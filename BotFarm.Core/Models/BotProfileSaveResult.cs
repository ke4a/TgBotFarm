namespace BotFarm.Core.Models;

/// <summary>
/// Profile texts submitted by an administrator for one entry of a bot.
/// </summary>
public sealed record BotProfileTextChange
{
    /// <summary>
    /// Empty for the default entry; otherwise a language code from the bot's language list.
    /// </summary>
    public string LanguageCode { get; init; } = string.Empty;

    /// <summary>
    /// New name; null keeps the current one. Required for the default entry; empty for a language makes
    /// it use the default name.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// New short description; null keeps the current one. Empty for a language makes it use the default
    /// short description.
    /// </summary>
    public string? ShortDescription { get; init; }

    /// <summary>
    /// New description; null keeps the current one. Empty for a language makes it use the default
    /// description.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>User name of the authenticated administrator making the change.</summary>
    public string ChangedBy { get; init; } = string.Empty;
}

/// <summary>
/// Rule a submitted profile change breaks.
/// </summary>
public enum BotProfileProblemKind
{
    /// <summary>The text is longer than its limit.</summary>
    TooLong,

    /// <summary>The name of the default entry is empty.</summary>
    NameRequired,

    /// <summary>The language code is not in the bot's language list.</summary>
    UnknownLanguage
}

/// <summary>
/// One rule a submitted profile change breaks.
/// </summary>
/// <param name="Field">
/// The text the problem is reported for; <see langword="null"/> when the problem is about the change as
/// a whole and not one text.
/// </param>
/// <param name="Kind">The rule that is broken.</param>
public sealed record BotProfileProblem(BotProfileField? Field, BotProfileProblemKind Kind);

/// <summary>
/// Outcome of saving a bot's profile texts.
/// </summary>
public abstract record BotProfileSaveResult
{
    private BotProfileSaveResult()
    {
    }

    /// <summary>
    /// The change breaks a rule; nothing was sent to Telegram.
    /// </summary>
    /// <param name="Problems">One problem per broken rule.</param>
    public sealed record Rejected(IReadOnlyList<BotProfileProblem> Problems) : BotProfileSaveResult;

    /// <summary>
    /// The bot has no usable token; nothing was sent to Telegram.
    /// </summary>
    public sealed record NotConfigured : BotProfileSaveResult;

    /// <summary>
    /// The change passed validation and its texts were handled one by one.
    /// </summary>
    /// <param name="Outcomes">One outcome per text set in the change; empty when none was set.</param>
    /// <param name="Profile">The profile read from Telegram after the last request.</param>
    public sealed record Completed(
        IReadOnlyList<BotProfileFieldOutcome> Outcomes,
        BotProfileLoadResult Profile) : BotProfileSaveResult;
}
