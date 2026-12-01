using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using FluentResults;
using Microsoft.Extensions.Logging;

namespace BotFarm.Core.Services;

/// <summary>
/// Downloads a bot's cloud backup copy to the server as a verified local archive. Used by the operations that need a
/// backup that is only in cloud storage on the server: downloading it to the dashboard and restoring it.
/// </summary>
/// <remarks>
/// <para>
/// The caller holds the backup's lock from <see cref="BackupOperationGate"/> for the whole call, so one operation
/// can download and then use the archive under a single hold. This class never takes the lock itself.
/// </para>
/// <para>
/// A copy without a stored checksum cannot be verified and fails with
/// <see cref="BackupOperationFailure.ChecksumMismatch"/> before anything is transferred. When the server already has
/// an archive of that name with the copy's size and MD5 checksum, it is returned without
/// a transfer. Otherwise the download needs free space for the copy's size plus <see cref="FreeSpaceMargin"/>, is
/// written to the path from <see cref="ILocalBackupHelperService.PrepareDownloadPath"/>, is compared with the copy's
/// size and MD5 checksum through <see cref="ArchiveChecksum"/>, and only then is moved into place with
/// <see cref="ILocalBackupHelperService.AddDownloadedArchive"/>. The partial file is deleted on any failure and on
/// cancellation.
/// </para>
/// </remarks>
public sealed class CloudArchiveDownloader
{
    /// <summary>The share of the copy's size that must be free on top of the size itself.</summary>
    internal const double FreeSpaceMargin = 0.1;

    private const string LogPrefix = $"[{nameof(CloudArchiveDownloader)}]";

    private readonly ILocalBackupHelperService _localBackups;
    private readonly ICloudBackupStore _cloudStore;
    private readonly IDiskSpace _diskSpace;
    private readonly ArchiveChecksum _checksum;
    private readonly ILogger<CloudArchiveDownloader> _logger;

    public CloudArchiveDownloader(
        ILocalBackupHelperService localBackups,
        ICloudBackupStore cloudStore,
        IDiskSpace diskSpace,
        ArchiveChecksum checksum,
        ILogger<CloudArchiveDownloader> logger)
    {
        _localBackups = localBackups;
        _cloudStore = cloudStore;
        _diskSpace = diskSpace;
        _checksum = checksum;
        _logger = logger;
    }

    /// <summary>
    /// Ensures the server has a verified archive of the bot's cloud copy <paramref name="backupName"/>. The caller
    /// must hold the backup's lock from <see cref="BackupOperationGate"/>.
    /// </summary>
    /// <param name="userName">The administrator who requested the operation.</param>
    /// <returns>
    /// The local archive's path, or a failure carrying a <see cref="ReasonError{TReason}"/> of
    /// <see cref="BackupOperationFailure"/>.
    /// </returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task<Result<string>> Download(
        string botName,
        string backupName,
        string userName,
        CancellationToken cancellationToken)
    {
        CloudBackupCopy? copy;
        try
        {
            var copies = await _cloudStore.List(botName, cancellationToken);
            copy = copies.FirstOrDefault(candidate => string.Equals(candidate.Name, backupName, StringComparison.Ordinal));
        }
        catch (CloudStorageException ex)
        {
            return Fail(ex.Reason, botName, backupName, userName, ex);
        }

        if (copy == null)
        {
            return Fail(BackupOperationFailure.NotFound, botName, backupName, userName, null);
        }

        if (string.IsNullOrEmpty(copy.Md5))
        {
            return Fail(BackupOperationFailure.ChecksumMismatch, botName, backupName, userName, null);
        }

        var existingPath = _localBackups.FindArchivePath(botName, backupName);
        if (existingPath != null && await _checksum.Matches(existingPath, copy, cancellationToken))
        {
            _logger.LogInformation(
                "{LogPrefix} Backup '{BackupName}' of bot {BotName} is already on the server; nothing to download for {UserName}.",
                LogPrefix,
                backupName,
                botName,
                userName);
            return Result.Ok(existingPath);
        }

        var partialPath = _localBackups.PrepareDownloadPath(botName, backupName);
        if (partialPath == null)
        {
            return Fail(BackupOperationFailure.NotFound, botName, backupName, userName, null);
        }

        var needed = copy.Size + (long)Math.Ceiling(copy.Size * FreeSpaceMargin);
        if (_diskSpace.GetAvailableBytes(Path.GetDirectoryName(partialPath)!) < needed)
        {
            return Fail(BackupOperationFailure.NotEnoughSpace, botName, backupName, userName, null);
        }

        try
        {
            await _cloudStore.Download(botName, backupName, partialPath, cancellationToken);
            if (!await _checksum.HasContentOf(partialPath, copy, cancellationToken))
            {
                DeletePartial(partialPath);
                return Fail(BackupOperationFailure.ChecksumMismatch, botName, backupName, userName, null);
            }

            var added = await _localBackups.AddDownloadedArchive(botName, partialPath, backupName);
            var archivePath = added.IsSuccess ? _localBackups.FindArchivePath(botName, backupName) : null;
            if (archivePath == null)
            {
                DeletePartial(partialPath);
                return Fail(BackupOperationFailure.Unexpected, botName, backupName, userName, null);
            }

            _logger.LogInformation(
                "{LogPrefix} Downloaded backup '{BackupName}' of bot {BotName} from cloud storage for {UserName}.",
                LogPrefix,
                backupName,
                botName,
                userName);
            return Result.Ok(archivePath);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            DeletePartial(partialPath);
            throw;
        }
        catch (CloudStorageException ex)
        {
            DeletePartial(partialPath);
            return Fail(ex.Reason, botName, backupName, userName, ex);
        }
        catch (Exception ex)
        {
            DeletePartial(partialPath);
            return Fail(BackupOperationFailure.Unexpected, botName, backupName, userName, ex);
        }
    }

    private Result<string> Fail(
        BackupOperationFailure reason,
        string botName,
        string backupName,
        string userName,
        Exception? exception)
    {
        _logger.LogWarning(
            exception,
            "{LogPrefix} Backup '{BackupName}' of bot {BotName} could not be downloaded from cloud storage for {UserName}: {Reason}",
            LogPrefix,
            backupName,
            botName,
            userName,
            reason.ToEnglishText());
        return Result.Fail<string>(new ReasonError<BackupOperationFailure>(reason, reason.ToEnglishText()));
    }

    private void DeletePartial(string partialPath)
    {
        try
        {
            File.Delete(partialPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "{LogPrefix} Partial download '{PartialPath}' could not be deleted.", LogPrefix, partialPath);
        }
    }
}
