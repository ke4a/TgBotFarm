using System.Threading.Channels;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Telemetry;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BotFarm.Core.Services;

/// <summary>
/// Copies queued backup archives to remote storage one at a time, applies the remote retention limit and alerts the
/// bot's admin chat when a copy fails.
/// </summary>
/// <remarks>
/// A problem with the storage settings is alerted once per bot until a copy for it succeeds. Other failures are not
/// alerted meanwhile, because a server that has just rejected a sign-in may refuse new connections for a while. A
/// failed archive is copied again only when it is queued again.
/// </remarks>
public sealed class BackupCopyWorker : BackgroundService, IBackupCopyQueue
{

    private readonly IRemoteCopyStatusStore _statusStore;
    private readonly IRemoteBackupStore _remoteStore;
    private readonly BackupOperationGate _gate;
    private readonly ArchiveChecksum _checksum;
    private readonly IOptionsMonitor<BackupRetentionOptions> _retention;
    private readonly ILocalBackupHelperService _localBackups;
    private readonly INotificationService _notificationService;
    private readonly BotEventMetrics _eventMetrics;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<BackupCopyWorker> _logger;

    private readonly Channel<BackupKey> _queue =
        Channel.CreateUnbounded<BackupKey>(new UnboundedChannelOptions { SingleReader = true });

    private readonly object _pendingSync = new();
    private readonly HashSet<BackupKey> _pending = [];

    public BackupCopyWorker(
        IRemoteCopyStatusStore statusStore,
        IRemoteBackupStore remoteStore,
        BackupOperationGate gate,
        ArchiveChecksum checksum,
        IOptionsMonitor<BackupRetentionOptions> retention,
        ILocalBackupHelperService localBackups,
        INotificationService notificationService,
        BotEventMetrics eventMetrics,
        TimeProvider timeProvider,
        ILogger<BackupCopyWorker> logger)
    {
        _statusStore = statusStore;
        _remoteStore = remoteStore;
        _gate = gate;
        _checksum = checksum;
        _retention = retention;
        _localBackups = localBackups;
        _notificationService = notificationService;
        _eventMetrics = eventMetrics;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public event Action<string, string>? CopyFinished;

    /// <inheritdoc />
    public void QueueArchive(string botName, string backupName)
    {
        var key = new BackupKey(botName, backupName);
        lock (_pendingSync)
        {
            if (!_pending.Add(key))
            {
                return;
            }
        }

        _queue.Writer.TryWrite(key);
    }

    /// <inheritdoc />
    public bool IsCopying(string botName, string backupName)
    {
        lock (_pendingSync)
        {
            return _pending.Contains(new BackupKey(botName, backupName));
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var archive in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await CopyAsync(archive.BotName, archive.BackupName, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    _logger.LogInformation(
                        "Copy of backup '{BackupName}' of bot {BotName} was cancelled because the app is stopping.",
                        archive.BackupName,
                        archive.BotName);
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogError(
                        ex,
                        "Copy of backup '{BackupName}' of bot {BotName} could not be processed.",
                        archive.BackupName,
                        archive.BotName);
                }
                finally
                {
                    Finish(archive);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // the host is stopping
        }
    }

    private void Finish(BackupKey archive)
    {
        lock (_pendingSync)
        {
            _pending.Remove(archive);
        }

        try
        {
            CopyFinished?.Invoke(archive.BotName, archive.BackupName);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "A handler of the finished copy of backup '{BackupName}' of bot {BotName} failed.",
                archive.BackupName,
                archive.BotName);
        }
    }

    private async Task CopyAsync(string botName, string backupName, CancellationToken cancellationToken)
    {
        if (!_remoteStore.Setup.IsConfigured)
        {
            _logger.LogDebug(
                "Backup '{BackupName}' of bot {BotName} is not copied because backup copies are not set up.",
                backupName,
                botName);
            return;
        }

        using var hold = await _gate.AcquireAsync(botName, backupName, cancellationToken);

        var localPath = _localBackups.FindArchivePath(botName, backupName);
        if (localPath == null)
        {
            _logger.LogInformation(
                "Backup '{BackupName}' of bot {BotName} is not copied because it is no longer on the server.",
                backupName,
                botName);
            return;
        }

        IReadOnlyList<RemoteBackupCopy> copies;
        bool uploaded;
        long size;
        try
        {
            copies = await _remoteStore.List(botName, cancellationToken);
            var existing = copies.FirstOrDefault(c => string.Equals(c.Name, backupName, StringComparison.Ordinal));
            if (existing != null && await _checksum.HasContentOf(localPath, existing, cancellationToken))
            {
                uploaded = false;
                size = existing.Size;
            }
            else
            {
                var md5 = await _checksum.GetMd5Async(localPath, cancellationToken);
                size = new FileInfo(localPath).Length;
                await _remoteStore.Upload(botName, localPath, md5, cancellationToken);
                uploaded = true;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (BackupException ex)
        {
            await RecordFailure(botName, backupName, ex.Reason, ex);
            return;
        }
        catch (Exception ex)
        {
            await RecordFailure(botName, backupName, BackupOperationFailure.Unexpected, ex);
            return;
        }

        await RecordSuccess(botName, backupName, size, uploaded, cancellationToken);
        await ApplyRetention(botName, backupName, copies.Select(c => c.Name).Append(backupName), cancellationToken);
    }

    private async Task RecordSuccess(
        string botName,
        string backupName,
        long size,
        bool uploaded,
        CancellationToken cancellationToken)
    {
        if (uploaded)
        {
            _eventMetrics.Record(botName, BotEvent.BackupUploaded);
            _logger.LogInformation(
                "Backup '{BackupName}' of bot {BotName} copied to remote storage ({Size} bytes).",
                backupName,
                botName,
                size);
        }
        else
        {
            _logger.LogInformation(
                "Backup '{BackupName}' of bot {BotName} already has a matching copy in remote storage.",
                backupName,
                botName);
        }

        try
        {
            await _statusStore.RecordCopySuccessAsync(
                botName, backupName, _timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        }
        catch (PersistenceException ex)
        {
            _logger.LogError(
                ex,
                "The copy of backup '{BackupName}' of bot {BotName} could not be recorded.",
                backupName,
                botName);
        }
    }

    private async Task RecordFailure(
        string botName,
        string backupName,
        BackupOperationFailure reason,
        Exception? exception)
    {
        _logger.LogWarning(
            exception,
            "Backup '{BackupName}' of bot {BotName} could not be copied to remote storage: {Reason}.",
            backupName,
            botName,
            reason);

        try
        {
            await _statusStore.RecordCopyFailureAsync(
                botName, backupName, reason, _timeProvider.GetUtcNow().UtcDateTime);
        }
        catch (PersistenceException ex)
        {
            _logger.LogError(
                ex,
                "The failed copy of backup '{BackupName}' of bot {BotName} could not be recorded.",
                backupName,
                botName);
        }

        if (reason is BackupOperationFailure.AccessRejected
            or BackupOperationFailure.HostKeyMismatch
            or BackupOperationFailure.PrivateKeyUnreadable)
        {
            await AlertSettingsMustBeFixed(botName, reason);
            return;
        }

        if (await IsAlerted(botName))
        {
            return;
        }

        await _notificationService.SendErrorNotification(
            $"Backup '{backupName}' of bot {botName} could not be copied to the SFTP server. {reason.ToEnglishText()}",
            botName);
    }

    // An unreadable status counts as not alerted, so an alert is sent rather than lost.
    private async Task<bool> IsAlerted(string botName)
    {
        try
        {
            var status = await _statusStore.GetAsync();
            return status?.AlertedBots.Contains(botName) == true;
        }
        catch (PersistenceException ex)
        {
            _logger.LogError(
                ex,
                "The alerted bots could not be read; the copy failure of bot {BotName} is alerted.",
                botName);
            return false;
        }
    }

    private async Task AlertSettingsMustBeFixed(string botName, BackupOperationFailure reason)
    {
        try
        {
            if (!await _statusStore.TryAddAlertedBotAsync(botName))
            {
                return;
            }
        }
        catch (PersistenceException ex)
        {
            _logger.LogError(
                ex,
                "The alert for bot {BotName} could not be recorded; it is sent anyway.",
                botName);
        }

        _logger.LogError(
            "Backups of bot {BotName} are not copied to remote storage until its settings are fixed: {Reason}",
            botName,
            reason.ToEnglishText());
        await _notificationService.SendErrorNotification(
            $"Backups of bot {botName} are not copied to the SFTP server. {reason.ToEnglishText()} Fix the backup copy settings on the dashboard.",
            botName);
    }

    // The caller holds the lock of heldBackupName, so that copy is deleted without taking it again.
    private async Task ApplyRetention(
        string botName,
        string heldBackupName,
        IEnumerable<string> copyNames,
        CancellationToken cancellationToken)
    {
        var expired = BackupArchiveName.SelectExpired(copyNames.Distinct(StringComparer.Ordinal), _retention.CurrentValue.KeepRemote);
        if (expired.Count == 0)
        {
            return;
        }

        var removed = new List<string>();
        foreach (var name in expired)
        {
            var heldByCaller = string.Equals(name, heldBackupName, StringComparison.Ordinal);
            using var hold = heldByCaller ? null : _gate.TryAcquire(botName, name);
            if (!heldByCaller && hold == null)
            {
                _logger.LogInformation(
                    "Remote retention kept copy '{BackupName}' of bot {BotName} because another action is running on it.",
                    name,
                    botName);
                continue;
            }

            try
            {
                await _remoteStore.Delete(botName, name, cancellationToken);
                removed.Add(name);
                _logger.LogInformation(
                    "Remote retention removed copy '{BackupName}' of bot {BotName}.",
                    name,
                    botName);
            }
            catch (BackupException ex) when (ex.Reason == BackupOperationFailure.NotFound)
            {
                removed.Add(name);
            }
            catch (BackupException ex)
            {
                _logger.LogWarning(
                    ex,
                    "Remote retention could not remove copy '{BackupName}' of bot {BotName}: {Reason}.",
                    name,
                    botName,
                    ex.Reason);
            }
        }

        if (removed.Count == 0)
        {
            return;
        }

        try
        {
            await _statusStore.RemoveFailuresAsync(botName, removed, cancellationToken);
        }
        catch (PersistenceException ex)
        {
            _logger.LogError(
                ex,
                "The failures of the copies removed by retention for bot {BotName} could not be removed.",
                botName);
        }
    }
}
