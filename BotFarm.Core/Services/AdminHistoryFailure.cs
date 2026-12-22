using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using MongoDB.Driver;
using Telegram.Bot.Exceptions;

namespace BotFarm.Core.Services;

/// <summary>
/// Tells how the history records an action that threw.
/// </summary>
public static class AdminHistoryFailure
{
    /// <summary>
    /// The reason code to record for <paramref name="exception"/>, or <see langword="null"/> when the action was
    /// refused before it started and is not recorded.
    /// </summary>
    public static string? From(Exception exception) => exception switch
    {
        BotControlBusyException or BotNotConfiguredException => null,
        BackupException { Reason: BackupOperationFailure.Busy } => null,
        BackupException backup => backup.Reason.ToString(),
        // The request errors come before the store errors, because they can wrap a timeout.
        ApiRequestException => AdminActions.Reasons.RefusedByTelegram,
        RequestException or HttpRequestException => AdminActions.Reasons.Unreachable,
        _ when IsStoreError(exception) || IsStoreError(exception.InnerException) =>
            AdminActions.Reasons.StoreUnavailable,
        _ => AdminActions.Reasons.Unexpected
    };

    private static bool IsStoreError(Exception? exception) =>
        exception is PersistenceException or MongoException or TimeoutException;
}
