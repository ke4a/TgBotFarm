using BotFarm.Core.Abstractions;

namespace BotFarm.Core.Services;

/// <summary>
/// Reports free disk space with <see cref="DriveInfo"/>.
/// </summary>
public sealed class DiskSpace : IDiskSpace
{
    /// <inheritdoc />
    public long GetAvailableBytes(string path) => new DriveInfo(Path.GetFullPath(path)).AvailableFreeSpace;
}
