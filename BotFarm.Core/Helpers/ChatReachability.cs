using Telegram.Bot.Exceptions;

namespace BotFarm.Core.Helpers;

/// <summary>
/// Tells from a failed Telegram request whether the bot has lost access to the chat for good.
/// </summary>
public static class ChatReachability
{
    /// <summary>
    /// Whether <paramref name="exception"/> is a Telegram API error saying the bot has lost access to the chat.
    /// Temporary errors and group-to-supergroup migrations are not.
    /// </summary>
    public static bool IsUnreachable(Exception exception)
    {
        return exception is ApiRequestException apiException
            && (apiException.ErrorCode == 403
                || (apiException.ErrorCode == 400
                    && apiException.Parameters?.MigrateToChatId == null
                    && apiException.Message.Contains("chat not found", StringComparison.OrdinalIgnoreCase)));
    }
}
