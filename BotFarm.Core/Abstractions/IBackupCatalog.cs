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
    /// storage cannot be read, only the server's archives are listed and <see cref="BackupList.RemoteStatus"/> is
    /// <see cref="RemoteListStatus.Unavailable"/>.
    /// </summary>
    /// <param name="refresh">
    /// When true, reads remote storage now; otherwise its part of the list may be a few minutes old.
    /// </param>
    /// <exception cref="BackupException">The server's archives could not be read.</exception>
    Task<BackupList> List(string botName, bool refresh = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the backup from each place in <paramref name="locations"/>. A failure in one place does not stop the
    /// delete in the other.
    /// </summary>
    /// <returns>
    /// The outcome for each place. A requested place fails with <see cref="BackupOperationFailure.Busy"/> while another
    /// action is running on the backup.
    /// </returns>
    Task<BackupDeleteResult> Delete(
        string botName,
        string backupName,
        BackupLocations locations,
        string userName);

    /// <summary>
    /// Ensures a verified local archive of the remote copy <paramref name="backupName"/> and returns its path.
    /// </summary>
    /// <exception cref="BackupException">The download failed, or another action is running on the backup
    /// (<see cref="BackupOperationFailure.Busy"/>).</exception>
    Task<string> DownloadFromRemote(
        string botName,
        string backupName,
        string userName,
        CancellationToken cancellationToken = default);
}
