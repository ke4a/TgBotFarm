using BotFarm.Core.Models;
using FluentResults;
using Microsoft.Extensions.Localization;

namespace BotFarm.Shared.Utilities;

/// <summary>
/// Turns backup failure reasons into localized texts for the dashboard UI.
/// </summary>
public static class FailureMessages
{
    private const string KeyPrefix = "BackupFailure";

    /// <summary>
    /// The localized text of <paramref name="reason"/>, or of <see cref="BackupOperationFailure.Unexpected"/> when
    /// there is no reason or its text is missing.
    /// </summary>
    /// <param name="localizer">The translation set that holds the <c>BackupFailure.*</c> texts.</param>
    /// <param name="reason">Why the operation failed.</param>
    public static string ReasonText(this IStringLocalizer localizer, BackupOperationFailure? reason)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        return reason is { } known && Find(localizer, known) is { } text
            ? text
            : localizer[Key(BackupOperationFailure.Unexpected)].Value;
    }

    /// <summary>
    /// The localized text of the first <see cref="BackupOperationFailure"/> reason in <paramref name="result"/>, or
    /// <paramref name="fallback"/> when the result carries no reason or its text is missing. It never contains an
    /// error's message.
    /// </summary>
    /// <param name="localizer">The translation set that holds the <c>BackupFailure.*</c> texts.</param>
    /// <param name="result">The failed result.</param>
    /// <param name="fallback">The operation's own failure text.</param>
    public static string FailureText(this IStringLocalizer localizer, ResultBase result, string fallback)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(result);

        return result.GetReason<BackupOperationFailure>() is { } reason && Find(localizer, reason) is { } text
            ? text
            : fallback;
    }

    private static string? Find(IStringLocalizer localizer, BackupOperationFailure reason)
    {
        var text = localizer[Key(reason)];
        return text.ResourceNotFound ? null : text.Value;
    }

    private static string Key(BackupOperationFailure reason) => $"{KeyPrefix}.{reason}";
}
