using System.Text.Json.Nodes;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using TestBotConstants = TestBot.Constants;

namespace BotFarm.IntegrationTests.Bots.TestBot;

/// <summary>
/// Registers TestBot's command menus and delivers /terms, /support and /paysupport to its webhook in the running app,
/// with payment support on and off.
/// </summary>
[TestFixture]
public class PaymentSupportWebhookTests
{
    private const string BotName = TestBotConstants.Name;
    private const string Contact = "support@example.com";
    private const string Terms = "These are the bot's terms.";
    private const long UserId = 777;

    private static readonly string[] PaymentCommands = ["terms", "support", "paysupport"];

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

    private async Task PaymentSupportIs(bool enabled)
    {
        var result = await _app.Services.GetRequiredService<IPaymentsService>().SaveAsync(
            BotName,
            new PaymentSettingsChange
            {
                DonationsEnabled = false,
                DonationAmounts = [10, 50, 100],
                PaymentSupportEnabled = enabled,
                SupportContact = Contact,
                Terms = new Dictionary<string, string> { [string.Empty] = Terms }
            },
            "integration-test");
        Assert.That(result, Is.TypeOf<PaymentSettingsSaveResult.Saved>());
    }

    // The menus the bot registers with Telegram after an administrator saved the settings, as the dashboard asks.
    private async Task<IReadOnlyList<JsonObject>> RegisterMenus()
    {
        var before = _app.Telegram.Calls.Count;
        var botService = _app.Services.GetRequiredService<IBotRegistry>().GetService<IBotService>(BotName);
        await _app.Services.GetRequiredService<IBotWebhookInitializer>().RegisterCommandMenusAsync(botService);

        return _app.Telegram.Calls.Skip(before)
            .Where(call => call.BotName == BotName && call.Method == "setMyCommands")
            .Select(call => call.Parameters)
            .ToList();
    }

    private static string[] CommandNames(JsonObject request) =>
        request["commands"]!.AsArray().Select(command => (string)command!["command"]!).ToArray();

    private static JsonObject MenuFor(IEnumerable<JsonObject> menus, string scope, string? languageCode) =>
        menus.Single(menu => (string)menu["scope"]!["type"]! == scope
                             && (string?)menu["language_code"] == languageCode);

    private async Task<HttpResponseMessage> SendCommand(
        JsonObject chat, string command, bool anonymousAdministrator = false, long fromUserId = UserId)
    {
        var message = TelegramUpdates.Message(chat, fromUserId).WithCommand(command);
        if (anonymousAdministrator)
        {
            message.FromAnonymousAdministrator();
        }

        return await _app.SendUpdateAsync(BotName, message.AsUpdate());
    }

    private static string GroupCommand(string command) => $"/{command}@{FakeTelegramApi.UsernameOf(BotName)}";

    [Test]
    public async Task SettingsSavedWithPaymentSupportOn_TheMenusListTheThreeCommandsEphemeralInGroupsWithDescriptions()
    {
        await PaymentSupportIs(true);

        var menus = await RegisterMenus();

        var english = MenuFor(menus, "default", null)["commands"]!.AsArray()
            .Where(command => PaymentCommands.Contains((string)command!["command"]!))
            .ToList();
        var russian = MenuFor(menus, "default", "ru")["commands"]!.AsArray()
            .Where(command => PaymentCommands.Contains((string)command!["command"]!))
            .ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(english.Select(command => (string)command!["command"]!), Is.EquivalentTo(PaymentCommands));
            Assert.That(english.Select(command => (bool?)command!["is_ephemeral"] ?? false), Has.All.False);
            Assert.That(
                MenuFor(menus, "all_group_chats", null)["commands"]!.AsArray()
                    .Where(command => PaymentCommands.Contains((string)command!["command"]!))
                    .Select(command => (bool?)command!["is_ephemeral"] ?? false),
                Has.Exactly(PaymentCommands.Length).True);
            Assert.That(english.Select(command => (string)command!["description"]!), Has.All.Not.Empty);
            Assert.That(russian.Select(command => (string)command!["command"]!), Is.EquivalentTo(PaymentCommands));
            Assert.That(
                (string)russian.Single(command => (string)command!["command"]! == "terms")!["description"]!,
                Is.EqualTo("Показать условия донатов и платежей"));
            Assert.That(CommandNames(MenuFor(menus, "all_group_chats", null)), Is.SupersetOf(PaymentCommands));
        }
    }

    [Test]
    public async Task SettingsSavedWithPaymentSupportOff_TheMenusListNoneOfTheThreeCommands()
    {
        await PaymentSupportIs(true);
        await RegisterMenus();
        await PaymentSupportIs(false);

        var menus = await RegisterMenus();

        Assert.That(menus.SelectMany(CommandNames), Is.Not.Empty.And.None.AnyOf(PaymentCommands));
    }

    [Test]
    public async Task Terms_InAGroupWhilePaymentSupportIsOn_AnswersOnlyTheSenderWithTheTerms()
    {
        await PaymentSupportIs(true);
        var chat = TelegramUpdates.GroupChat(-TelegramUpdates.NewChatId());

        using var response = await SendCommand(chat, GroupCommand("terms"));

        var reply = _app.Telegram.CallsTo(BotName, "sendMessage", chat["id"]!.GetValue<long>()).Single().Parameters;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.OK));
            Assert.That((string)reply["text"]!, Is.EqualTo(Terms));
            Assert.That((long)reply["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
        }
    }

    [TestCase("support", "For help, contact support@example.com.")]
    [TestCase("paysupport", "For questions about payments and refund requests, contact support@example.com.")]
    public async Task SupportCommands_InAGroupWhilePaymentSupportIsOn_AnswerOnlyTheSenderWithTheContact(
        string command, string text)
    {
        await PaymentSupportIs(true);
        var chat = TelegramUpdates.GroupChat(-TelegramUpdates.NewChatId());

        using var _ = await SendCommand(chat, GroupCommand(command));

        var reply = _app.Telegram.CallsTo(BotName, "sendMessage", chat["id"]!.GetValue<long>()).Single().Parameters;
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)reply["text"]!, Is.EqualTo(text));
            Assert.That((long)reply["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
        }
    }

    [Test]
    public async Task CommandFromTheMenu_RepliesToTheEphemeralCommand()
    {
        await PaymentSupportIs(true);
        var chat = TelegramUpdates.GroupChat(-TelegramUpdates.NewChatId());
        var update = TelegramUpdates.Message(chat, UserId)
            .WithCommand(GroupCommand("support"))
            .WithEphemeralMessageId(21)
            .AsUpdate();

        using var _ = await _app.SendUpdateAsync(BotName, update);

        var reply = _app.Telegram.CallsTo(BotName, "sendMessage", chat["id"]!.GetValue<long>()).Single().Parameters;
        using (Assert.EnterMultipleScope())
        {
            Assert.That((int)reply["reply_parameters"]!["ephemeral_message_id"]!, Is.EqualTo(21));
            Assert.That((long)reply["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
        }
    }

    [Test]
    public async Task Command_FromAnAnonymousAdministrator_GetsAnOrdinaryGroupMessage()
    {
        await PaymentSupportIs(true);
        var chat = TelegramUpdates.GroupChat(-TelegramUpdates.NewChatId());

        using var _ = await SendCommand(chat, GroupCommand("support"), anonymousAdministrator: true);

        var reply = _app.Telegram.CallsTo(BotName, "sendMessage", chat["id"]!.GetValue<long>()).Single().Parameters;
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)reply["text"]!, Is.EqualTo("For help, contact support@example.com."));
            Assert.That(reply["ephemeral_message_parameters"], Is.Null);
        }
    }

    [Test]
    public async Task Command_FromAMemberPostingAsAChannel_GetsAnOrdinaryGroupMessage()
    {
        await PaymentSupportIs(true);
        var chat = TelegramUpdates.GroupChat(-TelegramUpdates.NewChatId());
        var update = TelegramUpdates.Message(chat).WithCommand(GroupCommand("support")).FromChannel(-1_000_000_000_001).AsUpdate();

        using var _ = await _app.SendUpdateAsync(BotName, update);

        var reply = _app.Telegram.CallsTo(BotName, "sendMessage", chat["id"]!.GetValue<long>()).Single().Parameters;
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)reply["text"]!, Is.EqualTo("For help, contact support@example.com."));
            Assert.That(reply["ephemeral_message_parameters"], Is.Null);
        }
    }

    [Test]
    public async Task Terms_InThePrivateChat_AnswersWithAnOrdinaryMessage()
    {
        await PaymentSupportIs(true);
        var userId = TelegramUpdates.NewChatId();

        using var _ = await SendCommand(TelegramUpdates.PrivateChat(userId), "/terms", fromUserId: userId);

        var reply = _app.Telegram.CallsTo(BotName, "sendMessage", userId).Single().Parameters;
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)reply["text"]!, Is.EqualTo(Terms));
            Assert.That(reply["ephemeral_message_parameters"], Is.Null);
        }
    }

    [TestCase("terms")]
    [TestCase("support")]
    [TestCase("paysupport")]
    public async Task Commands_WhilePaymentSupportIsOff_AreNotAnswered(string command)
    {
        await PaymentSupportIs(false);
        var chat = TelegramUpdates.GroupChat(-TelegramUpdates.NewChatId());

        using var response = await SendCommand(chat, GroupCommand(command));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.OK));
            Assert.That(_app.Telegram.CallsTo(BotName, "sendMessage", chat["id"]!.GetValue<long>()), Is.Empty);
        }
    }
}
