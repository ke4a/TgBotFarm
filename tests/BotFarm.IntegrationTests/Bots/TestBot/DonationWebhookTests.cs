using System.Net;
using System.Text.Json.Nodes;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using TestBotConstants = TestBot.Constants;

namespace BotFarm.IntegrationTests.Bots.TestBot;

/// <summary>
/// Delivers the donation updates to TestBot's webhook in the running app: the Donate press in a group, the pre-checkout
/// query and the successful payment.
/// </summary>
[TestFixture]
public class DonationWebhookTests
{
    private const string BotName = TestBotConstants.Name;
    private const long DonorId = 777;
    private const long AdminChatId = 42;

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

    private async Task<(HttpStatusCode Status, string CallbackId)> PressDonate(long chatId)
    {
        var update = TelegramUpdates.CallbackQuery(
            TelegramUpdates.Message(TelegramUpdates.GroupChat(chatId), DonorId), "pay-donate");
        using var response = await _app.SendUpdateAsync(BotName, update);

        return (response.StatusCode, (string)update["callback_query"]!["id"]!);
    }

    private async Task<(HttpStatusCode Status, string QueryId)> SendPreCheckout(long chatId, int amount = 50)
    {
        var queryId = $"query-{Guid.NewGuid():N}";
        using var response = await _app.SendUpdateAsync(
            BotName, TelegramUpdates.PreCheckoutQuery(DonorId, queryId, amount, $"donation:{chatId}"));

        return (response.StatusCode, queryId);
    }

    private JsonObject PreCheckoutAnswer(string queryId) =>
        _app.Telegram.CallsTo(BotName, "answerPreCheckoutQuery")
            .Single(call => (string)call.Parameters["pre_checkout_query_id"]! == queryId).Parameters;

    [Test]
    public async Task DonatePress_InAGroup_ShowsTheAmountButtonsOnlyToThePresser()
    {
        await DonationsAre(true);
        var chatId = -TelegramUpdates.NewChatId();

        var (status, callbackId) = await PressDonate(chatId);

        var replies = _app.Telegram.CallsTo(BotName, "sendMessage", chatId);
        var reply = replies.Single().Parameters;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((string)reply["ephemeral_message_parameters"]!["callback_query_id"]!, Is.EqualTo(callbackId));
            Assert.That(
                reply["reply_markup"]!["inline_keyboard"]!.AsArray().Select(row => (string)row![0]!["text"]!),
                Is.EqualTo(new[] { "⭐ 10", "⭐ 50", "⭐ 100" }));
            Assert.That(
                _app.Telegram.CallsTo(BotName, "createInvoiceLink")
                    .Count(call => (string)call.Parameters["payload"]! == $"donation:{chatId}"),
                Is.EqualTo(3));
            Assert.That(
                _app.Telegram.CallsTo(BotName, "answerCallbackQuery")
                    .Any(call => (string)call.Parameters["callback_query_id"]! == callbackId),
                Is.True);
        }
    }

    [Test]
    public async Task PreCheckout_WhileDonationsAreOn_IsApproved()
    {
        await DonationsAre(true);

        var (status, queryId) = await SendPreCheckout(-TelegramUpdates.NewChatId());

        var answer = PreCheckoutAnswer(queryId);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((bool)answer["ok"]!, Is.True);
        }
    }

    [Test]
    public async Task SuccessfulPayment_SendsTheAdminChatASilentNoticeAndLogsTheDonation()
    {
        await DonationsAre(true);
        var chatId = -TelegramUpdates.NewChatId();
        var chargeId = $"charge-{Guid.NewGuid():N}";
        var payment = TelegramUpdates.Message(TelegramUpdates.PrivateChat(DonorId))
            .WithSuccessfulPayment(50, $"donation:{chatId}", chargeId)
            .AsUpdate();

        using var response = await _app.SendUpdateAsync(BotName, payment);

        var notice = _app.Telegram.CallsTo(BotName, "sendMessage", AdminChatId)
            .Select(call => call.Parameters)
            .Single(parameters => ((string)parameters["text"]!).Contains(chargeId));
        var text = (string)notice["text"]!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((bool)notice["disable_notification"]!, Is.True);
            Assert.That(text, Does.Contain("50"));
            Assert.That(text, Does.Contain($"tg://user?id={DonorId}"));
            Assert.That(text, Does.Contain("Integration tests"));
            Assert.That(
                _app.Logs.GetSnapshot().Any(record =>
                    record.Message.Contains("donation", StringComparison.OrdinalIgnoreCase)
                    && record.Message.Contains(chargeId, StringComparison.Ordinal)),
                Is.True);
        }
    }

    [Test]
    public async Task DonatePress_WhileDonationsAreOff_IsRefusedAndNoLinkIsCreated()
    {
        await DonationsAre(false);
        var chatId = -TelegramUpdates.NewChatId();

        var (status, callbackId) = await PressDonate(chatId);

        var reply = _app.Telegram.CallsTo(BotName, "sendMessage", chatId).Single().Parameters;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((string)reply["text"]!, Is.EqualTo("Donations are not available."));
            Assert.That((string)reply["ephemeral_message_parameters"]!["callback_query_id"]!, Is.EqualTo(callbackId));
            Assert.That(
                _app.Telegram.CallsTo(BotName, "createInvoiceLink")
                    .Any(call => (string)call.Parameters["payload"]! == $"donation:{chatId}"),
                Is.False);
        }
    }

    [Test]
    public async Task PreCheckout_WhileDonationsAreOff_IsRefused()
    {
        await DonationsAre(false);

        var (status, queryId) = await SendPreCheckout(-TelegramUpdates.NewChatId());

        var answer = PreCheckoutAnswer(queryId);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((bool)answer["ok"]!, Is.False);
            Assert.That((string)answer["error_message"]!, Is.EqualTo("Donations are not available."));
        }
    }
}
