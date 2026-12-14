namespace BotFarm.Core.Models;

/// <summary>
/// Whether backup copies are set up and where they are stored. Never contains a secret.
/// </summary>
public sealed record RemoteStorageSetup
{
    /// <summary>Whether the SFTP host is set, so backups are copied.</summary>
    public bool IsConfigured { get; init; }

    /// <summary>
    /// When set up, where the copies are stored, such as <c>user@host:port/folder</c>; otherwise
    /// <see langword="null"/>.
    /// </summary>
    public string? Target { get; init; }
}
