namespace BotFarm.Core.Models;

/// <summary>
/// Outcome of changing a bot's profile photo or behaviour settings.
/// </summary>
public abstract record BotProfileChangeResult
{
    private BotProfileChangeResult()
    {
    }

    /// <summary>
    /// The change was handled.
    /// </summary>
    /// <param name="Outcome">
    /// Whether Telegram accepted the change, for the field that was changed, and why not when it did not.
    /// </param>
    public sealed record Completed(BotProfileFieldOutcome Outcome) : BotProfileChangeResult;

    /// <summary>
    /// The bot has no usable token; nothing was sent to Telegram.
    /// </summary>
    public sealed record NotConfigured : BotProfileChangeResult;

    /// <summary>
    /// The change breaks a rule; nothing was sent to Telegram.
    /// </summary>
    public sealed record Rejected : BotProfileChangeResult;
}
