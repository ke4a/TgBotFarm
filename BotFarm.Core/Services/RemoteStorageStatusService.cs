using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using FluentResults;
using Microsoft.Extensions.Logging;

namespace BotFarm.Core.Services;

/// <summary>
/// Reports whether backup copies are set up and how they went, and checks the connection to remote storage on request.
/// </summary>
/// <remarks>
/// The setup is <see cref="IRemoteBackupStore.Setup"/> as the store reports it; the latest outcomes come from
/// <see cref="IRemoteCopyStatusStore"/>. The latest failure is the newest stored failure when it is later than the
/// latest success. The connection check is <see cref="IRemoteBackupStore.CheckAccess"/>, logged with the target and the
/// administrator, never with a secret.
/// </remarks>
public sealed class RemoteStorageStatusService : IRemoteStorageStatusService
{

    private readonly IRemoteCopyStatusStore _statusStore;
    private readonly IRemoteBackupStore _remoteStore;
    private readonly ILogger<RemoteStorageStatusService> _logger;

    public RemoteStorageStatusService(
        IRemoteCopyStatusStore statusStore,
        IRemoteBackupStore remoteStore,
        ILogger<RemoteStorageStatusService> logger)
    {
        _statusStore = statusStore;
        _remoteStore = remoteStore;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<RemoteStorageView> GetView(CancellationToken cancellationToken = default)
    {
        var status = await _statusStore.GetAsync(cancellationToken);

        return new RemoteStorageView
        {
            Setup = _remoteStore.Setup,
            LastSuccessAt = status?.LastSuccessAt,
            LastFailure = status == null ? null : FindLastFailure(status)
        };
    }

    /// <inheritdoc />
    public async Task<Result> CheckConnection(string userName, CancellationToken cancellationToken = default)
    {
        var setup = _remoteStore.Setup;
        if (!setup.IsConfigured)
        {
            _logger.LogWarning(
                "Connection check by {UserName} skipped: backup copies are not set up; '{Setting}' is missing.",
                userName,
                setup.MissingSetting);
            return Result.Fail("Backup copies are not set up.");
        }

        try
        {
            await _remoteStore.CheckAccess(cancellationToken);
        }
        catch (RemoteStorageException ex)
        {
            return Fail(ex.Reason, setup.Target, userName, ex);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Fail(BackupOperationFailure.Unexpected, setup.Target, userName, ex);
        }

        _logger.LogInformation(
            "Connection to remote storage {Target} checked by {UserName}: it can be written.",
            setup.Target,
            userName);
        return Result.Ok();
    }

    private Result Fail(BackupOperationFailure reason, string? target, string userName, Exception exception)
    {
        _logger.LogWarning(
            exception,
            "Connection check of remote storage {Target} by {UserName} failed: {Reason}",
            target,
            userName,
            reason.ToEnglishText());
        return Result.Fail(reason.ToFailure());
    }

    private static LastCopyFailure? FindLastFailure(RemoteCopyStatus status)
    {
        var newest = status.FailedCopies
            .SelectMany(bot => bot.Value.Select(failure => (BotName: bot.Key, Failure: failure)))
            .OrderByDescending(entry => entry.Failure.At)
            .FirstOrDefault();
        if (newest.Failure == null || newest.Failure.At <= status.LastSuccessAt)
        {
            return null;
        }

        return new LastCopyFailure
        {
            At = newest.Failure.At,
            BotName = newest.BotName,
            BackupName = newest.Failure.BackupName,
            Reason = newest.Failure.Reason
        };
    }
}
