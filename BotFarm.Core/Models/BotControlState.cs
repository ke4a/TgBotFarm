namespace BotFarm.Core.Models;

/// <summary>
/// Durable desired state for a registered bot.
/// </summary>
public sealed record BotControlState
{
    public string BotName { get; init; } = string.Empty;

    public bool DesiredEnabled { get; init; }

    public string? LastCommandId { get; init; }

    public DateTime UpdatedAtUtc { get; init; }
}