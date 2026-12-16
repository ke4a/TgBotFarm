using BotFarm.Core.Abstractions;
using BotFarm.Core.Extensions;
using BotFarm.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace TestBot.Handlers.Commands;

/// <summary>
/// Handles <c>/donate</c>: sends a demo message that carries the Donate button. The command is offered only while
/// donations are on.
/// </summary>
public class DonateCommandHandler : ICommandHandler
{
    private readonly BotIdentity _identity;
    private readonly IBotService _botService;
    private readonly ILocalizationService _localizationService;
    private readonly IPaymentsService _payments;
    private readonly ILogger<DonateCommandHandler> _logger;

    public string Command => Constants.Commands.Donate;

    public string DescriptionKey => "DonateCommandDescription";

    public bool IsAvailable => _payments.GetCachedSettings(Constants.Name).DonationsEnabled;

    public DonateCommandHandler(
        [FromKeyedServices(Constants.Name)] BotIdentity identity,
        [FromKeyedServices(Constants.Name)] IBotService botService,
        ILocalizationService localizationService,
        IPaymentsService payments,
        ILogger<DonateCommandHandler> logger)
    {
        _identity = identity;
        _botService = botService;
        _localizationService = localizationService;
        _payments = payments;
        _logger = logger;
    }

    public async Task Handle(Message message, string language)
    {
        _logger.LogInformation(
            "{LogPrefix} Donate demo requested by {User} in chat '{ChatTitle}' ({ChatId}).",
            _identity.LogPrefix,
            message.From.Describe(),
            message.Chat.Title,
            message.Chat.Id);

        var donate = await _payments.CreateDonateButtonAsync(Constants.Name, language);
        await _botService.Client.SendMessage(
            message.Chat.Id,
            _localizationService.GetLocalizedString(_identity.Name, "DonateDemoMessage", language),
            replyParameters: message.MessageId,
            replyMarkup: donate is null ? null : new InlineKeyboardMarkup(donate));
    }
}
