using System.Net;
using System.Text.Json.Nodes;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using TestBotConstants = TestBot.Constants;

namespace BotFarm.IntegrationTests.Bots.TestBot;

/// <summary>
/// Delivers updates to TestBot's webhook in the running app and checks the GIFs it stores and sends back, and its
/// donation demo command.
/// </summary>
[TestFixture]
public class TestBotWebhookTests
{
    private const string BotName = TestBotConstants.Name;

    private BotFarmAppFactory _app = null!;

    [OneTimeSetUp]
    public async Task StartApp()
    {
        _app = await BotFarmAppFactory.CreateAsync();
    }

    [OneTimeTearDown]
    public async Task StopApp()
    {
        await _app.DisposeAsync();
    }

    [Test]
    public async Task GifMessage_IsSavedForItsChatAndSender()
    {
        var chatId = -TelegramUpdates.NewChatId();
        const long userId = 777;

        using var response = await _app.SendUpdateAsync(
            BotName,
            TelegramUpdates.Message(TelegramUpdates.GroupChat(chatId), userId).WithAnimation("saved-gif").AsUpdate());

        var stored = await MongoServer.Client.GetDatabase("testbot").GetCollection<BsonDocument>("GifData")
            .Find(new BsonDocument("_id", new BsonDocument { { "ChatId", chatId }, { "UserId", userId } }))
            .SingleOrDefaultAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(stored?["FileId"].AsString, Is.EqualTo("saved-gif"));
        }
    }

    [Test]
    public async Task GetLastGifCommand_RepliesWithTheSendersLastGif()
    {
        var chat = TelegramUpdates.GroupChat(-TelegramUpdates.NewChatId());
        var chatId = chat["id"]!.GetValue<long>();
        (await _app.SendUpdateAsync(
            BotName,
            TelegramUpdates.Message(chat).WithAnimation("last-gif").AsUpdate())).Dispose();
        var command = $"{TestBotConstants.Commands.GetLastGif}@{FakeTelegramApi.UsernameOf(BotName)}";

        using var response = await _app.SendUpdateAsync(
            BotName,
            TelegramUpdates.Message(chat).WithCommand(command).AsUpdate());

        var replies = _app.Telegram.CallsTo(BotName, "sendAnimation", chatId);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(replies, Has.Count.EqualTo(1));
            Assert.That(replies.FirstOrDefault()?.Parameters["animation"]?.GetValue<string>(), Is.EqualTo("last-gif"));
        }
    }

    private async Task DonationsAre(bool enabled)
    {
        var result = await _app.Services.GetRequiredService<IPaymentsService>().SaveAsync(
            BotName,
            new PaymentSettingsChange
            {
                DonationsEnabled = enabled,
                DonationAmounts = [10, 50, 100],
                PaymentSupportEnabled = true,
                SupportContact = "support@example.com",
                Terms = new Dictionary<string, string>()
            },
            "integration-test");
        Assert.That(result, Is.TypeOf<PaymentSettingsSaveResult.Saved>());
    }

    private async Task<(HttpStatusCode Status, JsonObject Reply)> SendDonateCommand()
    {
        var chat = TelegramUpdates.GroupChat(-TelegramUpdates.NewChatId());
        var chatId = chat["id"]!.GetValue<long>();
        var command = $"{TestBotConstants.Commands.Donate}@{FakeTelegramApi.UsernameOf(BotName)}";

        using var response = await _app.SendUpdateAsync(
            BotName,
            TelegramUpdates.Message(chat).WithCommand(command).AsUpdate());

        return (response.StatusCode, _app.Telegram.CallsTo(BotName, "sendMessage", chatId).Single().Parameters);
    }

    [Test]
    public async Task DonateCommand_WhileDonationsAreOn_RepliesWithTheDonateButton()
    {
        await DonationsAre(true);

        var (status, reply) = await SendDonateCommand();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((string)reply["text"]!, Is.Not.Empty);
            Assert.That((string)reply["reply_markup"]!["inline_keyboard"]![0]![0]!["callback_data"]!, Is.EqualTo("pay-donate"));
        }
    }

    [Test]
    public async Task DonateCommand_WhileDonationsAreOff_GetsNoAnswer()
    {
        await DonationsAre(false);
        var chat = TelegramUpdates.GroupChat(-TelegramUpdates.NewChatId());
        var command = $"{TestBotConstants.Commands.Donate}@{FakeTelegramApi.UsernameOf(BotName)}";

        using var response = await _app.SendUpdateAsync(
            BotName,
            TelegramUpdates.Message(chat).WithCommand(command).AsUpdate());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(_app.Telegram.CallsTo(BotName, "sendMessage", chat["id"]!.GetValue<long>()), Is.Empty);
        }
    }
}
