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

namespace BotFarm.Core.UnitTests.Payments;

[TestFixture]
public class DonateCommandHandlerTests
{
    private const string BotName = "TestBot";
    private const long ChatId = -100500;
    private const long UserId = 67890;

    private FakeTelegram _telegram = null!;
    private IPaymentsService _payments = null!;
    private DonateCommandHandler _handler = null!;

    [SetUp]
    public void SetUp()
    {
        _telegram = new FakeTelegram();
        var botService = Substitute.For<IBotService>();
        botService.Name.Returns(BotName);
        botService.Client.Returns(_telegram.Client);
        _payments = Substitute.For<IPaymentsService>();
        var localization = new JsonLocalizationService();
        _handler = new DonateCommandHandler(
            botService,
            _payments,
            new DonationMessages(localization, new FakeLogger<DonationMessages>()));
    }

    private void DonationsAre(bool enabled, params int[] amounts)
    {
        var settings = new PaymentSettings
        {
            BotName = BotName,
            DonationsEnabled = enabled,
            DonationAmounts = amounts.Length == 0 ? [10, 50, 100] : amounts
        };
        _payments.GetSettingsAsync(BotName, Arg.Any<CancellationToken>()).Returns(settings);
        _payments.GetCachedSettings(BotName).Returns(settings);
    }

    private Task Send(
        ChatType chatType = ChatType.Supergroup,
        int? ephemeralMessageId = null,
        bool anonymousAdministrator = false,
        string language = "en-US")
    {
        var message = TelegramMessageFactory.CreateMessage(
            chatType == ChatType.Private ? UserId : ChatId, UserId, text: "/donate", chatType: chatType);
        message.EphemeralMessageId = ephemeralMessageId;
        if (anonymousAdministrator)
        {
            message.SenderChat = new Chat { Id = ChatId, Type = chatType };
        }

        return _handler.Handle(message, language);
    }

    [Test]
    public void Command_IsEphemeralWithItsSharedDescription()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_handler.Command, Is.EqualTo("/donate"));
            Assert.That(_handler.DescriptionKey, Is.EqualTo("DonateCommandDescription"));
            Assert.That(_handler.IsEphemeral, Is.True);
            Assert.That(((ICommandHandler)_handler).Visibility, Is.EqualTo(CommandVisibility.Everyone));
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void IsAvailable_FollowsDonations(bool donationsEnabled)
    {
        DonationsAre(donationsEnabled);

        Assert.That(_handler.IsAvailable, Is.EqualTo(donationsEnabled));
    }

    [Test]
    public async Task Handle_InAGroup_SendsTheAmountButtonsOnlyToTheSender()
    {
        DonationsAre(true, 10, 50, 100);

        await Send();

        var reply = _telegram.CallsTo("sendMessage").Single();
        var buttons = reply["reply_markup"]!["inline_keyboard"]!.AsArray().SelectMany(row => row!.AsArray()).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)reply["chat_id"]!, Is.EqualTo(ChatId));
            Assert.That((long)reply["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
            Assert.That(reply["reply_parameters"], Is.Null);
            Assert.That((string)reply["text"]!, Does.Contain("Thank you"));
            Assert.That(buttons.Select(button => (string)button!["text"]!), Is.EqualTo(new[] { "⭐ 10", "⭐ 50", "⭐ 100" }));
            Assert.That(buttons.Select(button => (string)button!["url"]!), Has.All.StartWith("https://t.me/$"));
        }
    }

    [Test]
    public async Task Handle_FromTheCommandMenu_RepliesToTheEphemeralCommand()
    {
        DonationsAre(true);

        await Send(ephemeralMessageId: 42);

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((int)reply["reply_parameters"]!["ephemeral_message_id"]!, Is.EqualTo(42));
            Assert.That((long)reply["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
        }
    }

    [Test]
    public async Task Handle_InAPrivateChat_SendsAnOrdinaryMessage()
    {
        DonationsAre(true);

        await Send(ChatType.Private);

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)reply["chat_id"]!, Is.EqualTo(UserId));
            Assert.That(reply["ephemeral_message_parameters"], Is.Null);
            Assert.That(reply["reply_markup"], Is.Not.Null);
        }
    }

    [TestCase(null)]
    [TestCase(42)]
    public async Task Handle_ForAnAnonymousAdministrator_SendsAnOrdinaryGroupMessage(int? ephemeralMessageId)
    {
        DonationsAre(true);

        await Send(ephemeralMessageId: ephemeralMessageId, anonymousAdministrator: true);

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)reply["chat_id"]!, Is.EqualTo(ChatId));
            Assert.That(reply["ephemeral_message_parameters"], Is.Null);
            Assert.That(reply["reply_parameters"], Is.Null);
            Assert.That(reply["reply_markup"], Is.Not.Null);
        }
    }

    [Test]
    public async Task Handle_WhenDonationsAreFoundOff_RepliesThatDonationsAreNotAvailable()
    {
        DonationsAre(true);
        _payments.GetSettingsAsync(BotName, Arg.Any<CancellationToken>()).Returns(new PaymentSettings
        {
            BotName = BotName,
            DonationsEnabled = false
        });

        await Send();

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)reply["text"]!, Is.EqualTo("Donations are not available."));
            Assert.That((long)reply["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
            Assert.That(reply["reply_markup"], Is.Null);
            Assert.That(_telegram.CallsTo("createInvoiceLink"), Is.Empty);
        }
    }

    [Test]
    public async Task Handle_WhenTheSettingsCannotBeRead_RepliesThatDonationsAreNotAvailable()
    {
        _payments.GetSettingsAsync(BotName, Arg.Any<CancellationToken>()).ThrowsAsync(new PersistenceException("Down."));

        await Send();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)_telegram.CallsTo("sendMessage").Single()["text"]!, Is.EqualTo("Donations are not available."));
            Assert.That(_telegram.CallsTo("createInvoiceLink"), Is.Empty);
        }
    }

    [Test]
    public async Task Handle_WhenALinkCannotBeCreated_RepliesThatItFailed()
    {
        DonationsAre(true);
        _telegram.Refuse("createInvoiceLink");

        await Send();

        var reply = _telegram.CallsTo("sendMessage").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)reply["text"]!, Is.EqualTo("Could not create a payment link. Try again later."));
            Assert.That((long)reply["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
            Assert.That(reply["reply_markup"], Is.Null);
        }
    }

    [Test]
    public async Task Handle_InTheChatLanguage_UsesThatLanguageForTheMessage()
    {
        DonationsAre(true);

        await Send(language: "ru-RU");

        Assert.That((string)_telegram.CallsTo("sendMessage").Single()["text"]!, Does.Not.Contain("Thank you"));
    }
}
