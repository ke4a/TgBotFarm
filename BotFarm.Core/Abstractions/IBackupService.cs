using BotFarm.Core.Models;
using FluentResults;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Coordinates backup and restore operations for bot databases.
/// </summary>
public interface IBackupService
{
    /// <summary>
    /// Creates a new backup archive for the bot named <paramref name="botName"/>. After a successful backup, the
    /// bot's archives beyond the server limit are removed and the new archive is queued for copying to cloud storage.
    /// </summary>
    /// <param name="botName">The bot whose database is backed up.</param>
    /// <param name="cancellationToken">Stops the backup; a partially written archive is removed.</param>
    /// <exception cref="OperationCanceledException">The backup was cancelled through <paramref name="cancellationToken"/>.</exception>
    Task<Result> BackupDatabase(string botName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Restores the named backup archive into the bot database.
    /// </summary>
    Task<Result> RestoreBackup(string backupName, string botName);

    /// <summary>
    /// Downloads the cloud copy <paramref name="backupName"/> of the bot named <paramref name="botName"/> as a
    /// verified local archive, then restores it like <see cref="RestoreBackup"/>. The archive stays on the server
    /// afterwards. No other action can run on the backup until the restore ends.
    /// </summary>
    /// <param name="userName">The administrator who requested the restore.</param>
    /// <returns>
    /// The restore's result. When the download fails, nothing is restored and the failure carries a
    /// <see cref="ReasonError{TReason}"/> of <see cref="BackupOperationFailure"/>.
    /// </returns>
    Task<Result> RestoreFromCloud(string backupName, string botName, string userName);
}
