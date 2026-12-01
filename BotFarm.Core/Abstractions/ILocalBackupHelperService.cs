using BotFarm.Core.Models;
using FluentResults;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Manages backup archives on local disk.
/// </summary>
public interface ILocalBackupHelperService
{
    /// <summary>
    /// Removes the bot's archives beyond the newest <paramref name="maxBackupsToKeep"/>, ordered by archive date, and
    /// partial downloads left over from interrupted transfers.
    /// </summary>
    /// <returns>The names of the archives that were removed; empty when none were.</returns>
    Task<IReadOnlyList<string>> CleanupBackups(string botName, int maxBackupsToKeep);

    /// <summary>
    /// Adds a verified download as the bot's archive <paramref name="backupName"/>, moving the file at
    /// <paramref name="partialPath"/> from <see cref="PrepareDownloadPath"/> into place.
    /// </summary>
    /// <returns>
    /// A failure, leaving every file as it was, when an archive with that name already exists, the name is not a plain
    /// file name, or <paramref name="partialPath"/> is not in the bot's backups folder.
    /// </returns>
    Task<Result> AddDownloadedArchive(string botName, string partialPath, string backupName);

    /// <summary>
    /// Creates an empty archive file ready to be populated with backup contents.
    /// </summary>
    Task<string> CreateArchive(string botName);

    /// <summary>
    /// The full path of the bot's stored archive <paramref name="backupName"/>, or <see langword="null"/> when the
    /// name is not a plain file name or no such archive exists. Sends no alert.
    /// </summary>
    string? FindArchivePath(string botName, string backupName);

    /// <summary>
    /// Resolves the full path to a stored backup archive.
    /// </summary>
    Task<string> GetBackupPath(string fileName, string botName);

    /// <summary>
    /// Lists the named bot's stored backup archives, newest first by archive date. Partial downloads are not listed.
    /// </summary>
    /// <returns>
    /// The archives, or a failure carrying a <see cref="ReasonError{TReason}"/> of <see cref="BackupOperationFailure"/>
    /// with <see cref="BackupOperationFailure.Unexpected"/> when the backups folder could not be read.
    /// </returns>
    Task<Result<IEnumerable<BackupInfo>>> GetBackupsList(string botName);

    /// <summary>
    /// Where a download of the bot's archive <paramref name="backupName"/> is written until it is verified, creating
    /// the bot's backups folder when needed. A file there is never listed as a backup.
    /// </summary>
    /// <returns>The path, or <see langword="null"/> when the name is not a plain file name.</returns>
    string? PrepareDownloadPath(string botName, string backupName);

    /// <summary>
    /// Deletes a stored backup archive. Sends no alert.
    /// </summary>
    /// <returns>
    /// A failure carrying a <see cref="ReasonError{TReason}"/> of <see cref="BackupOperationFailure"/>:
    /// <see cref="BackupOperationFailure.NotFound"/> when the name is not a plain file name or no such archive exists,
    /// and <see cref="BackupOperationFailure.Unexpected"/> when the file could not be deleted.
    /// </returns>
    Task<Result> RemoveBackup(string fileName, string botName);
}
