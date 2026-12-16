using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Payments;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.Payments;

namespace BotFarm.Core.UnitTests.Payments;

[TestFixture]
public class PaymentUpdateHandlerPaymentTests
{
    private const string BotName = "TestBot";
    private const long GroupId = -100500;
    private const long AdminChatId = -100900;
    private const long DonorId = 4242;
    private const string ChargeId = "charge_ABC-123";

    private FakeTelegram _telegram = null!;
    private IPaymentsService _payments = null!;
    private IUpdateService _updateService = null!;
    private FakeLogger<PaymentUpdateHandler> _logger = null!;
    private BotConfig _config = null!;
    private PaymentUpdateHandler _handler = null!;

    [SetUp]
    public void SetUp()
    {
        _telegram = new FakeTelegram();
        var botService = Substitute.For<IBotService>();
        botService.Client.Returns(_telegram.Client);
        var registry = Substitute.For<IBotRegistry>();
        registry.GetService<IBotService>(BotName).Returns(botService);
        _payments = Substitute.For<IPaymentsService>();
        _updateService = Substitute.For<IUpdateService>();
        _updateService.Name.Returns(BotName);
        _updateService.GetChatLanguage(Arg.Any<long>()).Returns("en-US");
        _logger = new FakeLogger<PaymentUpdateHandler>();
        _config = new BotConfig { AdminChatId = AdminChatId };
        var localization = new JsonLocalizationService();
        _handler = new PaymentUpdateHandler(
            registry,
            _payments,
            new DonationMessages(localization, new FakeLogger<DonationMessages>()),
            localization,
            new TestOptionsMonitor<BotConfig>(_config),
            _logger);
    }

    private void DonationsAre(bool enabled)
    {
        _payments.GetSettingsAsync(BotName, Arg.Any<CancellationToken>())
            .Returns(new PaymentSettings { BotName = BotName, DonationsEnabled = enabled });
    }

    private static Update PreCheckout(string payload = "donation:-100500", int amount = 50)
    {
        return new Update
        {
            Id = 1,
            PreCheckoutQuery = new PreCheckoutQuery
            {
                Id = "query-1",
                From = new User { Id = DonorId, FirstName = "Ann", Username = "ann" },
                Currency = "XTR",
                TotalAmount = amount,
                InvoicePayload = payload
            }
        };
    }

    private static Update Payment(
        string payload = "donation:-100500",
        int amount = 50,
        string firstName = "Ann",
        string? lastName = "Lee")
    {
        return new Update
        {
            Id = 2,
            Message = new Message
            {
                Id = 7,
                Chat = new Chat { Id = DonorId, Type = ChatType.Private },
                From = new User { Id = DonorId, FirstName = firstName, LastName = lastName },
                SuccessfulPayment = new SuccessfulPayment
                {
                    Currency = "XTR",
                    TotalAmount = amount,
                    InvoicePayload = payload,
                    TelegramPaymentChargeId = ChargeId,
                    ProviderPaymentChargeId = string.Empty
                }
            }
        };
    }

    [Test]
    public async Task HandleAsync_PreCheckoutWhileDonationsAreOn_ApprovesItWithoutPassingItOn()
    {
        DonationsAre(true);
        var update = PreCheckout();

        await _handler.HandleAsync(update, _updateService);

        var answer = _telegram.CallsTo("answerPreCheckoutQuery").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)answer["pre_checkout_query_id"]!, Is.EqualTo("query-1"));
            Assert.That((bool)answer["ok"]!, Is.True);
            Assert.That(answer["error_message"], Is.Null);
            Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
        }

        await _updateService.DidNotReceive().ProcessUpdate(Arg.Any<Update>());
    }

    [Test]
    public async Task HandleAsync_PreCheckoutWhileDonationsAreOff_RefusesItInTheLanguageOfTheChatInThePayload()
    {
        DonationsAre(false);
        _updateService.GetChatLanguage(GroupId).Returns("ru-RU");

        await _handler.HandleAsync(PreCheckout(), _updateService);

        var answer = _telegram.CallsTo("answerPreCheckoutQuery").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((bool)answer["ok"]!, Is.False);
            Assert.That((string)answer["error_message"]!, Is.EqualTo(
                new JsonLocalizationService().GetLocalizedString(BotName, "DonationsUnavailable", "ru-RU")));
            Assert.That((string)answer["error_message"]!, Is.Not.EqualTo("Donations are not available."));
        }

        await _updateService.DidNotReceive().ProcessUpdate(Arg.Any<Update>());
    }

    [Test]
    public async Task HandleAsync_RefusedPreCheckout_IsLoggedWithTheBotDonorAndAmount()
    {
        DonationsAre(false);

        await _handler.HandleAsync(PreCheckout(amount: 75), _updateService);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(entry.Message, Does.Contain(BotName).And.Contain("4242").And.Contain("75"));
        }
    }

    [Test]
    public async Task HandleAsync_PreCheckoutWhenTheSettingsCannotBeRead_RefusesIt()
    {
        _payments.GetSettingsAsync(BotName, Arg.Any<CancellationToken>()).ThrowsAsync(new PersistenceException("Down."));

        await _handler.HandleAsync(PreCheckout(), _updateService);

        var answer = _telegram.CallsTo("answerPreCheckoutQuery").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((bool)answer["ok"]!, Is.False);
            Assert.That((string)answer["error_message"]!, Is.EqualTo("Donations are not available."));
        }
    }

    [TestCase("order-42")]
    [TestCase("donation:abc")]
    [TestCase("")]
    public async Task HandleAsync_PreCheckoutWithAnotherPayload_IsPassedOn(string payload)
    {
        var update = PreCheckout(payload);

        await _handler.HandleAsync(update, _updateService);

        await _updateService.Received(1).ProcessUpdate(update);
        Assert.That(_telegram.Calls, Is.Empty);
    }

    [Test]
    public async Task HandleAsync_DonationPayment_LogsTheDonation()
    {
        await _handler.HandleAsync(Payment(amount: 50), _updateService);

        var entry = _logger.Collector.GetSnapshot().Single(record => record.Level == LogLevel.Information);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Message, Does.Contain(BotName));
            Assert.That(entry.Message, Does.Contain("50"));
            Assert.That(entry.Message, Does.Contain("4242"));
            Assert.That(entry.Message, Does.Contain("Ann Lee"));
            Assert.That(entry.Message, Does.Contain("-100500"));
            Assert.That(entry.Message, Does.Contain(ChargeId));
        }
    }

    [Test]
    public async Task HandleAsync_DonationPayment_SendsTheAdminChatASilentNotice()
    {
        await _handler.HandleAsync(Payment(amount: 50), _updateService);

        var notice = _telegram.CallsTo("sendMessage").Single();
        var text = (string)notice["text"]!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)notice["chat_id"]!, Is.EqualTo(AdminChatId));
            Assert.That((bool)notice["disable_notification"]!, Is.True);
            Assert.That((string)notice["parse_mode"]!, Is.EqualTo("Html"));
            Assert.That(text, Does.Contain("50"));
            Assert.That(text, Does.Contain("<a href=\"tg://user?id=4242\">Ann Lee</a>"));
            Assert.That(text, Does.Contain("Donors"));
            Assert.That(text, Does.Contain($"<code>{ChargeId}</code>"));
        }

        await _updateService.DidNotReceive().ProcessUpdate(Arg.Any<Update>());
    }

    [Test]
    public async Task HandleAsync_DonationPayment_GivesTheNoticeARefundButtonCarryingTheDonorAndAmount()
    {
        await _handler.HandleAsync(Payment(amount: 50), _updateService);

        var rows = _telegram.CallsTo("sendMessage").Single()["reply_markup"]!["inline_keyboard"]!.AsArray();
        var button = rows.Single()!.AsArray().Single()!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)button["text"]!, Is.EqualTo("Refund"));
            Assert.That((string)button["callback_data"]!, Is.EqualTo("pay-refund:4242:50"));
        }
    }

    [Test]
    public async Task HandleAsync_DonationPayment_LabelsTheRefundButtonInTheLanguageOfTheAdminChat()
    {
        _updateService.GetChatLanguage(AdminChatId).Returns("uk-UA");

        await _handler.HandleAsync(Payment(), _updateService);

        var button = _telegram.CallsTo("sendMessage").Single()["reply_markup"]!["inline_keyboard"]![0]![0]!;
        Assert.That((string)button["text"]!, Is.EqualTo("Повернути"));
    }

    [Test]
    public async Task HandleAsync_DonationPayment_NamesTheChatByTheTitleOfTheChatInThePayload()
    {
        await _handler.HandleAsync(Payment(), _updateService);

        Assert.That((long)_telegram.CallsTo("getChat").Single()["chat_id"]!, Is.EqualTo(GroupId));
    }

    [Test]
    public async Task HandleAsync_DonationPayment_WritesTheNoticeInTheLanguageOfTheAdminChat()
    {
        _updateService.GetChatLanguage(AdminChatId).Returns("ru-RU");
        _updateService.GetChatLanguage(GroupId).Returns("en-US");

        await _handler.HandleAsync(Payment(), _updateService);

        Assert.That((string)_telegram.CallsTo("sendMessage").Single()["text"]!, Does.Contain("Номер платежа"));
    }

    [Test]
    public async Task HandleAsync_WhenGetChatFails_NamesTheChatByItsId()
    {
        _telegram.Refuse("getChat", "Bad Request: chat not found");

        await _handler.HandleAsync(Payment(), _updateService);

        var text = (string)_telegram.CallsTo("sendMessage").Single()["text"]!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Contain("-100500"));
            Assert.That(text, Does.Not.Contain("Donors"));
        }
    }

    [Test]
    public async Task HandleAsync_WhenTheChatIsAPrivateChat_NamesItInTheLanguageOfTheAdminChat()
    {
        _telegram.AnswerGetChatWithAPrivateChat();
        _updateService.GetChatLanguage(AdminChatId).Returns("ru-RU");

        await _handler.HandleAsync(Payment(payload: "donation:4242"), _updateService);

        var text = (string)_telegram.CallsTo("sendMessage").Single()["text"]!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Contain("в чате с ботом"));
            Assert.That(text, Does.Not.Contain("in 4242").And.Not.Contain("чате 4242"));
        }
    }

    [Test]
    public async Task HandleAsync_WhenTheChatIsAPrivateChat_DoesNotShowItsNumber()
    {
        _telegram.AnswerGetChatWithAPrivateChat();

        await _handler.HandleAsync(Payment(payload: "donation:99887"), _updateService);

        var text = (string)_telegram.CallsTo("sendMessage").Single()["text"]!;
        Assert.That(text, Does.Contain("in a private chat").And.Not.Contain("99887"));
    }

    [Test]
    public async Task HandleAsync_DonorNameWithMarkup_IsEscapedInTheNotice()
    {
        await _handler.HandleAsync(Payment(firstName: "<b>Ann</b>", lastName: null), _updateService);

        var text = (string)_telegram.CallsTo("sendMessage").Single()["text"]!;
        Assert.That(text, Does.Contain("&lt;b&gt;Ann&lt;/b&gt;").And.Not.Contain("<b>"));
    }

    [Test]
    public async Task HandleAsync_DonationPaymentWithoutAnAdminChat_SendsNoNoticeButLogsTheDonation()
    {
        _config.AdminChatId = 0;

        await _handler.HandleAsync(Payment(), _updateService);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_telegram.CallsTo("sendMessage"), Is.Empty);
            Assert.That(_logger.Collector.GetSnapshot(), Has.Count.EqualTo(1));
        }
    }

    [TestCase("order-42")]
    [TestCase("donation:abc")]
    public async Task HandleAsync_PaymentWithAnotherPayload_IsPassedOn(string payload)
    {
        var update = Payment(payload);

        await _handler.HandleAsync(update, _updateService);

        await _updateService.Received(1).ProcessUpdate(update);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_telegram.Calls, Is.Empty);
            Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
        }
    }

    [Test]
    public async Task HandleAsync_OrdinaryUpdate_IsPassedOn()
    {
        var update = TelegramMessageFactory.CreateUpdate(3, TelegramMessageFactory.CreateMessage(GroupId, DonorId, text: "hi"));

        await _handler.HandleAsync(update, _updateService);

        await _updateService.Received(1).ProcessUpdate(update);
        Assert.That(_telegram.Calls, Is.Empty);
    }
}
