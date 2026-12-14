using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// The off-server store for backup copies, addressed by bot name and backup name.
/// </summary>
/// <remarks>
/// Every method throws <see cref="BackupException"/> naming the <see cref="BackupOperationFailure"/> when a
/// request fails, and <see cref="OperationCanceledException"/> when <c>cancellationToken</c> is cancelled.
/// </remarks>
public interface IRemoteBackupStore
{
    /// <summary>
    /// Whether backup copies are set up and where they are stored. Never contains a secret.
    /// </summary>
    RemoteStorageSetup Setup { get; }

    /// <summary>
    /// Lists the bot's backup copies, each with the checksum stored for it.
    /// </summary>
    Task<IReadOnlyList<RemoteBackupCopy>> List(string botName, CancellationToken cancellationToken);

    /// <summary>
    /// Stores the archive at <paramref name="localPath"/> as the bot's copy, replacing a copy with the same name. An
    /// interrupted or incomplete upload never looks like a copy.
    /// </summary>
    /// <param name="md5">The archive's MD5 checksum as 32 lowercase hex digits.</param>
    /// <exception cref="BackupException">
    /// The upload failed, or the uploaded file's size did not match the archive's
    /// (<see cref="BackupOperationFailure.ChecksumMismatch"/>).
    /// </exception>
    Task Upload(string botName, string localPath, string md5, CancellationToken cancellationToken);

    /// <summary>
    /// Downloads the bot's copy <paramref name="backupName"/> to <paramref name="destinationPath"/>, replacing any file
    /// there.
    /// </summary>
    /// <exception cref="BackupException">The download failed, or there is no such copy
    /// (<see cref="BackupOperationFailure.NotFound"/>).</exception>
    Task Download(string botName, string backupName, string destinationPath, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the bot's copy <paramref name="backupName"/> and its checksum. Only copies the farm created are
    /// deleted.
    /// </summary>
    /// <exception cref="BackupException">
    /// The request failed, or there is no such copy (<see cref="BackupOperationFailure.NotFound"/>).
    /// </exception>
    Task Delete(string botName, string backupName, CancellationToken cancellationToken);

    /// <summary>
    /// Signs in, creates the folder that holds the copies if it is missing, and confirms it can be written.
    /// </summary>
    Task CheckAccess(CancellationToken cancellationToken);
}
