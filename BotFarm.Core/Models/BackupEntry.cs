namespace BotFarm.Core.Models;

/// <summary>
/// Where a backup is stored.
/// </summary>
public enum BackupLocation
{
    /// <summary>A local archive and a remote copy with the same name, size and MD5 checksum.</summary>
    ServerAndRemote,

    /// <summary>A local archive with no copy, no recorded failure and no copy in progress.</summary>
    ServerOnly,

    /// <summary>A local archive that is queued for copying or being uploaded.</summary>
    Copying,

    /// <summary>A local archive whose latest copy attempt failed and that has no matching copy.</summary>
    CopyFailed,

    /// <summary>A remote copy with no local archive.</summary>
    RemoteOnly
}

/// <summary>
/// Places a backup can be deleted from.
/// </summary>
[Flags]
public enum BackupLocations
{
    /// <summary>No place.</summary>
    None = 0,

    /// <summary>The local archive.</summary>
    Server = 1,

    /// <summary>The remote copy.</summary>
    Remote = 2
}

/// <summary>
/// Whether a backup list includes the remote copies.
/// </summary>
public enum RemoteListStatus
{
    /// <summary>Backup copies are not set up; only the server's archives are listed.</summary>
    NotConnected,

    /// <summary>The remote copies are included.</summary>
    Available,

    /// <summary>The remote copies could not be read; only the server's archives are listed.</summary>
    Unavailable
}

/// <summary>
/// A backup in a bot's backup list, and where it is stored.
/// </summary>
/// <remarks>
/// For a <see cref="BackupLocation.RemoteOnly"/> backup, <see cref="BackupInfo.Size"/> and
/// <see cref="BackupInfo.Date"/> describe the remote copy; for every other backup, the local archive.
/// </remarks>
public sealed record BackupEntry : BackupInfo
{
    /// <summary>Where the backup is stored.</summary>
    public BackupLocation Location { get; init; }

    /// <summary>Why the latest copy attempt failed; set only for <see cref="BackupLocation.CopyFailed"/>.</summary>
    public BackupOperationFailure? FailureReason { get; init; }

    /// <summary>
    /// Whether a copy to remote storage can be requested for this backup: true for a
    /// <see cref="BackupLocation.ServerOnly"/> or <see cref="BackupLocation.CopyFailed"/> backup while backup copies
    /// are set up, unless remote retention would remove the copy right away.
    /// </summary>
    public bool CanCopyToRemote { get; init; }
}

/// <summary>
/// A bot's merged backup list.
/// </summary>
public sealed record BackupList
{
    /// <summary>The backups, sorted by <see cref="BackupInfo.Date"/>, newest first.</summary>
    public IReadOnlyList<BackupEntry> Entries { get; init; } = [];

    public RemoteListStatus RemoteStatus { get; init; }
}

/// <summary>
/// Outcome of deleting a backup from one place.
/// </summary>
public enum BackupDeleteOutcome
{
    /// <summary>The backup was removed from this place.</summary>
    Deleted,

    /// <summary>The backup was not stored in this place.</summary>
    NotFound,

    /// <summary>The backup could not be removed from this place.</summary>
    Failed,

    /// <summary>Deleting from this place was not requested.</summary>
    NotRequested
}

/// <summary>
/// Outcome of deleting a backup, for each place.
/// </summary>
public sealed record BackupDeleteResult
{
    public BackupDeleteOutcome Server { get; init; } = BackupDeleteOutcome.NotRequested;

    /// <summary>Why deleting the local archive failed; set only when <see cref="Server"/> is <see cref="BackupDeleteOutcome.Failed"/>.</summary>
    public BackupOperationFailure? ServerFailure { get; init; }

    public BackupDeleteOutcome Remote { get; init; } = BackupDeleteOutcome.NotRequested;

    /// <summary>
    /// Why deleting the remote copy failed; set only when <see cref="Remote"/> is
    /// <see cref="BackupDeleteOutcome.Failed"/>.
    /// </summary>
    public BackupOperationFailure? RemoteFailure { get; init; }
}

