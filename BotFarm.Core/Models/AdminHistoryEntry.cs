namespace BotFarm.Core.Models;

/// <summary>
/// One administrator action as the history keeps it.
/// </summary>
public sealed record AdminHistoryEntry
{
    /// <summary>When the entry was recorded, in UTC; set by the history.</summary>
    public DateTime AtUtc { get; init; }

    /// <summary>
    /// Dashboard user name, or the Telegram user's name when <see cref="TelegramUserId"/> is set;
    /// <see langword="null"/> when the administrator is unknown.
    /// </summary>
    public string? Administrator { get; init; }

    /// <summary>The administrator's Telegram user ID, set only for an action taken in Telegram.</summary>
    public long? TelegramUserId { get; init; }

    /// <summary>The bot, or <see langword="null"/> for an action that belongs to no bot.</summary>
    public string? BotName { get; init; }

    /// <summary>The action code, one of <see cref="AdminActions"/>.</summary>
    public required string Action { get; init; }

    /// <summary>What the action was performed on, such as a chat ID or a backup name.</summary>
    public string? Target { get; init; }

    /// <summary>The target chat's name when it was known.</summary>
    public string? TargetName { get; init; }

    /// <summary>How the action ended.</summary>
    public required AdminHistoryResult Result { get; init; }

    /// <summary>The reason code of a partial or failed result.</summary>
    public string? Reason { get; init; }

    /// <summary>Further facts about the action, in display order.</summary>
    public IReadOnlyList<AdminHistoryDetail> Details { get; init; } = [];
}

/// <summary>
/// One fact about an action: a detail code of <see cref="AdminActions.Details"/> and its value.
/// </summary>
public sealed record AdminHistoryDetail(string Code, string Value);

/// <summary>
/// How an administrator action ended.
/// </summary>
public enum AdminHistoryResult
{
    /// <summary>Everything the action covers succeeded.</summary>
    Done,

    /// <summary>Only some of it succeeded.</summary>
    Partial,

    /// <summary>None of it succeeded.</summary>
    Failed,

    /// <summary>The action was started and finishes after it returns.</summary>
    Requested
}

/// <summary>
/// Which history entries to return; every set condition must match.
/// </summary>
public sealed record AdminHistoryFilter
{
    /// <summary>
    /// The bot: <see langword="null"/> for any, empty for entries without a bot.
    /// </summary>
    public string? BotName { get; init; }

    /// <summary>One of <see cref="AdminActions.Types"/>, or <see langword="null"/> for any.</summary>
    public string? ActionType { get; init; }

    /// <summary>Only partial and failed entries.</summary>
    public bool ProblemsOnly { get; init; }
}

/// <summary>
/// One page of the history.
/// </summary>
/// <param name="Entries">The entries of the page, newest first.</param>
/// <param name="TotalCount">How many entries match the filter.</param>
public sealed record AdminHistoryPage(IReadOnlyList<AdminHistoryEntry> Entries, int TotalCount);
