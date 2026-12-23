using System.Globalization;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using Telegram.Bot.Exceptions;

namespace BotFarm.Shared.Utilities;

/// <summary>
/// Records dashboard actions that threw in an <see cref="IAdminHistory"/>.
/// </summary>
internal static class AdminHistoryExtensions
{
    /// <summary>
    /// Records <paramref name="entry"/> as failed by <paramref name="exception"/>, with Telegram's error code when there
    /// is one. An action refused before it started is not recorded.
    /// </summary>
    public static Task RecordFailureAsync(this IAdminHistory history, AdminHistoryEntry entry, Exception exception)
    {
        if (AdminHistoryFailure.From(exception) is not { } reason)
        {
            return Task.CompletedTask;
        }

        var failed = entry with { Result = AdminHistoryResult.Failed, Reason = reason };
        if (exception is ApiRequestException telegramError)
        {
            var errorCode = telegramError.ErrorCode.ToString(CultureInfo.InvariantCulture);
            failed = failed with
            {
                Details = [.. failed.Details, new AdminHistoryDetail(AdminActions.Details.TelegramError, errorCode)]
            };
        }

        return history.RecordAsync(failed);
    }
}
