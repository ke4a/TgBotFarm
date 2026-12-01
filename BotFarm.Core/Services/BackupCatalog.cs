using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using FluentResults;
using Microsoft.Extensions.Logging;

namespace BotFarm.Core.Services;

/// <summary>
/// A bot's backups across the server and cloud storage.
/// </summary>
/// <remarks>
/// <para>
/// The list merges the server's archives from <see cref="ILocalBackupHelperService.GetBackupsList"/>, the cloud
/// copies from <see cref="ICloudBackupStore.List"/>, the stored failed copies and the archives
/// <see cref="IBackupCopyQueue"/> is copying. A server archive and a cloud copy are the same backup when they share a
/// name, size and MD5 checksum, compared through <see cref="ArchiveChecksum"/>. Reading cloud storage never creates
/// anything there.
/// </para>
/// <para>
/// Cloud storage is read only while <see cref="ICloudBackupStore.Setup"/> says backup copies are set up; the stored
/// failures come
/// from <see cref="ICloudCopyStatusStore"/>. A read that fails, or that
/// takes longer than <see cref="CloudReadTimeout"/>, gives <see cref="CloudListStatus.Unavailable"/>; the server's
/// archives are then listed with their stored failures and running copies, and a copy can still be requested.
/// </para>
/// </remarks>
public sealed class BackupCatalog : IBackupCatalog
{
    /// <summary>The longest time the cloud part of a list may take.</summary>
    internal static readonly TimeSpan CloudReadTimeout = TimeSpan.FromSeconds(10);

    private const string LogPrefix = $"[{nameof(BackupCatalog)}]";

    private readonly ILocalBackupHelperService _localBackups;
    private readonly ICloudBackupStore _cloudStore;
    private readonly ICloudCopyStatusStore _statusStore;
    private readonly IBackupCopyQueue _copyQueue;
    private readonly ArchiveChecksum _checksum;
    private readonly BackupRetention _retention;
    private readonly BackupOperationGate _gate;
    private readonly CloudArchiveDownloader _downloader;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<BackupCatalog> _logger;

    public BackupCatalog(
        ILocalBackupHelperService localBackups,
        ICloudBackupStore cloudStore,
        ICloudCopyStatusStore statusStore,
        IBackupCopyQueue copyQueue,
        ArchiveChecksum checksum,
        BackupRetention retention,
        BackupOperationGate gate,
        CloudArchiveDownloader downloader,
        TimeProvider timeProvider,
        ILogger<BackupCatalog> logger)
    {
        _localBackups = localBackups;
        _cloudStore = cloudStore;
        _statusStore = statusStore;
        _copyQueue = copyQueue;
        _checksum = checksum;
        _retention = retention;
        _gate = gate;
        _downloader = downloader;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<BackupList> List(string botName, CancellationToken cancellationToken = default)
    {
        var localResult = await _localBackups.GetBackupsList(botName);
        var local = localResult.ValueOrDefault?.ToList() ?? [];

        if (!_cloudStore.Setup.IsConfigured)
        {
            return Build(
                local.Select(backup => ServerEntry(backup, BackupLocation.ServerOnly, null)),
                CloudListStatus.NotConnected);
        }

        CloudCopyStatus? status;
        try
        {
            status = await _statusStore.GetAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "{LogPrefix} The copy status of bot {BotName} could not be read; listing the server's backups only.",
                LogPrefix,
                botName);
            return Build(
                local.Select(backup => ServerEntry(backup, BackupLocation.ServerOnly, null)),
                CloudListStatus.Unavailable);
        }

        var failures = FailuresOf(status, botName);
        var copies = await ReadCopies(botName, cancellationToken);
        if (copies == null)
        {
            return Build(
                local.Select(backup => WithCopyAllowed(LocalEntry(backup), null)),
                CloudListStatus.Unavailable);
        }

        var copiesByName = copies.ToDictionary(copy => copy.Name, StringComparer.Ordinal);
        var entries = new List<BackupEntry>();
        foreach (var backup in local)
        {
            copiesByName.TryGetValue(backup.Name, out var copy);
            var matches = copy != null && await MatchesLocal(botName, copy, cancellationToken);
            var entry = matches
                ? ServerEntry(backup, BackupLocation.ServerAndCloud, null)
                : LocalEntry(backup);
            entries.Add(WithCopyAllowed(entry, copies));
        }

        var localNames = local.Select(backup => backup.Name).ToHashSet(StringComparer.Ordinal);
        entries.AddRange(copies
            .Where(copy => !localNames.Contains(copy.Name))
            .Select(copy => new BackupEntry
            {
                Name = copy.Name,
                Size = copy.Size,
                Date = copy.Date,
                Location = BackupLocation.CloudOnly
            }));

        return Build(entries, CloudListStatus.Available);

        BackupEntry LocalEntry(BackupInfo backup)
        {
            if (_copyQueue.IsCopying(botName, backup.Name))
            {
                return ServerEntry(backup, BackupLocation.Copying, null);
            }

            return failures.TryGetValue(backup.Name, out var reason)
                ? ServerEntry(backup, BackupLocation.CopyFailed, reason)
                : ServerEntry(backup, BackupLocation.ServerOnly, null);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Runs under the backup's lock from <see cref="BackupOperationGate"/>, taken once for the whole delete. The
    /// local archive is deleted with <see cref="ILocalBackupHelperService.RemoveBackup"/> and the cloud copy with
    /// <see cref="ICloudBackupStore.Delete"/>, whose <see cref="CloudStorageException.Reason"/> is reported as is.
    /// When at least one requested place no longer holds the backup, because it was deleted there or was already
    /// missing, the archive's stored copy failure is removed, once per delete; if that fails, the error is logged and
    /// the outcomes are reported unchanged. Nothing is queued for copying.
    /// </remarks>
    public async Task<BackupDeleteResult> Delete(
        string botName,
        string backupName,
        BackupLocations locations,
        string userName)
    {
        var deleteServer = locations.HasFlag(BackupLocations.Server);
        var deleteCloud = locations.HasFlag(BackupLocations.Cloud);
        if (!deleteServer && !deleteCloud)
        {
            return new BackupDeleteResult();
        }

        using var hold = _gate.TryAcquire(botName, backupName);
        if (hold == null)
        {
            _logger.LogWarning(
                "{LogPrefix} Backup '{BackupName}' of bot {BotName} was not deleted for {UserName}: {Reason}",
                LogPrefix,
                backupName,
                botName,
                userName,
                BackupOperationFailure.Busy.ToEnglishText());
            return new BackupDeleteResult
            {
                Server = deleteServer ? BackupDeleteOutcome.Failed : BackupDeleteOutcome.NotRequested,
                ServerFailure = deleteServer ? BackupOperationFailure.Busy : null,
                Cloud = deleteCloud ? BackupDeleteOutcome.Failed : BackupDeleteOutcome.NotRequested,
                CloudFailure = deleteCloud ? BackupOperationFailure.Busy : null
            };
        }

        var result = new BackupDeleteResult();
        if (deleteServer)
        {
            var (outcome, failure) = await DeleteFromServer(botName, backupName, userName);
            result = result with { Server = outcome, ServerFailure = failure };
        }

        if (deleteCloud)
        {
            var (outcome, failure) = await DeleteFromCloud(botName, backupName, userName);
            result = result with { Cloud = outcome, CloudFailure = failure };
        }

        if (IsGone(result.Server) || IsGone(result.Cloud))
        {
            await RemoveStoredFailure(botName, backupName);
        }

        return result;

        static bool IsGone(BackupDeleteOutcome outcome) =>
            outcome is BackupDeleteOutcome.Deleted or BackupDeleteOutcome.NotFound;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Runs under the backup's lock from <see cref="BackupOperationGate"/> and fails with
    /// <see cref="BackupOperationFailure.Busy"/> while another action holds it. The transfer and its checks are
    /// <see cref="CloudArchiveDownloader.Download"/>.
    /// </remarks>
    public async Task<Result<string>> DownloadFromCloud(
        string botName,
        string backupName,
        string userName,
        CancellationToken cancellationToken = default)
    {
        using var hold = _gate.TryAcquire(botName, backupName);
        if (hold == null)
        {
            _logger.LogWarning(
                "{LogPrefix} Backup '{BackupName}' of bot {BotName} was not downloaded for {UserName}: {Reason}",
                LogPrefix,
                backupName,
                botName,
                userName,
                BackupOperationFailure.Busy.ToEnglishText());
            return Result.Fail<string>(new ReasonError<BackupOperationFailure>(
                BackupOperationFailure.Busy,
                BackupOperationFailure.Busy.ToEnglishText()));
        }

        return await _downloader.Download(botName, backupName, userName, cancellationToken);
    }

    private async Task<(BackupDeleteOutcome Outcome, BackupOperationFailure? Failure)> DeleteFromServer(
        string botName,
        string backupName,
        string userName)
    {
        const string place = nameof(BackupLocations.Server);
        Result removal;
        try
        {
            removal = await _localBackups.RemoveBackup(backupName, botName);
        }
        catch (Exception ex)
        {
            LogDeleteFailure(ex, botName, backupName, place, userName, BackupOperationFailure.Unexpected);
            return (BackupDeleteOutcome.Failed, BackupOperationFailure.Unexpected);
        }

        if (removal.IsSuccess)
        {
            LogDeleted(botName, backupName, place, userName);
            return (BackupDeleteOutcome.Deleted, null);
        }

        var reason = removal.Errors.OfType<ReasonError<BackupOperationFailure>>().FirstOrDefault()?.Reason
                     ?? BackupOperationFailure.Unexpected;
        if (reason == BackupOperationFailure.NotFound)
        {
            LogNotFound(botName, backupName, place, userName);
            return (BackupDeleteOutcome.NotFound, null);
        }

        LogDeleteFailure(null, botName, backupName, place, userName, reason);
        return (BackupDeleteOutcome.Failed, reason);
    }

    private async Task<(BackupDeleteOutcome Outcome, BackupOperationFailure? Failure)> DeleteFromCloud(
        string botName,
        string backupName,
        string userName)
    {
        const string place = nameof(BackupLocations.Cloud);
        try
        {
            await _cloudStore.Delete(botName, backupName, CancellationToken.None);
            LogDeleted(botName, backupName, place, userName);
            return (BackupDeleteOutcome.Deleted, null);
        }
        catch (CloudStorageException ex) when (ex.Reason == BackupOperationFailure.NotFound)
        {
            LogNotFound(botName, backupName, place, userName);
            return (BackupDeleteOutcome.NotFound, null);
        }
        catch (CloudStorageException ex)
        {
            LogDeleteFailure(ex, botName, backupName, place, userName, ex.Reason);
            return (BackupDeleteOutcome.Failed, ex.Reason);
        }
        catch (Exception ex)
        {
            LogDeleteFailure(ex, botName, backupName, place, userName, BackupOperationFailure.Unexpected);
            return (BackupDeleteOutcome.Failed, BackupOperationFailure.Unexpected);
        }
    }

    private async Task RemoveStoredFailure(string botName, string backupName)
    {
        try
        {
            await _statusStore.RemoveFailuresAsync(botName, [backupName], CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "{LogPrefix} The stored copy failure of deleted backup '{BackupName}' of bot {BotName} could not be removed.",
                LogPrefix,
                backupName,
                botName);
        }
    }

    private void LogDeleted(string botName, string backupName, string place, string userName) =>
        _logger.LogInformation(
            "{LogPrefix} Deleted backup '{BackupName}' of bot {BotName} from {Place} for {UserName}.",
            LogPrefix,
            backupName,
            botName,
            place,
            userName);

    private void LogNotFound(string botName, string backupName, string place, string userName) =>
        _logger.LogInformation(
            "{LogPrefix} Backup '{BackupName}' of bot {BotName} was already gone from {Place} when {UserName} deleted it.",
            LogPrefix,
            backupName,
            botName,
            place,
            userName);

    private void LogDeleteFailure(
        Exception? exception,
        string botName,
        string backupName,
        string place,
        string userName,
        BackupOperationFailure reason) =>
        _logger.LogWarning(
            exception,
            "{LogPrefix} Backup '{BackupName}' of bot {BotName} was not deleted from {Place} for {UserName}: {Reason}",
            LogPrefix,
            backupName,
            botName,
            place,
            userName,
            reason.ToEnglishText());

    /// <summary>
    /// The bot's cloud copies, or <see langword="null"/> when cloud storage could not be read in time.
    /// </summary>
    private async Task<IReadOnlyList<CloudBackupCopy>?> ReadCopies(string botName, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(CloudReadTimeout, _timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            return await _cloudStore.List(botName, linked.Token).WaitAsync(CloudReadTimeout, _timeProvider, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            _logger.LogWarning(
                ex,
                "{LogPrefix} Cloud storage did not list the copies of bot {BotName} within {Timeout}.",
                LogPrefix,
                botName,
                CloudReadTimeout);
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "{LogPrefix} Cloud storage could not list the copies of bot {BotName}.",
                LogPrefix,
                botName);
            return null;
        }
    }

    private async Task<bool> MatchesLocal(string botName, CloudBackupCopy copy, CancellationToken cancellationToken)
    {
        var path = _localBackups.FindArchivePath(botName, copy.Name);
        if (path == null)
        {
            return false;
        }

        try
        {
            return await _checksum.Matches(path, copy, cancellationToken);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(
                ex,
                "{LogPrefix} Backup '{BackupName}' of bot {BotName} could not be compared with its cloud copy.",
                LogPrefix,
                copy.Name,
                botName);
            return false;
        }
    }

    /// <summary>
    /// Sets <see cref="BackupEntry.CanCopyToCloud"/> for a server backup while backup copies are set up. With
    /// <paramref name="copies"/> known, a copy is not offered when the bot already has
    /// <see cref="BackupRetention.KeepInCloud"/> copies and the backup is older than the oldest of them.
    /// </summary>
    private BackupEntry WithCopyAllowed(BackupEntry entry, IReadOnlyList<CloudBackupCopy>? copies)
    {
        if (entry.Location is not (BackupLocation.ServerOnly or BackupLocation.CopyFailed))
        {
            return entry;
        }

        var removedAtOnce = copies != null
            && copies.Count >= _retention.KeepInCloud
            && entry.Date < copies.Min(copy => copy.Date);

        return entry with { CanCopyToCloud = !removedAtOnce };
    }

    private static IReadOnlyDictionary<string, BackupOperationFailure> FailuresOf(
        CloudCopyStatus? status,
        string botName)
    {
        if (status == null || !status.FailedCopies.TryGetValue(botName, out var failures))
        {
            return new Dictionary<string, BackupOperationFailure>();
        }

        return failures
            .GroupBy(failure => failure.BackupName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.MaxBy(failure => failure.At)!.Reason, StringComparer.Ordinal);
    }

    private static BackupEntry ServerEntry(BackupInfo backup, BackupLocation location, BackupOperationFailure? reason) =>
        new()
        {
            Name = backup.Name,
            Size = backup.Size,
            Date = backup.Date,
            Location = location,
            FailureReason = reason
        };

    private static BackupList Build(IEnumerable<BackupEntry> entries, CloudListStatus status) => new()
    {
        Entries = entries
            .OrderByDescending(entry => entry.Date)
            .ThenBy(entry => entry.Name, BackupArchiveName.NewestFirst)
            .ToList(),
        CloudStatus = status
    };
}
