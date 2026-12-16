using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Telegram.Bot;
using Telegram.Bot.Types.ReplyMarkups;
using TestBot.Handlers.Commands;
using static BotFarm.TestKit.TelegramRequestAssertHelpers;

namespace TestBot.UnitTests.Handlers.Commands;

[TestFixture]
public class DonateCommandHandlerTests
{
    private const long ChatId = 12345;
    private const long UserId = 67890;

    private IBotService _botService = null!;
    private ILocalizationService _localizationService = null!;
    private IPaymentsService _payments = null!;
    private TelegramBotClient _client = null!;
    private DonateCommandHandler _handler = null!;

    [SetUp]
    public void SetUp()
    {
        _botService = Substitute.For<IBotService>();
        _localizationService = Substitute.For<ILocalizationService>();
        _payments = Substitute.For<IPaymentsService>();
        _client = TelegramBotClientFactory.CreateSubstitute();
        _botService.Client.Returns(_client);
        _localizationService.GetLocalizedString(Constants.Name, "DonateDemoMessage", "en").Returns("Support the bot.");
        _handler = new DonateCommandHandler(
            new BotIdentity(Constants.Name),
            _botService,
            _localizationService,
            _payments,
            Substitute.For<ILogger<DonateCommandHandler>>());
    }

    [Test]
    public void Command_IsDonate()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_handler.Command, Is.EqualTo("/donate"));
            Assert.That(_handler.DescriptionKey, Is.EqualTo("DonateCommandDescription"));
        }
    }

    [Test]
    public async Task Handle_WhileDonationsAreOn_SendsTheMessageWithTheDonateButton()
    {
        var donate = InlineKeyboardButton.WithCallbackData("Donate", "pay-donate");
        _payments.CreateDonateButtonAsync(Constants.Name, "en").Returns(donate);
        var message = TelegramMessageFactory.CreateMessage(ChatId, UserId, messageId: 7);

        await _handler.Handle(message, "en");

        var request = GetSingleRequest(_client, "SendMessageRequest");
        var markup = GetPropertyValue(request, "ReplyMarkup") as InlineKeyboardMarkup;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(request, "ChatId")?.ToString(), Is.EqualTo(ChatId.ToString()));
            Assert.That(GetPropertyValue(request, "Text"), Is.EqualTo("Support the bot."));
            Assert.That(markup?.InlineKeyboard.SelectMany(row => row), Is.EqualTo(new[] { donate }));
        }
    }

    [Test]
    public async Task Handle_WhileDonationsAreOff_SendsTheMessageWithoutAKeyboard()
    {
        _payments.CreateDonateButtonAsync(Constants.Name, "en").Returns((InlineKeyboardButton?)null);
        var message = TelegramMessageFactory.CreateMessage(ChatId, UserId, messageId: 7);

        await _handler.Handle(message, "en");

        var request = GetSingleRequest(_client, "SendMessageRequest");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetPropertyValue(request, "Text"), Is.EqualTo("Support the bot."));
            Assert.That(GetPropertyValue(request, "ReplyMarkup"), Is.Null);
        }
    }
}
