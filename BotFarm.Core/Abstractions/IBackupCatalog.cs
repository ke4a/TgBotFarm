using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// A bot's backups across the server and remote storage.
/// </summary>
public interface IBackupCatalog
{
    /// <summary>
    /// The bot's backups from the server and remote storage, merged by name and sorted newest first. When remote
    /// storage cannot be read, only the server's archives are listed and
    /// <see cref="BackupList.RemoteStatus"/> is <see cref="RemoteListStatus.Unavailable"/>.
    /// </summary>
    /// <exception cref="BackupException">The server's archives could not be read.</exception>
    Task<BackupList> List(string botName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the backup from each place in <paramref name="locations"/>. A failure in one place does not stop the
    /// delete in the other. Deleting the remote copy never causes the backup to be copied again.
    /// </summary>
    /// <param name="userName">The administrator who requested the delete.</param>
    /// <returns>
    /// The outcome for each place: <see cref="BackupDeleteOutcome.Deleted"/>, <see cref="BackupDeleteOutcome.NotFound"/>
    /// when the place does not hold the backup, or <see cref="BackupDeleteOutcome.Failed"/> with a
    /// <see cref="BackupOperationFailure"/>; places not in <paramref name="locations"/> are not requested. A requested
    /// place fails with <see cref="BackupOperationFailure.Busy"/> while another action is running on the backup.
    /// </returns>
    Task<BackupDeleteResult> Delete(
        string botName,
        string backupName,
        BackupLocations locations,
        string userName);

    /// <summary>
    /// Ensures a verified local archive of the remote copy <paramref name="backupName"/> and returns its
    /// path.
    /// </summary>
    /// <param name="userName">The administrator who requested the download.</param>
    /// <returns>The local archive's path.</returns>
    /// <exception cref="BackupException">
    /// The download failed; <see cref="BackupException.Reason"/> says why, and is
    /// <see cref="BackupOperationFailure.Busy"/> while another action is running on the backup.
    /// </exception>
    Task<string> DownloadFromRemote(
        string botName,
        string backupName,
        string userName,
        CancellationToken cancellationToken = default);
}
