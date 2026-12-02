namespace BotFarm.Core.Models;

/// <summary>
/// The latest failed copy attempt of one archive.
/// </summary>
public sealed record BackupCopyFailure
{
    /// <summary>Archive name, such as <c>20261128050000.zip</c>.</summary>
    public string BackupName { get; init; } = string.Empty;

    /// <summary>Why the copy failed.</summary>
    public BackupOperationFailure Reason { get; init; }

    /// <summary>Time of the attempt, in UTC.</summary>
    public DateTime At { get; init; }
}

/// <summary>
/// The farm's shared record of backup copy outcomes.
/// </summary>
public sealed record RemoteCopyStatus
{
    /// <summary>Time of the latest verified copy, in UTC, or <see langword="null"/> when there has been none.</summary>
    public DateTime? LastSuccessAt { get; init; }

    /// <summary>
    /// Per bot name, one entry for each archive whose latest copy attempt failed.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<BackupCopyFailure>> FailedCopies { get; init; } =
        new Dictionary<string, IReadOnlyList<BackupCopyFailure>>();

    /// <summary>
    /// Bots already alerted that the remote storage rejected the sign-in or could not be verified; a bot is removed
    /// when a copy for it succeeds.
    /// </summary>
    public IReadOnlyList<string> AlertedBots { get; init; } = [];
}
