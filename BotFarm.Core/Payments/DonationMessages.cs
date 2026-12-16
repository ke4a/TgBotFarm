using System.Globalization;
using BotFarm.Core.Abstractions;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types.Payments;
using Telegram.Bot.Types.ReplyMarkups;

namespace BotFarm.Core.Payments;

/// <summary>
/// Creates the invoice links of the donation flow and builds the donation message.
/// </summary>
internal sealed class DonationMessages
{
    private const string Currency = "XTR";

    private readonly ILocalizationService _localization;
    private readonly ILogger<DonationMessages> _logger;

    public DonationMessages(ILocalizationService localization, ILogger<DonationMessages> logger)
    {
        _localization = localization;
        _logger = logger;
    }

    /// <summary>
    /// Builds the donation message text: a thank-you and the invitation to pick an amount or reply with one.
    /// </summary>
    public string BuildText(string botName, string language)
    {
        var invitation = string.Format(
            CultureInfo.InvariantCulture,
            _localization.GetLocalizedString(botName, "DonationInvitation", language),
            PaymentLimits.MinDonationStars,
            PaymentLimits.MaxDonationStars);

        return $"{_localization.GetLocalizedString(botName, "DonationMessage", language)}\n\n{invitation}";
    }

    /// <summary>
    /// Creates one invoice link per amount at the same time and builds a keyboard of one button per amount, in the order
    /// of <paramref name="amounts"/>.
    /// </summary>
    /// <returns>The keyboard, or <see langword="null"/> when any link could not be created.</returns>
    public async Task<InlineKeyboardMarkup?> CreateKeyboardAsync(
        ITelegramBotClient client,
        string botName,
        long chatId,
        IReadOnlyList<int> amounts,
        string language)
    {
        var links = await Task.WhenAll(amounts.Select(amount => CreateLinkAsync(client, botName, chatId, amount, language)));
        if (links.Any(link => link is null))
        {
            return null;
        }

        var label = _localization.GetLocalizedString(botName, "DonationAmountButton", language);
        return new InlineKeyboardMarkup(amounts.Select((amount, index) =>
            new[]
            {
                InlineKeyboardButton.WithUrl(string.Format(CultureInfo.InvariantCulture, label, amount), links[index]!)
            }));
    }

    /// <summary>
    /// Creates the invoice link for a donation of <paramref name="amount"/> Stars made in the chat
    /// <paramref name="chatId"/>, with its texts in <paramref name="language"/>.
    /// </summary>
    /// <returns>The link, or <see langword="null"/> when Telegram could not create it.</returns>
    public async Task<string?> CreateLinkAsync(
        ITelegramBotClient client,
        string botName,
        long chatId,
        int amount,
        string language)
    {
        try
        {
            var title = _localization.GetLocalizedString(botName, "DonationInvoiceTitle", language);
            return await client.CreateInvoiceLink(
                title: title,
                description: title,
                payload: PaymentCallbacks.BuildDonationPayload(chatId),
                currency: Currency,
                prices: [new LabeledPrice(title, amount)]);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Bot {BotName} could not create an invoice link for {Amount} Stars in chat {ChatId}.",
                botName,
                amount,
                chatId);
            return null;
        }
    }
}
