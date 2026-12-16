using System.Text.Json.Nodes;
using BotFarm.Core.Payments;
using BotFarm.TestKit;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace BotFarm.Core.UnitTests.Payments;

[TestFixture]
public class PaymentRepliesTests
{
    private const long ChatId = -100500;
    private const long UserId = 67890;
    private const string Token = "123456:TEST-TOKEN";

    private List<JsonObject> _sent = null!;
    private TelegramBotClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _sent = [];
        var handler = new FakeHttpMessageHandler(request =>
        {
            _sent.Add(JsonNode.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!.AsObject());
            return FakeHttpMessageHandler.JsonResponse(
                """{"ok":true,"result":{"message_id":1,"date":1700000000,"chat":{"id":1,"type":"private"}}}""");
        });
        _client = new TelegramBotClient(new TelegramBotClientOptions(Token), new HttpClient(handler));
    }

    private static Message CreateMessage(ChatType chatType, int? ephemeralMessageId = null, long? senderChatId = null)
    {
        var message = TelegramMessageFactory.CreateMessage(
            chatType == ChatType.Private ? UserId : ChatId, UserId, chatType: chatType);
        message.EphemeralMessageId = ephemeralMessageId;
        if (senderChatId is { } id)
        {
            message.SenderChat = new Chat { Id = id, Type = ChatType.Channel };
        }

        return message;
    }

    private static InlineKeyboardMarkup Keyboard() =>
        new(InlineKeyboardButton.WithUrl("Pay", "https://t.me/$invoice"));

    [Test]
    public async Task SendToSenderAsync_InAGroup_SendsAnEphemeralMessageToTheSender()
    {
        await PaymentReplies.SendToSenderAsync(_client, CreateMessage(ChatType.Supergroup), "Hello");

        var request = _sent.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)request["chat_id"]!, Is.EqualTo(ChatId));
            Assert.That((string)request["text"]!, Is.EqualTo("Hello"));
            Assert.That((long)request["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
            Assert.That(request["reply_parameters"], Is.Null);
        }
    }

    [Test]
    public async Task SendToSenderAsync_AnsweringAnEphemeralMessage_RepliesToItEphemerally()
    {
        await PaymentReplies.SendToSenderAsync(_client, CreateMessage(ChatType.Supergroup, ephemeralMessageId: 42), "Hello");

        var request = _sent.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)request["reply_parameters"]!["ephemeral_message_id"]!, Is.EqualTo(42));
            Assert.That((long)request["ephemeral_message_parameters"]!["receiver_user_id"]!, Is.EqualTo(UserId));
        }
    }

    [Test]
    public async Task SendToSenderAsync_InAPrivateChat_SendsAnOrdinaryMessage()
    {
        await PaymentReplies.SendToSenderAsync(_client, CreateMessage(ChatType.Private), "Hello", Keyboard());

        var request = _sent.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)request["chat_id"]!, Is.EqualTo(UserId));
            Assert.That((string)request["text"]!, Is.EqualTo("Hello"));
            Assert.That(request["ephemeral_message_parameters"], Is.Null);
            Assert.That(request["reply_parameters"], Is.Null);
            Assert.That((string)request["reply_markup"]!["inline_keyboard"]![0]![0]!["url"]!,
                Is.EqualTo("https://t.me/$invoice"));
        }
    }

    [Test]
    public async Task SendToSenderAsync_WithAKeyboard_AttachesItToTheEphemeralMessage()
    {
        await PaymentReplies.SendToSenderAsync(_client, CreateMessage(ChatType.Group), "Hello", Keyboard());

        Assert.That((string)_sent.Single()["reply_markup"]!["inline_keyboard"]![0]![0]!["text"]!, Is.EqualTo("Pay"));
    }

    [Test]
    public async Task SendToSenderAsync_ForAnAnonymousAdministrator_SendsAnOrdinaryGroupMessage()
    {
        await PaymentReplies.SendToSenderAsync(
            _client, CreateMessage(ChatType.Supergroup, ephemeralMessageId: 42, senderChatId: ChatId), "Hello", Keyboard());

        var request = _sent.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)request["chat_id"]!, Is.EqualTo(ChatId));
            Assert.That((string)request["text"]!, Is.EqualTo("Hello"));
            Assert.That(request["ephemeral_message_parameters"], Is.Null);
            Assert.That(request["reply_parameters"], Is.Null);
            Assert.That((string)request["reply_markup"]!["inline_keyboard"]![0]![0]!["text"]!, Is.EqualTo("Pay"));
        }
    }

    [Test]
    public async Task SendToSenderAsync_ForAMemberPostingAsAChannel_SendsAnOrdinaryGroupMessage()
    {
        var message = CreateMessage(ChatType.Supergroup, senderChatId: -200);
        message.From = new User { Id = 136817688, IsBot = true, FirstName = "Channel" };

        await PaymentReplies.SendToSenderAsync(_client, message, "Hello");

        var request = _sent.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)request["chat_id"]!, Is.EqualTo(ChatId));
            Assert.That(request["ephemeral_message_parameters"], Is.Null);
            Assert.That(request["reply_parameters"], Is.Null);
        }
    }

    [Test]
    public async Task SendToPresserAsync_InAGroup_SendsAnEphemeralReplyToTheCallback()
    {
        await PaymentReplies.SendToPresserAsync(_client, "callback-1", CreateMessage(ChatType.Supergroup), "Hello");

        var request = _sent.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)request["chat_id"]!, Is.EqualTo(ChatId));
            Assert.That((string)request["ephemeral_message_parameters"]!["callback_query_id"]!, Is.EqualTo("callback-1"));
            Assert.That(request["ephemeral_message_parameters"]!["receiver_user_id"], Is.Null);
            Assert.That(request["reply_parameters"], Is.Null);
        }
    }

    [Test]
    public async Task SendToPresserAsync_FromAnEphemeralMessage_RepliesByTheCallbackWithoutReplyParameters()
    {
        await PaymentReplies.SendToPresserAsync(
            _client, "callback-1", CreateMessage(ChatType.Supergroup, ephemeralMessageId: 42), "Hello", Keyboard());

        var request = _sent.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(request["reply_parameters"], Is.Null);
            Assert.That((string)request["ephemeral_message_parameters"]!["callback_query_id"]!, Is.EqualTo("callback-1"));
        }
    }

    [Test]
    public async Task SendToPresserAsync_InAPrivateChat_SendsAnOrdinaryMessage()
    {
        await PaymentReplies.SendToPresserAsync(_client, "callback-1", CreateMessage(ChatType.Private), "Hello");

        var request = _sent.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((long)request["chat_id"]!, Is.EqualTo(UserId));
            Assert.That(request["ephemeral_message_parameters"], Is.Null);
            Assert.That(request["reply_parameters"], Is.Null);
        }
    }
}
