using System.Globalization;
using System.Net;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.Payments;

namespace BotFarm.Core.Payments;

/// <summary>
/// Handles the payment updates of every bot before the bot's own update service sees them, and passes the rest on.
/// </summary>
public class PaymentUpdateHandler
{
    private readonly IBotRegistry _botRegistry;
    private readonly IPaymentsService _payments;
    private readonly ILocalizationService _localization;
    private readonly IOptionsMonitor<BotConfig> _botConfigs;
    private readonly ILogger<PaymentUpdateHandler> _logger;

    public PaymentUpdateHandler(
        IBotRegistry botRegistry,
        IPaymentsService payments,
        ILocalizationService localization,
        IOptionsMonitor<BotConfig> botConfigs,
        ILogger<PaymentUpdateHandler> logger)
    {
        _botRegistry = botRegistry;
        _payments = payments;
        _localization = localization;
        _botConfigs = botConfigs;
        _logger = logger;
    }

    /// <summary>
    /// Handles <paramref name="update"/> when it belongs to the donation flow, otherwise passes it to
    /// <paramref name="updateService"/>.
    /// </summary>
    public virtual Task HandleAsync(Update update, IUpdateService updateService)
    {
        if (update.PreCheckoutQuery is { } query
            && PaymentCallbacks.TryParseDonationPayload(query.InvoicePayload, out var queryChatId))
        {
            return AnswerPreCheckoutAsync(query, queryChatId, updateService);
        }

        if (update.Message is { SuccessfulPayment: { } payment, From: { } donor }
            && PaymentCallbacks.TryParseDonationPayload(payment.InvoicePayload, out var paymentChatId))
        {
            return AnnounceDonationAsync(payment, donor, paymentChatId, updateService);
        }

        return updateService.ProcessUpdate(update);
    }

    private async Task AnswerPreCheckoutAsync(PreCheckoutQuery query, long chatId, IUpdateService updateService)
    {
        var botName = updateService.Name;
        var client = _botRegistry.GetService<IBotService>(botName).Client;

        if (await _payments.TryGetSettingsAsync(botName) is { DonationsEnabled: true })
        {
            await client.AnswerPreCheckoutQuery(query.Id);
            return;
        }

        _logger.LogInformation(
            "Bot {BotName} refused a donation of {Amount} Stars from {DonorName} ({DonorId}) because donations are off.",
            botName,
            query.TotalAmount,
            DisplayName(query.From),
            query.From.Id);

        var language = await updateService.GetChatLanguage(chatId);
        await client.AnswerPreCheckoutQuery(
            query.Id, _localization.GetLocalizedString(botName, "DonationsUnavailable", language));
    }

    private async Task AnnounceDonationAsync(
        SuccessfulPayment payment,
        User donor,
        long chatId,
        IUpdateService updateService)
    {
        var botName = updateService.Name;
        var donorName = DisplayName(donor);

        _logger.LogInformation(
            "Bot {BotName} received a donation of {Amount} Stars from {DonorName} ({DonorId}) in chat {ChatId}. Payment ID: {ChargeId}.",
            botName,
            payment.TotalAmount,
            donorName,
            donor.Id,
            chatId,
            payment.TelegramPaymentChargeId);

        var adminChatId = _botConfigs.Get(botName).AdminChatId;
        if (adminChatId == 0)
        {
            return;
        }

        var client = _botRegistry.GetService<IBotService>(botName).Client;
        var language = await updateService.GetChatLanguage(adminChatId);
        var notice = string.Format(
            CultureInfo.InvariantCulture,
            _localization.GetLocalizedString(botName, "DonationNotice", language),
            payment.TotalAmount,
            $"<a href=\"tg://user?id={donor.Id}\">{Encode(donorName)}</a>",
            Encode(await GetChatNameAsync(client, botName, chatId, language)),
            $"<code>{Encode(payment.TelegramPaymentChargeId)}</code>");

        await client.SendMessage(adminChatId, notice, parseMode: ParseMode.Html, disableNotification: true);
    }

    private async Task<string> GetChatNameAsync(ITelegramBotClient client, string botName, long chatId, string language)
    {
        try
        {
            var chat = await client.GetChat(chatId);
            return chat.Type == ChatType.Private
                ? _localization.GetLocalizedString(botName, "PrivateChatName", language)
                : chat.Title ?? chatId.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception, "Bot {BotName} could not get the title of chat {ChatId}.", botName, chatId);
            return chatId.ToString(CultureInfo.InvariantCulture);
        }
    }

    private static string DisplayName(User user)
    {
        return string.IsNullOrWhiteSpace(user.LastName) ? user.FirstName : $"{user.FirstName} {user.LastName}";
    }

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
