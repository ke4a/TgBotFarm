using BotFarm.Core.Payments;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace BotFarm.Core.UnitTests.Payments;

[TestFixture]
public class DonationRepliesTests
{
    private const long BotId = 123456;
    private const long ChatId = -100500;
    private const long UserId = 67890;
    private const string BotName = "TestBot";

    private FakeLogger<DonationRepliesTests> _logger = null!;

    [SetUp]
    public void SetUp()
    {
        _logger = new FakeLogger<DonationRepliesTests>();
    }

    private static Message Reply(string text, int? ephemeralMessageId = 5, Message? repliedTo = null)
    {
        var message = TelegramMessageFactory.CreateMessage(ChatId, UserId, text: text, chatType: ChatType.Supergroup);
        message.EphemeralMessageId = ephemeralMessageId;
        message.ReplyToMessage = repliedTo;
        return message;
    }

    private static Message BotMessage(long fromId, InlineKeyboardMarkup? keyboard)
    {
        var message = TelegramMessageFactory.CreateMessage(ChatId, fromId, chatType: ChatType.Supergroup);
        message.ReplyMarkup = keyboard;
        return message;
    }

    private static InlineKeyboardMarkup InvoiceKeyboard() =>
        new(InlineKeyboardButton.WithUrl("⭐ 10", "https://t.me/$invoice-10"));

    private DonationReplyKind Classify(Message message) =>
        DonationReplies.Classify(message, BotId, BotName, _logger);

    [Test]
    public void Classify_EphemeralMessageWithoutRepliedToMessage_IsUnlabelled()
    {
        Assert.That(Classify(Reply("7")), Is.EqualTo(DonationReplyKind.Unlabelled));
    }

    [Test]
    public void Classify_ReplyToTheBotsMessageWithAnInvoiceButton_AnswersTheDonationFlow()
    {
        var message = Reply("7", repliedTo: BotMessage(BotId, InvoiceKeyboard()));

        Assert.That(Classify(message), Is.EqualTo(DonationReplyKind.AnswersDonationFlow));
    }

    [Test]
    public void Classify_ReplyToAnotherBotMessage_IsOther()
    {
        var keyboard = new InlineKeyboardMarkup(InlineKeyboardButton.WithUrl("Site", "https://example.com"));
        var withKeyboard = Reply("7", repliedTo: BotMessage(BotId, keyboard));
        var withoutKeyboard = Reply("7", repliedTo: BotMessage(BotId, null));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Classify(withKeyboard), Is.EqualTo(DonationReplyKind.Other));
            Assert.That(Classify(withoutKeyboard), Is.EqualTo(DonationReplyKind.Other));
        }
    }

    [Test]
    public void Classify_ReplyToAMessageFromSomeoneElse_IsOther()
    {
        var message = Reply("7", repliedTo: BotMessage(BotId + 1, InvoiceKeyboard()));

        Assert.That(Classify(message), Is.EqualTo(DonationReplyKind.Other));
    }

    private static Message PrivateReply(string text, Message? repliedTo = null)
    {
        var message = TelegramMessageFactory.CreateMessage(UserId, UserId, text: text);
        message.ReplyToMessage = repliedTo;
        return message;
    }

    [Test]
    public void Classify_PrivateChatReplyToTheBotsInvoiceMessage_AnswersTheDonationFlow()
    {
        var message = PrivateReply("7", BotMessage(BotId, InvoiceKeyboard()));

        Assert.That(Classify(message), Is.EqualTo(DonationReplyKind.AnswersDonationFlow));
    }

    [Test]
    public void Classify_PrivateChatMessageWithoutARepliedToMessage_IsOther()
    {
        Assert.That(Classify(PrivateReply("7")), Is.EqualTo(DonationReplyKind.Other));
    }

    [Test]
    public void Classify_PrivateChatReplyToAnotherMessageOrACommand_IsOther()
    {
        var other = PrivateReply("7", BotMessage(BotId, null));
        var command = PrivateReply("/terms", BotMessage(BotId, InvoiceKeyboard()));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Classify(other), Is.EqualTo(DonationReplyKind.Other));
            Assert.That(Classify(command), Is.EqualTo(DonationReplyKind.Other));
        }
    }

    [Test]
    public void Classify_PlainGroupMessage_IsOther()
    {
        Assert.That(Classify(Reply("7", ephemeralMessageId: null)), Is.EqualTo(DonationReplyKind.Other));
    }

    [Test]
    public void Classify_EphemeralCommand_IsOtherWithAndWithoutARepliedToMessage()
    {
        var withReply = Reply("/terms", repliedTo: BotMessage(BotId, InvoiceKeyboard()));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Classify(Reply("/terms")), Is.EqualTo(DonationReplyKind.Other));
            Assert.That(Classify(withReply), Is.EqualTo(DonationReplyKind.Other));
        }
    }

    [Test]
    public void Classify_EphemeralMessageWithoutText_IsOther()
    {
        var message = Reply("7");
        message.Text = null;

        Assert.That(Classify(message), Is.EqualTo(DonationReplyKind.Other));
    }

    [Test]
    public void Classify_EphemeralReply_LogsWhatItFoundAtDebugLevel()
    {
        Classify(Reply("7", repliedTo: BotMessage(BotId, InvoiceKeyboard())));

        var record = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(record.Level, Is.EqualTo(LogLevel.Debug));
            Assert.That(record.Message, Does.Contain(BotName));
            Assert.That(record.Message, Does.Contain(ChatId.ToString()));
            Assert.That(record.Message, Does.Contain("reply present True"));
            Assert.That(record.Message, Does.Contain("keyboard present True"));
            Assert.That(record.Message, Does.Contain(nameof(DonationReplyKind.AnswersDonationFlow)));
        }
    }

    [Test]
    public void Classify_PlainGroupMessage_LogsNothing()
    {
        Classify(Reply("7", ephemeralMessageId: null));

        Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
    }

    [TestCase("1", 1)]
    [TestCase("7", 7)]
    [TestCase("10000", 10000)]
    public void TryParseAmount_WholeNumberInRange_ReturnsIt(string text, int expected)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(DonationReplies.TryParseAmount(text, out var amount), Is.True);
            Assert.That(amount, Is.EqualTo(expected));
        }
    }

    [TestCase("abc")]
    [TestCase("")]
    [TestCase(null)]
    [TestCase("0")]
    [TestCase("-5")]
    [TestCase("10001")]
    [TestCase("99999999999")]
    [TestCase("7.5")]
    [TestCase("7 stars")]
    public void TryParseAmount_AnythingElse_IsRejected(string? text)
    {
        Assert.That(DonationReplies.TryParseAmount(text, out _), Is.False);
    }
}
