namespace BotFarm.Core.Models;

/// <summary>
/// Whether backup copies are set up, where they are stored, or the first setting that is missing. Never contains a
/// secret.
/// </summary>
public sealed record RemoteStorageSetup
{
    /// <summary>Whether every required setting is present, so backups are copied.</summary>
    public bool IsConfigured { get; init; }

    /// <summary>
    /// When set up, where the copies are stored, such as <c>user@host:port/folder</c>; otherwise
    /// <see langword="null"/>.
    /// </summary>
    public string? Target { get; init; }

    /// <summary>When not set up, the first required setting that is missing; otherwise <see langword="null"/>.</summary>
    public string? MissingSetting { get; init; }
}
