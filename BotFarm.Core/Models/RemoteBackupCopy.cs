namespace BotFarm.Core.Models;

/// <summary>
/// A backup copy stored in remote storage.
/// </summary>
public sealed record RemoteBackupCopy : BackupInfo
{
    /// <summary>
    /// MD5 checksum stored with the copy, as lowercase hex, or <see cref="string.Empty"/> when none is stored. An empty
    /// checksum never matches an archive.
    /// </summary>
    public string Md5 { get; init; } = string.Empty;
}
