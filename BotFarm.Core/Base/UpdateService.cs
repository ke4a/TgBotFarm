using BotFarm.Core.Abstractions;
using BotFarm.Core.Extensions;
using BotFarm.Core.Models;
using BotFarm.Core.Telemetry;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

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
        _commandHandlers = (commandHandlers ?? []).ToDictionary(h => h.Command);
        _callbackHandlers = (callbackHandlers ?? []).ToDictionary(h => h.CallbackKey);
        CommandKeys = new[] { Constants.Commands.Start, Constants.Commands.ChangeLanguage }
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
                Constants.Commands.ChangeLanguage => ChangeLanguage(message, language),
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

            await (callbackKey switch
            {
                Constants.Callbacks.LanguageSet => SetLanguage(update.CallbackQuery.Id, callbackMessage, user,
                    parameter),
                _ => HandleCallback(callbackKey, update.CallbackQuery.Id, callbackMessage, user, parameter,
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
    /// Sends the standard language chooser prompt in response to a change-language command.
    /// </summary>
    protected async Task ChangeLanguage(Message message, string language)
    {
        Logger.LogInformation(
            "{LogPrefix} Chat language change requested by {User} in chat '{ChatTitle}' ({ChatId}).",
            Identity.LogPrefix,
            message.From.Describe(),
            message.Chat.Title,
            message.Chat.Id);

        await BotService.Client.SendMessage(
            message.Chat.Id,
            LocalizationService.GetLocalizedString(Name, "ChooseLanguage", language),
            replyParameters: message.MessageId,
            replyMarkup: MarkupService.GenerateChangeLanguageMarkup());
    }

    /// <summary>
    /// Saves the chat's new language, updates the original callback message and acknowledges the callback. A language
    /// the bot has no translation for is not saved.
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
            LocalizationService.GetLocalizedString(Name, "NowISpeak", newLanguage));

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

    private bool IsRoutedCommand(string command)
    {
        return command is Constants.Commands.Start or Constants.Commands.ChangeLanguage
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