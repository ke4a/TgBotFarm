using BotFarm.Core.Abstractions;
using BotFarm.Core.Extensions;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;

namespace BotFarm.Core.Payments;

/// <summary>
/// Answers a press of the Donate button with the donation message, shown only to the presser.
/// </summary>
internal sealed class DonateCallbackHandler : ICallbackHandler
{
    private readonly IBotService _botService;
    private readonly IPaymentsService _payments;
    private readonly DonationMessages _donationMessages;
    private readonly ILocalizationService _localization;
    private readonly ILogger<DonateCallbackHandler> _logger;

    public DonateCallbackHandler(
        IBotService botService,
        IPaymentsService payments,
        DonationMessages donationMessages,
        ILocalizationService localization,
        ILogger<DonateCallbackHandler> logger)
    {
        _botService = botService;
        _payments = payments;
        _donationMessages = donationMessages;
        _localization = localization;
        _logger = logger;
    }

    /// <inheritdoc />
    public string CallbackKey => PaymentCallbacks.Donate;

    /// <inheritdoc />
    public async Task Handle(string callbackId, Message message, User user, string parameter, string language)
    {
        var client = _botService.Client;
        try
        {
            await ReplyAsync(client, callbackId, message, language);
        }
        finally
        {
            await client.TryAnswerCallbackQuery(callbackId, _logger);
        }
    }

    private async Task ReplyAsync(ITelegramBotClient client, string callbackId, Message message, string language)
    {
        var botName = _botService.Name;
        var settings = await _payments.TryGetSettingsAsync(botName);

        if (settings is not { DonationsEnabled: true })
        {
            await PaymentReplies.SendToPresserAsync(
                client, callbackId, message, _localization.GetLocalizedString(botName, "DonationsUnavailable", language));
        }
        else if (await _donationMessages.CreateKeyboardAsync(
                     client, botName, message.Chat.Id, settings.DonationAmounts, language) is { } keyboard)
        {
            await PaymentReplies.SendToPresserAsync(
                client, callbackId, message, _donationMessages.BuildText(botName, language), keyboard);
        }
        else
        {
            await PaymentReplies.SendToPresserAsync(
                client, callbackId, message, _localization.GetLocalizedString(botName, "DonationLinkFailed", language));
        }
    }
}
