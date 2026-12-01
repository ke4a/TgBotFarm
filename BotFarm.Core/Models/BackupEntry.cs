namespace BotFarm.Core.Models;

/// <summary>
/// Where a backup is stored.
/// </summary>
public enum BackupLocation
{
    /// <summary>A local archive and a cloud copy with the same name, size and MD5 checksum.</summary>
    ServerAndCloud,

    /// <summary>A local archive with no copy, no recorded failure and no copy in progress.</summary>
    ServerOnly,

    /// <summary>A local archive that is queued for copying or being uploaded.</summary>
    Copying,

    /// <summary>A local archive whose latest copy attempt failed and that has no matching copy.</summary>
    CopyFailed,

    /// <summary>A cloud copy with no local archive.</summary>
    CloudOnly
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

    /// <summary>The cloud copy.</summary>
    Cloud = 2
}

/// <summary>
/// Whether a backup list includes the cloud copies.
/// </summary>
public enum CloudListStatus
{
    /// <summary>Backup copies are not set up; only the server's archives are listed.</summary>
    NotConnected,

    /// <summary>The cloud copies are included.</summary>
    Available,

    /// <summary>The cloud copies could not be read; only the server's archives are listed.</summary>
    Unavailable
}

/// <summary>
/// A backup in a bot's backup list, and where it is stored.
/// </summary>
/// <remarks>
/// For a <see cref="BackupLocation.CloudOnly"/> backup, <see cref="BackupInfo.Size"/> and
/// <see cref="BackupInfo.Date"/> describe the cloud copy; for every other backup, the local archive.
/// </remarks>
public sealed record BackupEntry : BackupInfo
{
    /// <summary>Where the backup is stored.</summary>
    public BackupLocation Location { get; init; }

    /// <summary>Why the latest copy attempt failed; set only for <see cref="BackupLocation.CopyFailed"/>.</summary>
    public BackupOperationFailure? FailureReason { get; init; }

    /// <summary>
    /// Whether a copy to cloud storage can be requested for this backup: true for a
    /// <see cref="BackupLocation.ServerOnly"/> or <see cref="BackupLocation.CopyFailed"/> backup while backup copies
    /// are set up, unless cloud retention would remove the copy right away.
    /// </summary>
    public bool CanCopyToCloud { get; init; }
}

/// <summary>
/// A bot's merged backup list.
/// </summary>
public sealed record BackupList
{
    /// <summary>The backups, sorted by <see cref="BackupInfo.Date"/>, newest first.</summary>
    public IReadOnlyList<BackupEntry> Entries { get; init; } = [];

    public CloudListStatus CloudStatus { get; init; }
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

    public BackupDeleteOutcome Cloud { get; init; } = BackupDeleteOutcome.NotRequested;

    /// <summary>
    /// Why deleting the cloud copy failed; set only when <see cref="Cloud"/> is
    /// <see cref="BackupDeleteOutcome.Failed"/>.
    /// </summary>
    public BackupOperationFailure? CloudFailure { get; init; }
}

