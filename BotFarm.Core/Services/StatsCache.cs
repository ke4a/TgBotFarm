using Microsoft.Extensions.Caching.Hybrid;

namespace BotFarm.Core.Services;

/// <summary>
/// Cache settings for the statistics and remote backup copies shown on a bot's dashboard, which do not need to be current to the second.
/// </summary>
internal static class StatsCache
{
    /// <summary>
    /// How long cached data is kept before it is read again.
    /// </summary>
    public static readonly TimeSpan Duration = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Entry options that expire cached data after <see cref="Duration"/>.
    /// </summary>
    public static readonly HybridCacheEntryOptions EntryOptions = new()
    {
        Expiration = Duration,
        LocalCacheExpiration = Duration
    };
}
