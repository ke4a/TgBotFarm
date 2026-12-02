using BotFarm.Core.Models;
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

    private static string? Find(IStringLocalizer localizer, BackupOperationFailure reason)
    {
        var text = localizer[Key(reason)];
        return text.ResourceNotFound ? null : text.Value;
    }

    private static string Key(BackupOperationFailure reason) => $"{KeyPrefix}.{reason}";
}
