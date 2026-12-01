using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using FluentResults;
using Microsoft.Extensions.Logging;

namespace BotFarm.Core.Services;

/// <summary>
/// Reports whether backup copies are set up and how they went, and checks the connection to cloud storage on request.
/// </summary>
/// <remarks>
/// Whether copies are set up, the first missing setting and the target come from <see cref="ICloudBackupStore.Setup"/>;
/// the
/// latest outcomes come from <see cref="ICloudCopyStatusStore"/>. The latest failure is the newest stored failure
/// when it is later than the latest success. The connection check is <see cref="ICloudBackupStore.CheckAccess"/>,
/// logged with the target and the administrator, never with a secret.
/// </remarks>
public sealed class CloudStorageStatusService : ICloudStorageStatusService
{
    private const string LogPrefix = $"[{nameof(CloudStorageStatusService)}]";

    private readonly ICloudCopyStatusStore _statusStore;
    private readonly ICloudBackupStore _cloudStore;
    private readonly ILogger<CloudStorageStatusService> _logger;

    public CloudStorageStatusService(
        ICloudCopyStatusStore statusStore,
        ICloudBackupStore cloudStore,
        ILogger<CloudStorageStatusService> logger)
    {
        _statusStore = statusStore;
        _cloudStore = cloudStore;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<CloudStorageView> GetView(CancellationToken cancellationToken = default)
    {
        var setup = _cloudStore.Setup;
        var status = await _statusStore.GetAsync(cancellationToken);

        return new CloudStorageView
        {
            Availability = setup.IsConfigured
                ? CloudStorageAvailability.Configured
                : CloudStorageAvailability.NotConfigured,
            MissingSetting = setup.IsConfigured ? null : setup.MissingSetting,
            Target = setup.IsConfigured ? setup.Target : null,
            LastSuccessAt = status?.LastSuccessAt,
            LastFailure = status == null ? null : FindLastFailure(status)
        };
    }

    /// <inheritdoc />
    public async Task<Result> CheckConnection(string userName, CancellationToken cancellationToken = default)
    {
        var setup = _cloudStore.Setup;
        if (!setup.IsConfigured)
        {
            _logger.LogWarning(
                "{LogPrefix} Connection check by {UserName} skipped: backup copies are not set up; '{Setting}' is missing.",
                LogPrefix,
                userName,
                setup.MissingSetting);
            return Result.Fail("Backup copies are not set up.");
        }

        try
        {
            await _cloudStore.CheckAccess(cancellationToken);
        }
        catch (CloudStorageException ex)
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
            "{LogPrefix} Connection to cloud storage {Target} checked by {UserName}: it can be written.",
            LogPrefix,
            setup.Target,
            userName);
        return Result.Ok();
    }

    private Result Fail(BackupOperationFailure reason, string? target, string userName, Exception exception)
    {
        _logger.LogWarning(
            exception,
            "{LogPrefix} Connection check of cloud storage {Target} by {UserName} failed: {Reason}",
            LogPrefix,
            target,
            userName,
            reason.ToEnglishText());
        return Result.Fail(new ReasonError<BackupOperationFailure>(reason, reason.ToEnglishText()));
    }

    private static LastCopyFailure? FindLastFailure(CloudCopyStatus status)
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
