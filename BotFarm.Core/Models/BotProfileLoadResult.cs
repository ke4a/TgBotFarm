namespace BotFarm.Core.Models;

/// <summary>
/// Outcome of reading a bot's profile from Telegram.
/// </summary>
public abstract record BotProfileLoadResult
{
    private BotProfileLoadResult()
    {
    }

    /// <summary>
    /// Telegram answered every request.
    /// </summary>
    /// <param name="View">The profile for the requested entry.</param>
    public sealed record Loaded(BotProfileView View) : BotProfileLoadResult;

    /// <summary>
    /// The bot has no usable token, so its profile cannot be read.
    /// </summary>
    public sealed record NotConfigured : BotProfileLoadResult;

    /// <summary>
    /// Telegram could not be reached or refused a request.
    /// </summary>
    /// <param name="TelegramBotId">
    /// Numeric Telegram bot ID of the stored token; <see langword="null"/> when none is stored.
    /// </param>
    /// <param name="Failure">Why the profile could not be read.</param>
    public sealed record Unavailable(long? TelegramBotId, BotProfileFailure Failure) : BotProfileLoadResult;
}
