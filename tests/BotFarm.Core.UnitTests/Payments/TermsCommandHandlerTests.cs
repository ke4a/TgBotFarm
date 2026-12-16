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
public class TermsCommandHandlerTests
{
    private const string BotName = "TestBot";
    private const long ChatId = -100500;
    private const long UserId = 67890;
    private const string Contact = "support@example.com";

    private FakeTelegram _telegram = null!;
    private IPaymentsService _payments = null!;
    private TermsCommandHandler _handler = null!;

    [SetUp]
    public void SetUp()
    {
        _telegram = new FakeTelegram();
        var botService = Substitute.For<IBotService>();
        botService.Name.Returns(BotName);
        botService.Client.Returns(_telegram.Client);
        _payments = Substitute.For<IPaymentsService>();
        _handler = new TermsCommandHandler(botService, _payments, new JsonLocalizationService());
        SettingsAre(supportEnabled: true);
    }

    private void SettingsAre(bool supportEnabled, IReadOnlyDictionary<string, string>? terms = null)
    {
        _payments.GetCachedSettings(BotName).Returns(new PaymentSettings
        {
            BotName = BotName,
            PaymentSupportEnabled = supportEnabled,
            SupportContact = Contact,
            Terms = terms ?? new Dictionary<string, string>()
        });
    }

    private static Message CommandMessage(ChatType chatType = ChatType.Supergroup, int? ephemeralMessageId = null)
    {
        var message = TelegramMessageFactory.CreateMessage(
            chatType == ChatType.Private ? UserId : ChatId, UserId, text: "/terms", chatType: chatType);
        message.EphemeralMessageId = ephemeralMessageId;
        return message;
    }

    private string AnswerText() => (string)_telegram.CallsTo("sendMessage").Single()["text"]!;

    [Test]
    public void Command_IsTermsWithTheSharedDescriptionAndIsEphemeral()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_handler.Command, Is.EqualTo("/terms"));
            Assert.That(_handler.DescriptionKey, Is.EqualTo("TermsCommandDescription"));
            Assert.That(_handler.IsEphemeral, Is.True);
            Assert.That(((ICommandHandler)_handler).Visibility, Is.EqualTo(CommandVisibility.Everyone));
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void IsAvailable_FollowsPaymentSupport(bool supportEnabled)
    {
        SettingsAre(supportEnabled);

        Assert.That(_handler.IsAvailable, Is.EqualTo(supportEnabled));
    }

    [Test]
    public async Task Handle_WithTermsForTheChatLanguage_AnswersWithThem()
    {
        SettingsAre(true, new Dictionary<string, string> { [""] = "Default terms.", ["ru-RU"] = "Условия." });

        await _handler.Handle(CommandMessage(), "ru-RU");

        Assert.That(AnswerText(), Is.EqualTo("Условия."));
    }

    [Test]
    public async Task Handle_WithoutTermsForTheLanguage_AnswersWithTheDefaultEntry()
    {
        SettingsAre(true, new Dictionary<string, string> { [""] = "Default terms.", ["ru-RU"] = "Условия." });

        await _handler.Handle(CommandMessage(), "uk-UA");

        Assert.That(AnswerText(), Is.EqualTo("Default terms."));
    }

    [TestCase("en-US", "Donations are voluntary and give nothing in return. To request a refund, contact support@example.com.")]
    [TestCase("ru-RU", "Донаты добровольны и ничего не дают взамен. Чтобы запросить возврат, обращайтесь: support@example.com.")]
    [TestCase("uk-UA", "Донати добровільні й нічого не дають натомість. Щоб запросити повернення, зверніться: support@example.com.")]
    public async Task Handle_WithoutAnyTermsOfItsOwn_AnswersWithTheSharedTermsAndTheContact(string language, string expected)
    {
        await _handler.Handle(CommandMessage(), language);

        Assert.That(AnswerText(), Is.EqualTo(expected));
    }

    [Test]
    public async Task Handle_InAGroup_AnswersOnlyTheSender()
    {
        await _handler.Handle(CommandMessage(), "en-US");

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)reply["chat_id"]!, Is.EqualTo(ChatId));
            Assert.That((long)reply["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
            Assert.That(reply["reply_parameters"], Is.Null);
        }
    }

    [Test]
    public async Task Handle_FromTheCommandMenu_RepliesToTheEphemeralCommand()
    {
        await _handler.Handle(CommandMessage(ephemeralMessageId: 42), "en-US");

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((int)reply["reply_parameters"]!["ephemeral_message_id"]!, Is.EqualTo(42));
            Assert.That((long)reply["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
        }
    }

    [Test]
    public async Task Handle_InAPrivateChat_AnswersWithAnOrdinaryMessage()
    {
        await _handler.Handle(CommandMessage(ChatType.Private), "en-US");

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)reply["chat_id"]!, Is.EqualTo(UserId));
            Assert.That(reply["ephemeral_message_parameters"], Is.Null);
        }
    }

    [TestCase("en-US", "Show the terms of donations and payments")]
    [TestCase("ru-RU", "Показать условия донатов и платежей")]
    [TestCase("uk-UA", "Показати умови донатів і платежів")]
    public void TheCommandDescription_ComesFromTheSharedTexts(string language, string expected)
    {
        var localization = new JsonLocalizationService();

        Assert.That(localization.GetLocalizedString(BotName, _handler.DescriptionKey, language), Is.EqualTo(expected));
    }
}
