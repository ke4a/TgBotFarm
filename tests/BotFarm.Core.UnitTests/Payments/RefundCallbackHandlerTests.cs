using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Payments;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace BotFarm.Core.UnitTests.Payments;

[TestFixture]
public class RefundCallbackHandlerTests
{
    private const string BotName = "TestBot";
    private const long AdminChatId = -100900;
    private const long OtherChatId = -100500;
    private const long DonorId = 4242;
    private const long AdministratorId = 9001;
    private const string ChargeId = "charge_ABC-123";
    private const string CallbackId = "callback-1";
    private const string Data = "4242:50";
    private const int NoticeId = 77;

    private FakeTelegram _telegram = null!;
    private FakeLogger<RefundCallbackHandler> _logger = null!;
    private IBotService _botService = null!;
    private JsonLocalizationService _localization = null!;
    private TestOptionsMonitor<BotConfig> _configs = null!;
    private IAdminHistory _history = null!;
    private List<AdminHistoryEntry> _entries = null!;

    [SetUp]
    public void SetUp()
    {
        _telegram = new FakeTelegram();
        _botService = Substitute.For<IBotService>();
        _botService.Name.Returns(BotName);
        _botService.Client.Returns(_telegram.Client);
        _history = Substitute.For<IAdminHistory>();
        _entries = [];
        _history.RecordAsync(Arg.Do<AdminHistoryEntry>(_entries.Add));
        _logger = new FakeLogger<RefundCallbackHandler>();
        _localization = new JsonLocalizationService();
        _configs = new TestOptionsMonitor<BotConfig>(new BotConfig { AdminChatId = AdminChatId });
    }

    private RefundCallbackHandler HandlerFor(string key) =>
        new(key, _botService, _configs, _localization, _history, _logger);

    private static Message Notice(long chatId = AdminChatId)
    {
        const string text = "⭐ Donation of 50 ⭐ from Ann Lee in Donors.\nPayment ID: " + ChargeId;
        return new Message
        {
            Id = NoticeId,
            Text = text,
            Chat = new Chat { Id = chatId, Type = ChatType.Supergroup, Title = "Admins" },
            Date = new DateTime(2024, 01, 01, 0, 0, 0, DateTimeKind.Utc),
            Entities =
            [
                new MessageEntity
                {
                    Type = MessageEntityType.TextMention,
                    Offset = text.IndexOf("Ann Lee", StringComparison.Ordinal),
                    Length = "Ann Lee".Length,
                    User = new User { Id = DonorId, FirstName = "Ann", LastName = "Lee" }
                },
                new MessageEntity
                {
                    Type = MessageEntityType.Code,
                    Offset = text.IndexOf(ChargeId, StringComparison.Ordinal),
                    Length = ChargeId.Length
                }
            ]
        };
    }

    private Task Press(string key, long chatId = AdminChatId, string language = "en-US")
    {
        var administrator = new User { Id = AdministratorId, FirstName = "Bob", LastName = "Admin", Username = "bob" };
        return HandlerFor(key).Handle(CallbackId, Notice(chatId), administrator, Data, language);
    }

    private static IEnumerable<string> ButtonTexts(System.Text.Json.Nodes.JsonObject call) =>
        call["reply_markup"]!["inline_keyboard"]!.AsArray()
            .SelectMany(row => row!.AsArray())
            .Select(button => (string)button!["text"]!);

    private static IEnumerable<string> ButtonData(System.Text.Json.Nodes.JsonObject call) =>
        call["reply_markup"]!["inline_keyboard"]!.AsArray()
            .SelectMany(row => row!.AsArray())
            .Select(button => (string)button!["callback_data"]!);

    private void AssertCallbackAnswered()
    {
        Assert.That(
            _telegram.CallsTo("answerCallbackQuery").Select(call => (string)call["callback_query_id"]!),
            Is.EqualTo(new[] { CallbackId }));
    }

    [TestCase(PaymentCallbacks.Refund)]
    [TestCase(PaymentCallbacks.RefundConfirm)]
    [TestCase(PaymentCallbacks.RefundCancel)]
    public void CallbackKey_IsTheKeyTheHandlerWasCreatedFor(string key)
    {
        Assert.That(HandlerFor(key).CallbackKey, Is.EqualTo(key));
    }

    [Test]
    public async Task Refund_ReplacesTheKeyboardWithConfirmAndCancelAndRefundsNothing()
    {
        await Press(PaymentCallbacks.Refund);

        var edit = _telegram.CallsTo("editMessageReplyMarkup").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)edit["chat_id"]!, Is.EqualTo(AdminChatId));
            Assert.That((int)edit["message_id"]!, Is.EqualTo(NoticeId));
            Assert.That(ButtonTexts(edit), Is.EqualTo(new[] { "Confirm refund", "Cancel" }));
            Assert.That(ButtonData(edit), Is.EqualTo(new[] { "pay-refund-yes:4242:50", "pay-refund-no:4242:50" }));
            Assert.That(_telegram.CallsTo("refundStarPayment"), Is.Empty);
            Assert.That(_telegram.CallsTo("editMessageText"), Is.Empty);
        }

        AssertCallbackAnswered();
    }

    [Test]
    public async Task Refund_InTheLanguageOfTheAdminChat_LabelsTheButtonsInIt()
    {
        await Press(PaymentCallbacks.Refund, language: "ru-RU");

        Assert.That(
            ButtonTexts(_telegram.CallsTo("editMessageReplyMarkup").Single()),
            Is.EqualTo(new[] { "Подтвердить возврат", "Отмена" }));
    }

    [Test]
    public async Task Cancel_RestoresTheRefundButtonAndLeavesTheNoticeUnchanged()
    {
        await Press(PaymentCallbacks.RefundCancel);

        var edit = _telegram.CallsTo("editMessageReplyMarkup").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ButtonTexts(edit), Is.EqualTo(new[] { "Refund" }));
            Assert.That(ButtonData(edit), Is.EqualTo(new[] { "pay-refund:4242:50" }));
            Assert.That(_telegram.CallsTo("refundStarPayment"), Is.Empty);
            Assert.That(_telegram.CallsTo("editMessageText"), Is.Empty);
        }

        AssertCallbackAnswered();
    }

    [Test]
    public async Task Confirm_RefundsTheDonorsPaymentByTheChargeIdOfTheNotice()
    {
        await Press(PaymentCallbacks.RefundConfirm);

        var refund = _telegram.CallsTo("refundStarPayment").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)refund["user_id"]!, Is.EqualTo(DonorId));
            Assert.That((string)refund["telegram_payment_charge_id"]!, Is.EqualTo(ChargeId));
        }
    }

    [Test]
    public async Task Confirm_WhenTelegramAccepts_NamesTheAdministratorOnTheNoticeAndRemovesItsKeyboard()
    {
        await Press(PaymentCallbacks.RefundConfirm);

        var edit = _telegram.CallsTo("editMessageText").Single();
        var text = (string)edit["text"]!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)edit["chat_id"]!, Is.EqualTo(AdminChatId));
            Assert.That((int)edit["message_id"]!, Is.EqualTo(NoticeId));
            Assert.That(text, Does.StartWith(Notice().Text!));
            Assert.That(text, Does.EndWith("Refunded by Bob Admin."));
            Assert.That(edit["entities"]!.AsArray(), Has.Count.EqualTo(2));
            Assert.That(edit["reply_markup"], Is.Null);
            Assert.That(_telegram.CallsTo("sendMessage"), Is.Empty);
        }

        AssertCallbackAnswered();
    }

    [Test]
    public async Task Confirm_WhenTelegramAccepts_WritesTheNoticeInTheLanguageOfTheAdminChat()
    {
        await Press(PaymentCallbacks.RefundConfirm, language: "uk-UA");

        Assert.That((string)_telegram.CallsTo("editMessageText").Single()["text"]!, Does.EndWith("Повернення виконав(ла): Bob Admin."));
    }

    [Test]
    public async Task Confirm_WhenTelegramAccepts_LogsTheRefund()
    {
        await Press(PaymentCallbacks.RefundConfirm);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(entry.Message, Does.Contain(BotName));
            Assert.That(entry.Message, Does.Contain("bob"));
            Assert.That(entry.Message, Does.Contain("9001"));
            Assert.That(entry.Message, Does.Contain("4242"));
            Assert.That(entry.Message, Does.Contain("50"));
            Assert.That(entry.Message, Does.Contain(ChargeId));
        }
    }

    [Test]
    public async Task Confirm_WhenTelegramSaysTheChargeWasAlreadyRefunded_MarksTheNoticeRefundedWithoutAKeyboard()
    {
        _telegram.Refuse("refundStarPayment", "Bad Request: CHARGE_ALREADY_REFUNDED");

        await Press(PaymentCallbacks.RefundConfirm);

        var edit = _telegram.CallsTo("editMessageText").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)edit["text"]!, Does.StartWith(Notice().Text!).And.EndWith("Already refunded."));
            Assert.That(edit["reply_markup"], Is.Null);
            Assert.That(_telegram.CallsTo("sendMessage"), Is.Empty);
            Assert.That(_telegram.CallsTo("editMessageReplyMarkup"), Is.Empty);
        }

        AssertCallbackAnswered();
    }

    [Test]
    public async Task Confirm_WhenTelegramSaysTheChargeWasAlreadyRefunded_LogsTheRefusedRefundWithTheException()
    {
        _telegram.Refuse("refundStarPayment", "Bad Request: CHARGE_ALREADY_REFUNDED");

        await Press(PaymentCallbacks.RefundConfirm);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(entry.Exception, Is.Not.Null);
            Assert.That(entry.Message, Does.Contain(BotName).And.Contain("9001").And.Contain("4242").And.Contain(ChargeId));
            Assert.That(entry.Message, Does.Contain("CHARGE_ALREADY_REFUNDED"));
        }
    }

    [Test]
    public async Task Confirm_WhenTelegramRefusesForAnotherReason_RepliesToTheNoticeWithTelegramsDescription()
    {
        _telegram.Refuse("refundStarPayment", "Bad Request: not enough Stars");

        await Press(PaymentCallbacks.RefundConfirm);

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)reply["chat_id"]!, Is.EqualTo(AdminChatId));
            Assert.That((int)reply["reply_parameters"]!["message_id"]!, Is.EqualTo(NoticeId));
            Assert.That((string)reply["text"]!, Is.EqualTo("Refund failed: Bad Request: not enough Stars"));
            Assert.That(_telegram.CallsTo("editMessageText"), Is.Empty);
        }

        AssertCallbackAnswered();
    }

    [Test]
    public async Task Confirm_WhenTelegramRefusesForAnotherReason_RestoresTheRefundButton()
    {
        _telegram.Refuse("refundStarPayment", "Bad Request: not enough Stars");

        await Press(PaymentCallbacks.RefundConfirm);

        var edit = _telegram.CallsTo("editMessageReplyMarkup").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((int)edit["message_id"]!, Is.EqualTo(NoticeId));
            Assert.That(ButtonData(edit), Is.EqualTo(new[] { "pay-refund:4242:50" }));
        }
    }

    [Test]
    public async Task Confirm_WhenTelegramRefusesForAnotherReason_LogsAWarningWithTheException()
    {
        _telegram.Refuse("refundStarPayment", "Bad Request: not enough Stars");

        await Press(PaymentCallbacks.RefundConfirm);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(entry.Exception, Is.Not.Null);
            Assert.That(entry.Message, Does.Contain(BotName).And.Contain("9001").And.Contain("4242").And.Contain(ChargeId));
            Assert.That(entry.Message, Does.Contain("not enough Stars"));
        }
    }

    [TestCase(PaymentCallbacks.Refund)]
    [TestCase(PaymentCallbacks.RefundConfirm)]
    [TestCase(PaymentCallbacks.RefundCancel)]
    public async Task Handle_FromAChatOtherThanTheAdminChat_DoesNothingButAnswerTheCallback(string key)
    {
        await Press(key, chatId: OtherChatId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_telegram.Calls.Select(call => call.Method), Is.EqualTo(new[] { "answerCallbackQuery" }));
            Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
        }
    }

    [Test]
    public async Task Handle_WhenTheBotHasNoAdminChat_DoesNothingButAnswerTheCallback()
    {
        _configs.CurrentValue.AdminChatId = 0;

        await Press(PaymentCallbacks.RefundConfirm);

        Assert.That(_telegram.Calls.Select(call => call.Method), Is.EqualTo(new[] { "answerCallbackQuery" }));
    }

    [Test]
    public void Handle_WhenTelegramRefusesTheKeyboardChange_StillAnswersTheCallback()
    {
        _telegram.Refuse("editMessageReplyMarkup");

        Assert.ThrowsAsync<Telegram.Bot.Exceptions.ApiRequestException>(() => Press(PaymentCallbacks.Refund));

        AssertCallbackAnswered();
    }

    [Test]
    public async Task Confirm_WhenTelegramAccepts_RecordsTheRefundByTheTelegramUser()
    {
        await Press(PaymentCallbacks.RefundConfirm);

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Administrator, Is.EqualTo("Bob Admin"));
            Assert.That(entry.TelegramUserId, Is.EqualTo(AdministratorId));
            Assert.That(entry.BotName, Is.EqualTo(BotName));
            Assert.That(entry.Action, Is.EqualTo(AdminActions.RefundDonation));
            Assert.That(entry.Target, Is.EqualTo("4242"));
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Done));
            Assert.That(entry.Reason, Is.Null);
            Assert.That(entry.Details, Is.EqualTo(new[] { new AdminHistoryDetail("stars", "50") }));
        }
    }

    [TestCase("Bad Request: CHARGE_ALREADY_REFUNDED", "AlreadyRefunded")]
    [TestCase("Bad Request: not enough Stars", "RefusedByTelegram")]
    public async Task Confirm_WhenTelegramRefuses_RecordsAFailedRefund(string description, string reason)
    {
        _telegram.Refuse("refundStarPayment", description);

        await Press(PaymentCallbacks.RefundConfirm);

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Failed));
            Assert.That(entry.Reason, Is.EqualTo(reason));
            Assert.That(entry.Details, Is.EqualTo(new[]
            {
                new AdminHistoryDetail("stars", "50"),
                new AdminHistoryDetail("telegram-error", "400")
            }));
        }
    }

    [TestCase(PaymentCallbacks.Refund, AdminChatId)]
    [TestCase(PaymentCallbacks.RefundCancel, AdminChatId)]
    [TestCase(PaymentCallbacks.RefundConfirm, OtherChatId)]
    public async Task Handle_WithoutARefundRequest_RecordsNothing(string key, long chatId)
    {
        await Press(key, chatId);

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task Confirm_WithUnreadableData_RecordsNothing()
    {
        await HandlerFor(PaymentCallbacks.RefundConfirm)
            .Handle(CallbackId, Notice(), new User { Id = AdministratorId, FirstName = "Bob" }, "unreadable", "en-US");

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public void Confirm_WhenTelegramCannotBeReached_RecordsNothing()
    {
        _telegram.Respond("refundStarPayment", _ => throw new HttpRequestException("Connection refused"));

        Assert.That(
            async () => await Press(PaymentCallbacks.RefundConfirm),
            Throws.InstanceOf<Telegram.Bot.Exceptions.RequestException>());
        Assert.That(_entries, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Confirm_WhenEditingTheNoticeFails_HasRecordedTheRefund(bool refused)
    {
        if (refused)
        {
            _telegram.Refuse("refundStarPayment", "Bad Request: CHARGE_ALREADY_REFUNDED");
        }

        _telegram.Refuse("editMessageText");

        Assert.ThrowsAsync<Telegram.Bot.Exceptions.ApiRequestException>(() => Press(PaymentCallbacks.RefundConfirm));

        Assert.That(
            _entries.Single().Result,
            Is.EqualTo(refused ? AdminHistoryResult.Failed : AdminHistoryResult.Done));
    }
}
