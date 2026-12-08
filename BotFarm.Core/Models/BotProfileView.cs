namespace BotFarm.Core.Models;

/// <summary>
/// One entry a bot's profile texts can be read and changed for: the default entry or one of the bot's
/// languages.
/// </summary>
/// <param name="Code">
/// Empty for the default entry; otherwise a two-letter lowercase language code.
/// </param>
public sealed record BotProfileLanguage(string Code);

/// <summary>
/// One profile text as users of the selected entry see it.
/// </summary>
/// <param name="Value">
/// The entry's own text, or the default text when the entry has none; empty when neither exists.
/// </param>
/// <param name="IsFallback">
/// Whether the entry is a language whose own text is empty or equal to the default text. Always
/// <see langword="false"/> for the default entry.
/// </param>
public sealed record BotProfileText(string Value, bool IsFallback);

/// <summary>
/// A bot's Telegram profile as Telegram reports it for one entry.
/// </summary>
/// <param name="BotName">The registered bot.</param>
/// <param name="TelegramBotId">Numeric Telegram ID of the bot.</param>
/// <param name="Username">Telegram username of the bot, without the leading <c>@</c>.</param>
/// <param name="Language">The entry the texts were loaded for.</param>
/// <param name="Name">The bot's name.</param>
/// <param name="ShortDescription">The text shown on the bot's profile page and in shared links.</param>
/// <param name="Description">The text shown in an empty chat with the bot.</param>
/// <param name="Settings">The bot's behaviour settings. They are the same for every entry.</param>
public sealed record BotProfileView(
    string BotName,
    long TelegramBotId,
    string Username,
    BotProfileLanguage Language,
    BotProfileText Name,
    BotProfileText ShortDescription,
    BotProfileText Description,
    BotProfileSettings Settings);
