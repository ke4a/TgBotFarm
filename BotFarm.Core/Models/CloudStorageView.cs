namespace BotFarm.Core.Models;

/// <summary>
/// Whether backup copies are set up.
/// </summary>
public enum CloudStorageAvailability
{
    /// <summary>A required setting is missing; backups stay on the server only.</summary>
    NotConfigured,

    /// <summary>Every required setting is present, so backups are copied.</summary>
    Configured
}

/// <summary>
/// The newest failed copy attempt, derived from the stored failures.
/// </summary>
public sealed record LastCopyFailure
{
    /// <summary>Time of the attempt, in UTC.</summary>
    public DateTime At { get; init; }

    /// <summary>The bot whose archive failed to copy.</summary>
    public string BotName { get; init; } = string.Empty;

    /// <summary>Archive name, such as <c>20261128050000.zip</c>.</summary>
    public string BackupName { get; init; } = string.Empty;

    /// <summary>Why the copy failed.</summary>
    public BackupOperationFailure Reason { get; init; }
}

/// <summary>
/// The status of backup copies. Never contains a secret.
/// </summary>
public sealed record CloudStorageView
{
    /// <summary>Whether backup copies are set up.</summary>
    public CloudStorageAvailability Availability { get; init; }

    /// <summary>
    /// When not set up, the first required setting that is missing; otherwise <see langword="null"/>.
    /// </summary>
    public string? MissingSetting { get; init; }

    /// <summary>
    /// When set up, where the copies are stored, as <c>user@host:port/folder</c>; otherwise <see langword="null"/>.
    /// </summary>
    public string? Target { get; init; }

    /// <summary>Time of the latest verified copy, in UTC.</summary>
    public DateTime? LastSuccessAt { get; init; }

    /// <summary>The newest failed copy attempt, when it is later than the latest verified copy.</summary>
    public LastCopyFailure? LastFailure { get; init; }
}
