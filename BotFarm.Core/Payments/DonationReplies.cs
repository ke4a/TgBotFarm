using System.Globalization;
using Microsoft.Extensions.Logging;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace BotFarm.Core.Payments;

/// <summary>
/// How a message relates to the donation flow.
/// </summary>
internal enum DonationReplyKind
{
    /// <summary>The message is not a candidate for a donation amount and goes to the bot's update service.</summary>
    Other,

    /// <summary>The message replies to a message of the donation flow.</summary>
    AnswersDonationFlow,

    /// <summary>The ephemeral message has no replied-to message, so it may be an amount for the donation flow.</summary>
    Unlabelled
}

/// <summary>
/// Decides whether a message answers the donation flow and reads the amount from its text.
/// </summary>
internal static class DonationReplies
{
    private const string InvoiceLinkPrefix = "https://t.me/$";

    /// <summary>
    /// Classifies <paramref name="message"/> for the bot whose Telegram ID is <paramref name="botId"/>.
    /// </summary>
    public static DonationReplyKind Classify(Message message, long botId, string botName, ILogger logger)
    {
        if (!IsCandidate(message))
        {
            return DonationReplyKind.Other;
        }

        var isPrivate = message.Chat.Type == ChatType.Private;
        var repliedTo = message.ReplyToMessage;
        var hasKeyboard = repliedTo?.ReplyMarkup is not null;
        var kind = repliedTo switch
        {
            null when isPrivate => DonationReplyKind.Other,
            null => DonationReplyKind.Unlabelled,
            _ when repliedTo.From?.Id == botId && HasInvoiceButton(repliedTo.ReplyMarkup) =>
                DonationReplyKind.AnswersDonationFlow,
            _ => DonationReplyKind.Other
        };

        logger.LogDebug(
            "Bot {BotName} checked a message for the donation flow in chat {ChatId}: reply present {ReplyPresent}, keyboard present {KeyboardPresent}, matched {Rule}.",
            botName,
            message.Chat.Id,
            repliedTo is not null,
            hasKeyboard,
            kind);

        return kind;
    }

    /// <summary>
    /// Whether <paramref name="message"/> is an ephemeral or private-chat message with text that is not a command, so
    /// <see cref="Classify"/> has to look at it.
    /// </summary>
    public static bool IsCandidate(Message message)
    {
        return (message.EphemeralMessageId is not null || message.Chat.Type == ChatType.Private)
               && message.Text is { } text
               && !text.StartsWith('/');
    }

    /// <summary>
    /// Reads a whole number of Stars within the donation limits from <paramref name="text"/>.
    /// </summary>
    public static bool TryParseAmount(string? text, out int amount)
    {
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out amount)
               && amount is >= PaymentLimits.MinDonationStars and <= PaymentLimits.MaxDonationStars;
    }

    private static bool HasInvoiceButton(InlineKeyboardMarkup? keyboard)
    {
        return keyboard?.InlineKeyboard.SelectMany(row => row).Any(button =>
            button.Url?.StartsWith(InvoiceLinkPrefix, StringComparison.Ordinal) == true) == true;
    }
}
