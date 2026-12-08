using System.Globalization;
using BotFarm.Core.Models;
using Microsoft.Extensions.Localization;

namespace BotFarm.Shared.Utilities;

/// <summary>
/// Turns the reason a bot's profile could not be read or changed into a localized text for the dashboard UI.
/// </summary>
public static class BotProfileFailureText
{
    /// <summary>
    /// The localized message for <paramref name="failure"/>: that the profile was changed too often, with the wait
    /// when Telegram gave one; that Telegram refused, with its error code; or that Telegram could not be reached.
    /// It is built from the failure's kind, error code and wait only.
    /// </summary>
    /// <param name="localizer">The translation set that holds the <c>BotProfile.Failure.*</c> texts.</param>
    /// <param name="failure">Why the request did not succeed.</param>
    public static string FailureText(this IStringLocalizer localizer, BotProfileFailure failure)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(failure);

        return failure.Kind switch
        {
            BotProfileFailureKind.RateLimited when failure.RetryAfter is { } wait && wait > TimeSpan.Zero =>
                localizer["BotProfile.Failure.RateLimited.Wait", WaitText(localizer, wait)],
            BotProfileFailureKind.RateLimited => localizer["BotProfile.Failure.RateLimited"],
            BotProfileFailureKind.RefusedByTelegram =>
                localizer["BotProfile.Failure.RefusedByTelegram", failure.ErrorCode?.ToString(CultureInfo.InvariantCulture) ?? "?"],
            _ => localizer["BotProfile.Failure.Unreachable"]
        };
    }

    /// <summary>
    /// <paramref name="wait"/> as whole hours and minutes, rounded up to the next minute so the text never names a
    /// time before the wait is over.
    /// </summary>
    private static string WaitText(IStringLocalizer localizer, TimeSpan wait)
    {
        var totalMinutes = (long)Math.Ceiling(wait.TotalMinutes);
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;

        return hours == 0
            ? localizer["BotProfile.Failure.Wait.Minutes", minutes]
            : minutes == 0
                ? localizer["BotProfile.Failure.Wait.Hours", hours]
                : localizer["BotProfile.Failure.Wait.HoursMinutes", hours, minutes];
    }
}
