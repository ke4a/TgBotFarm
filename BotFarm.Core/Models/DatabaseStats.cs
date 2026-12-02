namespace BotFarm.Core.Models;

/// <summary>
/// Size statistics of a bot's database, in bytes.
/// </summary>
/// <param name="StorageSize">The space the stored data takes.</param>
/// <param name="IndexSize">The space the indexes take.</param>
/// <param name="TotalSize">The space the data and the indexes take together.</param>
public sealed record DatabaseStats(long StorageSize, long IndexSize, long TotalSize);
