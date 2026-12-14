namespace BotFarm.Core.Models;

/// <summary>
/// Size statistics of a bot's database, in bytes.
/// </summary>
public sealed record DatabaseStats(long StorageSize, long IndexSize, long TotalSize);
