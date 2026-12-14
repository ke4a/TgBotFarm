namespace BotFarm.Core.Models;

/// <summary>
/// The number of a bot's chats that use one language; <see langword="null"/> stands for chats with no language set.
/// </summary>
public sealed record ChatLanguageCount(string? Language, long Count);
