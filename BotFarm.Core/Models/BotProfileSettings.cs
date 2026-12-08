namespace BotFarm.Core.Models;

/// <summary>
/// A bot's behaviour settings as Telegram reports them.
/// </summary>
/// <param name="CanJoinGroups">Whether the bot can be added to groups.</param>
/// <param name="CanReadAllGroupMessages">
/// Whether the bot receives every message of the groups it is in. <see langword="false"/> means group privacy
/// mode is on: the bot receives only commands, replies to its messages and messages that mention it.
/// </param>
/// <param name="SupportsInlineQueries">
/// Whether the bot can be called from any chat by typing its username.
/// </param>
public sealed record BotProfileSettings(bool CanJoinGroups, bool CanReadAllGroupMessages, bool SupportsInlineQueries);

/// <summary>
/// Behaviour settings submitted by an administrator for a bot.
/// </summary>
public sealed record BotProfileSettingsChange
{
    /// <summary>
    /// Whether the bot can be added to groups; null keeps the current value.
    /// </summary>
    public bool? CanJoinGroups { get; init; }

    /// <summary>
    /// Whether the bot receives every message of the groups it is in; null keeps the current value.
    /// <see langword="false"/> turns group privacy mode on.
    /// </summary>
    public bool? CanReadAllGroupMessages { get; init; }

    /// <summary>
    /// Whether the bot can be called from any chat by typing its username; null keeps the current value.
    /// </summary>
    public bool? SupportsInlineQueries { get; init; }

    /// <summary>User name of the authenticated administrator making the change.</summary>
    public string ChangedBy { get; init; } = string.Empty;
}

/// <summary>
/// Outcome of saving a bot's behaviour settings.
/// </summary>
public abstract record BotProfileSettingsResult
{
    private BotProfileSettingsResult()
    {
    }

    /// <summary>
    /// The change was handled.
    /// </summary>
    /// <param name="Outcome">
    /// Whether Telegram accepted the change, for <see cref="BotProfileField.Settings"/>, and why not when it did
    /// not.
    /// </param>
    public sealed record Completed(BotProfileFieldOutcome Outcome) : BotProfileSettingsResult;

    /// <summary>
    /// The bot has no usable token; nothing was sent to Telegram.
    /// </summary>
    public sealed record NotConfigured : BotProfileSettingsResult;
}
