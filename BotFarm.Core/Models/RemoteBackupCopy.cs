namespace BotFarm.Core.Models;

/// <summary>
/// A backup copy stored in remote storage.
/// </summary>
/// <remarks>
/// <see cref="BackupInfo.Size"/> is the size remote storage holds. <see cref="BackupInfo.Date"/> follows the same rule
/// as for a server archive: the time in the archive name, or the time the copy was stored when the name has none.
/// </remarks>
public sealed record RemoteBackupCopy : BackupInfo
{
    /// <summary>
    /// MD5 checksum stored with the copy, as lowercase hex, or <see cref="string.Empty"/> when none is stored. An empty
    /// checksum never matches an archive.
    /// </summary>
    public string Md5 { get; init; } = string.Empty;
}
