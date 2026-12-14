using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Manages backup archives on local disk. Never sends alerts: callers report failures.
/// </summary>
public interface ILocalBackupHelperService
{
    /// <summary>
    /// Removes the bot's archives beyond the newest <paramref name="maxBackupsToKeep"/>, and partial downloads left
    /// over from interrupted transfers. An archive another backup operation is working on is kept.
    /// </summary>
    BackupCleanupResult CleanupBackups(string botName, int maxBackupsToKeep);

    /// <summary>
    /// Adds a verified download at <paramref name="partialPath"/> as the bot's archive <paramref name="backupName"/>,
    /// moving the file into place.
    /// </summary>
    /// <returns>The archive's full path.</returns>
    /// <exception cref="BackupException">An archive with that name already exists or the file could not be moved. Every
    /// file is left as it was.</exception>
    string AddDownloadedArchive(string botName, string partialPath, string backupName);

    /// <summary>
    /// The full path for a new archive of the bot, named after the current time. Creates the bot's backups folder when
    /// needed, but not the file.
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
    /// <exception cref="BackupException">
    /// <see cref="BackupOperationFailure.Unexpected"/>: the backups folder could not be read.
    /// </exception>
    IEnumerable<BackupInfo> GetBackupsList(string botName);

    /// <summary>
    /// Where a download of the bot's archive <paramref name="backupName"/> is written until it is verified. A file
    /// there is never listed as a backup.
    /// </summary>
    /// <returns>The path, or <see langword="null"/> when the name is not a plain file name.</returns>
    string? PrepareDownloadPath(string botName, string backupName);

    /// <summary>
    /// Deletes a stored backup archive.
    /// </summary>
    /// <exception cref="BackupException">There is no such archive (<see cref="BackupOperationFailure.NotFound"/>), or
    /// the file could not be deleted (<see cref="BackupOperationFailure.Unexpected"/>).</exception>
    void RemoveBackup(string fileName, string botName);
}
