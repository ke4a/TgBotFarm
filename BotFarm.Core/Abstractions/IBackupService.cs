using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Coordinates backup and restore operations for bot databases.
/// </summary>
public interface IBackupService
{
    /// <summary>
    /// Creates a new backup archive for the bot named <paramref name="botName"/>. After a successful backup, the
    /// bot's archives beyond the server limit are removed and the new archive is queued for copying to remote storage.
    /// </summary>
    /// <param name="botName">The bot whose database is backed up.</param>
    /// <param name="cancellationToken">Stops the backup; a partially written archive is removed.</param>
    /// <returns>The file name of the new archive.</returns>
    /// <exception cref="BackupException">
    /// The backup failed: <see cref="BackupOperationFailure.NoDatabase"/> when the bot has no database,
    /// <see cref="BackupOperationFailure.UpdatesNotPaused"/> when the bot's updates could not be paused, and
    /// <see cref="BackupOperationFailure.BackupFailed"/> when the archive could not be written.
    /// </exception>
    /// <exception cref="OperationCanceledException">The backup was cancelled through <paramref name="cancellationToken"/>.</exception>
    Task<string> BackupDatabase(string botName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Restores the named backup archive into the bot database. No other action can run on the backup until the
    /// restore ends.
    /// </summary>
    /// <exception cref="BackupException">
    /// The restore failed: <see cref="BackupOperationFailure.Busy"/> when another action is running on the backup,
    /// <see cref="BackupOperationFailure.NotFound"/> when the bot has no stored archive with that name,
    /// <see cref="BackupOperationFailure.UpdatesNotPaused"/> when the bot's updates could not be paused, and
    /// <see cref="BackupOperationFailure.RestoreFailed"/> when the archive could not be restored.
    /// </exception>
    Task RestoreBackup(string backupName, string botName);

    /// <summary>
    /// Downloads the remote copy <paramref name="backupName"/> of the bot named <paramref name="botName"/> as a
    /// verified local archive, then restores it like <see cref="RestoreBackup"/>. The archive stays on the server
    /// afterwards. No other action can run on the backup until the restore ends.
    /// </summary>
    /// <param name="userName">The administrator who requested the restore.</param>
    /// <exception cref="BackupException">
    /// The download failed, and nothing was restored, or the restore failed as in <see cref="RestoreBackup"/>.
    /// </exception>
    Task RestoreFromRemote(string backupName, string botName, string userName);
}
