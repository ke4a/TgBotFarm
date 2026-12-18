using BotFarm.Core.Abstractions;
using BotFarm.Core.Base;
using BotFarm.Core.Models;
using BotFarm.Core.Telemetry;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using static BotFarm.TestKit.TelegramRequestAssertHelpers;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class UpdateServiceTests
{
    private TestUpdateService _service = null!;
    private IBotService _botService = null!;
    private IBotControlService _botControlService = null!;
    private ILogger _logger = null!;
    private IDatabaseService _databaseService = null!;
    private ILocalizationService _localizationService = null!;
    private IMarkupService _markupService = null!;
    private TelegramBotClient _mockClient = null!;

    private const long TestChatId = 12345;
    private const long TestUserId = 67890;
    private const string TestBotName = "TestBot";
    private const long BotUserId = 54321;

    [SetUp]
    public void SetUp()
    {
        _botService = Substitute.For<IBotService>();
        _botControlService = Substitute.For<IBotControlService>();
        _logger = Substitute.For<ILogger>();
        _databaseService = Substitute.For<IDatabaseService>();
        _localizationService = Substitute.For<ILocalizationService>();
        _markupService = Substitute.For<IMarkupService>();
        _mockClient = TelegramBotClientFactory.CreateSubstitute();

        _botService.Client.Returns(_mockClient);
        _botService.Me.Returns(new User { Id = BotUserId, Username = "testbot" });

        _service = new TestUpdateService(
            _botService,
            _botControlService,
            _logger,
            _databaseService,
            _localizationService,
            _markupService);
    }

    [Test]
    public void Constructor_WithValidDependencies_CreatesInstance()
    {
        // Assert
        Assert.That(_service, Is.Not.Null);
        Assert.That(_service.Name, Is.EqualTo(TestBotName));
    }

    [Test]
    public void Name_ReturnsCorrectValue()
    {
        // Act
        var name = _service.Name;

        // Assert
        Assert.That(name, Is.EqualTo(TestBotName));
    }

    [Test]
    public async Task SetLanguage_UpdatesLanguageInDatabase()
    {
        // Arrange
        const string callbackId = "callback-123";
        const string newLanguage = "es-ES";
        const string localizedString = "I now speak Spanish";
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId);
        var user = TelegramMessageFactory.CreateUser(TestUserId);

        _localizationService.GetAvailableLanguages(TestBotName).Returns(["en-US", newLanguage]);
        _localizationService.GetLocalizedString(TestBotName, "NowISpeak", newLanguage).Returns(localizedString);
        _databaseService.SetChatLanguage<TestChatSettings>(Arg.Any<long>(), Arg.Any<string>())
            .Returns(Task.CompletedTask);

        // Act
        await _service.TestSetLanguage(callbackId, message, user, newLanguage);

        // Assert
        var editRequest = GetSingleRequest(_mockClient, "EditMessageTextRequest");
        var callbackRequest = GetSingleRequest(_mockClient, "AnswerCallbackQueryRequest");

        await _databaseService.Received(1).SetChatLanguage<TestChatSettings>(TestChatId, newLanguage);
        _localizationService.Received(1).GetLocalizedString(TestBotName, "NowISpeak", newLanguage);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(editRequest, "ChatId")?.ToString(), Is.EqualTo(TestChatId.ToString()));
            Assert.That(GetPropertyValue(editRequest, "MessageId"), Is.EqualTo(message.MessageId));
            Assert.That(GetPropertyValue(editRequest, "Text"), Is.EqualTo(localizedString));
            Assert.That(GetPropertyValue(callbackRequest, "CallbackQueryId"), Is.EqualTo(callbackId));
        }
    }

    [Test]
    public async Task Welcome_SendsWelcomeMessageWithCorrectLanguage()
    {
        // Arrange
        const string expectedLanguage = "en-US";
        const string welcomeMessage = "Welcome to the bot!";

        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns(expectedLanguage);
        _localizationService.GetLocalizedString(TestBotName, "Welcome", expectedLanguage).Returns(welcomeMessage);

        // Act
        await _service.TestWelcome(TestChatId);

        // Assert
        var sendMessageRequest = GetSingleRequest(_mockClient, "SendMessageRequest");

        await _databaseService.Received(1).GetChatLanguage<TestChatSettings>(TestChatId);
        _localizationService.Received(1).GetLocalizedString(TestBotName, "Welcome", expectedLanguage);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(sendMessageRequest, "ChatId")?.ToString(), Is.EqualTo(TestChatId.ToString()));
            Assert.That(GetPropertyValue(sendMessageRequest, "Text"), Is.EqualTo(welcomeMessage));
        }
    }

    [Test]
    public async Task HandleCommand_WithRegisteredHandler_InvokesHandlerWithMessageAndLanguage()
    {
        // Arrange
        const string language = "en-US";
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId);
        var handler = Substitute.For<ICommandHandler>();
        handler.Command.Returns("/test");
        handler.IsAvailable.Returns(true);
        var service = new TestUpdateService(_botService, _botControlService, _logger, _databaseService,
            _localizationService, _markupService, [handler], []);

        // Act
        await service.TestHandleCommand("/test", message, language);

        // Assert
        await handler.Received(1).Handle(message, language);
    }

    [Test]
    public void HandleCommand_WithNoRegisteredHandler_DoesNothing()
    {
        // Arrange
        var service = new TestUpdateService(_botService, _botControlService, _logger, _databaseService,
            _localizationService, _markupService, [], []);
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId);

        // Act & Assert
        Assert.DoesNotThrowAsync(async () => await service.TestHandleCommand("/unknown", message, "en-US"));
    }

    [Test]
    public async Task HandleCallback_WithRegisteredHandler_InvokesHandlerWithAllArguments()
    {
        // Arrange
        const string language = "en-US";
        const string callbackId = "callback-1";
        const string parameter = "yes";
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId);
        var user = TelegramMessageFactory.CreateUser(TestUserId);
        var handler = Substitute.For<ICallbackHandler>();
        handler.CallbackKey.Returns("test-callback");
        var service = new TestUpdateService(_botService, _botControlService, _logger, _databaseService,
            _localizationService, _markupService, [], [handler]);

        // Act
        await service.TestHandleCallback("test-callback", callbackId, message, user, parameter, language);

        // Assert
        await handler.Received(1).Handle(callbackId, message, user, parameter, language);
    }

    [Test]
    public void HandleCallback_WithNoRegisteredHandler_DoesNothing()
    {
        // Arrange
        var service = new TestUpdateService(_botService, _botControlService, _logger, _databaseService,
            _localizationService, _markupService, [], []);
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId);
        var user = TelegramMessageFactory.CreateUser(TestUserId);

        // Act & Assert
        Assert.DoesNotThrowAsync(async () =>
            await service.TestHandleCallback("unknown-callback", "callback-1", message, user, "param", "en-US"));
    }

    [TestCase(null)]
    [TestCase("")]
    public void TryParseCallbackData_WithNullOrEmptyData_ReturnsFalse(string? data)
    {
        var parsed = TestUpdateService.TestTryParseCallbackData(data, out var key, out var parameter);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(parsed, Is.False);
            Assert.That(key, Is.Empty);
            Assert.That(parameter, Is.Empty);
        }
    }

    [TestCase("language-set", "language-set", "")]
    [TestCase("language-set:", "language-set", "")]
    [TestCase("language-set:uk", "language-set", "uk")]
    [TestCase("custom:a:b:c", "custom", "a:b:c")]
    [TestCase(":value", "", "value")]
    public void TryParseCallbackData_SplitsAtFirstColon(string data, string expectedKey, string expectedParameter)
    {
        var parsed = TestUpdateService.TestTryParseCallbackData(data, out var key, out var parameter);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(parsed, Is.True);
            Assert.That(key, Is.EqualTo(expectedKey));
            Assert.That(parameter, Is.EqualTo(expectedParameter));
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void CanProcessUpdates_AsksTheControlServiceForThisBot(bool canProcess)
    {
        _botControlService.CanProcessUpdates(TestBotName).Returns(canProcess);

        Assert.That(_service.CanProcessUpdates, Is.EqualTo(canProcess));
    }

    [Test]
    public void Constructor_WithDuplicateCommandHandlers_ThrowsNamingTheBotAndTheKey()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => CreateService(
            [CreateCommandHandler("/test"), CreateCommandHandler("/test")], []));

        Assert.That(exception?.Message, Does.Contain(TestBotName).And.Contain("/test"));
    }

    [Test]
    public void Constructor_WithDuplicateCallbackHandlers_ThrowsNamingTheBotAndTheKey()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => CreateService(
            [], [CreateConfigButton("clear"), CreateCallbackHandler("clear")]));

        Assert.That(exception?.Message, Does.Contain(TestBotName).And.Contain("clear"));
    }

    [TestCase("/start")]
    [TestCase("/config")]
    [TestCase("config")]
    [TestCase("config-language")]
    [TestCase("config-close")]
    [TestCase("language-set")]
    public void Constructor_WithCommandHandlerUsingAReservedKey_ThrowsNamingTheBotAndTheKey(string key)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => CreateService([CreateCommandHandler(key)], []));

        Assert.That(exception?.Message, Does.Contain(TestBotName).And.Contain(key));
    }

    [TestCase("/start")]
    [TestCase("/config")]
    [TestCase("config")]
    [TestCase("config-language")]
    [TestCase("config-close")]
    [TestCase("language-set")]
    public void Constructor_WithCallbackHandlerUsingAReservedKey_ThrowsNamingTheBotAndTheKey(string key)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => CreateService(
            [], [CreateConfigButton(key)]));

        Assert.That(exception?.Message, Does.Contain(TestBotName).And.Contain(key));
    }

    [Test]
    public void Constructor_WithToggleSharingAnotherCallbackHandlersKey_ThrowsNamingTheBotAndTheKey()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => CreateService(
            [], [CreateCallbackHandler("clear"), CreateConfigToggle("clear")]));

        Assert.That(exception?.Message, Does.Contain(TestBotName).And.Contain("clear"));
    }

    [TestCase("config")]
    [TestCase("config-language")]
    [TestCase("config-close")]
    [TestCase("language-set")]
    public void Constructor_WithToggleUsingAReservedKey_ThrowsNamingTheBotAndTheKey(string key)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => CreateService(
            [], [CreateConfigToggle(key)]));

        Assert.That(exception?.Message, Does.Contain(TestBotName).And.Contain(key));
    }

    [Test]
    public async Task ProcessUpdate_WithCommandInPrivateChat_DispatchesToRegisteredHandler()
    {
        var handler = CreateCommandHandler("/test");
        var service = CreateService([handler], []);
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");
        var message = CreateCommandMessage("/test", ChatType.Private);

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(message: message));

        await handler.Received(1).Handle(message, "uk");
        Assert.That(service.OnUpdateCalls, Is.Empty);
    }

    [Test]
    public async Task ProcessUpdate_WithCommandOfAnUnavailableHandler_DoesNotAnswerIt()
    {
        var handler = CreateCommandHandler("/test");
        handler.IsAvailable.Returns(false);
        var service = CreateService([handler], []);
        var message = CreateCommandMessage("/test", ChatType.Private);

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(message: message));

        await handler.DidNotReceiveWithAnyArgs().Handle(default!, default!);
        Assert.That(service.OnUpdateCalls, Is.Empty);
    }

    [Test]
    public async Task ProcessUpdate_WhenAHandlerBecomesAvailable_RoutesItsCommandFromThenOn()
    {
        var handler = CreateCommandHandler("/test");
        handler.IsAvailable.Returns(false, true);
        var service = CreateService([handler], []);
        var message = CreateCommandMessage("/test", ChatType.Private);

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(message: message));
        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(message: message));

        await handler.Received(1).Handle(message, Arg.Any<string>());
    }

    [Test]
    public void Describe_CommandOfAnUnavailableHandler_IsAnUnknownCommand()
    {
        var handler = CreateCommandHandler("/test");
        handler.IsAvailable.Returns(false);
        var service = CreateService([handler], []);

        var description = service.Describe(TelegramMessageFactory.CreateUpdate(
            message: CreateCommandMessage("/test", ChatType.Private)));

        Assert.That(description, Is.EqualTo(new UpdateDescription(UpdateKind.Command, Constants.Telemetry.UnknownCommand)));
    }

    [Test]
    public async Task GetChatLanguage_ReturnsTheLanguageStoredForTheChat()
    {
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");

        var language = await _service.GetChatLanguage(TestChatId);

        Assert.That(language, Is.EqualTo("uk"));
    }

    [TestCase("/test@testbot")]
    [TestCase("/test@TestBot")]
    public async Task ProcessUpdate_WithGroupCommandAddressedToThisBot_DispatchesWithoutUsernameSuffix(string text)
    {
        var handler = CreateCommandHandler("/test");
        var service = CreateService([handler], []);
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("en");
        var message = CreateCommandMessage(text, ChatType.Group);

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(message: message));

        await handler.Received(1).Handle(message, "en");
    }

    [TestCase("/test")]
    [TestCase("/test@otherbot")]
    [TestCase("/test@mytestbot")]
    public async Task ProcessUpdate_WithGroupCommandNotAddressedToThisBot_PassesItToOnUpdate(string text)
    {
        var handler = CreateCommandHandler("/test");
        var service = CreateService([handler], []);
        var update = TelegramMessageFactory.CreateUpdate(message: CreateCommandMessage(text, ChatType.Supergroup));

        await service.ProcessUpdate(update);

        await handler.DidNotReceiveWithAnyArgs().Handle(default!, default!);
        await _databaseService.DidNotReceiveWithAnyArgs().GetChatLanguage<TestChatSettings>(default);
        Assert.That(service.OnUpdateCalls, Is.EqualTo(new[] { update }));
    }

    [Test]
    public async Task ProcessUpdate_WithGroupCommandWhenBotUserIsUnknown_DoesNotDispatch()
    {
        _botService.Me.Returns((User?)null);
        var handler = CreateCommandHandler("/test");
        var service = CreateService([handler], []);

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            message: CreateCommandMessage("/test@testbot", ChatType.Group)));

        await handler.DidNotReceiveWithAnyArgs().Handle(default!, default!);
    }

    [Test]
    public async Task ProcessUpdate_WithPrivateCommandWhenBotUserIsUnknown_Dispatches()
    {
        _botService.Me.Returns((User?)null);
        var handler = CreateCommandHandler("/test");
        var service = CreateService([handler], []);
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("en");
        var message = CreateCommandMessage("/test", ChatType.Private);

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(message: message));

        await handler.Received(1).Handle(message, "en");
    }

    [Test]
    public async Task ProcessUpdate_WithCommandNotAtStartOfMessage_PassesItToOnUpdate()
    {
        var handler = CreateCommandHandler("/test");
        var service = CreateService([handler], []);
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, text: "hi /test",
            entities: [new MessageEntity { Type = MessageEntityType.BotCommand, Offset = 3, Length = 5 }]);
        var update = TelegramMessageFactory.CreateUpdate(message: message);

        await service.ProcessUpdate(update);

        await handler.DidNotReceiveWithAnyArgs().Handle(default!, default!);
        Assert.That(service.OnUpdateCalls, Is.EqualTo(new[] { update }));
    }

    [Test]
    public async Task ProcessUpdate_WithCommandEntityButNoText_PassesItToOnUpdate()
    {
        var handler = CreateCommandHandler("/test");
        var service = CreateService([handler], []);
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId,
            entities: [new MessageEntity { Type = MessageEntityType.BotCommand, Offset = 0, Length = 5 }]);
        var update = TelegramMessageFactory.CreateUpdate(message: message);

        await service.ProcessUpdate(update);

        await handler.DidNotReceiveWithAnyArgs().Handle(default!, default!);
        Assert.That(service.OnUpdateCalls, Is.EqualTo(new[] { update }));
    }

    [Test]
    public async Task ProcessUpdate_WithUnknownCommand_DoesNothing()
    {
        var handler = CreateCommandHandler("/test");
        var service = CreateService([handler], []);
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("en");

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            message: CreateCommandMessage("/unknown", ChatType.Private)));

        await handler.DidNotReceiveWithAnyArgs().Handle(default!, default!);
        Assert.That(_mockClient.ReceivedCalls(), Is.Empty);
        Assert.That(service.OnUpdateCalls, Is.Empty);
    }

    [Test]
    public async Task ProcessUpdate_WithStartCommand_SendsWelcomeInChatLanguage()
    {
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");
        _localizationService.GetLocalizedString(TestBotName, "Welcome", "uk").Returns("Welcome!");

        await _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            message: CreateCommandMessage(Constants.Commands.Start, ChatType.Private)));

        var request = GetSingleRequest(_mockClient, "SendMessageRequest");
        Assert.That(GetPropertyValue(request, "Text"), Is.EqualTo("Welcome!"));
    }

    [Test]
    public async Task SetLanguage_WithUnsupportedLanguage_DoesNotSaveItAndAnswersCallback()
    {
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId);
        var user = TelegramMessageFactory.CreateUser(TestUserId);
        _localizationService.GetAvailableLanguages(TestBotName).Returns(["en-US", "uk-UA"]);

        await _service.TestSetLanguage("callback-1", message, user, "zz");

        await _databaseService.DidNotReceiveWithAnyArgs().SetChatLanguage<TestChatSettings>(default, default!);
        var answer = GetSingleRequest(_mockClient, "AnswerCallbackQueryRequest");
        Assert.That(GetPropertyValue(answer, "CallbackQueryId"), Is.EqualTo("callback-1"));
    }

    [Test]
    public async Task SetLanguage_MatchesSupportedLanguageIgnoringCase()
    {
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId);
        var user = TelegramMessageFactory.CreateUser(TestUserId);
        _localizationService.GetAvailableLanguages(TestBotName).Returns(["en-US", "uk-UA"]);

        await _service.TestSetLanguage("callback-1", message, user, "UK-ua");

        await _databaseService.Received(1).SetChatLanguage<TestChatSettings>(TestChatId, "UK-ua");
    }

    [Test]
    public async Task ProcessUpdate_WithLanguageSetCallback_SavesLanguageAndAnswersCallback()
    {
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);
        var callbackQuery = TelegramMessageFactory.CreateCallbackQuery(
            "callback-1", $"{Constants.Callbacks.LanguageSet}:uk-UA", message);
        _localizationService.GetAvailableLanguages(TestBotName).Returns(["en-US", "uk-UA"]);

        await _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(callbackQuery: callbackQuery));

        await _databaseService.Received(1).SetChatLanguage<TestChatSettings>(TestChatId, "uk-UA");
        var answer = GetSingleRequest(_mockClient, "AnswerCallbackQueryRequest");
        Assert.That(GetPropertyValue(answer, "CallbackQueryId"), Is.EqualTo("callback-1"));
    }

    [TestCase("custom:yes", "yes")]
    [TestCase("custom", "")]
    public async Task ProcessUpdate_WithCallbackQuery_DispatchesToRegisteredHandler(string data,
        string expectedParameter)
    {
        var handler = Substitute.For<ICallbackHandler>();
        handler.CallbackKey.Returns("custom");
        var service = CreateService([], [handler]);
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId);
        var user = TelegramMessageFactory.CreateUser(TestUserId);

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery("callback-1", data, message, user)));

        await handler.Received(1).Handle("callback-1", message, user, expectedParameter, "uk");
    }

    [Test]
    public async Task ProcessUpdate_WithCallbackQueryWithoutMessage_IgnoresIt()
    {
        var handler = Substitute.For<ICallbackHandler>();
        handler.CallbackKey.Returns("custom");
        var service = CreateService([], [handler]);
        var callbackQuery = TelegramMessageFactory.CreateCallbackQuery("callback-1", "custom:yes");
        callbackQuery.Message = null;

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(callbackQuery: callbackQuery));

        await handler.DidNotReceiveWithAnyArgs().Handle(default!, default!, default!, default!, default!);
        await _databaseService.DidNotReceiveWithAnyArgs().GetChatLanguage<TestChatSettings>(default);
        Assert.That(service.OnUpdateCalls, Is.Empty);
    }

    [TestCase(null)]
    [TestCase("")]
    public async Task ProcessUpdate_WithCallbackQueryWithoutData_IgnoresIt(string? data)
    {
        var handler = Substitute.For<ICallbackHandler>();
        handler.CallbackKey.Returns("custom");
        var service = CreateService([], [handler]);
        var callbackQuery = TelegramMessageFactory.CreateCallbackQuery("callback-1", "custom:yes");
        callbackQuery.Data = data;

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(callbackQuery: callbackQuery));

        await handler.DidNotReceiveWithAnyArgs().Handle(default!, default!, default!, default!, default!);
        Assert.That(service.OnUpdateCalls, Is.Empty);
    }

    [Test]
    public async Task ProcessUpdate_WhenBotIsAddedToChat_SendsWelcomeMessage()
    {
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("en");
        _localizationService.GetLocalizedString(TestBotName, "Welcome", "en").Returns("Welcome!");
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, chatType: ChatType.Group,
            newChatMembers: [TelegramMessageFactory.CreateUser(BotUserId, "testbot")]);

        await _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(message: message));

        var request = GetSingleRequest(_mockClient, "SendMessageRequest");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(request, "ChatId")?.ToString(), Is.EqualTo(TestChatId.ToString()));
            Assert.That(GetPropertyValue(request, "Text"), Is.EqualTo("Welcome!"));
            Assert.That(_service.OnUpdateCalls, Is.Empty);
        }
    }

    [Test]
    public async Task ProcessUpdate_WhenOtherMembersJoin_PassesItToOnUpdate()
    {
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, chatType: ChatType.Group,
            newChatMembers: [TelegramMessageFactory.CreateUser(TestUserId)]);
        var update = TelegramMessageFactory.CreateUpdate(message: message);

        await _service.ProcessUpdate(update);

        Assert.That(_mockClient.ReceivedCalls(), Is.Empty);
        Assert.That(_service.OnUpdateCalls, Is.EqualTo(new[] { update }));
    }

    [Test]
    public async Task ProcessUpdate_WithOtherMessage_PassesItToOnUpdate()
    {
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId,
            animation: new Animation { FileId = "gif-file-id" });
        var update = TelegramMessageFactory.CreateUpdate(message: message);

        await _service.ProcessUpdate(update);

        Assert.That(_service.OnUpdateCalls, Is.EqualTo(new[] { update }));
    }

    [Test]
    public async Task ProcessUpdate_WithOtherUpdateType_PassesItToOnUpdate()
    {
        var update = new Update { Id = 1, EditedMessage = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId) };

        await _service.ProcessUpdate(update);

        Assert.That(_service.OnUpdateCalls, Is.EqualTo(new[] { update }));
    }

    [Test]
    public async Task ProcessUpdate_WithMigrateFromChatIdMessage_MovesDataThenCallsHookOnce()
    {
        const long newChatId = -1001234567890;
        RecordDataMoves(TestChatId, newChatId);
        var message = TelegramMessageFactory.CreateMessage(newChatId, TestUserId, chatType: ChatType.Supergroup);
        message.MigrateFromChatId = TestChatId;

        await _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(message: message));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_service.MigrationEvents,
                Is.EqualTo(new[] { $"move:{TestChatId}:{newChatId}", $"hook:{TestChatId}:{newChatId}" }));
            Assert.That(_service.OnUpdateCalls, Is.Empty);
        }
    }

    [Test]
    public async Task ProcessUpdate_WithMigrateToChatIdMessage_PassesItToOnUpdateWithoutMigrating()
    {
        const long newChatId = -1001234567890;
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, chatType: ChatType.Group);
        message.MigrateToChatId = newChatId;
        var update = TelegramMessageFactory.CreateUpdate(message: message);

        await _service.ProcessUpdate(update);

        await _databaseService.DidNotReceiveWithAnyArgs().MigrateChat(default, default);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_service.MigrationEvents, Is.Empty);
            Assert.That(_service.OnUpdateCalls, Is.EqualTo(new[] { update }));
        }
    }

    [Test]
    public async Task ProcessUpdate_WhenChatDataMoveFails_LogsErrorRethrowsAndSkipsHook()
    {
        const long newChatId = -1001234567890;
        var failure = new InvalidOperationException("migration failed");
        _databaseService.MigrateChat(TestChatId, newChatId).Returns<Task>(_ => throw failure);
        var message = TelegramMessageFactory.CreateMessage(newChatId, TestUserId, chatType: ChatType.Supergroup);
        message.MigrateFromChatId = TestChatId;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(message: message)));

        var errorLogs = _logger.LoggedEntries().Where(entry => entry.Level == LogLevel.Error).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(thrown, Is.SameAs(failure));
            Assert.That(errorLogs, Has.Count.EqualTo(1));
            Assert.That(errorLogs[0].Message, Does.Contain(TestChatId.ToString()));
            Assert.That(errorLogs[0].Message, Does.Contain(newChatId.ToString()));
            Assert.That(errorLogs[0].Exception, Is.SameAs(failure));
            Assert.That(_service.OnUpdateCalls, Is.Empty);
            Assert.That(_service.MigrationEvents, Is.Empty);
        }
    }

    [Test]
    public async Task ProcessUpdate_WithOrdinaryMessage_DoesNotMigrateChat()
    {
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, text: "hello",
            chatType: ChatType.Group);

        await _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(message: message));

        await _databaseService.DidNotReceiveWithAnyArgs().MigrateChat(default, default);
    }

    [TestCase("/start", "start")]
    [TestCase("/config", "config")]
    [TestCase("/test", "test")]
    [TestCase("/nope", Constants.Telemetry.UnknownCommand)]
    public void Describe_CommandInPrivateChat_IsACommandWithItsKey(string text, string expectedKey)
    {
        var service = CreateService([CreateCommandHandler("/test")], []);

        var description = service.Describe(TelegramMessageFactory.CreateUpdate(
            message: CreateCommandMessage(text, ChatType.Private)));

        Assert.That(description, Is.EqualTo(new UpdateDescription(UpdateKind.Command, expectedKey)));
    }

    [Test]
    public void Describe_GroupCommandAddressedToThisBot_IsACommandWithoutTheUsername()
    {
        var service = CreateService([CreateCommandHandler("/help")], []);

        var description = service.Describe(TelegramMessageFactory.CreateUpdate(
            message: CreateCommandMessage("/help@TestBot", ChatType.Group)));

        Assert.That(description, Is.EqualTo(new UpdateDescription(UpdateKind.Command, "help")));
    }

    [Test]
    public void Describe_GroupCommandAddressedToAnotherBot_IsOther()
    {
        var service = CreateService([CreateCommandHandler("/help")], []);

        var description = service.Describe(TelegramMessageFactory.CreateUpdate(
            message: CreateCommandMessage("/help@OtherBot", ChatType.Group)));

        Assert.That(description, Is.EqualTo(new UpdateDescription(UpdateKind.Other, null)));
    }

    [Test]
    public void Describe_UpperCaseCommand_HasALowerCaseKey()
    {
        var service = CreateService([CreateCommandHandler("/GetLastGif")], []);

        var description = service.Describe(TelegramMessageFactory.CreateUpdate(
            message: CreateCommandMessage("/GetLastGif", ChatType.Private)));

        Assert.That(description, Is.EqualTo(new UpdateDescription(UpdateKind.Command, "getlastgif")));
    }

    [Test]
    public void Describe_CallbackQuery_IsACallbackQuery()
    {
        var update = TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery("callback-1", "some-key:value"));

        Assert.That(_service.Describe(update), Is.EqualTo(new UpdateDescription(UpdateKind.CallbackQuery, null)));
    }

    [Test]
    public void Describe_PlainMessage_IsOther()
    {
        var update = TelegramMessageFactory.CreateUpdate(
            message: TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, text: "hello"));

        Assert.That(_service.Describe(update), Is.EqualTo(new UpdateDescription(UpdateKind.Other, null)));
    }

    [Test]
    public void Describe_ChatMemberUpdate_IsOther()
    {
        var update = new Update
        {
            Id = 1,
            MyChatMember = new ChatMemberUpdated
            {
                Chat = new Chat { Id = TestChatId, Type = ChatType.Group },
                From = TelegramMessageFactory.CreateUser(TestUserId),
                Date = DateTime.UtcNow,
                OldChatMember = new ChatMemberLeft { User = TelegramMessageFactory.CreateUser(BotUserId, "testbot") },
                NewChatMember = new ChatMemberMember { User = TelegramMessageFactory.CreateUser(BotUserId, "testbot") }
            }
        };

        Assert.That(_service.Describe(update), Is.EqualTo(new UpdateDescription(UpdateKind.Other, null)));
    }

    [Test]
    public void Describe_UpdateWithoutAMessage_DoesNotThrowAndIsOther()
    {
        var service = CreateService([CreateCommandHandler("/test")], []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(service.Describe(new Update()), Is.EqualTo(new UpdateDescription(UpdateKind.Other, null)));
            Assert.That(service.Describe(new Update { Message = new Message() }),
                Is.EqualTo(new UpdateDescription(UpdateKind.Other, null)));
        }
    }

    [Test]
    public void Describe_DoesNotReadStorageOrCallTelegram()
    {
        var service = CreateService([CreateCommandHandler("/test")], []);

        service.Describe(TelegramMessageFactory.CreateUpdate(message: CreateCommandMessage("/test", ChatType.Private)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_databaseService.ReceivedCalls(), Is.Empty);
            Assert.That(_mockClient.ReceivedCalls(), Is.Empty);
            Assert.That(service.OnUpdateCalls, Is.Empty);
        }
    }

    [Test]
    public void CommandKeys_AreTheBuiltInAndRegisteredCommandsInLowerCaseWithoutSlash()
    {
        var service = CreateService([CreateCommandHandler("/test"), CreateCommandHandler("/GetLastGif")], []);

        Assert.That(service.CommandKeys, Is.EquivalentTo(new[] { "start", "config", "test", "getlastgif" }));
    }

    [Test]
    public async Task ProcessUpdate_WithConfigCommand_RepliesWithTheMainScreenInChatLanguage()
    {
        var button = CreateConfigButton("clear");
        var other = Substitute.For<ICallbackHandler>();
        other.CallbackKey.Returns("other");
        var later = CreateConfigButton("later");
        var service = CreateService([], [button, other, later]);
        var markup = new InlineKeyboardMarkup();
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");
        _localizationService.GetLocalizedString(TestBotName, "ConfigPrompt", "uk").Returns("Settings");
        _markupService.GenerateConfigMarkup("uk", Arg.Any<IEnumerable<IConfigButton>>(), Arg.Any<IReadOnlyDictionary<string, bool>>()).Returns(markup);
        var command = CreateCommandMessage(Constants.Commands.Config, ChatType.Private);
        command.Id = 77;

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(message: command));

        var request = GetSingleRequest(_mockClient, "SendMessageRequest");
        var replyParameters = GetPropertyValue(request, "ReplyParameters") as ReplyParameters;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(request, "ChatId")?.ToString(), Is.EqualTo(TestChatId.ToString()));
            Assert.That(GetPropertyValue(request, "Text"), Is.EqualTo("Settings"));
            Assert.That(GetPropertyValue(request, "ReplyMarkup"), Is.SameAs(markup));
            Assert.That(replyParameters?.MessageId, Is.EqualTo(77));
            Assert.That(
                _markupService.ReceivedCalls().Single(call => call.GetMethodInfo().Name == "GenerateConfigMarkup")
                    .GetArguments()[1],
                Is.EqualTo(new[] { button, later }));
        }
    }

    [Test]
    public async Task ProcessUpdate_WithConfigCommandWithoutSenderUser_StillRepliesAndLogsOpening()
    {
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("en");
        var command = CreateCommandMessage(Constants.Commands.Config, ChatType.Private);
        command.From = null;

        await _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(message: command));

        GetSingleRequest(_mockClient, "SendMessageRequest");
        Assert.That(_logger.LoggedEntries().Where(entry => entry.Level == LogLevel.Information), Is.Not.Empty);
    }

    [Test]
    public async Task ProcessUpdate_WithConfigCallback_EditsTheMessageToTheMainScreenInChatLanguage()
    {
        var button = CreateConfigButton("clear");
        var service = CreateService([], [button]);
        var markup = new InlineKeyboardMarkup();
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");
        _localizationService.GetLocalizedString(TestBotName, "ConfigPrompt", "uk").Returns("Settings");
        _markupService.GenerateConfigMarkup("uk", Arg.Is<IEnumerable<IConfigButton>>(buttons => buttons.SequenceEqual(new[] { button })), Arg.Any<IReadOnlyDictionary<string, bool>>())
            .Returns(markup);

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery("callback-1", Constants.Callbacks.Config, message)));

        var edit = GetSingleRequest(_mockClient, "EditMessageTextRequest");
        var answer = GetSingleRequest(_mockClient, "AnswerCallbackQueryRequest");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(edit, "MessageId"), Is.EqualTo(5));
            Assert.That(GetPropertyValue(edit, "Text"), Is.EqualTo("Settings"));
            Assert.That(GetPropertyValue(edit, "ReplyMarkup"), Is.SameAs(markup));
            Assert.That(GetPropertyValue(answer, "CallbackQueryId"), Is.EqualTo("callback-1"));
        }
    }

    [Test]
    public async Task ProcessUpdate_WithConfigLanguageCallback_EditsTheMessageToTheLanguageList()
    {
        var markup = new InlineKeyboardMarkup();
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");
        _localizationService.GetLocalizedString(TestBotName, "ChooseLanguage", "uk").Returns("Choose");
        _markupService.GenerateLanguageMarkup("uk").Returns(markup);

        await _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery(
                "callback-1", Constants.Callbacks.ConfigLanguage, message)));

        var edit = GetSingleRequest(_mockClient, "EditMessageTextRequest");
        var answer = GetSingleRequest(_mockClient, "AnswerCallbackQueryRequest");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(edit, "MessageId"), Is.EqualTo(5));
            Assert.That(GetPropertyValue(edit, "Text"), Is.EqualTo("Choose"));
            Assert.That(GetPropertyValue(edit, "ReplyMarkup"), Is.SameAs(markup));
            Assert.That(GetPropertyValue(answer, "CallbackQueryId"), Is.EqualTo("callback-1"));
        }
    }

    [Test]
    public async Task ProcessUpdate_WithLanguageSetCallback_ConfirmsInTheNewLanguageWithBack()
    {
        var back = new InlineKeyboardMarkup();
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("en-US");
        _localizationService.GetAvailableLanguages(TestBotName).Returns(["en-US", "uk-UA"]);
        _localizationService.GetLocalizedString(TestBotName, "NowISpeak", "uk-UA").Returns("Now Ukrainian");
        _markupService.AddConfigBackButton(Arg.Any<InlineKeyboardMarkup>(), "uk-UA").Returns(back);

        await _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery(
                "callback-1", $"{Constants.Callbacks.LanguageSet}:uk-UA", message)));

        var edit = GetSingleRequest(_mockClient, "EditMessageTextRequest");
        await _databaseService.Received(1).SetChatLanguage<TestChatSettings>(TestChatId, "uk-UA");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(edit, "MessageId"), Is.EqualTo(5));
            Assert.That(GetPropertyValue(edit, "Text"), Is.EqualTo("Now Ukrainian"));
            Assert.That(GetPropertyValue(edit, "ReplyMarkup"), Is.SameAs(back));
            Assert.That(_logger.LoggedEntries().Any(entry => entry.Level == LogLevel.Information), Is.True);
        }
    }

    [Test]
    public async Task ProcessUpdate_WithLanguageSetCallbackForAnUnsupportedLanguage_ChangesNothing()
    {
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("en-US");
        _localizationService.GetAvailableLanguages(TestBotName).Returns(["en-US", "uk-UA"]);

        await _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery(
                "callback-1", $"{Constants.Callbacks.LanguageSet}:zz", message)));

        await _databaseService.DidNotReceiveWithAnyArgs().SetChatLanguage<TestChatSettings>(default, default!);
        var answer = GetSingleRequest(_mockClient, "AnswerCallbackQueryRequest");
        Assert.That(GetPropertyValue(answer, "CallbackQueryId"), Is.EqualTo("callback-1"));
        Assert.That(
            _mockClient.ReceivedCalls().SelectMany(call => call.GetArguments())
                .Any(argument => argument?.GetType().Name == "EditMessageTextRequest"),
            Is.False);
    }

    [Test]
    public async Task ProcessUpdate_WithConfigCloseCallback_DeletesTheMessageAndAnswersCallback()
    {
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);

        await _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery(
                "callback-1", Constants.Callbacks.ConfigClose, message)));

        var delete = GetSingleRequest(_mockClient, "DeleteMessageRequest");
        var answer = GetSingleRequest(_mockClient, "AnswerCallbackQueryRequest");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(delete, "ChatId")?.ToString(), Is.EqualTo(TestChatId.ToString()));
            Assert.That(GetPropertyValue(delete, "MessageId"), Is.EqualTo(5));
            Assert.That(GetPropertyValue(answer, "CallbackQueryId"), Is.EqualTo("callback-1"));
            Assert.That(
                _mockClient.ReceivedCalls().SelectMany(call => call.GetArguments())
                    .Any(argument => argument?.GetType().Name == "EditMessageReplyMarkupRequest"),
                Is.False);
        }
    }

    [Test]
    public async Task ProcessUpdate_WithConfigCloseCallbackWhenDeleteIsRefused_RemovesTheKeyboardAndLogsTheRefusal()
    {
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);
        var refusal = new ApiRequestException("Bad Request: message can't be deleted", 400);
        _mockClient.SendRequest(Arg.Any<DeleteMessageRequest>(), Arg.Any<CancellationToken>()).ThrowsAsync(refusal);

        await _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery(
                "callback-1", Constants.Callbacks.ConfigClose, message)));

        var edit = GetSingleRequest(_mockClient, "EditMessageReplyMarkupRequest");
        var answer = GetSingleRequest(_mockClient, "AnswerCallbackQueryRequest");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(edit, "MessageId"), Is.EqualTo(5));
            Assert.That(GetPropertyValue(edit, "ReplyMarkup"), Is.Null);
            Assert.That(GetPropertyValue(answer, "CallbackQueryId"), Is.EqualTo("callback-1"));
            Assert.That(
                _logger.LoggedEntries().Where(entry => ReferenceEquals(entry.Exception, refusal)),
                Has.Exactly(1).Items);
        }
    }

    [TestCase(Constants.Callbacks.ConfigLanguage, "")]
    [TestCase(Constants.Callbacks.LanguageSet, "uk-UA")]
    [TestCase(Constants.Callbacks.ConfigClose, "")]
    public async Task ProcessUpdate_WithAdminOnlyBuiltInCallbackFromNonAdministrator_RefusesWithAnAlert(
        string key, string parameter)
    {
        var message = TelegramMessageFactory.CreateMessage(
            TestChatId, TestUserId, messageId: 5, chatType: ChatType.Supergroup);
        var user = TelegramMessageFactory.CreateUser(24680);
        SetChatAdministrators(TelegramMessageFactory.CreateUser(11111));
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");
        _localizationService.GetAvailableLanguages(TestBotName).Returns(["en-US", "uk-UA"]);
        _localizationService.GetLocalizedString(TestBotName, "OnlyAdmins", "uk").Returns("Only admins");

        await _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery(
                "callback-1", parameter.Length == 0 ? key : $"{key}:{parameter}", message, user)));

        var answer = GetSingleRequest(_mockClient, "AnswerCallbackQueryRequest");
        await _databaseService.DidNotReceiveWithAnyArgs().SetChatLanguage<TestChatSettings>(default, default!);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(answer, "CallbackQueryId"), Is.EqualTo("callback-1"));
            Assert.That(GetPropertyValue(answer, "Text"), Is.EqualTo("Only admins"));
            Assert.That(GetPropertyValue(answer, "ShowAlert"), Is.EqualTo(true));
            Assert.That(
                SentRequestNames(),
                Is.EquivalentTo(new[] { "GetChatAdministratorsRequest", "AnswerCallbackQueryRequest" }));
            Assert.That(_logger.LoggedEntries().Any(entry => entry.Level == LogLevel.Information), Is.True);
        }
    }

    [TestCase("")]
    [TestCase("screen-2")]
    public async Task ProcessUpdate_WithAdminOnlyConfigButtonFromNonAdministrator_RefusesWithoutCallingTheHandler(
        string parameter)
    {
        var button = CreateConfigButton("clear");
        button.AdminOnly.Returns(true);
        var service = CreateService([], [button]);
        var message = TelegramMessageFactory.CreateMessage(
            TestChatId, TestUserId, messageId: 5, chatType: ChatType.Group);
        SetChatAdministrators(TelegramMessageFactory.CreateUser(11111));
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");
        _localizationService.GetLocalizedString(TestBotName, "OnlyAdmins", "uk").Returns("Only admins");

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery(
                "callback-1", parameter.Length == 0 ? "clear" : $"clear:{parameter}", message,
                TelegramMessageFactory.CreateUser(24680))));

        await button.DidNotReceiveWithAnyArgs().Handle(default!, default!, default!, default!, default!);
        var answer = GetSingleRequest(_mockClient, "AnswerCallbackQueryRequest");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(answer, "Text"), Is.EqualTo("Only admins"));
            Assert.That(GetPropertyValue(answer, "ShowAlert"), Is.EqualTo(true));
        }
    }

    [TestCase("")]
    [TestCase("screen-2")]
    public async Task ProcessUpdate_WithAdminOnlyConfigButtonFromAdministrator_CallsTheHandler(string parameter)
    {
        var button = CreateConfigButton("clear");
        button.AdminOnly.Returns(true);
        var service = CreateService([], [button]);
        var message = TelegramMessageFactory.CreateMessage(
            TestChatId, TestUserId, messageId: 5, chatType: ChatType.Supergroup);
        var user = TelegramMessageFactory.CreateUser(24680);
        SetChatAdministrators(user);
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery(
                "callback-1", parameter.Length == 0 ? "clear" : $"clear:{parameter}", message, user)));

        await button.Received(1).Handle("callback-1", message, user, parameter, "uk");
    }

    [Test]
    public async Task ProcessUpdate_WithAdminOnlyConfigButtonFromAnonymousAdministrator_CallsTheHandler()
    {
        var button = CreateConfigButton("clear");
        button.AdminOnly.Returns(true);
        var service = CreateService([], [button]);
        var message = TelegramMessageFactory.CreateMessage(
            TestChatId, TestUserId, messageId: 5, chatType: ChatType.Supergroup);
        var user = TelegramMessageFactory.CreateUser(24680);
        _mockClient.SendRequest(Arg.Any<GetChatAdministratorsRequest>(), Arg.Any<CancellationToken>())
            .Returns([new ChatMemberAdministrator { User = user, IsAnonymous = true }]);
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery("callback-1", "clear", message, user)));

        await button.Received(1).Handle("callback-1", message, user, string.Empty, "uk");
    }

    [Test]
    public async Task ProcessUpdate_WithAdminOnlyConfigButtonInPrivateChat_CallsTheHandlerWithoutAdminLookup()
    {
        var button = CreateConfigButton("clear");
        button.AdminOnly.Returns(true);
        var service = CreateService([], [button]);
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);
        var user = TelegramMessageFactory.CreateUser(TestUserId);
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery("callback-1", "clear:x", message, user)));

        await button.Received(1).Handle("callback-1", message, user, "x", "uk");
        Assert.That(SentRequestNames(), Does.Not.Contain("GetChatAdministratorsRequest"));
    }

    [Test]
    public async Task ProcessUpdate_WithConfigButtonThatIsNotAdminOnly_CallsTheHandlerForAnyone()
    {
        var button = CreateConfigButton("open");
        button.AdminOnly.Returns(false);
        var service = CreateService([], [button]);
        var message = TelegramMessageFactory.CreateMessage(
            TestChatId, TestUserId, messageId: 5, chatType: ChatType.Supergroup);
        var user = TelegramMessageFactory.CreateUser(24680);
        SetChatAdministrators(TelegramMessageFactory.CreateUser(11111));
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery("callback-1", "open", message, user)));

        await button.Received(1).Handle("callback-1", message, user, string.Empty, "uk");
        Assert.That(SentRequestNames(), Does.Not.Contain("GetChatAdministratorsRequest"));
    }

    [Test]
    public async Task ProcessUpdate_WithAdminOnlyBuiltInCallbackFromAdministrator_Handles()
    {
        var message = TelegramMessageFactory.CreateMessage(
            TestChatId, TestUserId, messageId: 5, chatType: ChatType.Supergroup);
        var user = TelegramMessageFactory.CreateUser(24680);
        SetChatAdministrators(user);

        await _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery(
                "callback-1", Constants.Callbacks.ConfigClose, message, user)));

        var delete = GetSingleRequest(_mockClient, "DeleteMessageRequest");
        Assert.That(GetPropertyValue(delete, "MessageId"), Is.EqualTo(5));
    }

    [Test]
    public async Task ProcessUpdate_WithAdminOnlyBuiltInCallbackInPrivateChat_HandlesWithoutAdminLookup()
    {
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);

        await _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery(
                "callback-1", Constants.Callbacks.ConfigClose, message)));

        GetSingleRequest(_mockClient, "DeleteMessageRequest");
        Assert.That(SentRequestNames(), Does.Not.Contain("GetChatAdministratorsRequest"));
    }

    [Test]
    public async Task ProcessUpdate_WithConfigCallbackFromNonAdministrator_ShowsTheMainScreen()
    {
        var message = TelegramMessageFactory.CreateMessage(
            TestChatId, TestUserId, messageId: 5, chatType: ChatType.Supergroup);
        SetChatAdministrators(TelegramMessageFactory.CreateUser(11111));
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");

        await _service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery(
                "callback-1", Constants.Callbacks.Config, message, TelegramMessageFactory.CreateUser(24680))));

        var edit = GetSingleRequest(_mockClient, "EditMessageTextRequest");
        Assert.That(GetPropertyValue(edit, "MessageId"), Is.EqualTo(5));
        Assert.That(SentRequestNames(), Does.Not.Contain("GetChatAdministratorsRequest"));
    }

    [TestCase("")]
    [TestCase("screen-2")]
    public async Task ProcessUpdate_WithUnavailableConfigButtonPress_AnswersWithoutTextAndSkipsTheHandler(
        string parameter)
    {
        var button = CreateConfigButton("clear");
        button.AdminOnly.Returns(true);
        button.IsAvailable.Returns(false);
        var service = CreateService([], [button]);
        var message = TelegramMessageFactory.CreateMessage(
            TestChatId, TestUserId, messageId: 5, chatType: ChatType.Group);
        SetChatAdministrators(TelegramMessageFactory.CreateUser(11111));
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery(
                "callback-1", parameter.Length == 0 ? "clear" : $"clear:{parameter}", message,
                TelegramMessageFactory.CreateUser(24680))));

        await button.DidNotReceiveWithAnyArgs().Handle(default!, default!, default!, default!, default!);
        var answer = GetSingleRequest(_mockClient, "AnswerCallbackQueryRequest");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(answer, "CallbackQueryId"), Is.EqualTo("callback-1"));
            Assert.That(GetPropertyValue(answer, "Text"), Is.Null);
            Assert.That(GetPropertyValue(answer, "ShowAlert"), Is.Null.Or.EqualTo(false));
            Assert.That(SentRequestNames(), Is.EqualTo(new[] { "AnswerCallbackQueryRequest" }));
        }
    }

    [Test]
    public async Task ProcessUpdate_WithConfigCommandAndToggles_ReadsStatesWithTheChatIdAndPassesThemToTheMarkup()
    {
        var on = CreateConfigToggle("sound", isOn: true);
        var off = CreateConfigToggle("night", isOn: false);
        var unavailable = CreateConfigToggle("hidden", isOn: true);
        unavailable.IsAvailable.Returns(false);
        var service = CreateService([], [on, CreateConfigButton("clear"), off, unavailable]);
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            message: CreateCommandMessage(Constants.Commands.Config, ChatType.Private)));

        await on.Received(1).IsOn(TestChatId);
        await off.Received(1).IsOn(TestChatId);
        await unavailable.DidNotReceiveWithAnyArgs().IsOn(default);
        _markupService.Received(1).GenerateConfigMarkup(
            "uk",
            Arg.Any<IEnumerable<IConfigButton>>(),
            Arg.Is<IReadOnlyDictionary<string, bool>>(states =>
                states.Count == 2 && states["sound"] && !states["night"]));
    }

    [Test]
    public async Task ProcessUpdate_WithConfigCallbackAndToggles_ReadsFreshStates()
    {
        var toggle = CreateConfigToggle("sound", isOn: true);
        var service = CreateService([], [toggle]);
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery("callback-1", Constants.Callbacks.Config, message)));

        await toggle.Received(1).IsOn(TestChatId);
        _markupService.Received(1).GenerateConfigMarkup(
            "uk",
            Arg.Any<IEnumerable<IConfigButton>>(),
            Arg.Is<IReadOnlyDictionary<string, bool>>(states => states.Count == 1 && states["sound"]));
    }

    [TestCase("sound:0", false, true)]
    [TestCase("sound:1", true, false)]
    [TestCase("sound:0", false, false)]
    [TestCase("sound:1", true, true)]
    public async Task ProcessUpdate_WithTogglePress_SavesTheCarriedStateAndRedrawsTheMainScreenInPlace(
        string data, bool expected, bool storedState)
    {
        var toggle = CreateConfigToggle("sound", isOn: storedState);
        var service = CreateService([], [toggle]);
        var markup = new InlineKeyboardMarkup();
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");
        _localizationService.GetLocalizedString(TestBotName, "ConfigPrompt", "uk").Returns("Settings");
        _markupService.GenerateConfigMarkup("uk", Arg.Any<IEnumerable<IConfigButton>>(), Arg.Any<IReadOnlyDictionary<string, bool>>())
            .Returns(markup);

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery("callback-1", data, message)));

        await toggle.Received(1).SetOn(TestChatId, expected);
        var edit = GetSingleRequest(_mockClient, "EditMessageTextRequest");
        var answer = GetSingleRequest(_mockClient, "AnswerCallbackQueryRequest");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(edit, "MessageId"), Is.EqualTo(5));
            Assert.That(GetPropertyValue(edit, "Text"), Is.EqualTo("Settings"));
            Assert.That(GetPropertyValue(edit, "ReplyMarkup"), Is.SameAs(markup));
            Assert.That(GetPropertyValue(answer, "CallbackQueryId"), Is.EqualTo("callback-1"));
            Assert.That(SentRequestNames(), Does.Not.Contain("SendMessageRequest"));
        }
    }

    [Test]
    public async Task ProcessUpdate_WithTogglePress_SavesBeforeReadingTheStatesForTheRedraw()
    {
        var events = new List<string>();
        var toggle = CreateConfigToggle("sound");
        toggle.SetOn(default, default).ReturnsForAnyArgs(_ =>
        {
            events.Add("save");
            return Task.CompletedTask;
        });
        toggle.IsOn(default).ReturnsForAnyArgs(_ =>
        {
            events.Add("read");
            return Task.FromResult(true);
        });
        var service = CreateService([], [toggle]);
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery("callback-1", "sound:1", message)));

        Assert.That(events, Is.EqualTo(new[] { "save", "read" }));
    }

    [Test]
    public async Task ProcessUpdate_WithTogglePress_LogsTheSwitchAtInformation()
    {
        var toggle = CreateConfigToggle("sound");
        var service = CreateService([], [toggle]);
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery("callback-1", "sound:1", message)));

        var entry = _logger.LoggedEntries().Single(entry => entry.Contains("sound"));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(entry.Contains(TestUserId.ToString()), Is.True);
            Assert.That(entry.Contains(TestChatId.ToString()), Is.True);
            Assert.That(entry["IsOn"], Is.EqualTo(true));
        }
    }

    [Test]
    public async Task ProcessUpdate_WithAdminOnlyTogglePressInPrivateChat_SwitchesWithoutAdminLookup()
    {
        var toggle = CreateConfigToggle("sound");
        toggle.AdminOnly.Returns(true);
        var service = CreateService([], [toggle]);
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery("callback-1", "sound:1", message)));

        await toggle.Received(1).SetOn(TestChatId, true);
        Assert.That(SentRequestNames(), Does.Not.Contain("GetChatAdministratorsRequest"));
    }

    [Test]
    public async Task ProcessUpdate_WithTheSameStaleTogglePressTwice_NeverSwitchesTheSettingBack()
    {
        var toggle = CreateConfigToggle("sound", isOn: true);
        var service = CreateService([], [toggle]);
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);

        foreach (var callbackId in new[] { "callback-1", "callback-2" })
        {
            await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
                callbackQuery: TelegramMessageFactory.CreateCallbackQuery(callbackId, "sound:1", message)));
        }

        await toggle.Received(2).SetOn(TestChatId, true);
        await toggle.DidNotReceive().SetOn(TestChatId, false);
    }

    [Test]
    public async Task ProcessUpdate_WithAdminOnlyTogglePressFromNonAdministrator_ShowsTheAlertAndSavesNothing()
    {
        var toggle = CreateConfigToggle("sound");
        toggle.AdminOnly.Returns(true);
        var service = CreateService([], [toggle]);
        var message = TelegramMessageFactory.CreateMessage(
            TestChatId, TestUserId, messageId: 5, chatType: ChatType.Supergroup);
        SetChatAdministrators(TelegramMessageFactory.CreateUser(11111));
        _databaseService.GetChatLanguage<TestChatSettings>(TestChatId).Returns("uk");
        _localizationService.GetLocalizedString(TestBotName, "OnlyAdmins", "uk").Returns("Only admins");

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery(
                "callback-1", "sound:1", message, TelegramMessageFactory.CreateUser(24680))));

        await toggle.DidNotReceiveWithAnyArgs().SetOn(default, default);
        var answer = GetSingleRequest(_mockClient, "AnswerCallbackQueryRequest");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(answer, "Text"), Is.EqualTo("Only admins"));
            Assert.That(GetPropertyValue(answer, "ShowAlert"), Is.EqualTo(true));
            Assert.That(SentRequestNames(), Does.Not.Contain("EditMessageTextRequest"));
        }
    }

    [Test]
    public async Task ProcessUpdate_WithUnavailableTogglePress_AnswersWithoutTextAndSavesNothing()
    {
        var toggle = CreateConfigToggle("sound");
        toggle.IsAvailable.Returns(false);
        var service = CreateService([], [toggle]);
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery("callback-1", "sound:1", message)));

        await toggle.DidNotReceiveWithAnyArgs().SetOn(default, default);
        var answer = GetSingleRequest(_mockClient, "AnswerCallbackQueryRequest");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(answer, "Text"), Is.Null);
            Assert.That(SentRequestNames(), Is.EqualTo(new[] { "AnswerCallbackQueryRequest" }));
        }
    }

    [TestCase("sound")]
    [TestCase("sound:")]
    [TestCase("sound:2")]
    [TestCase("sound:on")]
    public async Task ProcessUpdate_WithTogglePressThatCarriesNoValidState_AnswersAndChangesNothing(string data)
    {
        var toggle = CreateConfigToggle("sound");
        var service = CreateService([], [toggle]);
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);

        await service.ProcessUpdate(TelegramMessageFactory.CreateUpdate(
            callbackQuery: TelegramMessageFactory.CreateCallbackQuery("callback-1", data, message)));

        await toggle.DidNotReceiveWithAnyArgs().SetOn(default, default);
        var answer = GetSingleRequest(_mockClient, "AnswerCallbackQueryRequest");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(answer, "CallbackQueryId"), Is.EqualTo("callback-1"));
            Assert.That(SentRequestNames(), Is.EqualTo(new[] { "AnswerCallbackQueryRequest" }));
            Assert.That(_logger.LoggedEntries().Any(entry => entry.Level == LogLevel.Warning), Is.True);
        }
    }

    [Test]
    public async Task ProcessUpdate_WhenReadingAToggleStateFailsOnTheConfigCommand_SendsNothingAndThrows()
    {
        var failure = new InvalidOperationException("read failed");
        var toggle = CreateConfigToggle("sound");
        toggle.IsOn(default).ThrowsAsyncForAnyArgs(failure);
        var service = CreateService([], [toggle]);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ProcessUpdate(
            TelegramMessageFactory.CreateUpdate(
                message: CreateCommandMessage(Constants.Commands.Config, ChatType.Private))));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(thrown, Is.SameAs(failure));
            Assert.That(SentRequestNames(), Does.Not.Contain("SendMessageRequest"));
        }
    }

    [Test]
    public async Task ProcessUpdate_WhenReadingAToggleStateFailsAfterAPress_EditsNothingAndThrows()
    {
        var failure = new InvalidOperationException("read failed");
        var toggle = CreateConfigToggle("sound");
        toggle.IsOn(default).ThrowsAsyncForAnyArgs(failure);
        var service = CreateService([], [toggle]);
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ProcessUpdate(
            TelegramMessageFactory.CreateUpdate(
                callbackQuery: TelegramMessageFactory.CreateCallbackQuery("callback-1", "sound:1", message))));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(thrown, Is.SameAs(failure));
            Assert.That(SentRequestNames(), Does.Not.Contain("EditMessageTextRequest"));
        }
    }

    [Test]
    public async Task ProcessUpdate_WhenSavingAToggleStateFails_EditsNothingAndThrows()
    {
        var failure = new InvalidOperationException("save failed");
        var toggle = CreateConfigToggle("sound");
        toggle.SetOn(default, default).ThrowsAsyncForAnyArgs(failure);
        var service = CreateService([], [toggle]);
        var message = TelegramMessageFactory.CreateMessage(TestChatId, TestUserId, messageId: 5);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ProcessUpdate(
            TelegramMessageFactory.CreateUpdate(
                callbackQuery: TelegramMessageFactory.CreateCallbackQuery("callback-1", "sound:1", message))));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(thrown, Is.SameAs(failure));
            Assert.That(SentRequestNames(), Does.Not.Contain("EditMessageTextRequest"));
        }
    }

    private void SetChatAdministrators(params User[] administrators)
    {
        _mockClient.SendRequest(Arg.Any<GetChatAdministratorsRequest>(), Arg.Any<CancellationToken>())
            .Returns(administrators.Select(administrator => (ChatMember)new ChatMemberOwner { User = administrator })
                                   .ToArray());
    }

    private List<string> SentRequestNames()
    {
        return _mockClient.ReceivedCalls()
                          .SelectMany(call => call.GetArguments())
                          .Where(argument => argument?.GetType().Name.EndsWith("Request") == true)
                          .Select(argument => argument!.GetType().Name)
                          .ToList();
    }

    private void RecordDataMoves(long fromChatId, long toChatId)
    {
        _databaseService.MigrateChat(fromChatId, toChatId).Returns(_ =>
        {
            _service.MigrationEvents.Add($"move:{fromChatId}:{toChatId}");
            return Task.CompletedTask;
        });
    }

    private TestUpdateService CreateService(IEnumerable<ICommandHandler> commandHandlers,
        IEnumerable<ICallbackHandler> callbackHandlers)
    {
        return new TestUpdateService(_botService, _botControlService, _logger, _databaseService,
            _localizationService, _markupService, commandHandlers, callbackHandlers);
    }

    private static IConfigButton CreateConfigButton(string callbackKey)
    {
        var button = Substitute.For<IConfigButton>();
        button.CallbackKey.Returns(callbackKey);
        button.IsAvailable.Returns(true);
        return button;
    }

    private static IConfigToggle CreateConfigToggle(string callbackKey, bool isOn = false)
    {
        var toggle = Substitute.For<IConfigToggle>();
        toggle.CallbackKey.Returns(callbackKey);
        toggle.IsAvailable.Returns(true);
        toggle.IsOn(default).ReturnsForAnyArgs(isOn);
        return toggle;
    }

    private static ICallbackHandler CreateCallbackHandler(string callbackKey)
    {
        var handler = Substitute.For<ICallbackHandler>();
        handler.CallbackKey.Returns(callbackKey);
        return handler;
    }

    private static ICommandHandler CreateCommandHandler(string command)
    {
        var handler = Substitute.For<ICommandHandler>();
        handler.Command.Returns(command);
        handler.IsAvailable.Returns(true);
        return handler;
    }

    private static Message CreateCommandMessage(string text, ChatType chatType)
    {
        return TelegramMessageFactory.CreateMessage(
            TestChatId,
            TestUserId,
            text: text,
            chatType: chatType,
            entities: [new MessageEntity { Type = MessageEntityType.BotCommand, Offset = 0, Length = text.Length }]);
    }

    private class TestUpdateService : UpdateService<TestChatSettings>
    {
        public List<Update> OnUpdateCalls { get; } = [];

        public List<string> MigrationEvents { get; } = [];

        public TestUpdateService(
            IBotService botService,
            IBotControlService botControlService,
            ILogger logger,
            IDatabaseService databaseService,
            ILocalizationService localizationService,
            IMarkupService markupService,
            IEnumerable<ICommandHandler>? commandHandlers = null,
            IEnumerable<ICallbackHandler>? callbackHandlers = null)
            : base(new BotIdentity(TestBotName), botService, botControlService, logger, databaseService,
                localizationService, markupService, commandHandlers, callbackHandlers)
        {
        }

        protected override Task OnUpdate(Update update)
        {
            OnUpdateCalls.Add(update);
            return Task.CompletedTask;
        }

        protected override Task OnChatMigrated(long fromChatId, long toChatId)
        {
            MigrationEvents.Add($"hook:{fromChatId}:{toChatId}");
            return Task.CompletedTask;
        }

        public async Task TestSetLanguage(string callbackId, Message message, User user, string newLanguage)
        {
            await SetLanguage(callbackId, message, user, newLanguage);
        }

        public static bool TestTryParseCallbackData(string? data, out string key, out string parameter)
        {
            return TryParseCallbackData(data, out key, out parameter);
        }

        public async Task TestWelcome(long chatId)
        {
            await Welcome(chatId);
        }

        public async Task TestHandleCommand(string command, Message message, string language)
        {
            await HandleCommand(command, message, language);
        }

        public async Task TestHandleCallback(string callbackKey, string callbackId, Message message, User user,
            string parameter, string language)
        {
            await HandleCallback(callbackKey, callbackId, message, user, parameter, language);
        }
    }

    private class TestChatSettings : Models.ChatSettings
    {
    }
}