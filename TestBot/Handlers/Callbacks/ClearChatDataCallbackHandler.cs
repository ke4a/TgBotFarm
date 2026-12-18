using BotFarm.Core.Abstractions;
using BotFarm.Core.Extensions;
using BotFarm.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;
using TestBot.Abstractions;

namespace TestBot.Handlers.Callbacks;

/// <summary>
/// The admin-only "Clear chat data" button of the config dialog. Its screens ask for confirmation and then clear the
/// chat's data.
/// </summary>
public class ClearChatDataCallbackHandler : IConfigButton
{
    private readonly BotIdentity _identity;
    private readonly IBotService _botService;
    private readonly ILocalizationService _localizationService;
    private readonly ITestBotMarkupService _markupService;
    private readonly ITestBotDatabaseService _databaseService;
    private readonly ILogger<ClearChatDataCallbackHandler> _logger;

    public string CallbackKey => TestBot.Constants.Callbacks.ChatDataClear;

    public string LabelKey => "ClearChatDataButton";

    public bool AdminOnly => true;

    public ClearChatDataCallbackHandler(
        [FromKeyedServices(Constants.Name)] BotIdentity identity,
        [FromKeyedServices(Constants.Name)] IBotService botService,
        ILocalizationService localizationService,
        ITestBotMarkupService markupService,
        ITestBotDatabaseService databaseService,
        ILogger<ClearChatDataCallbackHandler> logger)
    {
        _identity = identity;
        _botService = botService;
        _localizationService = localizationService;
        _markupService = markupService;
        _databaseService = databaseService;
        _logger = logger;
    }

    public async Task Handle(string callbackId, Message message, User user, string parameter, string language)
    {
        if (parameter == "yes")
        {
            await _databaseService.ClearChatData(message.Chat.Id);
            _logger.LogInformation(
                "{LogPrefix} Chat data cleared by {User} in chat '{ChatTitle}' ({ChatId}).",
                _identity.LogPrefix,
                user.Describe(),
                message.Chat.Title,
                message.Chat.Id);

            await _botService.Client.EditMessageText(
                message.Chat.Id,
                message.MessageId,
                _localizationService.GetLocalizedString(_identity.Name, "DataCleared", language),
                replyMarkup: _markupService.AddConfigBackButton(new InlineKeyboardMarkup(), language));
        }
        else
        {
            await _botService.Client.EditMessageText(
                message.Chat.Id,
                message.MessageId,
                _localizationService.GetLocalizedString(_identity.Name, "AreYouSureClear", language),
                replyMarkup: _markupService.GenerateClearChatDataMarkup(language));
        }

        await _botService.Client.TryAnswerCallbackQuery(callbackId, _logger);
    }
}
