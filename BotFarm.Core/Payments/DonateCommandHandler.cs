using BotFarm.Core.Abstractions;
using Telegram.Bot.Types;

namespace BotFarm.Core.Payments;

/// <summary>
/// Answers <c>/donate</c> with the donation message, shown only to the user who sent the command.
/// </summary>
internal sealed class DonateCommandHandler : ICommandHandler
{
    private readonly IBotService _botService;
    private readonly IPaymentsService _payments;
    private readonly DonationMessages _donationMessages;

    public DonateCommandHandler(IBotService botService, IPaymentsService payments, DonationMessages donationMessages)
    {
        _botService = botService;
        _payments = payments;
        _donationMessages = donationMessages;
    }

    /// <inheritdoc />
    public string Command => "/donate";

    /// <inheritdoc />
    public string DescriptionKey => "DonateCommandDescription";

    /// <inheritdoc />
    public bool IsAvailable => _payments.GetCachedSettings(_botService.Name).DonationsEnabled;

    /// <inheritdoc />
    public bool IsEphemeral => true;

    /// <inheritdoc />
    public async Task Handle(Message message, string language)
    {
        var client = _botService.Client;
        var (text, keyboard) = await _donationMessages.BuildReplyAsync(
            client, _payments, _botService.Name, message.Chat.Id, language);
        await PaymentReplies.SendToSenderAsync(client, message, text, keyboard);
    }
}
