using System.Diagnostics;

namespace BotFarm.Health;

/// <summary>
/// Reads how much memory the app uses, for <see cref="MemoryHealthCheck"/> and the exported metrics.
/// </summary>
internal static class ProcessMemory
{
    /// <summary>
    /// The process's private memory on Windows, and its working set on other systems, in bytes.
    /// </summary>
    /// <remarks>
    /// Windows can trim the working set of a running process to almost nothing, which hides what the app uses. Elsewhere
    /// .NET's private memory is not usable: on Linux it counts reserved address space such as whole thread stacks, and on
    /// macOS it is always zero.
    /// </remarks>
    public static long GetUsedBytes()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Environment.WorkingSet;
        }

        using var process = Process.GetCurrentProcess();
        return process.PrivateMemorySize64;
    }
}
