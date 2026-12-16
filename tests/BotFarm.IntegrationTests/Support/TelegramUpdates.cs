using System.Text.Json.Nodes;

namespace BotFarm.IntegrationTests.Support;

/// <summary>
/// Builds Telegram updates in the JSON form Telegram posts to a bot's webhook.
/// </summary>
/// <example>
/// <code>
/// var update = TelegramUpdates.Message(TelegramUpdates.PrivateChat(chatId)).WithCommand("/start").AsUpdate();
/// </code>
/// </example>
public static class TelegramUpdates
{
    private static int _lastUpdateId;
    private static long _lastChatId;

    /// <summary>
    /// An update ID no other update in the test run has.
    /// </summary>
    public static int NewUpdateId() => Interlocked.Increment(ref _lastUpdateId);

    /// <summary>
    /// A positive chat ID no other chat in the test run has. A private chat has its user's ID.
    /// </summary>
    public static long NewChatId() => 1_000_000 + Interlocked.Increment(ref _lastChatId);

    /// <summary>
    /// A private chat with the user <paramref name="userId"/>.
    /// </summary>
    public static JsonObject PrivateChat(long userId)
    {
        return new JsonObject { ["id"] = userId, ["type"] = "private", ["first_name"] = "Tester" };
    }

    /// <summary>
    /// A supergroup with the ID <paramref name="chatId"/>, which is negative for groups.
    /// </summary>
    public static JsonObject GroupChat(long chatId)
    {
        return new JsonObject { ["id"] = chatId, ["type"] = "supergroup", ["title"] = "Integration tests" };
    }

    /// <summary>
    /// A message in <paramref name="chat"/> from the user <paramref name="fromUserId"/>; in a private chat the sender
    /// is the chat's user unless given.
    /// </summary>
    public static JsonObject Message(JsonObject chat, long? fromUserId = null)
    {
        var senderId = fromUserId ?? (chat["type"]?.GetValue<string>() == "private" ? chat["id"]!.GetValue<long>() : 777);

        return new JsonObject
        {
            ["message_id"] = NewUpdateId(),
            ["date"] = 1_767_225_600,
            ["chat"] = chat.DeepClone(),
            ["from"] = new JsonObject { ["id"] = senderId, ["is_bot"] = false, ["first_name"] = "Tester" }
        };
    }

    /// <summary>
    /// Makes <paramref name="message"/> one an anonymous group administrator sent: Telegram names the group as its
    /// sender chat and a shared account as its sender.
    /// </summary>
    public static JsonObject FromAnonymousAdministrator(this JsonObject message)
    {
        message["sender_chat"] = message["chat"]!.DeepClone();
        message["from"] = new JsonObject { ["id"] = 1_087_968_824, ["is_bot"] = true, ["first_name"] = "Group" };

        return message;
    }

    /// <summary>
    /// Makes <paramref name="message"/> one a group member posted as the channel <paramref name="channelId"/>: Telegram
    /// names the channel as its sender chat and a shared account as its sender.
    /// </summary>
    public static JsonObject FromChannel(this JsonObject message, long channelId)
    {
        message["sender_chat"] = new JsonObject { ["id"] = channelId, ["type"] = "channel", ["title"] = "Channel" };
        message["from"] = new JsonObject { ["id"] = 136_817_688, ["is_bot"] = true, ["first_name"] = "Channel" };

        return message;
    }

    /// <summary>
    /// Makes <paramref name="message"/> a bot command, such as <c>/start</c> or <c>/start@some_bot</c>.
    /// </summary>
    public static JsonObject WithCommand(this JsonObject message, string command)
    {
        message["text"] = command;
        message["entities"] = new JsonArray(new JsonObject
        {
            ["type"] = "bot_command",
            ["offset"] = 0,
            ["length"] = command.Length
        });

        return message;
    }

    /// <summary>
    /// Makes <paramref name="message"/> carry the GIF <paramref name="fileId"/>.
    /// </summary>
    public static JsonObject WithAnimation(this JsonObject message, string fileId)
    {
        message["animation"] = new JsonObject
        {
            ["file_id"] = fileId,
            ["file_unique_id"] = $"unique-{fileId}",
            ["width"] = 320,
            ["height"] = 240,
            ["duration"] = 2
        };

        return message;
    }

    /// <summary>
    /// Gives <paramref name="message"/> the plain text <paramref name="text"/>.
    /// </summary>
    public static JsonObject WithText(this JsonObject message, string text)
    {
        message["text"] = text;
        return message;
    }

    /// <summary>
    /// Makes <paramref name="message"/> an ephemeral message, which only the bot and its sender see, with the ID
    /// <paramref name="ephemeralMessageId"/>.
    /// </summary>
    public static JsonObject WithEphemeralMessageId(this JsonObject message, int ephemeralMessageId)
    {
        message["ephemeral_message_id"] = ephemeralMessageId;
        return message;
    }

    /// <summary>
    /// Makes <paramref name="message"/> a reply to <paramref name="repliedTo"/>.
    /// </summary>
    public static JsonObject WithReplyTo(this JsonObject message, JsonObject repliedTo)
    {
        message["reply_to_message"] = repliedTo.DeepClone();
        return message;
    }

    /// <summary>
    /// Gives <paramref name="message"/> one inline keyboard button that opens <paramref name="url"/>.
    /// </summary>
    public static JsonObject WithUrlButton(this JsonObject message, string text, string url)
    {
        message["reply_markup"] = new JsonObject
        {
            ["inline_keyboard"] = new JsonArray(new JsonArray(new JsonObject { ["text"] = text, ["url"] = url }))
        };

        return message;
    }

    /// <summary>
    /// Marks the part of the text of <paramref name="message"/> from <paramref name="offset"/> for
    /// <paramref name="length"/> characters as an entity of the Bot API type <paramref name="type"/>, such as
    /// <c>code</c>.
    /// </summary>
    public static JsonObject WithEntity(this JsonObject message, string type, int offset, int length)
    {
        var entities = message["entities"] as JsonArray ?? [];
        entities.Add(new JsonObject { ["type"] = type, ["offset"] = offset, ["length"] = length });
        message["entities"] = entities;

        return message;
    }

    /// <summary>
    /// An update with a press of the inline button carrying <paramref name="data"/> under <paramref name="message"/>,
    /// by the message's sender unless <paramref name="pressedByUserId"/> is given.
    /// </summary>
    public static JsonObject CallbackQuery(JsonObject message, string data, long? pressedByUserId = null)
    {
        return new JsonObject
        {
            ["update_id"] = NewUpdateId(),
            ["callback_query"] = new JsonObject
            {
                ["id"] = $"callback-{NewUpdateId()}",
                ["from"] = pressedByUserId is { } userId
                    ? new JsonObject { ["id"] = userId, ["is_bot"] = false, ["first_name"] = "Tester" }
                    : message["from"]!.DeepClone(),
                ["chat_instance"] = "integration-tests",
                ["message"] = message.DeepClone(),
                ["data"] = data
            }
        };
    }

    /// <summary>
    /// Makes <paramref name="message"/> the receipt of a Stars payment with the invoice payload
    /// <paramref name="payload"/>.
    /// </summary>
    public static JsonObject WithSuccessfulPayment(
        this JsonObject message,
        int amount,
        string payload,
        string chargeId)
    {
        message["successful_payment"] = new JsonObject
        {
            ["currency"] = "XTR",
            ["total_amount"] = amount,
            ["invoice_payload"] = payload,
            ["telegram_payment_charge_id"] = chargeId,
            ["provider_payment_charge_id"] = string.Empty
        };

        return message;
    }

    /// <summary>
    /// An update with the pre-checkout query <paramref name="queryId"/>, in which the user <paramref name="fromUserId"/>
    /// is about to pay <paramref name="amount"/> Stars for an invoice with the payload <paramref name="payload"/>.
    /// </summary>
    public static JsonObject PreCheckoutQuery(long fromUserId, string queryId, int amount, string payload)
    {
        return new JsonObject
        {
            ["update_id"] = NewUpdateId(),
            ["pre_checkout_query"] = new JsonObject
            {
                ["id"] = queryId,
                ["from"] = new JsonObject { ["id"] = fromUserId, ["is_bot"] = false, ["first_name"] = "Tester" },
                ["currency"] = "XTR",
                ["total_amount"] = amount,
                ["invoice_payload"] = payload
            }
        };
    }

    /// <summary>
    /// Wraps <paramref name="message"/> in an update, with a new update ID unless given.
    /// </summary>
    public static JsonObject AsUpdate(this JsonObject message, int? updateId = null)
    {
        return new JsonObject { ["update_id"] = updateId ?? NewUpdateId(), ["message"] = message };
    }
}
