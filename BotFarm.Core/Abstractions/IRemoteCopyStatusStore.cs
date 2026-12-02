using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Persists the farm's single <see cref="RemoteCopyStatus"/>. Every update creates the record when it does not exist
/// yet.
/// </summary>
public interface IRemoteCopyStatusStore
{
    /// <summary>
    /// Reads the stored copy status, or <see langword="null"/> when there has been no copy outcome yet.
    /// </summary>
    /// <exception cref="PersistenceException">The status could not be read.</exception>
    Task<RemoteCopyStatus?> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a verified copy: removes the archive's failure, removes the bot from
    /// <see cref="RemoteCopyStatus.AlertedBots"/> and sets <see cref="RemoteCopyStatus.LastSuccessAt"/> to
    /// <paramref name="at"/>.
    /// </summary>
    /// <exception cref="PersistenceException">The write failed or could not be confirmed.</exception>
    Task RecordCopySuccessAsync(
        string botName,
        string backupName,
        DateTime at,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a failed copy attempt, replacing any earlier failure of the archive.
    /// </summary>
    /// <exception cref="PersistenceException">The write failed or could not be confirmed.</exception>
    Task RecordCopyFailureAsync(
        string botName,
        string backupName,
        BackupOperationFailure reason,
        DateTime at,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the bot's failures of <paramref name="backupNames"/>.
    /// </summary>
    /// <exception cref="PersistenceException">The write failed or could not be confirmed.</exception>
    Task RemoveFailuresAsync(
        string botName,
        IEnumerable<string> backupNames,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds <paramref name="botName"/> to <see cref="RemoteCopyStatus.AlertedBots"/>.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when the bot was added; <see langword="false"/> when it was already listed.
    /// </returns>
    /// <exception cref="PersistenceException">The write failed or could not be confirmed.</exception>
    Task<bool> TryAddAlertedBotAsync(string botName, CancellationToken cancellationToken = default);
}
