using BotFarm.Core.Payments;
using BotFarm.Core.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace BotFarm.Core.UnitTests.Payments;

[TestFixture]
public class DonationMessagesTests
{
    private const string BotName = "TestBot";
    private const long ChatId = -100500;

    private FakeTelegram _telegram = null!;
    private FakeLogger<DonationMessages> _logger = null!;
    private DonationMessages _messages = null!;

    [SetUp]
    public void SetUp()
    {
        _telegram = new FakeTelegram();
        _logger = new FakeLogger<DonationMessages>();
        _messages = new DonationMessages(new JsonLocalizationService(), _logger);
    }

    [Test]
    public async Task CreateKeyboardAsync_CreatesOneLinkPerAmountInStarsWithTheChatPayload()
    {
        await _messages.CreateKeyboardAsync(_telegram.Client, BotName, ChatId, [10, 50, 100], "en-US");

        var requests = _telegram.CallsTo("createInvoiceLink");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(requests, Has.Count.EqualTo(3));
            Assert.That(requests.Select(request => (int)request["prices"]![0]!["amount"]!),
                Is.EquivalentTo(new[] { 10, 50, 100 }));
            Assert.That(requests.Select(request => (string)request["currency"]!), Is.All.EqualTo("XTR"));
            Assert.That(requests.Select(request => (string)request["title"]!), Is.All.EqualTo("Donation"));
            Assert.That(requests.Select(request => (string)request["description"]!), Is.All.EqualTo("Donation"));
            Assert.That(requests.Select(request => (string)request["prices"]![0]!["label"]!), Is.All.EqualTo("Donation"));
            Assert.That(requests.Select(request => (string)request["payload"]!), Is.All.EqualTo("donation:-100500"));
            Assert.That(requests.Select(request => request["prices"]!.AsArray().Count), Is.All.EqualTo(1));
        }
    }

    [Test]
    public async Task CreateKeyboardAsync_CreatesTheLinksWithTheTextsInTheChatLanguage()
    {
        await _messages.CreateKeyboardAsync(_telegram.Client, BotName, ChatId, [10], "ru-RU");

        var request = _telegram.CallsTo("createInvoiceLink").Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)request["title"]!, Is.EqualTo("Донат"));
            Assert.That((string)request["description"]!, Is.EqualTo("Донат"));
            Assert.That((string)request["prices"]![0]!["label"]!, Is.EqualTo("Донат"));
        }
    }

    [Test]
    public async Task CreateKeyboardAsync_ReturnsOneUrlButtonPerAmountInAscendingOrder()
    {
        var keyboard = await _messages.CreateKeyboardAsync(_telegram.Client, BotName, ChatId, [10, 50, 100], "en-US");

        var buttons = keyboard!.InlineKeyboard.SelectMany(row => row).ToArray();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(buttons.Select(button => button.Text), Is.EqualTo(new[] { "⭐ 10", "⭐ 50", "⭐ 100" }));
            Assert.That(buttons.Select(button => button.Url),
                Is.EqualTo(new[] { "https://t.me/$invoice-10", "https://t.me/$invoice-50", "https://t.me/$invoice-100" }));
        }
    }

    [Test]
    public async Task CreateKeyboardAsync_PutsThreeButtonsInARow()
    {
        var keyboard = await _messages.CreateKeyboardAsync(_telegram.Client, BotName, ChatId, [10, 50, 100, 500], "en-US");

        Assert.That(keyboard!.InlineKeyboard.Select(row => row.Select(button => button.Text).ToArray()),
            Is.EqualTo(new[] { new[] { "⭐ 10", "⭐ 50", "⭐ 100" }, new[] { "⭐ 500" } }));
    }

    [Test]
    public async Task CreateKeyboardAsync_WhenALinkFails_ReturnsNullAndLogsTheExceptionWithTheBotChatAndAmount()
    {
        _telegram.Refuse("createInvoiceLink", "Bad Request: nope", when: parameters => Amount(parameters) == 50);

        var keyboard = await _messages.CreateKeyboardAsync(_telegram.Client, BotName, ChatId, [10, 50, 100], "en-US");

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(keyboard, Is.Null);
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Error));
            Assert.That(entry.Exception, Is.Not.Null);
            Assert.That(entry.Exception!.Message, Does.Contain("nope"));
            Assert.That(entry.Message, Does.Contain(BotName).And.Contain("-100500").And.Contain("50"));
        }
    }

    [Test]
    public async Task CreateLinkAsync_ReturnsTheLinkOfTheAmount()
    {
        var link = await _messages.CreateLinkAsync(_telegram.Client, BotName, ChatId, 7, "en-US");

        Assert.That(link, Is.EqualTo("https://t.me/$invoice-7"));
    }

    [Test]
    public async Task CreateLinkAsync_WhenTelegramRefuses_ReturnsNull()
    {
        _telegram.Refuse("createInvoiceLink");

        Assert.That(await _messages.CreateLinkAsync(_telegram.Client, BotName, ChatId, 7, "en-US"), Is.Null);
    }

    [Test]
    public void BuildText_ThanksAndInvitesAnAmountWithinTheLimits()
    {
        var text = _messages.BuildText(BotName, "en-US");

        Assert.That(text, Does.Contain("Thank you").And.Contain("from 1 to 10000"));
    }

    [Test]
    public void BuildText_UsesTheChatLanguage()
    {
        Assert.That(_messages.BuildText(BotName, "ru-RU"), Does.Contain("от 1 до 10000"));
    }

    private static int Amount(System.Text.Json.Nodes.JsonObject parameters) => (int)parameters["prices"]![0]!["amount"]!;
}
