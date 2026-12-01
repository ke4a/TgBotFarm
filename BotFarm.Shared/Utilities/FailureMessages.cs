using BotFarm.Core.Models;
using FluentResults;
using Microsoft.Extensions.Localization;

namespace BotFarm.Shared.Utilities;

/// <summary>
/// Turns failed results into localized texts for the dashboard UI.
/// </summary>
public static class FailureMessages
{
    /// <summary>
    /// The localized text <c>{keyPrefix}.{reason}</c> for the reason of the first
    /// <see cref="ReasonError{TReason}"/> in <paramref name="result"/>, or <paramref name="fallback"/> when the result
    /// carries no such error or the text is missing. It never contains an error's message.
    /// </summary>
    /// <param name="localizer">The translation set that holds the reason texts.</param>
    /// <param name="result">The failed result.</param>
    /// <param name="keyPrefix">The key prefix of the reason texts, for example <c>BackupFailure</c>.</param>
    /// <param name="fallback">The text shown when no reason text applies.</param>
    public static string GetFailureMessage<TReason>(
        this IStringLocalizer localizer,
        ResultBase result,
        string keyPrefix,
        string fallback)
        where TReason : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(result);

        if (result.Errors.OfType<ReasonError<TReason>>().FirstOrDefault() is not { } error)
        {
            return fallback;
        }

        var text = localizer[$"{keyPrefix}.{error.Reason}"];
        return text.ResourceNotFound ? fallback : text.Value;
    }
}
