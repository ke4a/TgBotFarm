using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Coordinates backup and restore operations for bot databases.
/// </summary>
public interface IBackupService
{
    /// <summary>
    /// Creates a new backup archive for the bot, removes its archives beyond the server limit and queues the new one
    /// for copying to remote storage.
    /// </summary>
    /// <returns>The file name of the new archive.</returns>
    /// <exception cref="BackupException">The backup failed: <see cref="BackupOperationFailure.NoDatabase"/>,
    /// <see cref="BackupOperationFailure.UpdatesNotPaused"/> or
    /// <see cref="BackupOperationFailure.BackupFailed"/>.</exception>
    /// <exception cref="OperationCanceledException">The backup was cancelled; no partial archive is left.</exception>
    Task<string> BackupDatabase(string botName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Restores the named backup archive into the bot database. No other action can run on the backup until the restore
    /// ends.
    /// </summary>
    /// <exception cref="BackupException">The restore failed: <see cref="BackupOperationFailure.Busy"/>,
    /// <see cref="BackupOperationFailure.NotFound"/>, <see cref="BackupOperationFailure.UpdatesNotPaused"/> or
    /// <see cref="BackupOperationFailure.RestoreFailed"/>.</exception>
    Task RestoreBackup(string backupName, string botName);

    /// <summary>
    /// Downloads the remote copy <paramref name="backupName"/> as a verified local archive, then restores it like
    /// <see cref="RestoreBackup"/>. The archive stays on the server afterwards.
    /// </summary>
    /// <exception cref="BackupException">
    /// The download failed, and nothing was restored, or the restore failed as in <see cref="RestoreBackup"/>.
    /// </exception>
    Task RestoreFromRemote(string backupName, string botName, string userName);
}
