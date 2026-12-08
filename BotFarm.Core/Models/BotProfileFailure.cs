namespace BotFarm.Core.Models;

/// <summary>
/// Reason a Telegram request for a bot's profile did not succeed.
/// </summary>
public enum BotProfileFailureKind
{
    /// <summary>Telegram answered with error 429: the profile was changed or read too often.</summary>
    RateLimited,

    /// <summary>Telegram answered with any other error.</summary>
    RefusedByTelegram,

    /// <summary>Telegram could not be reached.</summary>
    Unreachable,

    /// <summary>The deadline of a save passed before the request was sent or answered.</summary>
    TimedOut
}

/// <summary>
/// Why a Telegram request for a bot's profile did not succeed.
/// </summary>
/// <param name="Kind">The category of the failure.</param>
/// <param name="ErrorCode">Telegram's error code when Telegram answered; otherwise <see langword="null"/>.</param>
/// <param name="RetryAfter">The wait Telegram gave when it gave one; otherwise <see langword="null"/>.</param>
public sealed record BotProfileFailure(BotProfileFailureKind Kind, int? ErrorCode, TimeSpan? RetryAfter);

/// <summary>
/// A part of a bot's profile that can be changed.
/// </summary>
public enum BotProfileField
{
    /// <summary>The bot's name.</summary>
    Name,

    /// <summary>The text shown on the bot's profile page and in shared links.</summary>
    ShortDescription,

    /// <summary>The text shown in an empty chat with the bot.</summary>
    Description,

    /// <summary>The bot's profile photo.</summary>
    Photo,

    /// <summary>The bot's behaviour settings, changed together.</summary>
    Settings
}

/// <summary>
/// Whether Telegram accepted a change to one part of a bot's profile.
/// </summary>
/// <param name="Field">The part of the profile the change was for.</param>
/// <param name="Saved">Whether Telegram accepted the value.</param>
/// <param name="Failure">
/// Why the value was not accepted when <paramref name="Saved"/> is <see langword="false"/>; otherwise
/// <see langword="null"/>.
/// </param>
public sealed record BotProfileFieldOutcome(BotProfileField Field, bool Saved, BotProfileFailure? Failure);
