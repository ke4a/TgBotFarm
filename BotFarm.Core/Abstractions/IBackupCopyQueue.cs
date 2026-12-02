namespace BotFarm.Core.Abstractions;

/// <summary>
/// Copies backup archives to remote storage in the background.
/// </summary>
public interface IBackupCopyQueue
{
    /// <summary>
    /// Requests that the archive <paramref name="backupName"/> of <paramref name="botName"/> be copied to remote
    /// storage in the background. A repeated request while the archive is still waiting or uploading has no further
    /// effect, and a request while backup copies are not set up is ignored.
    /// </summary>
    void QueueArchive(string botName, string backupName);

    /// <summary>
    /// Whether a copy of the archive has been requested and has not finished yet.
    /// </summary>
    bool IsCopying(string botName, string backupName);

    /// <summary>
    /// Raised with the bot name and the backup name after each copy attempt.
    /// </summary>
    event Action<string, string>? CopyFinished;
}
