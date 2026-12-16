using System.Net;
using System.Text.Json.Nodes;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using TestBotConstants = TestBot.Constants;

namespace BotFarm.IntegrationTests.Bots.TestBot;

/// <summary>
/// Delivers the donation updates to TestBot's webhook in the running app: the Donate press in a group, number replies,
/// the pre-checkout query and the successful payment.
/// </summary>
[TestFixture]
public class DonationWebhookTests
{
    private const string BotName = TestBotConstants.Name;
    private const long DonorId = 777;
    private const long AdminChatId = 42;
    private const long AdministratorId = 888;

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

    private static JsonObject BotMessage(JsonObject chat, bool withInvoiceButton)
    {
        var botId = long.Parse(BotFarmAppFactory.TokenFor(BotName).Split(':')[0]);
        var message = TelegramUpdates.Message(chat, botId);

        return withInvoiceButton ? message.WithUrlButton("⭐ 10", "https://t.me/$invoice-10") : message;
    }

    [Test]
    public async Task NumberReply_ToTheDonationMessage_SendsOnlyTheReplierAPaymentButtonForThatAmount()
    {
        await DonationsAre(true);
        var chat = TelegramUpdates.GroupChat(-TelegramUpdates.NewChatId());
        var chatId = chat["id"]!.GetValue<long>();
        var update = TelegramUpdates.Message(chat, DonorId)
            .WithText("7")
            .WithEphemeralMessageId(11)
            .WithReplyTo(BotMessage(chat, withInvoiceButton: true))
            .AsUpdate();

        using var response = await _app.SendUpdateAsync(BotName, update);

        var reply = _app.Telegram.CallsTo(BotName, "sendMessage", chatId).Single().Parameters;
        var button = reply["reply_markup"]!["inline_keyboard"]![0]![0]!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((long)reply["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(DonorId));
            Assert.That((int)reply["reply_parameters"]!["ephemeral_message_id"]!, Is.EqualTo(11));
            Assert.That((string)button["text"]!, Is.EqualTo("⭐ Donate 7"));
            Assert.That(
                _app.Telegram.CallsTo(BotName, "createInvoiceLink")
                    .Count(call => (string)call.Parameters["payload"]! == $"donation:{chatId}"
                                   && (int)call.Parameters["prices"]![0]!["amount"]! == 7),
                Is.EqualTo(1));
        }
    }

    [Test]
    public async Task TextReply_ToTheDonationMessage_IsToldTheRange()
    {
        await DonationsAre(true);
        var chat = TelegramUpdates.GroupChat(-TelegramUpdates.NewChatId());
        var update = TelegramUpdates.Message(chat, DonorId)
            .WithText("abc")
            .WithEphemeralMessageId(12)
            .WithReplyTo(BotMessage(chat, withInvoiceButton: true))
            .AsUpdate();

        using var _ = await _app.SendUpdateAsync(BotName, update);

        var reply = _app.Telegram.CallsTo(BotName, "sendMessage", chat["id"]!.GetValue<long>()).Single().Parameters;
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)reply["text"]!, Is.EqualTo("Reply with a whole number of Stars from 1 to 10000."));
            Assert.That(reply["reply_markup"], Is.Null);
        }
    }

    [Test]
    public async Task NumberReply_ToAnotherBotMessage_GetsNoPaymentButton()
    {
        await DonationsAre(true);
        var chat = TelegramUpdates.GroupChat(-TelegramUpdates.NewChatId());
        var chatId = chat["id"]!.GetValue<long>();
        var update = TelegramUpdates.Message(chat, DonorId)
            .WithText("7")
            .WithEphemeralMessageId(13)
            .WithReplyTo(BotMessage(chat, withInvoiceButton: false))
            .AsUpdate();

        using var response = await _app.SendUpdateAsync(BotName, update);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(_app.Telegram.CallsTo(BotName, "sendMessage", chatId), Is.Empty);
            Assert.That(
                _app.Telegram.CallsTo(BotName, "createInvoiceLink")
                    .Any(call => (string)call.Parameters["payload"]! == $"donation:{chatId}"),
                Is.False);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Command_RepliedToABotMessage_ReachesTheBotsUpdateService(bool donationMessage)
    {
        await DonationsAre(true);
        var chat = TelegramUpdates.GroupChat(-TelegramUpdates.NewChatId());
        var chatId = chat["id"]!.GetValue<long>();
        (await _app.SendUpdateAsync(
            BotName,
            TelegramUpdates.Message(chat, DonorId).WithAnimation("donor-gif").AsUpdate())).Dispose();
        var command = $"{TestBotConstants.Commands.GetLastGif}@{FakeTelegramApi.UsernameOf(BotName)}";
        var update = TelegramUpdates.Message(chat, DonorId)
            .WithCommand(command)
            .WithEphemeralMessageId(14)
            .WithReplyTo(BotMessage(chat, withInvoiceButton: donationMessage))
            .AsUpdate();

        using var response = await _app.SendUpdateAsync(BotName, update);

        var replies = _app.Telegram.CallsTo(BotName, "sendAnimation", chatId);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(replies.Single().Parameters["animation"]!.GetValue<string>(), Is.EqualTo("donor-gif"));
            Assert.That(_app.Telegram.CallsTo(BotName, "createInvoiceLink").Any(call =>
                (string)call.Parameters["payload"]! == $"donation:{chatId}"), Is.False);
        }
    }

    [Test]
    public async Task NumberReply_InThePrivateChat_SendsAnOrdinaryMessageWithTheButton()
    {
        await DonationsAre(true);
        var userId = TelegramUpdates.NewChatId();
        var chat = TelegramUpdates.PrivateChat(userId);
        var update = TelegramUpdates.Message(chat)
            .WithText("7")
            .WithReplyTo(BotMessage(chat, withInvoiceButton: true))
            .AsUpdate();

        using var response = await _app.SendUpdateAsync(BotName, update);

        var reply = _app.Telegram.CallsTo(BotName, "sendMessage", userId).Single().Parameters;
        var button = reply["reply_markup"]!["inline_keyboard"]![0]![0]!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(reply["ephemeral_message_parameters"], Is.Null);
            Assert.That((string)button["text"]!, Is.EqualTo("⭐ Donate 7"));
            Assert.That(
                _app.Telegram.CallsTo(BotName, "createInvoiceLink")
                    .Count(call => (string)call.Parameters["payload"]! == $"donation:{userId}"
                                   && (int)call.Parameters["prices"]![0]!["amount"]! == 7),
                Is.EqualTo(1));
        }
    }

    [Test]
    public async Task NumberReply_WhileDonationsAreOff_SaysDonationsAreNotAvailable()
    {
        await DonationsAre(false);
        var chat = TelegramUpdates.GroupChat(-TelegramUpdates.NewChatId());
        var update = TelegramUpdates.Message(chat, DonorId)
            .WithText("7")
            .WithEphemeralMessageId(15)
            .AsUpdate();

        using var _ = await _app.SendUpdateAsync(BotName, update);

        var reply = _app.Telegram.CallsTo(BotName, "sendMessage", chat["id"]!.GetValue<long>()).Single().Parameters;
        Assert.That((string)reply["text"]!, Is.EqualTo("Donations are not available."));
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

    private sealed record DonationNotice(string ChargeId, JsonObject Message, string RefundData);

    // Sends the payment that makes the bot post the notice, and rebuilds the notice as Telegram delivers it back with a
    // button press: plain text with its Payment ID as a code entity.
    private async Task<DonationNotice> Donate(int amount = 50)
    {
        await DonationsAre(true);
        var chargeId = $"charge-{Guid.NewGuid():N}";
        var payment = TelegramUpdates.Message(TelegramUpdates.PrivateChat(DonorId))
            .WithSuccessfulPayment(amount, $"donation:{-TelegramUpdates.NewChatId()}", chargeId)
            .AsUpdate();
        (await _app.SendUpdateAsync(BotName, payment)).Dispose();

        var sent = _app.Telegram.CallsTo(BotName, "sendMessage", AdminChatId)
            .Select(call => call.Parameters)
            .Single(parameters => ((string)parameters["text"]!).Contains(chargeId));
        var button = sent["reply_markup"]!["inline_keyboard"]![0]![0]!;
        var text = $"⭐ Donation of {amount} ⭐ from Tester in Integration tests.\nPayment ID: {chargeId}";
        var message = TelegramUpdates.Message(TelegramUpdates.GroupChat(AdminChatId), BotIdOf(BotName))
            .WithText(text)
            .WithEntity("code", text.IndexOf(chargeId, StringComparison.Ordinal), chargeId.Length);

        return new DonationNotice(chargeId, message, (string)button["callback_data"]!);
    }

    private static long BotIdOf(string botName) => long.Parse(BotFarmAppFactory.TokenFor(botName).Split(':')[0]);

    private async Task<HttpStatusCode> PressOnNotice(DonationNotice notice, string callbackData, long? chatId = null)
    {
        var message = chatId is null
            ? notice.Message
            : TelegramUpdates.Message(TelegramUpdates.GroupChat(chatId.Value), BotIdOf(BotName))
                .WithText((string)notice.Message["text"]!);
        using var response = await _app.SendUpdateAsync(
            BotName, TelegramUpdates.CallbackQuery(message, callbackData, pressedByUserId: AdministratorId));

        return response.StatusCode;
    }

    private IReadOnlyList<JsonObject> KeyboardEdits(DonationNotice notice) =>
        _app.Telegram.CallsTo(BotName, "editMessageReplyMarkup", AdminChatId)
            .Select(call => call.Parameters)
            .Where(parameters => (int)parameters["message_id"]! == (int)notice.Message["message_id"]!)
            .ToList();

    private IReadOnlyList<JsonObject> RefundsOf(DonationNotice notice) =>
        _app.Telegram.CallsTo(BotName, "refundStarPayment")
            .Select(call => call.Parameters)
            .Where(parameters => (string)parameters["telegram_payment_charge_id"]! == notice.ChargeId)
            .ToList();

    private static IEnumerable<string> CallbackData(JsonObject edit) =>
        edit["reply_markup"]!["inline_keyboard"]!.AsArray()
            .SelectMany(row => row!.AsArray())
            .Select(button => (string)button!["callback_data"]!);

    [Test]
    public async Task SuccessfulPayment_GivesTheNoticeARefundButtonForTheDonorAndAmount()
    {
        var notice = await Donate(amount: 25);

        Assert.That(notice.RefundData, Is.EqualTo($"pay-refund:{DonorId}:25"));
    }

    [Test]
    public async Task RefundPress_AsksForConfirmationWithoutRefundingAndCancelRestoresTheButton()
    {
        var notice = await Donate();

        var refundStatus = await PressOnNotice(notice, notice.RefundData);
        var afterRefund = KeyboardEdits(notice).Single();
        var cancelStatus = await PressOnNotice(notice, $"pay-refund-no:{DonorId}:50");
        var afterCancel = KeyboardEdits(notice).Last();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refundStatus, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(cancelStatus, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(CallbackData(afterRefund), Is.EqualTo(new[]
            {
                $"pay-refund-yes:{DonorId}:50", $"pay-refund-no:{DonorId}:50"
            }));
            Assert.That(CallbackData(afterCancel), Is.EqualTo(new[] { notice.RefundData }));
            Assert.That(RefundsOf(notice), Is.Empty);
        }
    }

    [Test]
    public async Task ConfirmedRefund_RefundsTheDonorNamesTheAdministratorAndLogsIt()
    {
        var notice = await Donate();

        var status = await PressOnNotice(notice, $"pay-refund-yes:{DonorId}:50");

        var refund = RefundsOf(notice).Single();
        var edit = _app.Telegram.CallsTo(BotName, "editMessageText", AdminChatId)
            .Select(call => call.Parameters)
            .Single(parameters => ((string)parameters["text"]!).Contains(notice.ChargeId));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((long)refund["user_id"]!, Is.EqualTo(DonorId));
            Assert.That((string)edit["text"]!, Does.StartWith((string)notice.Message["text"]!).And.EndWith("Refunded by Tester."));
            Assert.That(edit["reply_markup"], Is.Null);
            Assert.That(
                _app.Logs.GetSnapshot().Any(record =>
                    record.Message.Contains("refunded", StringComparison.OrdinalIgnoreCase)
                    && record.Message.Contains(notice.ChargeId, StringComparison.Ordinal)),
                Is.True);
        }
    }

    [Test]
    public async Task RefundRefusedByTelegram_RepliesWithTheFailureAndRestoresTheButton()
    {
        var notice = await Donate();
        _app.Telegram.Refuse(
            "refundStarPayment",
            parameters => (string)parameters["telegram_payment_charge_id"]! == notice.ChargeId,
            "Bad Request: not enough Stars");

        await PressOnNotice(notice, $"pay-refund-yes:{DonorId}:50");

        var reply = _app.Telegram.CallsTo(BotName, "sendMessage", AdminChatId)
            .Select(call => call.Parameters)
            .Single(parameters => ((string)parameters["text"]!).StartsWith("Refund failed", StringComparison.Ordinal)
                                  && (int?)parameters["reply_parameters"]?["message_id"] == (int)notice.Message["message_id"]!);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)reply["text"]!, Is.EqualTo("Refund failed: Bad Request: not enough Stars"));
            Assert.That(CallbackData(KeyboardEdits(notice).Single()), Is.EqualTo(new[] { notice.RefundData }));
            Assert.That(
                _app.Telegram.CallsTo(BotName, "editMessageText", AdminChatId)
                    .Any(call => ((string)call.Parameters["text"]!).Contains(notice.ChargeId)),
                Is.False);
        }
    }

    [Test]
    public async Task RefundOfAnAlreadyRefundedDonation_MarksTheNoticeRefundedWithoutAButton()
    {
        var notice = await Donate();
        _app.Telegram.Refuse(
            "refundStarPayment",
            parameters => (string)parameters["telegram_payment_charge_id"]! == notice.ChargeId,
            "Bad Request: CHARGE_ALREADY_REFUNDED");

        await PressOnNotice(notice, $"pay-refund-yes:{DonorId}:50");

        var edit = _app.Telegram.CallsTo(BotName, "editMessageText", AdminChatId)
            .Select(call => call.Parameters)
            .Single(parameters => ((string)parameters["text"]!).Contains(notice.ChargeId));
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)edit["text"]!, Does.EndWith("Already refunded."));
            Assert.That(edit["reply_markup"], Is.Null);
            Assert.That(KeyboardEdits(notice), Is.Empty);
        }
    }

    [Test]
    public async Task RefundPressFromAnotherChat_RefundsNothing()
    {
        var notice = await Donate();

        var status = await PressOnNotice(notice, $"pay-refund-yes:{DonorId}:50", chatId: -TelegramUpdates.NewChatId());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(RefundsOf(notice), Is.Empty);
        }
    }
}
