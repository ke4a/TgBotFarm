using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// The off-server store for backup copies, called remote storage throughout the code whatever the provider behind
/// it. Callers address copies by bot name and backup name only.
/// </summary>
/// <remarks>
/// Every method throws <see cref="RemoteStorageException"/> naming the <see cref="BackupOperationFailure"/> when a
/// request fails, and <see cref="OperationCanceledException"/> when <c>cancellationToken</c> is cancelled.
/// </remarks>
public interface IRemoteBackupStore
{
    /// <summary>
    /// Whether backup copies are set up, where they are stored, or the first setting that is missing. Never contains
    /// a secret.
    /// </summary>
    RemoteStorageSetup Setup { get; }

    /// <summary>
    /// Lists the bot's backup copies. Never creates anything.
    /// </summary>
    /// <returns>
    /// The copies, each with the checksum stored for it, or <see cref="string.Empty"/> as
    /// <see cref="RemoteBackupCopy.Md5"/> when none is stored; an empty list when the bot has none yet.
    /// </returns>
    /// <exception cref="RemoteStorageException">The request failed.</exception>
    Task<IReadOnlyList<RemoteBackupCopy>> List(string botName, CancellationToken cancellationToken);

    /// <summary>
    /// Stores the archive at <paramref name="localPath"/> as a copy of <paramref name="botName"/>, named after the
    /// archive's file name, with <paramref name="md5"/> as its checksum, replacing a copy with the same name. The copy
    /// appears complete in one step and only with the archive's size, so an interrupted or incomplete upload never
    /// looks like a copy.
    /// </summary>
    /// <param name="md5">The archive's MD5 checksum as 32 lowercase hex digits.</param>
    /// <exception cref="RemoteStorageException">
    /// The upload failed, or the uploaded file's size did not match the archive's
    /// (<see cref="BackupOperationFailure.ChecksumMismatch"/>).
    /// </exception>
    Task Upload(string botName, string localPath, string md5, CancellationToken cancellationToken);

    /// <summary>
    /// Downloads the bot's copy <paramref name="backupName"/> to <paramref name="destinationPath"/>, replacing any
    /// file there.
    /// </summary>
    /// <exception cref="RemoteStorageException">
    /// The download failed, or there is no such copy (<see cref="BackupOperationFailure.NotFound"/>).
    /// </exception>
    Task Download(string botName, string backupName, string destinationPath, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the bot's copy <paramref name="backupName"/> and its checksum. Only copies the farm created are
    /// deleted.
    /// </summary>
    /// <exception cref="RemoteStorageException">
    /// The request failed, or there is no such copy (<see cref="BackupOperationFailure.NotFound"/>).
    /// </exception>
    Task Delete(string botName, string backupName, CancellationToken cancellationToken);

    /// <summary>
    /// Signs in, creates the folder that holds the copies if it is missing, and confirms it can be written, leaving no
    /// test file behind.
    /// </summary>
    /// <exception cref="RemoteStorageException">The check failed.</exception>
    Task CheckAccess(CancellationToken cancellationToken);
}
