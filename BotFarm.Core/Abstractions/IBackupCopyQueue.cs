namespace BotFarm.Core.Abstractions;

/// <summary>
/// Copies backup archives to remote storage in the background.
/// </summary>
public interface IBackupCopyQueue
{
    /// <summary>
    /// Requests that the archive be copied to remote storage in the background. Ignored while the same archive is
    /// already waiting or uploading, or when backup copies are not set up.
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
