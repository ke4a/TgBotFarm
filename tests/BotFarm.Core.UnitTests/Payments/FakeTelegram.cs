using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;
using BotFarm.TestKit;
using Telegram.Bot;

namespace BotFarm.Core.UnitTests.Payments;

/// <summary>
/// A <see cref="TelegramBotClient"/> whose requests are recorded and answered here, with a default answer per Bot API
/// method that a test can replace.
/// </summary>
internal sealed class FakeTelegram
{
    private const string Token = "123456:TEST-TOKEN";

    private readonly ConcurrentQueue<TelegramCall> _calls = new();
    private readonly ConcurrentDictionary<string, Func<JsonObject, HttpResponseMessage?>> _responders = new(StringComparer.Ordinal);

    public FakeTelegram()
    {
        Client = new TelegramBotClient(
            new TelegramBotClientOptions(Token),
            new HttpClient(new FakeHttpMessageHandler(Handle)));
    }

    public TelegramBotClient Client { get; }

    /// <summary>
    /// Every request made so far, in order.
    /// </summary>
    public IReadOnlyList<TelegramCall> Calls => _calls.ToArray();

    /// <summary>
    /// The requests made to the Bot API method <paramref name="method"/>, such as <c>sendMessage</c>.
    /// </summary>
    public IReadOnlyList<JsonObject> CallsTo(string method) =>
        _calls.Where(call => call.Method == method).Select(call => call.Parameters).ToArray();

    /// <summary>
    /// Makes Telegram refuse <paramref name="method"/> with <paramref name="description"/>, only for the requests that
    /// satisfy <paramref name="when"/> when it is given.
    /// </summary>
    public void Refuse(string method, string description = "Bad Request: refused", Func<JsonObject, bool>? when = null)
    {
        _responders[method] = parameters => when is null || when(parameters)
            ? new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent(
                    new JsonObject { ["ok"] = false, ["error_code"] = 400, ["description"] = description }.ToJsonString(),
                    System.Text.Encoding.UTF8,
                    "application/json")
            }
            : null;
    }

    /// <summary>
    /// Makes <paramref name="method"/> answer with the result <paramref name="result"/>.
    /// </summary>
    public void Respond(string method, Func<JsonObject, JsonNode?> result)
    {
        _responders[method] = parameters => FakeHttpMessageHandler.JsonResponse(
            new JsonObject { ["ok"] = true, ["result"] = result(parameters) }.ToJsonString());
    }

    /// <summary>
    /// Makes <c>getChat</c> answer with a private chat, which has no title.
    /// </summary>
    public void AnswerGetChatWithAPrivateChat()
    {
        Respond("getChat", parameters => new JsonObject
        {
            ["id"] = parameters["chat_id"]!.DeepClone(),
            ["type"] = "private",
            ["first_name"] = "Ann",
            ["accent_color_id"] = 0,
            ["max_reaction_count"] = 0
        });
    }

    private HttpResponseMessage Handle(HttpRequestMessage request)
    {
        var method = request.RequestUri!.Segments[^1];
        var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
        var parameters = string.IsNullOrEmpty(body) ? new JsonObject() : JsonNode.Parse(body)!.AsObject();
        _calls.Enqueue(new TelegramCall(method, parameters));

        return (_responders.TryGetValue(method, out var responder) ? responder(parameters) : null)
               ?? FakeHttpMessageHandler.JsonResponse(DefaultAnswer(method, parameters));
    }

    private static string DefaultAnswer(string method, JsonObject parameters)
    {
        JsonNode result = method switch
        {
            "createInvoiceLink" =>
                $"https://t.me/$invoice-{parameters["prices"]![0]!["amount"]}",
            "getChat" => new JsonObject
            {
                ["id"] = parameters["chat_id"]!.DeepClone(),
                ["type"] = "supergroup",
                ["title"] = "Donors",
                ["accent_color_id"] = 0,
                ["max_reaction_count"] = 0
            },
            _ when method.StartsWith("send", StringComparison.Ordinal)
                   || method.StartsWith("edit", StringComparison.Ordinal) => new JsonObject
            {
                ["message_id"] = 1,
                ["date"] = 1700000000,
                ["chat"] = new JsonObject { ["id"] = parameters["chat_id"]!.DeepClone(), ["type"] = "supergroup" }
            },
            _ => true
        };

        return new JsonObject { ["ok"] = true, ["result"] = result }.ToJsonString();
    }
}

/// <summary>
/// One Bot API request: the method name and its JSON parameters.
/// </summary>
internal sealed record TelegramCall(string Method, JsonObject Parameters);
