using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Payments;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace BotFarm.Core.UnitTests.Payments;

[TestFixture]
public class PaymentUpdateHandlerReplyTests
{
    private const string BotName = "TestBot";
    private const long BotId = 123456;
    private const long GroupId = -100500;
    private const long UserId = 4242;
    private const int EphemeralMessageId = 9;

    private FakeTelegram _telegram = null!;
    private IPaymentsService _payments = null!;
    private IUpdateService _updateService = null!;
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
        var localization = new JsonLocalizationService();
        _handler = new PaymentUpdateHandler(
            registry,
            _payments,
            new DonationMessages(localization, new FakeLogger<DonationMessages>()),
            localization,
            new TestOptionsMonitor<BotConfig>(new BotConfig()),
            new FakeLogger<PaymentUpdateHandler>());
    }

    private void DonationsAre(bool enabled)
    {
        _payments.GetSettingsAsync(BotName, Arg.Any<CancellationToken>())
            .Returns(new PaymentSettings { BotName = BotName, DonationsEnabled = enabled });
    }

    private static Message DonationMessage()
    {
        var message = TelegramMessageFactory.CreateMessage(GroupId, BotId, chatType: ChatType.Supergroup);
        message.ReplyMarkup = new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl("⭐ 10", "https://t.me/$invoice-10"));
        return message;
    }

    private static Update Reply(string text, Message? repliedTo = null, int? ephemeralMessageId = EphemeralMessageId)
    {
        var message = TelegramMessageFactory.CreateMessage(
            GroupId, UserId, messageId: 3, text: text, chatType: ChatType.Supergroup);
        message.EphemeralMessageId = ephemeralMessageId;
        message.ReplyToMessage = repliedTo;
        return new Update { Id = 1, Message = message };
    }

    [Test]
    public async Task HandleAsync_NumberReplyToTheDonationMessage_SendsOnlyTheReplierAButtonForThatAmount()
    {
        DonationsAre(true);
        var update = Reply("7", DonationMessage());

        await _handler.HandleAsync(update, _updateService);

        var link = _telegram.CallsTo("createInvoiceLink").Single();
        var reply = _telegram.CallsTo("sendMessage").Single();
        var button = reply["reply_markup"]!["inline_keyboard"]!.AsArray().Single()!.AsArray().Single()!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That((int)link["prices"]![0]!["amount"]!, Is.EqualTo(7));
            Assert.That((string)link["payload"]!, Is.EqualTo("donation:-100500"));
            Assert.That((string)button["text"]!, Is.EqualTo("⭐ Donate 7"));
            Assert.That((string)button["url"]!, Is.EqualTo("https://t.me/$invoice-7"));
            Assert.That((long)reply["chat_id"]!, Is.EqualTo(GroupId));
            Assert.That((long)reply["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
            Assert.That((int)reply["reply_parameters"]!["ephemeral_message_id"]!, Is.EqualTo(EphemeralMessageId));
        }

        await _updateService.DidNotReceive().ProcessUpdate(Arg.Any<Update>());
    }

    [Test]
    public async Task HandleAsync_NumberReplyFromAnAnonymousAdministrator_SendsAnOrdinaryGroupMessageWithTheButton()
    {
        DonationsAre(true);
        var update = Reply("7", DonationMessage());
        update.Message!.SenderChat = new Chat { Id = GroupId, Type = ChatType.Supergroup };
        update.Message.From = new User { Id = 1087968824, IsBot = true, FirstName = "Group" };

        await _handler.HandleAsync(update, _updateService);

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)reply["chat_id"]!, Is.EqualTo(GroupId));
            Assert.That(reply["ephemeral_message_parameters"], Is.Null);
            Assert.That(
                (string)reply["reply_markup"]!["inline_keyboard"]![0]![0]!["text"]!, Is.EqualTo("⭐ Donate 7"));
        }
    }

    [Test]
    public async Task HandleAsync_UnlabelledNumber_SendsAButtonForThatAmount()
    {
        DonationsAre(true);

        await _handler.HandleAsync(Reply("25"), _updateService);

        var button = _telegram.CallsTo("sendMessage").Single()["reply_markup"]!["inline_keyboard"]![0]![0]!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)button["text"]!, Is.EqualTo("⭐ Donate 25"));
            Assert.That((string)button["url"]!, Is.EqualTo("https://t.me/$invoice-25"));
        }

        await _updateService.DidNotReceive().ProcessUpdate(Arg.Any<Update>());
    }

    [TestCase("abc")]
    [TestCase("0")]
    [TestCase("-3")]
    [TestCase("10001")]
    public async Task HandleAsync_NonAmountReplyToTheDonationMessage_SendsTheRangeHintAndNoButton(string text)
    {
        DonationsAre(true);

        await _handler.HandleAsync(Reply(text, DonationMessage()), _updateService);

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)reply["text"]!, Is.EqualTo("Reply with a whole number of Stars from 1 to 10000."));
            Assert.That(reply["reply_markup"], Is.Null);
            Assert.That((long)reply["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
            Assert.That((int)reply["reply_parameters"]!["ephemeral_message_id"]!, Is.EqualTo(EphemeralMessageId));
            Assert.That(_telegram.CallsTo("createInvoiceLink"), Is.Empty);
        }

        await _updateService.DidNotReceive().ProcessUpdate(Arg.Any<Update>());
    }

    [TestCase("hello")]
    [TestCase("0")]
    public async Task HandleAsync_UnlabelledNonAmount_IsPassedOnWithoutAHint(string text)
    {
        DonationsAre(true);

        await AssertPassedOnAfterHandling(Reply(text));
    }

    [Test]
    public async Task HandleAsync_EphemeralCommand_IsPassedOn()
    {
        DonationsAre(true);

        await AssertPassedOnAfterHandling(Reply("/terms"));
    }

    [Test]
    public async Task HandleAsync_NumberReplyToAnotherMessage_IsPassedOn()
    {
        DonationsAre(true);
        var other = TelegramMessageFactory.CreateMessage(GroupId, BotId, chatType: ChatType.Supergroup);

        await AssertPassedOnAfterHandling(Reply("7", other));
    }

    [Test]
    public async Task HandleAsync_NumberWithoutAnEphemeralMessageId_IsPassedOn()
    {
        DonationsAre(true);

        await AssertPassedOnAfterHandling(Reply("7", DonationMessage(), ephemeralMessageId: null));
    }

    [Test]
    public async Task HandleAsync_NumberReplyWhileDonationsAreOff_SaysDonationsAreNotAvailable()
    {
        DonationsAre(false);

        await _handler.HandleAsync(Reply("7", DonationMessage()), _updateService);

        await AssertDonationsUnavailable();
    }

    [Test]
    public async Task HandleAsync_NonAmountReplyToTheDonationMessageWhileDonationsAreOff_SaysDonationsAreNotAvailable()
    {
        DonationsAre(false);

        await _handler.HandleAsync(Reply("abc", DonationMessage()), _updateService);

        await AssertDonationsUnavailable();
    }

    [Test]
    public async Task HandleAsync_UnlabelledNumberWhileDonationsAreOff_SaysDonationsAreNotAvailable()
    {
        DonationsAre(false);

        await _handler.HandleAsync(Reply("7"), _updateService);

        await AssertDonationsUnavailable();
    }

    [Test]
    public async Task HandleAsync_UnlabelledTextWhileDonationsAreOff_IsPassedOn()
    {
        DonationsAre(false);

        await AssertPassedOnAfterHandling(Reply("hello"));
    }

    [Test]
    public async Task HandleAsync_SettingsCannotBeRead_SaysDonationsAreNotAvailable()
    {
        _payments.GetSettingsAsync(BotName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new PersistenceException("MongoDB is down"));

        await _handler.HandleAsync(Reply("7", DonationMessage()), _updateService);

        await AssertDonationsUnavailable();
    }

    [Test]
    public async Task HandleAsync_LinkCannotBeCreated_SaysSoWithoutAButton()
    {
        DonationsAre(true);
        _telegram.Refuse("createInvoiceLink");

        await _handler.HandleAsync(Reply("7", DonationMessage()), _updateService);

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)reply["text"]!, Is.EqualTo("Could not create a payment link. Try again later."));
            Assert.That(reply["reply_markup"], Is.Null);
            Assert.That((long)reply["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
        }
    }

    private static Update PrivateMessage(string text, Message? repliedTo = null)
    {
        var message = TelegramMessageFactory.CreateMessage(UserId, UserId, messageId: 3, text: text);
        message.ReplyToMessage = repliedTo;
        return new Update { Id = 1, Message = message };
    }

    private static Message PrivateDonationMessage()
    {
        var message = TelegramMessageFactory.CreateMessage(UserId, BotId);
        message.ReplyMarkup = new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl("⭐ 10", "https://t.me/$invoice-10"));
        return message;
    }

    [Test]
    public async Task HandleAsync_PrivateChatNumberReplyToTheDonationMessage_SendsAnOrdinaryMessageWithTheButton()
    {
        DonationsAre(true);

        await _handler.HandleAsync(PrivateMessage("7", PrivateDonationMessage()), _updateService);

        var reply = _telegram.CallsTo("sendMessage").Single();
        var button = reply["reply_markup"]!["inline_keyboard"]![0]![0]!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)reply["chat_id"]!, Is.EqualTo(UserId));
            Assert.That(reply["ephemeral_message_parameters"], Is.Null);
            Assert.That((string)button["text"]!, Is.EqualTo("⭐ Donate 7"));
            Assert.That((string)button["url"]!, Is.EqualTo("https://t.me/$invoice-7"));
        }

        await _updateService.DidNotReceive().ProcessUpdate(Arg.Any<Update>());
    }

    [Test]
    public async Task HandleAsync_PrivateChatTextReplyToTheDonationMessage_SendsTheRangeHint()
    {
        DonationsAre(true);

        await _handler.HandleAsync(PrivateMessage("abc", PrivateDonationMessage()), _updateService);

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)reply["text"]!, Is.EqualTo("Reply with a whole number of Stars from 1 to 10000."));
            Assert.That(reply["ephemeral_message_parameters"], Is.Null);
            Assert.That(reply["reply_markup"], Is.Null);
        }
    }

    [TestCase("7")]
    [TestCase("hello")]
    public async Task HandleAsync_PrivateChatMessageWithoutARepliedToMessage_IsPassedOn(string text)
    {
        DonationsAre(true);

        await AssertPassedOnAfterHandling(PrivateMessage(text));
    }

    [Test]
    public async Task HandleAsync_UnlabelledNumberOutOfRangeWhileDonationsAreOff_IsPassedOn()
    {
        DonationsAre(false);

        await AssertPassedOnAfterHandling(Reply("0"));
    }

    private async Task AssertPassedOnAfterHandling(Update update)
    {
        await _handler.HandleAsync(update, _updateService);

        await _updateService.Received(1).ProcessUpdate(update);
        Assert.That(_telegram.Calls, Is.Empty);
    }

    private async Task AssertDonationsUnavailable()
    {
        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)reply["text"]!, Is.EqualTo("Donations are not available."));
            Assert.That(reply["reply_markup"], Is.Null);
            Assert.That(_telegram.CallsTo("createInvoiceLink"), Is.Empty);
        }

        await _updateService.DidNotReceive().ProcessUpdate(Arg.Any<Update>());
    }
}
