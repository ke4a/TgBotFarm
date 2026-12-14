using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Exceptions;

namespace BotFarm.Core.Extensions;

/// <summary>
/// Helpers for answering Telegram callback queries.
/// </summary>
public static class CallbackQueryExtensions
{
    /// <summary>
    /// Answers a callback query. Telegram accepts an answer only for a short time after the button click, so an answer
    /// that comes too late is logged and ignored; any other error is thrown.
    /// </summary>
    public static async Task TryAnswerCallbackQuery(
        this ITelegramBotClient client,
        string callbackId,
        ILogger logger,
        string? text = null,
        bool showAlert = false)
    {
        try
        {
            await client.AnswerCallbackQuery(callbackQueryId: callbackId, text: text, showAlert: showAlert);
        }
        catch (ApiRequestException ex) when (ex.Message.Contains("query is too old", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation("Callback query {CallbackId} expired before it was answered.", callbackId);
        }
    }
}
