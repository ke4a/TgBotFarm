using BotFarm.Core.Abstractions;
using BotFarm.Core.Extensions;
using BotFarm.Core.Helpers;
using BotFarm.Core.Models;
using BotFarm.Core.Telemetry;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace BotFarm.Core.Base;

/// <summary>
/// Base class for bot-specific update handlers. Routes commands, callback queries, welcomes and chat upgrades to the
/// built-in flows or the registered handlers, and all other updates to <see cref="OnUpdate"/>.
/// </summary>
/// <typeparam name="TChatSettings">The bot's chat settings type, used to read and store the chat language.</typeparam>
public abstract class UpdateService<TChatSettings> : IUpdateService
    where TChatSettings : ChatSettings
{
    protected readonly IBotService BotService;
    protected readonly ILogger Logger;
    protected readonly IDatabaseService DatabaseService;
    protected readonly ILocalizationService LocalizationService;
    protected readonly IMarkupService MarkupService;
    protected readonly BotIdentity Identity;

    private readonly IBotControlService _botControlService;
    private readonly IReadOnlyDictionary<string, ICommandHandler> _commandHandlers;
    private readonly IReadOnlyDictionary<string, ICallbackHandler> _callbackHandlers;
    private readonly IReadOnlyList<IConfigButton> _configButtons;

    private static readonly string[] ReservedKeys =
    [
        Constants.Commands.Start,
        Constants.Commands.Config,
        Constants.Callbacks.Config,
        Constants.Callbacks.ConfigLanguage,
        Constants.Callbacks.ConfigClose,
        Constants.Callbacks.LanguageSet
    ];

    public string Name => Identity.Name;
    public bool CanProcessUpdates => _botControlService.CanProcessUpdates(Name);

    /// <inheritdoc />
    public IReadOnlyCollection<string> CommandKeys { get; }

    /// <summary>
    /// Wires together the bot-specific services commonly needed while processing updates.
    /// </summary>
    protected UpdateService(
        BotIdentity identity,
        IBotService botService,
        IBotControlService botControlService,
        ILogger logger,
        IDatabaseService databaseService,
        ILocalizationService localizationService,
        IMarkupService markupService,
        IEnumerable<ICommandHandler>? commandHandlers = null,
        IEnumerable<ICallbackHandler>? callbackHandlers = null)
    {
        Identity = identity;
        BotService = botService;
        _botControlService = botControlService;
        Logger = logger;
        DatabaseService = databaseService;
        LocalizationService = localizationService;
        MarkupService = markupService;
        _commandHandlers = ToHandlerDictionary(commandHandlers ?? [], h => h.Command, "command");
        var callbackHandlerList = (callbackHandlers ?? []).ToList();
        _callbackHandlers = ToHandlerDictionary(callbackHandlerList, h => h.CallbackKey, "callback");
        _configButtons = callbackHandlerList.OfType<IConfigButton>().ToList();
        CommandKeys = new[] { Constants.Commands.Start, Constants.Commands.Config }
            .Concat(_commandHandlers.Keys)
            .Select(ToCommandKey)
            .Where(key => key.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    /// <inheritdoc />
    /// <remarks>
    /// Must agree with the routing of <see cref="ProcessUpdate"/>, so a group command addressed to another bot is not
    /// counted as a command.
    /// </remarks>
    public virtual UpdateDescription Describe(Update update)
    {
        try
        {
            var message = update.Message;
            if (update.Type == UpdateType.Message && message != null && TryGetCommandForThisBot(message, out var command))
            {
                return new UpdateDescription(
                    UpdateKind.Command,
                    IsRoutedCommand(command) ? ToCommandKey(command) : Constants.Telemetry.UnknownCommand);
            }

            return update.Type == UpdateType.CallbackQuery && update.CallbackQuery != null
                ? new UpdateDescription(UpdateKind.CallbackQuery, null)
                : new UpdateDescription(UpdateKind.Other, null);
        }
        catch (Exception)
        {
            return new UpdateDescription(UpdateKind.Other, null);
        }
    }

    /// <inheritdoc />
    public Task<string> GetChatLanguage(long chatId)
    {
        return DatabaseService.GetChatLanguage<TChatSettings>(chatId);
    }

    /// <summary>
    /// Routes an update to the matching handler. In chats other than private ones, a command counts only when it ends
    /// with <c>@</c> and this bot's username.
    /// </summary>
    public virtual async Task ProcessUpdate(Update update)
    {
        var message = update.Message;

        if (update.Type == UpdateType.Message && message != null && TryGetCommandForThisBot(message, out var command))
        {
            var language = await DatabaseService.GetChatLanguage<TChatSettings>(message.Chat.Id);

            await (command switch
            {
                Constants.Commands.Config => OpenConfig(message, language),
                Constants.Commands.Start => Welcome(message.Chat.Id),
                _ => HandleCommand(command, message, language)
            });
        }
        else if (update.Type == UpdateType.CallbackQuery && update.CallbackQuery != null)
        {
            // ignore callback queries whose message is no longer available or whose data isn't in the
            // expected format, since there is nothing to act on
            var callbackMessage = update.CallbackQuery.Message;
            if (callbackMessage == null
                || !TryParseCallbackData(update.CallbackQuery.Data, out var callbackKey, out var parameter))
            {
                return;
            }

            var language = await DatabaseService.GetChatLanguage<TChatSettings>(callbackMessage.Chat.Id);
            var user = update.CallbackQuery.From;

            if (_callbackHandlers.TryGetValue(callbackKey, out var pressedHandler)
                && pressedHandler is IConfigButton { IsAvailable: false })
            {
                await BotService.Client.TryAnswerCallbackQuery(update.CallbackQuery.Id, Logger);
                return;
            }

            if (await IsRefusedAsAdminOnly(callbackKey, update.CallbackQuery.Id, callbackMessage, user, language))
            {
                return;
            }

            await (callbackKey switch
            {
                Constants.Callbacks.Config => ShowConfig(update.CallbackQuery.Id, callbackMessage, language),
                Constants.Callbacks.ConfigLanguage => ShowLanguages(update.CallbackQuery.Id, callbackMessage,
                    language),
                Constants.Callbacks.LanguageSet => SetLanguage(update.CallbackQuery.Id, callbackMessage, user,
                    parameter),
                Constants.Callbacks.ConfigClose => CloseConfig(update.CallbackQuery.Id, callbackMessage, user),
                _ => pressedHandler is IConfigToggle toggle
                    ? SwitchToggle(toggle, update.CallbackQuery.Id, callbackMessage, user, parameter, language)
                    : HandleCallback(callbackKey, update.CallbackQuery.Id, callbackMessage, user, parameter,
                        language)
            });
        }
        else if (update.Type == UpdateType.Message
                 && message?.Type == MessageType.NewChatMembers
                 && message.NewChatMembers != null
                 && BotService.Me != null
                 && message.NewChatMembers.Any(u => u.Id == BotService.Me.Id))
        {
            await Welcome(message.Chat.Id);
        }
        else if (update.Type == UpdateType.Message
                 && message?.Type == MessageType.MigrateFromChatId
                 && message.MigrateFromChatId is { } oldChatId)
        {
            var newChatId = message.Chat.Id;
            Logger.LogInformation(
                "{LogPrefix} Chat {FromChatId} migrated to {ToChatId} for bot '{BotName}'. Moving chat data.",
                Identity.LogPrefix,
                oldChatId,
                newChatId,
                Name);

            try
            {
                await DatabaseService.MigrateChat(oldChatId, newChatId);
            }
            catch (Exception exception)
            {
                Logger.LogError(
                    exception,
                    "{LogPrefix} Failed to move chat data from {FromChatId} to {ToChatId} for bot '{BotName}'.",
                    Identity.LogPrefix,
                    oldChatId,
                    newChatId,
                    Name);
                throw;
            }

            await OnChatMigrated(oldChatId, newChatId);
        }
        else
        {
            await OnUpdate(update);
        }
    }

    /// <summary>
    /// Reacts to a group being upgraded to a supergroup, after the chat's data has moved to the new ID. Not called when
    /// the move fails; does nothing by default.
    /// </summary>
    /// <remarks>
    /// The old group does not accept messages, so send any message to <paramref name="toChatId"/>.
    /// </remarks>
    protected virtual Task OnChatMigrated(long fromChatId, long toChatId)
    {
        return Task.CompletedTask;
    }

    /// <summary>
    /// Handles the updates that make up this bot's own behavior, such as GIFs, photos, or other members joining a chat.
    /// Does nothing by default.
    /// </summary>
    protected virtual Task OnUpdate(Update update)
    {
        return Task.CompletedTask;
    }

    /// <summary>
    /// Sends the config dialog's main screen as a reply to the command message.
    /// </summary>
    protected async Task OpenConfig(Message message, string language)
    {
        Logger.LogInformation(
            "{LogPrefix} Config dialog opened by {User} in chat '{ChatTitle}' ({ChatId}).",
            Identity.LogPrefix,
            message.From.Describe(),
            message.Chat.Title,
            message.Chat.Id);

        await BotService.Client.SendMessage(
            message.Chat.Id,
            LocalizationService.GetLocalizedString(Name, "ConfigPrompt", language),
            replyParameters: message.MessageId,
            replyMarkup: MarkupService.GenerateConfigMarkup(
                language, _configButtons, await ReadToggleStates(message.Chat.Id)));
    }

    /// <summary>
    /// Shows the config dialog's main screen in the callback message and acknowledges the callback.
    /// </summary>
    protected async Task ShowConfig(string callbackId, Message message, string language)
    {
        await BotService.Client.EditMessageText(
            message.Chat.Id,
            message.MessageId,
            LocalizationService.GetLocalizedString(Name, "ConfigPrompt", language),
            replyMarkup: MarkupService.GenerateConfigMarkup(
                language, _configButtons, await ReadToggleStates(message.Chat.Id)));

        await BotService.Client.TryAnswerCallbackQuery(callbackId, Logger);
    }

    /// <summary>
    /// Reads the state of each available toggle in the chat, keyed by callback key.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, bool>> ReadToggleStates(long chatId)
    {
        var states = new Dictionary<string, bool>();
        foreach (var toggle in _configButtons.OfType<IConfigToggle>().Where(toggle => toggle.IsAvailable))
        {
            states[toggle.CallbackKey] = await toggle.IsOn(chatId);
        }

        return states;
    }

    /// <summary>
    /// Saves the state a toggle's button carries (<c>1</c> for on, <c>0</c> for off), shows the main screen again in the
    /// callback message and acknowledges the callback. A press carrying any other state is acknowledged and changes
    /// nothing.
    /// </summary>
    private async Task SwitchToggle(
        IConfigToggle toggle, string callbackId, Message message, User user, string parameter, string language)
    {
        if (parameter is not ("1" or "0"))
        {
            Logger.LogWarning(
                "{LogPrefix} Ignored toggle '{CallbackKey}' pressed by {User} in chat '{ChatTitle}' ({ChatId}) with the invalid state '{Parameter}'.",
                Identity.LogPrefix,
                toggle.CallbackKey,
                user.Describe(),
                message.Chat.Title,
                message.Chat.Id,
                parameter);
            await BotService.Client.TryAnswerCallbackQuery(callbackId, Logger);
            return;
        }

        var isOn = parameter == "1";
        await toggle.SetOn(message.Chat.Id, isOn);
        Logger.LogInformation(
            "{LogPrefix} Toggle '{CallbackKey}' switched to {IsOn} by {User} in chat '{ChatTitle}' ({ChatId}).",
            Identity.LogPrefix,
            toggle.CallbackKey,
            isOn,
            user.Describe(),
            message.Chat.Title,
            message.Chat.Id);

        await ShowConfig(callbackId, message, language);
    }

    /// <summary>
    /// Shows the language list in the callback message and acknowledges the callback.
    /// </summary>
    protected async Task ShowLanguages(string callbackId, Message message, string language)
    {
        await BotService.Client.EditMessageText(
            message.Chat.Id,
            message.MessageId,
            LocalizationService.GetLocalizedString(Name, "ChooseLanguage", language),
            replyMarkup: MarkupService.GenerateLanguageMarkup(language));

        await BotService.Client.TryAnswerCallbackQuery(callbackId, Logger);
    }

    /// <summary>
    /// Deletes the config dialog message, or removes its keyboard when Telegram refuses to delete it, and acknowledges
    /// the callback.
    /// </summary>
    /// <remarks>
    /// Telegram does not let bots delete some messages once they are old, so an old dialog can only lose its keyboard.
    /// </remarks>
    protected async Task CloseConfig(string callbackId, Message message, User user)
    {
        try
        {
            await BotService.Client.DeleteMessage(message.Chat.Id, message.MessageId);
            Logger.LogInformation(
                "{LogPrefix} Config dialog closed by {User} in chat '{ChatTitle}' ({ChatId}).",
                Identity.LogPrefix,
                user.Describe(),
                message.Chat.Title,
                message.Chat.Id);
        }
        catch (ApiRequestException exception)
        {
            Logger.LogWarning(
                exception,
                "{LogPrefix} Telegram refused to delete the config dialog closed by {User} in chat '{ChatTitle}' ({ChatId}). Removing its keyboard instead.",
                Identity.LogPrefix,
                user.Describe(),
                message.Chat.Title,
                message.Chat.Id);

            await BotService.Client.EditMessageReplyMarkup(message.Chat.Id, message.MessageId);
        }

        await BotService.Client.TryAnswerCallbackQuery(callbackId, Logger);
    }

    /// <summary>
    /// Saves the chat's new language, confirms it in that language with a Back button in the callback message and
    /// acknowledges the callback. A language the bot has no translation for is not saved.
    /// </summary>
    protected async Task SetLanguage(string callbackId, Message message, User user, string newLanguage)
    {
        var isSupported = LocalizationService.GetAvailableLanguages(Name)
                                             .Contains(newLanguage, StringComparer.OrdinalIgnoreCase);
        if (!isSupported)
        {
            Logger.LogWarning(
                "{LogPrefix} Ignored unsupported language '{Language}' requested by {User} in chat '{ChatTitle}' ({ChatId}).",
                Identity.LogPrefix,
                newLanguage,
                user.Describe(),
                message.Chat.Title,
                message.Chat.Id);
            await BotService.Client.TryAnswerCallbackQuery(callbackId, Logger);
            return;
        }

        await DatabaseService.SetChatLanguage<TChatSettings>(message.Chat.Id, newLanguage);
        Logger.LogInformation(
            "{LogPrefix} Chat language changed to '{Language}' by {User} in chat '{ChatTitle}' ({ChatId}).",
            Identity.LogPrefix,
            newLanguage,
            user.Describe(),
            message.Chat.Title,
            message.Chat.Id);

        await BotService.Client.EditMessageText(
            message.Chat.Id,
            message.MessageId,
            LocalizationService.GetLocalizedString(Name, "NowISpeak", newLanguage),
            replyMarkup: MarkupService.AddConfigBackButton(new InlineKeyboardMarkup(), newLanguage));

        await BotService.Client.TryAnswerCallbackQuery(callbackId, Logger);
    }

    /// <summary>
    /// Splits callback data at its first ':' into a callback key and a parameter, which is empty when there is no ':'.
    /// </summary>
    /// <returns><see langword="false"/> when <paramref name="data"/> is null or empty.</returns>
    protected static bool TryParseCallbackData(string? data, out string key, out string parameter)
    {
        if (string.IsNullOrEmpty(data))
        {
            key = string.Empty;
            parameter = string.Empty;
            return false;
        }

        var separatorIndex = data.IndexOf(':');
        if (separatorIndex < 0)
        {
            key = data;
            parameter = string.Empty;
        }
        else
        {
            key = data[..separatorIndex];
            parameter = data[(separatorIndex + 1)..];
        }

        return true;
    }

    /// <summary>
    /// Sends the standard localized welcome message to a chat.
    /// </summary>
    protected async Task Welcome(long chatId)
    {
        var language = await DatabaseService.GetChatLanguage<TChatSettings>(chatId);

        _ = await BotService.Client.SendMessage(
            chatId,
            LocalizationService.GetLocalizedString(Name, "Welcome", language));
    }

    /// <summary>
    /// Dispatches to the registered <see cref="ICommandHandler"/> for <paramref name="command"/>, or
    /// does nothing if no handler is registered for it or the handler is unavailable.
    /// </summary>
    protected Task HandleCommand(string command, Message message, string language)
    {
        return _commandHandlers.TryGetValue(command, out var handler) && handler.IsAvailable
            ? handler.Handle(message, language)
            : Task.CompletedTask;
    }

    /// <summary>
    /// Dispatches to the registered <see cref="ICallbackHandler"/> for <paramref name="callbackKey"/>, or
    /// does nothing if no handler is registered for it.
    /// </summary>
    protected Task HandleCallback(string callbackKey, string callbackId, Message message, User user, string parameter,
        string language)
    {
        return _callbackHandlers.TryGetValue(callbackKey, out var handler)
            ? handler.Handle(callbackId, message, user, parameter, language)
            : Task.CompletedTask;
    }

    /// <summary>
    /// Refuses a press that only administrators may make when the user is not one: answers the callback with an
    /// alert and logs the press.
    /// </summary>
    /// <returns><see langword="true"/> when the press was refused and must not be handled.</returns>
    private async Task<bool> IsRefusedAsAdminOnly(string callbackKey, string callbackId, Message message, User user,
        string language)
    {
        var isAdminOnly = callbackKey is Constants.Callbacks.ConfigLanguage
                              or Constants.Callbacks.LanguageSet
                              or Constants.Callbacks.ConfigClose
                          || (_callbackHandlers.TryGetValue(callbackKey, out var handler)
                              && handler is IConfigButton { AdminOnly: true });
        if (!isAdminOnly
            || await TgUserAuthorizationHelper.IsFromAdminOrPrivate(message, BotService, Logger, user))
        {
            return false;
        }

        Logger.LogInformation(
            "{LogPrefix} Refused the admin-only callback '{CallbackKey}' pressed by {User} in chat '{ChatTitle}' ({ChatId}).",
            Identity.LogPrefix,
            callbackKey,
            user.Describe(),
            message.Chat.Title,
            message.Chat.Id);

        await BotService.Client.TryAnswerCallbackQuery(
            callbackId,
            Logger,
            LocalizationService.GetLocalizedString(Name, "OnlyAdmins", language),
            showAlert: true);
        return true;
    }

    private Dictionary<string, THandler> ToHandlerDictionary<THandler>(
        IEnumerable<THandler> handlers, Func<THandler, string> keyOf, string kind)
    {
        var dictionary = new Dictionary<string, THandler>();
        foreach (var handler in handlers)
        {
            var key = keyOf(handler);
            if (ReservedKeys.Contains(key))
            {
                throw new InvalidOperationException(
                    $"Bot '{Identity.Name}' registers the {kind} key '{key}', which the platform reserves.");
            }

            if (!dictionary.TryAdd(key, handler))
            {
                throw new InvalidOperationException(
                    $"Bot '{Identity.Name}' registers the {kind} key '{key}' more than once.");
            }
        }

        return dictionary;
    }

    private bool IsRoutedCommand(string command)
    {
        return command is Constants.Commands.Start or Constants.Commands.Config
               || (_commandHandlers.TryGetValue(command, out var handler) && handler.IsAvailable);
    }

    private static string ToCommandKey(string command)
    {
        return command.TrimStart('/').ToLowerInvariant();
    }

    private bool TryGetCommandForThisBot(Message message, out string command)
    {
        command = string.Empty;

        var entity = message.Entities?.FirstOrDefault();
        if (entity is not { Type: MessageEntityType.BotCommand, Offset: 0 }
            || message.Text is not { } text
            || entity.Length > text.Length)
        {
            return false;
        }

        var commandText = text[..entity.Length];
        var separatorIndex = commandText.IndexOf('@');

        if (message.Chat.Type != ChatType.Private)
        {
            // the bot's username is only known once the bot has been enabled
            var username = BotService.Me?.Username;
            var addressee = separatorIndex < 0 ? null : commandText[(separatorIndex + 1)..];
            if (string.IsNullOrEmpty(username)
                || !string.Equals(addressee, username, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        command = separatorIndex < 0 ? commandText : commandText[..separatorIndex];
        return true;
    }
}