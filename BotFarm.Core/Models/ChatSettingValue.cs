namespace BotFarm.Core.Models;

/// <summary>
/// One setting a bot stores for a chat, as text for display.
/// </summary>
/// <param name="Name">The name of the setting.</param>
/// <param name="Value">The stored value as text, or <see langword="null"/> when no value is stored.</param>
public sealed record ChatSettingValue(string Name, string? Value);
