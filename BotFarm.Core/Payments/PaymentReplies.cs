using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace BotFarm.Core.Payments;

/// <summary>
/// Sends the replies of the donation and payment support flows: only to the user in a group, as an ordinary message in
/// a private chat and for a sender that posts as a chat.
/// </summary>
internal static class PaymentReplies
{
    /// <summary>
    /// Replies to the user who sent <paramref name="message"/>. Answers an ephemeral message with an ephemeral reply to
    /// it.
    /// </summary>
    /// <remarks>
    /// A sender that posts as a chat, such as an anonymous group administrator or a member posting as a channel, appears
    /// as a shared Telegram account that cannot receive an ephemeral message, so the reply is an ordinary group message.
    /// </remarks>
    public static Task SendToSenderAsync(
        ITelegramBotClient client,
        Message message,
        string text,
        InlineKeyboardMarkup? replyMarkup = null)
    {
        if (message.SenderChat is not null)
        {
            return client.SendMessage(message.Chat.Id, text, replyMarkup: replyMarkup);
        }

        return SendAsync(client, message, text, replyMarkup, new EphemeralMessageParameters
        {
            ReceiverUserId = message.From!.Id
        });
    }

    /// <summary>
    /// Replies to the user who pressed a button of <paramref name="message"/>.
    /// </summary>
    /// <remarks>
    /// The callback query ties the reply to the press, so it needs no reply parameters even when the button was on an
    /// ephemeral message.
    /// </remarks>
    public static Task SendToPresserAsync(
        ITelegramBotClient client,
        string callbackId,
        Message message,
        string text,
        InlineKeyboardMarkup? replyMarkup = null)
    {
        return SendAsync(client, message, text, replyMarkup, new EphemeralMessageParameters
        {
            CallbackQueryId = callbackId
        }, replyToEphemeralMessage: false);
    }

    private static Task SendAsync(
        ITelegramBotClient client,
        Message message,
        string text,
        InlineKeyboardMarkup? replyMarkup,
        EphemeralMessageParameters ephemeral,
        bool replyToEphemeralMessage = true)
    {
        if (message.Chat.Type == ChatType.Private)
        {
            return client.SendMessage(message.Chat.Id, text, replyMarkup: replyMarkup);
        }

        var replyParameters = replyToEphemeralMessage && message.EphemeralMessageId is { } ephemeralMessageId
            ? new ReplyParameters { EphemeralMessageId = ephemeralMessageId }
            : null;
        return client.SendMessage(
            message.Chat.Id,
            text,
            replyParameters: replyParameters,
            replyMarkup: replyMarkup,
            ephemeralMessageParameters: ephemeral);
    }
}
