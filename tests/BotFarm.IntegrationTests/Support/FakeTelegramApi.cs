using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using BotFarm.Core.Abstractions;
using Microsoft.AspNetCore.WebUtilities;
using Telegram.Bot;
using ContentDispositionHeaderValue = System.Net.Http.Headers.ContentDispositionHeaderValue;

namespace BotFarm.IntegrationTests.Support;

/// <summary>
/// Stands in for the Telegram Bot API: creates bot clients whose requests are recorded and answered here. Keeps a
/// profile per bot, so profile changes can be read back.
/// </summary>
public sealed class FakeTelegramApi : ITelegramBotClientFactory
{
    private readonly ConcurrentDictionary<string, FakeBot> _botsByToken = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<TelegramApiCall> _calls = new();
    private readonly ConcurrentDictionary<string, byte[]> _files = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<Refusal> _refusals = new();

    /// <summary>
    /// Every Bot API call made so far by any bot, in the order they were made.
    /// </summary>
    public IReadOnlyList<TelegramApiCall> Calls => _calls.ToArray();

    /// <summary>
    /// Adds the bot that signs its requests with <paramref name="token"/>, whose Telegram user ID is the number before
    /// the token's colon. Its profile has only a name, the bot's.
    /// </summary>
    public void AddBot(string botName, string token)
    {
        var userId = long.Parse(token[..token.IndexOf(':')]);
        _botsByToken[token] = new FakeBot(botName, userId, UsernameOf(botName));
    }

    /// <summary>
    /// Adds a file the bots can fetch with <c>getFile</c> and then download, such as a photo sent in a message.
    /// </summary>
    public void AddFile(string fileId, byte[] content)
    {
        _files[fileId] = content;
    }

    /// <summary>
    /// Makes Telegram refuse every later call to <paramref name="method"/> whose parameters satisfy
    /// <paramref name="when"/>, with a 400 error that says <paramref name="description"/>.
    /// </summary>
    public void Refuse(string method, Func<JsonObject, bool> when, string description)
    {
        _refusals.Enqueue(new Refusal(method, when, description));
    }

    /// <summary>
    /// The Telegram username <c>getMe</c> returns for the bot, such as <c>testbot_bot</c> for TestBot.
    /// </summary>
    public static string UsernameOf(string botName) => $"{botName.ToLowerInvariant()}_bot";

    /// <inheritdoc />
    public TelegramBotClient Create(string token)
    {
        if (!_botsByToken.ContainsKey(token))
        {
            throw new InvalidOperationException("The app asked for a bot client with a token the test did not set.");
        }

        return new TelegramBotClient(new TelegramBotClientOptions(token), new HttpClient(new Handler(this, token)));
    }

    /// <summary>
    /// The calls <paramref name="botName"/> made to the Bot API method <paramref name="method"/>, such as
    /// <c>sendMessage</c>, optionally only those for the chat <paramref name="chatId"/>.
    /// </summary>
    public IReadOnlyList<TelegramApiCall> CallsTo(string botName, string method, long? chatId = null)
    {
        return Calls
            .Where(call => call.BotName == botName
                           && call.Method == method
                           && (chatId == null || call.ChatId == chatId))
            .ToList();
    }

    private string Answer(FakeBot bot, string method, JsonObject parameters)
    {
        if (ProfileTextFields.TryGetValue(method, out var textField))
        {
            var languageCode = parameters["language_code"]?.GetValue<string>() ?? string.Empty;
            if (method.StartsWith("get", StringComparison.Ordinal))
            {
                // A language without a text of its own has an empty one.
                var text = bot.ProfileTexts.GetValueOrDefault((textField, languageCode), string.Empty);
                return Ok(new JsonObject { [textField] = text });
            }

            var value = parameters[textField]?.GetValue<string>() ?? string.Empty;
            if (value.Length == 0)
            {
                // An empty text removes the one the language has of its own.
                bot.ProfileTexts.TryRemove((textField, languageCode), out _);
            }
            else
            {
                bot.ProfileTexts[(textField, languageCode)] = value;
            }

            return Ok(true);
        }

        if (method == "getUserProfilePhotos")
        {
            var photos = new JsonArray();
            if (parameters["user_id"]?.GetValue<long>() == bot.UserId
                && bot.PhotoFileId is { } photoFileId
                && _files.TryGetValue(photoFileId, out var photo))
            {
                photos.Add(new JsonArray(new JsonObject
                {
                    ["file_id"] = photoFileId,
                    ["file_unique_id"] = $"unique-{photoFileId}",
                    ["width"] = ProfilePhotoWidth,
                    ["height"] = ProfilePhotoWidth,
                    ["file_size"] = photo.Length
                }));
            }

            return Ok(new JsonObject { ["total_count"] = photos.Count, ["photos"] = photos });
        }

        if (method == "setMySettings")
        {
            // A setting the request does not carry stays as it is.
            foreach (var setting in bot.Settings.Keys)
            {
                if (parameters[setting] is JsonValue value)
                {
                    bot.Settings[setting] = value.GetValue<bool>();
                }
            }

            return Ok(true);
        }

        if (method == "removeMyProfilePhoto")
        {
            RemoveProfilePhoto(bot);
            return Ok(true);
        }

        if (method == "getFile")
        {
            var fileId = parameters["file_id"]!.GetValue<string>();
            if (!_files.TryGetValue(fileId, out var content))
            {
                return new JsonObject
                {
                    ["ok"] = false,
                    ["error_code"] = 400,
                    ["description"] = "Bad Request: invalid file_id"
                }.ToJsonString();
            }

            return new JsonObject
            {
                ["ok"] = true,
                ["result"] = new JsonObject
                {
                    ["file_id"] = fileId,
                    ["file_unique_id"] = $"unique-{fileId}",
                    ["file_size"] = content.Length,
                    ["file_path"] = $"{FilePathPrefix}{fileId}"
                }
            }.ToJsonString();
        }

        JsonNode result = method switch
        {
            "getMe" => new JsonObject
            {
                ["id"] = bot.UserId,
                ["is_bot"] = true,
                ["first_name"] = bot.Name,
                ["username"] = bot.Username,
                ["can_join_groups"] = bot.Settings["can_join_groups"],
                ["can_read_all_group_messages"] = bot.Settings["can_read_all_group_messages"],
                ["supports_inline_queries"] = bot.Settings["supports_inline_queries"]
            },
            "getWebhookInfo" => new JsonObject
            {
                ["url"] = string.Empty,
                ["has_custom_certificate"] = false,
                ["pending_update_count"] = 0
            },
            "createInvoiceLink" => $"https://t.me/$invoice-{parameters["prices"]?[0]?["amount"]}",
            "getChat" => new JsonObject
            {
                ["id"] = parameters["chat_id"]?.DeepClone(),
                ["type"] = "supergroup",
                ["title"] = "Integration tests",
                ["accent_color_id"] = 0,
                ["max_reaction_count"] = 0
            },
            // No user is an administrator of any group.
            "getChatAdministrators" => new JsonArray(),
            "getChatMember" => new JsonObject
            {
                ["status"] = "member",
                ["user"] = new JsonObject
                {
                    ["id"] = parameters["user_id"]?.DeepClone(),
                    ["is_bot"] = false,
                    ["first_name"] = "Tester"
                }
            },
            // Sending, and editing a message the bot sent, return the message.
            _ when method.StartsWith("send", StringComparison.Ordinal)
                   || method.StartsWith("edit", StringComparison.Ordinal) => new JsonObject
            {
                ["message_id"] = 1,
                ["date"] = 0,
                ["chat"] = new JsonObject
                {
                    ["id"] = parameters["chat_id"]?.DeepClone(),
                    ["type"] = "private"
                }
            },
            _ => true
        };

        return Ok(result);
    }

    private static string Ok(JsonNode result)
    {
        return new JsonObject { ["ok"] = true, ["result"] = result }.ToJsonString();
    }

    // Fetching the photo it replaces fails from then on.
    private void SetProfilePhoto(FakeBot bot, byte[] content)
    {
        RemoveProfilePhoto(bot);
        var fileId = $"profile-photo-{bot.UserId}-{Interlocked.Increment(ref _profilePhotoCount)}";
        _files[fileId] = content;
        bot.PhotoFileId = fileId;
    }

    private void RemoveProfilePhoto(FakeBot bot)
    {
        if (Interlocked.Exchange(ref bot.PhotoFileId, null) is { } fileId)
        {
            _files.TryRemove(fileId, out _);
        }
    }

    // Each Bot API method with the name its text has in the method's parameters and result.
    private static readonly Dictionary<string, string> ProfileTextFields = new(StringComparer.Ordinal)
    {
        ["getMyName"] = "name",
        ["setMyName"] = "name",
        ["getMyShortDescription"] = "short_description",
        ["setMyShortDescription"] = "short_description",
        ["getMyDescription"] = "description",
        ["setMyDescription"] = "description"
    };

    private const int ProfilePhotoWidth = 160;

    private int _profilePhotoCount;

    // Starts the file path getFile returns; the rest is the file ID.
    private const string FilePathPrefix = "file-";

    private sealed record Refusal(string Method, Func<JsonObject, bool> When, string Description);

    private sealed class FakeBot
    {
        /// <summary>
        /// The file ID of the bot's profile photo; <see langword="null"/> when it has none.
        /// </summary>
        public string? PhotoFileId;

        public FakeBot(string name, long userId, string username)
        {
            Name = name;
            UserId = userId;
            Username = username;
            ProfileTexts[("name", string.Empty)] = name;
        }

        public string Name { get; }

        public long UserId { get; }

        public string Username { get; }

        /// <summary>
        /// The profile texts by their Bot API name and language code. The code is empty for the default entry.
        /// </summary>
        public ConcurrentDictionary<(string Field, string LanguageCode), string> ProfileTexts { get; } = new();

        /// <summary>
        /// The behaviour settings by their Bot API name.
        /// </summary>
        public ConcurrentDictionary<string, bool> Settings { get; } = new(StringComparer.Ordinal)
        {
            ["can_join_groups"] = true,
            ["can_read_all_group_messages"] = false,
            ["supports_inline_queries"] = false
        };
    }

    private sealed class Handler(FakeTelegramApi api, string token) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var bot = api._botsByToken[token];

            // File downloads go to /file/bot<token>/<file path>.
            if (request.RequestUri!.AbsolutePath.StartsWith("/file/", StringComparison.Ordinal))
            {
                var fileId = request.RequestUri.Segments[^1][FilePathPrefix.Length..];
                return api._files.TryGetValue(fileId, out var file)
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file) }
                    : new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            // Bot API requests go to /bot<token>/<method>.
            var method = request.RequestUri!.Segments[^1];
            JsonObject parameters;
            if (request.Content?.Headers.ContentType?.MediaType == "multipart/form-data")
            {
                (parameters, var file) = await ReadFormAsync(request.Content, cancellationToken);
                if (method == "setMyProfilePhoto" && file is not null)
                {
                    api.SetProfilePhoto(bot, file);
                }
            }
            else
            {
                var content = request.Content == null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync(cancellationToken);
                parameters = string.IsNullOrEmpty(content) ? new JsonObject() : JsonNode.Parse(content)!.AsObject();
            }

            api._calls.Enqueue(new TelegramApiCall(bot.Name, method, parameters));

            if (api._refusals.FirstOrDefault(refusal => refusal.Method == method && refusal.When(parameters)) is { } refusal)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent(
                        new JsonObject
                        {
                            ["ok"] = false,
                            ["error_code"] = 400,
                            ["description"] = refusal.Description
                        }.ToJsonString(),
                        Encoding.UTF8,
                        "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(api.Answer(bot, method, parameters), Encoding.UTF8, "application/json")
            };
        }

        private static async Task<(JsonObject Parameters, byte[]? File)> ReadFormAsync(
            HttpContent content,
            CancellationToken cancellationToken)
        {
            var boundary = content.Headers.ContentType!.Parameters
                .Single(parameter => parameter.Name == "boundary").Value!.Trim('"');
            var reader = new MultipartReader(boundary, await content.ReadAsStreamAsync(cancellationToken));
            var parameters = new JsonObject();
            byte[]? file = null;
            while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
            {
                var disposition = ContentDispositionHeaderValue.Parse(section.ContentDisposition!);
                using var body = new MemoryStream();
                await section.Body.CopyToAsync(body, cancellationToken);
                if (disposition.FileName is not null || disposition.FileNameStar is not null)
                {
                    file ??= body.ToArray();
                }
                else
                {
                    parameters[disposition.Name!.Trim('"')] = Encoding.UTF8.GetString(body.ToArray());
                }
            }

            return (parameters, file);
        }
    }
}

/// <summary>
/// One Bot API call: the bot that made it, the method name and the JSON parameters sent with it.
/// </summary>
public sealed record TelegramApiCall(string BotName, string Method, JsonObject Parameters)
{
    /// <summary>
    /// The <c>chat_id</c> parameter, when the call has a numeric one.
    /// </summary>
    public long? ChatId =>
        Parameters["chat_id"] is JsonValue value && value.TryGetValue(out long chatId) ? chatId : null;
}
