using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Telegram.Bot;
using Telegram.Bot.Types.ReplyMarkups;
using TestBot.Abstractions;
using TestBot.Handlers.Callbacks;
using static BotFarm.TestKit.TelegramRequestAssertHelpers;

namespace TestBot.UnitTests.Handlers.Callbacks;

[TestFixture]
public class ClearChatDataCallbackHandlerTests
{
    private const long ChatId = 12345;
    private const long UserId = 67890;

    private IBotService _botService = null!;
    private ILocalizationService _localizationService = null!;
    private ITestBotMarkupService _markupService = null!;
    private ITestBotDatabaseService _databaseService = null!;
    private TelegramBotClient _client = null!;
    private ClearChatDataCallbackHandler _handler = null!;

    [SetUp]
    public void SetUp()
    {
        _botService = Substitute.For<IBotService>();
        _localizationService = Substitute.For<ILocalizationService>();
        _markupService = Substitute.For<ITestBotMarkupService>();
        _databaseService = Substitute.For<ITestBotDatabaseService>();
        _client = TelegramBotClientFactory.CreateSubstitute();
        _botService.Client.Returns(_client);
        _handler = new ClearChatDataCallbackHandler(
            new BotIdentity(Constants.Name),
            _botService,
            _localizationService,
            _markupService,
            _databaseService,
            Substitute.For<ILogger<ClearChatDataCallbackHandler>>());
    }

    [Test]
    public void ConfigButtonSettings_AreAdminOnlyWithTheClearChatDataLabel()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_handler.CallbackKey, Is.EqualTo(Constants.Callbacks.ChatDataClear));
            Assert.That(_handler.AdminOnly, Is.True);
            Assert.That(_handler.LabelKey, Is.EqualTo("ClearChatDataButton"));
        }
    }

    [Test]
    public async Task Handle_WithEmptyParameter_EditsTheDialogToTheConfirmationWithoutClearingData()
    {
        var message = TelegramMessageFactory.CreateMessage(ChatId, UserId, messageId: 7);
        var user = TelegramMessageFactory.CreateUser(UserId);
        var markup = new InlineKeyboardMarkup();
        _localizationService.GetLocalizedString(Constants.Name, "AreYouSureClear", "en").Returns("Are you sure?");
        _markupService.GenerateClearChatDataMarkup("en").Returns(markup);

        await _handler.Handle("callback-1", message, user, string.Empty, "en");

        await _databaseService.DidNotReceive().ClearChatData(Arg.Any<long>());
        var edit = GetSingleRequest(_client, "EditMessageTextRequest");
        var answer = GetSingleRequest(_client, "AnswerCallbackQueryRequest");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(edit, "MessageId"), Is.EqualTo(7));
            Assert.That(GetPropertyValue(edit, "Text"), Is.EqualTo("Are you sure?"));
            Assert.That(GetPropertyValue(edit, "ReplyMarkup"), Is.SameAs(markup));
            Assert.That(GetPropertyValue(answer, "CallbackQueryId"), Is.EqualTo("callback-1"));
        }
    }

    [Test]
    public async Task Handle_WithYes_ClearsDataAndEditsTheDialogToDataClearedWithBack()
    {
        var message = TelegramMessageFactory.CreateMessage(ChatId, UserId, messageId: 7);
        var user = TelegramMessageFactory.CreateUser(UserId);
        var markup = new InlineKeyboardMarkup();
        _localizationService.GetLocalizedString(Constants.Name, "DataCleared", "en").Returns("Data cleared.");
        _markupService.AddConfigBackButton(Arg.Any<InlineKeyboardMarkup>(), "en").Returns(markup);

        await _handler.Handle("callback-1", message, user, "yes", "en");

        await _databaseService.Received(1).ClearChatData(ChatId);
        var edit = GetSingleRequest(_client, "EditMessageTextRequest");
        var answer = GetSingleRequest(_client, "AnswerCallbackQueryRequest");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(edit, "MessageId"), Is.EqualTo(7));
            Assert.That(GetPropertyValue(edit, "Text"), Is.EqualTo("Data cleared."));
            Assert.That(GetPropertyValue(edit, "ReplyMarkup"), Is.SameAs(markup));
            Assert.That(GetPropertyValue(answer, "CallbackQueryId"), Is.EqualTo("callback-1"));
        }
    }
}
