using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Payments;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using NSubstitute;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace BotFarm.Core.UnitTests.Payments;

[TestFixture]
public class SupportCommandHandlerTests
{
    private const string BotName = "TestBot";
    private const long ChatId = -100500;
    private const long UserId = 67890;
    private const string Contact = "support@example.com";

    private FakeTelegram _telegram = null!;
    private IPaymentsService _payments = null!;
    private IBotService _botService = null!;
    private JsonLocalizationService _localization = null!;

    [SetUp]
    public void SetUp()
    {
        _telegram = new FakeTelegram();
        _botService = Substitute.For<IBotService>();
        _botService.Name.Returns(BotName);
        _botService.Client.Returns(_telegram.Client);
        _payments = Substitute.For<IPaymentsService>();
        _localization = new JsonLocalizationService();
        SupportIs(true);
    }

    private SupportCommandHandler CreateHandler(string command) =>
        new(command, _botService, _payments, _localization);

    private void SupportIs(bool enabled)
    {
        _payments.GetCachedSettings(BotName).Returns(new PaymentSettings
        {
            BotName = BotName,
            PaymentSupportEnabled = enabled,
            SupportContact = Contact
        });
    }

    private static Message CommandMessage(
        string command,
        ChatType chatType = ChatType.Supergroup,
        int? ephemeralMessageId = null,
        bool anonymousAdministrator = false)
    {
        var message = TelegramMessageFactory.CreateMessage(
            chatType == ChatType.Private ? UserId : ChatId, UserId, text: command, chatType: chatType);
        message.EphemeralMessageId = ephemeralMessageId;
        if (anonymousAdministrator)
        {
            message.SenderChat = new Chat { Id = ChatId, Type = chatType };
        }

        return message;
    }

    [TestCase("/support", "SupportCommandDescription")]
    [TestCase("/paysupport", "PaySupportCommandDescription")]
    public void Command_IsEphemeralWithItsSharedDescription(string command, string descriptionKey)
    {
        var handler = CreateHandler(command);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(handler.Command, Is.EqualTo(command));
            Assert.That(handler.DescriptionKey, Is.EqualTo(descriptionKey));
            Assert.That(handler.IsEphemeral, Is.True);
            Assert.That(((ICommandHandler)handler).Visibility, Is.EqualTo(CommandVisibility.Everyone));
        }
    }

    [TestCase("/support", true)]
    [TestCase("/support", false)]
    [TestCase("/paysupport", true)]
    [TestCase("/paysupport", false)]
    public void IsAvailable_FollowsPaymentSupport(string command, bool supportEnabled)
    {
        SupportIs(supportEnabled);

        Assert.That(CreateHandler(command).IsAvailable, Is.EqualTo(supportEnabled));
    }

    [TestCase("/support", "en-US", "For help, contact support@example.com.")]
    [TestCase("/support", "ru-RU", "За помощью обращайтесь: support@example.com.")]
    [TestCase("/support", "uk-UA", "По допомогу звертайтеся: support@example.com.")]
    [TestCase("/paysupport", "en-US", "For questions about payments and refund requests, contact support@example.com.")]
    [TestCase("/paysupport", "ru-RU", "По вопросам платежей и возвратов обращайтесь: support@example.com.")]
    [TestCase("/paysupport", "uk-UA", "З питань платежів і повернень звертайтеся: support@example.com.")]
    public async Task Handle_AnswersWithTheContactInTheChatLanguage(string command, string language, string expected)
    {
        await CreateHandler(command).Handle(CommandMessage(command), language);

        Assert.That((string)_telegram.CallsTo("sendMessage").Single()["text"]!, Is.EqualTo(expected));
    }

    [TestCase("/support")]
    [TestCase("/paysupport")]
    public async Task Handle_InAGroup_AnswersOnlyTheSender(string command)
    {
        await CreateHandler(command).Handle(CommandMessage(command), "en-US");

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)reply["chat_id"]!, Is.EqualTo(ChatId));
            Assert.That((long)reply["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
            Assert.That(reply["reply_parameters"], Is.Null);
        }
    }

    [TestCase("/support")]
    [TestCase("/paysupport")]
    public async Task Handle_FromTheCommandMenu_RepliesToTheEphemeralCommand(string command)
    {
        await CreateHandler(command).Handle(CommandMessage(command, ephemeralMessageId: 42), "en-US");

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((int)reply["reply_parameters"]!["ephemeral_message_id"]!, Is.EqualTo(42));
            Assert.That((long)reply["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
        }
    }

    [TestCase("/support")]
    [TestCase("/paysupport")]
    public async Task Handle_InAPrivateChat_AnswersWithAnOrdinaryMessage(string command)
    {
        await CreateHandler(command).Handle(CommandMessage(command, ChatType.Private), "en-US");

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)reply["chat_id"]!, Is.EqualTo(UserId));
            Assert.That(reply["ephemeral_message_parameters"], Is.Null);
        }
    }

    [TestCase("/support", null)]
    [TestCase("/paysupport", null)]
    [TestCase("/support", 42)]
    [TestCase("/paysupport", 42)]
    public async Task Handle_ForAnAnonymousAdministrator_AnswersWithAnOrdinaryGroupMessage(string command, int? ephemeralMessageId)
    {
        await CreateHandler(command).Handle(
            CommandMessage(command, ephemeralMessageId: ephemeralMessageId, anonymousAdministrator: true), "en-US");

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)reply["chat_id"]!, Is.EqualTo(ChatId));
            Assert.That(reply["ephemeral_message_parameters"], Is.Null);
            Assert.That(reply["reply_parameters"], Is.Null);
            Assert.That((string)reply["text"]!, Does.Contain(Contact));
        }
    }
}
