namespace BotFarm.Core.Models;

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
public sealed record RemoteStorageView
{
    /// <summary>Whether backup copies are set up, where they are stored, or the first setting that is missing.</summary>
    public RemoteStorageSetup Setup { get; init; } = new();

    /// <summary>Time of the latest verified copy, in UTC.</summary>
    public DateTime? LastSuccessAt { get; init; }

    /// <summary>The newest failed copy attempt, when it is later than the latest verified copy.</summary>
    public LastCopyFailure? LastFailure { get; init; }
}
