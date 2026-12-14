namespace BotFarm.Core.Models;

/// <summary>
/// One setting a bot stores for a chat, as text for display.
/// </summary>
public sealed record ChatSettingValue(string Name, string? Value);
