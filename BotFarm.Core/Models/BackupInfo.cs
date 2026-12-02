namespace BotFarm.Core.Models;

/// <summary>
/// Describes a backup archive: its name, size and when it was made.
/// </summary>
public record BackupInfo
{
    /// <summary>Archive name, such as <c>20261128050000.zip</c>.</summary>
    public required string Name { get; init; }

    /// <summary>Size of the archive in bytes.</summary>
    public long Size { get; init; }

    /// <summary>
    /// When the backup was made: the server local time in the archive name, or, for a name without one, the time the
    /// archive file was last written or the remote copy was stored.
    /// </summary>
    public DateTime Date { get; init; }
}
