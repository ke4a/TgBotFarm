using BotFarm.Core.Abstractions;
using BotFarm.Core.Extensions;
using Microsoft.Extensions.Logging;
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
    private readonly ILogger<DonateCallbackHandler> _logger;

    public DonateCallbackHandler(
        IBotService botService,
        IPaymentsService payments,
        DonationMessages donationMessages,
        ILogger<DonateCallbackHandler> logger)
    {
        _botService = botService;
        _payments = payments;
        _donationMessages = donationMessages;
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
            var (text, keyboard) = await _donationMessages.BuildReplyAsync(
                client, _payments, _botService.Name, message.Chat.Id, language);
            await PaymentReplies.SendToPresserAsync(client, callbackId, message, text, keyboard);
        }
        finally
        {
            await client.TryAnswerCallbackQuery(callbackId, _logger);
        }
    }
}
