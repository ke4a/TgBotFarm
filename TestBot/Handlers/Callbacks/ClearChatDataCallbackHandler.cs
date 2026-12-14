using BotFarm.Core.Abstractions;
using BotFarm.Core.Extensions;
using BotFarm.Core.Helpers;
using BotFarm.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using TestBot.Abstractions;

namespace TestBot.Handlers.Callbacks;

/// <summary>
/// Handles the <c>chatdata-clear</c> callback: confirms or cancels a pending chat-data clear request.
/// </summary>
public class ClearChatDataCallbackHandler : ICallbackHandler
{
    private readonly BotIdentity _identity;
    private readonly IBotService _botService;
    private readonly ILocalizationService _localizationService;
    private readonly ITestBotDatabaseService _databaseService;
    private readonly ILogger<ClearChatDataCallbackHandler> _logger;

    public string CallbackKey => TestBot.Constants.Callbacks.ChatDataClear;

    public ClearChatDataCallbackHandler(
        [FromKeyedServices(Constants.Name)] BotIdentity identity,
        [FromKeyedServices(Constants.Name)] IBotService botService,
        ILocalizationService localizationService,
        ITestBotDatabaseService databaseService,
        ILogger<ClearChatDataCallbackHandler> logger)
    {
        _identity = identity;
        _botService = botService;
        _localizationService = localizationService;
        _databaseService = databaseService;
        _logger = logger;
    }

    public async Task Handle(string callbackId, Message message, User user, string parameter, string language)
    {
        if (!await TgUserAuthorizationHelper.IsFromAdminOrPrivate(message, _botService, _logger, user))
        {
            await _botService.Client.TryAnswerCallbackQuery(
                callbackId,
                _logger,
                text: _localizationService.GetLocalizedString(Constants.Name, "OnlyAdminsClear", language),
                showAlert: true);
            return;
        }
        
        if (parameter.Equals("yes"))
        {
            await _databaseService.ClearChatData(message.Chat.Id);
            _logger.LogInformation(
                "{LogPrefix} Chat data cleared by user '{Username}' ({UserId}) in chat '{ChatTitle}' ({ChatId}).",
                _identity.LogPrefix,
                user.Username,
                user.Id,
                message.Chat.Title,
                message.Chat.Id);

            await _botService.Client.EditMessageText(
                message.Chat.Id,
                message.MessageId,
                _localizationService.GetLocalizedString(_identity.Name, "DataCleared", language));
        }
        else
        {
            await _botService.Client.DeleteMessage(message.Chat.Id, message.MessageId);
        }

        await _botService.Client.TryAnswerCallbackQuery(callbackId, _logger);
    }
}