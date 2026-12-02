using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using FluentResults;
using Microsoft.Extensions.Logging;

namespace BotFarm.Core.Services;

/// <summary>
/// Downloads a bot's remote backup copy to the server as a verified local archive. Used by the operations that need a
/// backup that is only in remote storage on the server: downloading it to the dashboard and restoring it.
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
public sealed class RemoteArchiveDownloader
{
    /// <summary>The share of the copy's size that must be free on top of the size itself.</summary>
    internal const double FreeSpaceMargin = 0.1;


    private readonly ILocalBackupHelperService _localBackups;
    private readonly IRemoteBackupStore _remoteStore;
    private readonly IDiskSpace _diskSpace;
    private readonly ArchiveChecksum _checksum;
    private readonly ILogger<RemoteArchiveDownloader> _logger;

    public RemoteArchiveDownloader(
        ILocalBackupHelperService localBackups,
        IRemoteBackupStore remoteStore,
        IDiskSpace diskSpace,
        ArchiveChecksum checksum,
        ILogger<RemoteArchiveDownloader> logger)
    {
        _localBackups = localBackups;
        _remoteStore = remoteStore;
        _diskSpace = diskSpace;
        _checksum = checksum;
        _logger = logger;
    }

    /// <summary>
    /// Ensures the server has a verified archive of the bot's remote copy <paramref name="backupName"/>. The caller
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
        RemoteBackupCopy? copy;
        try
        {
            var copies = await _remoteStore.List(botName, cancellationToken);
            copy = copies.FirstOrDefault(candidate => string.Equals(candidate.Name, backupName, StringComparison.Ordinal));
        }
        catch (RemoteStorageException ex)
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
                "Backup '{BackupName}' of bot {BotName} is already on the server; nothing to download for {UserName}.",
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
            await _remoteStore.Download(botName, backupName, partialPath, cancellationToken);
            if (!await _checksum.HasContentOf(partialPath, copy, cancellationToken))
            {
                DeletePartial(partialPath);
                return Fail(BackupOperationFailure.ChecksumMismatch, botName, backupName, userName, null);
            }

            var added = _localBackups.AddDownloadedArchive(botName, partialPath, backupName);
            if (added.IsFailed)
            {
                DeletePartial(partialPath);
                return Fail(BackupOperationFailure.Unexpected, botName, backupName, userName, null);
            }

            _logger.LogInformation(
                "Downloaded backup '{BackupName}' of bot {BotName} from remote storage for {UserName}.",
                backupName,
                botName,
                userName);
            return Result.Ok(added.Value);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            DeletePartial(partialPath);
            throw;
        }
        catch (RemoteStorageException ex)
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
            "Backup '{BackupName}' of bot {BotName} could not be downloaded from remote storage for {UserName}: {Reason}",
            backupName,
            botName,
            userName,
            reason.ToEnglishText());
        return Result.Fail<string>(reason.ToFailure());
    }

    private void DeletePartial(string partialPath)
    {
        try
        {
            File.Delete(partialPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Partial download '{PartialPath}' could not be deleted.", partialPath);
        }
    }
}
