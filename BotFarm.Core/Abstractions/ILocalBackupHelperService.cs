using BotFarm.Core.Models;
using FluentResults;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Manages backup archives on local disk. Never sends alerts: callers report failures.
/// </summary>
public interface ILocalBackupHelperService
{
    /// <summary>
    /// Removes the bot's archives beyond the newest <paramref name="maxBackupsToKeep"/>, ordered by archive date, and
    /// partial downloads left over from interrupted transfers. An archive another backup operation is working on is
    /// kept until a later cleanup. Stops at the first file that cannot be removed.
    /// </summary>
    /// <returns>The archives that were removed, and the error that stopped the cleanup, if any.</returns>
    BackupCleanupResult CleanupBackups(string botName, int maxBackupsToKeep);

    /// <summary>
    /// Adds a verified download as the bot's archive <paramref name="backupName"/>, moving the file at
    /// <paramref name="partialPath"/> from <see cref="PrepareDownloadPath"/> into place.
    /// </summary>
    /// <returns>
    /// The archive's full path, or a failure carrying a <see cref="ReasonError{TReason}"/> of
    /// <see cref="BackupOperationFailure"/>, leaving every file as it was:
    /// <see cref="BackupOperationFailure.NotFound"/> when the name is not a plain file name, and
    /// <see cref="BackupOperationFailure.Unexpected"/> when <paramref name="partialPath"/> is not in the bot's backups
    /// folder or an archive with that name already exists.
    /// </returns>
    Result<string> AddDownloadedArchive(string botName, string partialPath, string backupName);

    /// <summary>
    /// The full path for a new archive of the bot, named after the current time, creating the bot's backups folder
    /// when needed. Nothing is written to the path.
    /// </summary>
    /// <exception cref="IOException">The backups folder could not be created.</exception>
    /// <exception cref="UnauthorizedAccessException">The backups folder could not be created.</exception>
    string CreateArchivePath(string botName);

    /// <summary>
    /// The full path of the bot's stored archive <paramref name="backupName"/>, or <see langword="null"/> when the
    /// name is not a plain file name or no such archive exists.
    /// </summary>
    string? FindArchivePath(string botName, string backupName);

    /// <summary>
    /// Lists the named bot's stored backup archives, newest first by archive date. Partial downloads are not listed.
    /// </summary>
    /// <returns>
    /// The archives, or a failure carrying a <see cref="ReasonError{TReason}"/> of <see cref="BackupOperationFailure"/>
    /// with <see cref="BackupOperationFailure.Unexpected"/> when the backups folder could not be read.
    /// </returns>
    Result<IEnumerable<BackupInfo>> GetBackupsList(string botName);

    /// <summary>
    /// Where a download of the bot's archive <paramref name="backupName"/> is written until it is verified, creating
    /// the bot's backups folder when needed. A file there is never listed as a backup.
    /// </summary>
    /// <returns>The path, or <see langword="null"/> when the name is not a plain file name.</returns>
    string? PrepareDownloadPath(string botName, string backupName);

    /// <summary>
    /// Deletes a stored backup archive.
    /// </summary>
    /// <returns>
    /// A failure carrying a <see cref="ReasonError{TReason}"/> of <see cref="BackupOperationFailure"/>:
    /// <see cref="BackupOperationFailure.NotFound"/> when the name is not a plain file name or no such archive exists,
    /// and <see cref="BackupOperationFailure.Unexpected"/> when the file could not be deleted.
    /// </returns>
    Result RemoveBackup(string fileName, string botName);
}
