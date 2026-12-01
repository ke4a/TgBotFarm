namespace BotFarm.Core.Abstractions;

/// <summary>
/// Reports free disk space.
/// </summary>
public interface IDiskSpace
{
    /// <summary>
    /// Bytes available to the current user on the drive that holds <paramref name="path"/>.
    /// </summary>
    long GetAvailableBytes(string path);
}
