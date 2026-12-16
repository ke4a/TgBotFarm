using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Payments;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace BotFarm.Core.UnitTests.Payments;

[TestFixture]
public class DonateCallbackHandlerTests
{
    private const string BotName = "TestBot";
    private const long ChatId = -100500;
    private const long PresserId = 67890;
    private const string CallbackId = "callback-1";

    private FakeTelegram _telegram = null!;
    private IPaymentsService _payments = null!;
    private DonateCallbackHandler _handler = null!;

    [SetUp]
    public void SetUp()
    {
        _telegram = new FakeTelegram();
        var botService = Substitute.For<IBotService>();
        botService.Name.Returns(BotName);
        botService.Client.Returns(_telegram.Client);
        _payments = Substitute.For<IPaymentsService>();
        var localization = new JsonLocalizationService();
        _handler = new DonateCallbackHandler(
            botService,
            _payments,
            new DonationMessages(localization, new FakeLogger<DonationMessages>()),
            new FakeLogger<DonateCallbackHandler>());
    }

    private void DonationsAre(bool enabled, params int[] amounts)
    {
        _payments.GetSettingsAsync(BotName, Arg.Any<CancellationToken>()).Returns(new PaymentSettings
        {
            BotName = BotName,
            DonationsEnabled = enabled,
            DonationAmounts = amounts.Length == 0 ? [10, 50, 100] : amounts
        });
    }

    private Task Press(ChatType chatType = ChatType.Supergroup)
    {
        var message = TelegramMessageFactory.CreateMessage(
            chatType == ChatType.Private ? PresserId : ChatId, 1, chatType: chatType);
        return _handler.Handle(CallbackId, message, TelegramMessageFactory.CreateUser(PresserId), string.Empty, "en-US");
    }

    [Test]
    public void CallbackKey_IsThePayDonateKey()
    {
        Assert.That(_handler.CallbackKey, Is.EqualTo("pay-donate"));
    }

    [Test]
    public async Task Handle_WhileDonationsAreOn_SendsTheAmountButtonsOnlyToThePresser()
    {
        DonationsAre(true, 10, 50, 100);

        await Press();

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)reply["chat_id"]!, Is.EqualTo(ChatId));
            Assert.That((string)reply["ephemeral_message_parameters"]!["callback_query_id"]!, Is.EqualTo(CallbackId));
            Assert.That(reply["reply_parameters"], Is.Null);
            Assert.That((string)reply["text"]!, Does.Contain("Thank you"));
            Assert.That(
                reply["reply_markup"]!["inline_keyboard"]!.AsArray().SelectMany(row => row!.AsArray()).Select(button => (string)button!["text"]!),
                Is.EqualTo(new[] { "⭐ 10", "⭐ 50", "⭐ 100" }));
            Assert.That(
                reply["reply_markup"]!["inline_keyboard"]!.AsArray().SelectMany(row => row!.AsArray()).Select(button => (string)button!["url"]!),
                Has.All.StartWith("https://t.me/$"));
        }
    }

    [Test]
    public async Task Handle_WhileDonationsAreOn_OffersTheSavedAmounts()
    {
        DonationsAre(true, 5, 7);

        await Press();

        Assert.That(
            _telegram.CallsTo("createInvoiceLink").Select(request => (int)request["prices"]![0]!["amount"]!),
            Is.EquivalentTo(new[] { 5, 7 }));
    }

    [Test]
    public async Task Handle_WhileDonationsAreOn_AnswersTheCallbackQuery()
    {
        DonationsAre(true);

        await Press();

        Assert.That(
            (string)_telegram.CallsTo("answerCallbackQuery").Single()["callback_query_id"]!, Is.EqualTo(CallbackId));
    }

    [Test]
    public async Task Handle_InAPrivateChat_SendsAnOrdinaryMessage()
    {
        DonationsAre(true);

        await Press(ChatType.Private);

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)reply["chat_id"]!, Is.EqualTo(PresserId));
            Assert.That(reply["ephemeral_message_parameters"], Is.Null);
            Assert.That(reply["reply_markup"], Is.Not.Null);
        }
    }

    [Test]
    public async Task Handle_WhileDonationsAreOff_RepliesOnlyToThePresserThatDonationsAreNotAvailable()
    {
        DonationsAre(false);

        await Press();

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)reply["text"]!, Is.EqualTo("Donations are not available."));
            Assert.That((string)reply["ephemeral_message_parameters"]!["callback_query_id"]!, Is.EqualTo(CallbackId));
            Assert.That(reply["reply_markup"], Is.Null);
            Assert.That(_telegram.CallsTo("createInvoiceLink"), Is.Empty);
            Assert.That(_telegram.CallsTo("answerCallbackQuery"), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task Handle_WhenTheSettingsCannotBeRead_RepliesThatDonationsAreNotAvailable()
    {
        _payments.GetSettingsAsync(BotName, Arg.Any<CancellationToken>()).ThrowsAsync(new PersistenceException("Down."));

        await Press();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)_telegram.CallsTo("sendMessage").Single()["text"]!, Is.EqualTo("Donations are not available."));
            Assert.That(_telegram.CallsTo("createInvoiceLink"), Is.Empty);
            Assert.That(_telegram.CallsTo("answerCallbackQuery"), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task Handle_WhenALinkCannotBeCreated_RepliesOnlyToThePresserThatItFailed()
    {
        DonationsAre(true);
        _telegram.Refuse("createInvoiceLink");

        await Press();

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)reply["text"]!, Is.EqualTo("Could not create a payment link. Try again later."));
            Assert.That((string)reply["ephemeral_message_parameters"]!["callback_query_id"]!, Is.EqualTo(CallbackId));
            Assert.That(reply["reply_markup"], Is.Null);
            Assert.That(_telegram.CallsTo("answerCallbackQuery"), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task Handle_WhenTheReplyCannotBeSent_StillAnswersTheCallbackQuery()
    {
        DonationsAre(true);
        _telegram.Refuse("sendMessage");

        await Assert.ThrowsAsync<ApiRequestException>(() => Press());

        Assert.That(_telegram.CallsTo("answerCallbackQuery"), Has.Count.EqualTo(1));
    }
}
