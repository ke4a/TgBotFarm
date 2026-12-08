using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using Telegram.Bot;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class BotProfileServiceLoadTests
{
    private const string TestBotName = "TestBot";
    private const long StoredBotId = 123456;
    private const string Token = "123456:TEST-TOKEN-SECRET-PART-abcdefghijklmnop";
    private const string SecretPart = "TEST-TOKEN-SECRET-PART";

    private static readonly string[] ReadMethods = ["getMe", "getMyName", "getMyShortDescription", "getMyDescription"];

    private ConcurrentQueue<(string Method, string Body)> _requests = default!;
    private Dictionary<string, Func<HttpResponseMessage>> _answers = default!;
    private Dictionary<(string Method, string LanguageCode), Func<HttpResponseMessage>> _languageAnswers = default!;
    private ILocalizationService _localizationService = default!;
    private IBotService _botService = default!;
    private FakeLogger<BotProfileService> _logger = default!;
    private BotProfileService _service = default!;

    [SetUp]
    public void SetUp()
    {
        _requests = new ConcurrentQueue<(string Method, string Body)>();
        _answers = new Dictionary<string, Func<HttpResponseMessage>>();
        _languageAnswers = new Dictionary<(string Method, string LanguageCode), Func<HttpResponseMessage>>();
        AnswerProfile("My bot", "Short text", "Long text");

        _botService = Substitute.For<IBotService>();
        UseHandler(new FakeHttpMessageHandler(Answer));

        var botRegistry = Substitute.For<IBotRegistry>();
        botRegistry.GetService<IBotService>(TestBotName).Returns(_botService);

        var settingsService = Substitute.For<IBotSettingsService>();
        settingsService.GetView(TestBotName).Returns(new BotSettingsView
        {
            BotName = TestBotName,
            HasToken = true,
            TelegramBotId = StoredBotId
        });

        _localizationService = Substitute.For<ILocalizationService>();
        _localizationService.GetAvailableLanguages(TestBotName).Returns(["en-US", "ru-RU", "uk-UA"]);

        _logger = new FakeLogger<BotProfileService>();
        _service = new BotProfileService(
            botRegistry, settingsService, _localizationService, TimeProvider.System, _logger);
    }

    private void UseHandler(HttpMessageHandler handler, TimeSpan? timeout = null)
    {
        var httpClient = new HttpClient(handler) { Timeout = timeout ?? TimeSpan.FromSeconds(5) };
        var client = new TelegramBotClient(new TelegramBotClientOptions(Token), httpClient);
        _botService.Client.Returns(client);
    }

    private HttpResponseMessage Answer(HttpRequestMessage request)
    {
        var method = request.RequestUri!.Segments[^1];
        var body = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
        _requests.Enqueue((method, body));

        if (_languageAnswers.TryGetValue((method, LanguageCode(body)), out var languageAnswer))
        {
            return languageAnswer();
        }

        return _answers.TryGetValue(method, out var answer)
            ? answer()
            : TelegramError(404, "Not Found");
    }

    /// <summary>
    /// The language code a request was sent for; empty when it names none.
    /// </summary>
    private static string LanguageCode(string body) =>
        !string.IsNullOrEmpty(body)
        && JsonDocument.Parse(body).RootElement.TryGetProperty("language_code", out var value)
            ? value.GetString() ?? string.Empty
            : string.Empty;

    /// <summary>
    /// Answers the requests for the texts of <paramref name="languageCode"/> with these values. Requests for
    /// other entries keep their answers.
    /// </summary>
    private void AnswerLanguage(string languageCode, string name, string shortDescription, string description)
    {
        _languageAnswers[("getMyName", languageCode)] = () => Result(JsonSerializer.Serialize(new { name }));
        _languageAnswers[("getMyShortDescription", languageCode)] =
            () => Result(JsonSerializer.Serialize(new { short_description = shortDescription }));
        _languageAnswers[("getMyDescription", languageCode)] =
            () => Result(JsonSerializer.Serialize(new { description }));
    }

    private void AnswerProfile(string name, string shortDescription, string description)
    {
        _answers["getMe"] = () => Result(
            """{"id":987654321,"is_bot":true,"first_name":"My bot","username":"my_test_bot"}""");
        _answers["getMyName"] = () => Result(JsonSerializer.Serialize(new { name }));
        _answers["getMyShortDescription"] = () => Result(JsonSerializer.Serialize(new { short_description = shortDescription }));
        _answers["getMyDescription"] = () => Result(JsonSerializer.Serialize(new { description }));
    }

    private static HttpResponseMessage Result(string resultJson) =>
        FakeHttpMessageHandler.JsonResponse($$"""{"ok":true,"result":{{resultJson}}}""");

    private static HttpResponseMessage TelegramError(int errorCode, string description, int? retryAfter = null)
    {
        var parameters = retryAfter is null ? string.Empty : $$""","parameters":{"retry_after":{{retryAfter}}}""";
        return new HttpResponseMessage((HttpStatusCode)errorCode)
        {
            Content = new StringContent(
                $$"""{"ok":false,"error_code":{{errorCode}},"description":"{{description}}"{{parameters}}}""",
                Encoding.UTF8,
                "application/json")
        };
    }

    private void AnswerEveryMethodWith(Func<HttpResponseMessage> answer)
    {
        foreach (var method in ReadMethods)
        {
            _answers[method] = answer;
        }
    }

    private async Task<BotProfileLoadResult.Unavailable> LoadUnavailable()
    {
        var result = await _service.LoadAsync(TestBotName, string.Empty);

        Assert.That(result, Is.InstanceOf<BotProfileLoadResult.Unavailable>());
        return (BotProfileLoadResult.Unavailable)result;
    }

    [Test]
    public void GetLanguages_ReturnsTheDefaultEntryThenTheLanguagesOfTheBotsLanguageFiles()
    {
        var languages = _service.GetLanguages(TestBotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(languages, Is.EqualTo(new[]
            {
                new BotProfileLanguage(string.Empty),
                new BotProfileLanguage("en"),
                new BotProfileLanguage("ru"),
                new BotProfileLanguage("uk")
            }));
            Assert.That(_requests, Is.Empty);
        }
    }

    [Test]
    public void GetLanguages_TwoLocalesWithOneCode_GivesOneEntry()
    {
        _localizationService.GetAvailableLanguages(TestBotName).Returns(["en-US", "en-GB", "uk-UA"]);

        var languages = _service.GetLanguages(TestBotName);

        Assert.That(languages, Is.EqualTo(new[]
        {
            new BotProfileLanguage(string.Empty),
            new BotProfileLanguage("en"),
            new BotProfileLanguage("uk")
        }));
    }

    [Test]
    public void GetLanguages_BotWithoutLanguageFiles_ReturnsOnlyTheDefaultEntry()
    {
        _localizationService.GetAvailableLanguages(TestBotName)
            .Returns(_ => throw new InvalidOperationException("Bot 'TestBot' has no translation folder."));

        var languages = _service.GetLanguages(TestBotName);

        Assert.That(languages, Is.EqualTo(new[] { new BotProfileLanguage(string.Empty) }));
    }

    [Test]
    public async Task LoadAsync_Language_RequestsTheTextsForTheDefaultEntryAndForTheLanguage()
    {
        await _service.LoadAsync(TestBotName, "uk");

        var requested = _requests
            .Where(request => request.Method != "getMe")
            .Select(request => (request.Method, LanguageCode(request.Body)))
            .ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(requested, Is.EquivalentTo(new[]
            {
                ("getMyName", string.Empty),
                ("getMyShortDescription", string.Empty),
                ("getMyDescription", string.Empty),
                ("getMyName", "uk"),
                ("getMyShortDescription", "uk"),
                ("getMyDescription", "uk")
            }));
            Assert.That(_requests.Count(request => request.Method == "getMe"), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task LoadAsync_LanguageTextsTelegramReturnsEmpty_AreTheDefaultTextsMarkedAsFallback()
    {
        AnswerLanguage("uk", string.Empty, string.Empty, string.Empty);

        var result = await _service.LoadAsync(TestBotName, "uk");

        Assert.That(result, Is.EqualTo(new BotProfileLoadResult.Loaded(new BotProfileView(
            TestBotName,
            987654321,
            "my_test_bot",
            new BotProfileLanguage("uk"),
            new BotProfileText("My bot", true),
            new BotProfileText("Short text", true),
            new BotProfileText("Long text", true),
            new BotProfileSettings(false, false, false)))));
    }

    [Test]
    public async Task LoadAsync_LanguageTextsTelegramReturnsEqualToTheDefault_AreMarkedAsFallback()
    {
        AnswerLanguage("uk", "My bot", "Short text", "Long text");

        var result = await _service.LoadAsync(TestBotName, "uk");

        var view = ((BotProfileLoadResult.Loaded)result).View;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(view.Name, Is.EqualTo(new BotProfileText("My bot", true)));
            Assert.That(view.ShortDescription, Is.EqualTo(new BotProfileText("Short text", true)));
            Assert.That(view.Description, Is.EqualTo(new BotProfileText("Long text", true)));
        }
    }

    [Test]
    public async Task LoadAsync_LanguageTextsThatDifferFromTheDefault_AreTheLanguagesOwn()
    {
        AnswerLanguage("uk", "Ukrainian name", string.Empty, "Ukrainian long text");

        var result = await _service.LoadAsync(TestBotName, "uk");

        var view = ((BotProfileLoadResult.Loaded)result).View;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(view.Name, Is.EqualTo(new BotProfileText("Ukrainian name", false)));
            Assert.That(view.ShortDescription, Is.EqualTo(new BotProfileText("Short text", true)));
            Assert.That(view.Description, Is.EqualTo(new BotProfileText("Ukrainian long text", false)));
        }
    }

    [Test]
    public async Task LoadAsync_DefaultEntry_IsNotAffectedByTheTextsOfALanguage()
    {
        AnswerLanguage("uk", "Ukrainian name", "Ukrainian short text", "Ukrainian long text");

        var result = await _service.LoadAsync(TestBotName, string.Empty);

        var view = ((BotProfileLoadResult.Loaded)result).View;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(view.Language, Is.EqualTo(new BotProfileLanguage(string.Empty)));
            Assert.That(view.Name, Is.EqualTo(new BotProfileText("My bot", false)));
            Assert.That(view.ShortDescription, Is.EqualTo(new BotProfileText("Short text", false)));
            Assert.That(view.Description, Is.EqualTo(new BotProfileText("Long text", false)));
        }
    }

    [TestCase("")]
    [TestCase("uk")]
    public async Task LoadAsync_Language_OneRefusedRequest_IsUnavailable(string refusedLanguageCode)
    {
        _languageAnswers[("getMyDescription", refusedLanguageCode)] = () => TelegramError(400, "Bad Request");

        var result = await _service.LoadAsync(TestBotName, "uk");

        Assert.That(result, Is.EqualTo(new BotProfileLoadResult.Unavailable(
            StoredBotId,
            new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null))));
    }

    [Test]
    public async Task LoadAsync_ReturnsIdAndUsernameFromGetMeAndTheThreeTexts()
    {
        var result = await _service.LoadAsync(TestBotName, string.Empty);

        Assert.That(result, Is.EqualTo(new BotProfileLoadResult.Loaded(new BotProfileView(
            TestBotName,
            987654321,
            "my_test_bot",
            new BotProfileLanguage(string.Empty),
            new BotProfileText("My bot", false),
            new BotProfileText("Short text", false),
            new BotProfileText("Long text", false),
            new BotProfileSettings(false, false, false)))));
    }

    [Test]
    public async Task LoadAsync_TextsTelegramDoesNotHave_AreEmptyAndNotFallback()
    {
        AnswerProfile("My bot", string.Empty, string.Empty);

        var result = await _service.LoadAsync(TestBotName, string.Empty);

        var view = ((BotProfileLoadResult.Loaded)result).View;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(view.ShortDescription, Is.EqualTo(new BotProfileText(string.Empty, false)));
            Assert.That(view.Description, Is.EqualTo(new BotProfileText(string.Empty, false)));
        }
    }

    [Test]
    public async Task LoadAsync_SendsEachReadRequestOnceWithAnEmptyLanguageCode()
    {
        await _service.LoadAsync(TestBotName, string.Empty);

        Assert.That(_requests.Select(request => request.Method), Is.EquivalentTo(ReadMethods));
        foreach (var (method, body) in _requests.Where(request => request.Method != "getMe"))
        {
            var languageCode = string.IsNullOrEmpty(body)
                ? null
                : JsonDocument.Parse(body).RootElement.TryGetProperty("language_code", out var value)
                    ? value.GetString()
                    : null;
            Assert.That(languageCode, Is.Null.Or.Empty, $"{method} was sent for a language.");
        }
    }

    [Test]
    public async Task LoadAsync_SendsNoRequestThatChangesTheBotOrItsWebhook()
    {
        await _service.LoadAsync(TestBotName, string.Empty);
        AnswerEveryMethodWith(() => TelegramError(400, "Bad Request"));
        await _service.LoadAsync(TestBotName, string.Empty);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_requests.Select(request => request.Method).Distinct(), Is.EquivalentTo(ReadMethods));
            await _botService.DidNotReceiveWithAnyArgs().InitializeWebHook(default!);
            await _botService.DidNotReceiveWithAnyArgs().Pause();
            await _botService.DidNotReceiveWithAnyArgs().DropPendingUpdates();
            _botService.DidNotReceive().ReloadClient();
        }
    }

    [Test]
    public async Task LoadAsync_CalledTwice_AsksTelegramAgainAndReturnsTheNewValues()
    {
        await _service.LoadAsync(TestBotName, string.Empty);
        AnswerProfile("Renamed bot", "New short text", "New long text");

        var result = await _service.LoadAsync(TestBotName, string.Empty);

        var view = ((BotProfileLoadResult.Loaded)result).View;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_requests, Has.Count.EqualTo(8));
            Assert.That(view.Name.Value, Is.EqualTo("Renamed bot"));
            Assert.That(view.ShortDescription.Value, Is.EqualTo("New short text"));
            Assert.That(view.Description.Value, Is.EqualTo("New long text"));
        }
    }

    [Test]
    public async Task LoadAsync_BotWithoutAUsableToken_IsNotConfiguredAndSendsNothing()
    {
        _botService.Client.Returns(_ => throw new BotNotConfiguredException(TestBotName));

        var result = await _service.LoadAsync(TestBotName, string.Empty);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new BotProfileLoadResult.NotConfigured()));
            Assert.That(_requests, Is.Empty);
            Assert.That(_logger.Collector.GetSnapshot().Where(entry => entry.Level >= LogLevel.Warning), Is.Empty);
        }
    }

    [Test]
    public void LoadAsync_LanguageCodeThatIsNotAnEntry_ThrowsAndSendsNothing()
    {
        Assert.That(
            async () => await _service.LoadAsync(TestBotName, "de"),
            Throws.ArgumentException.With.Property(nameof(ArgumentException.ParamName)).EqualTo("languageCode"));
        Assert.That(_requests, Is.Empty);
    }

    [Test]
    public async Task LoadAsync_NetworkFailure_IsUnavailableWithTheStoredBotIdAndUnreachable()
    {
        UseHandler(new FakeHttpMessageHandler(_ => throw new HttpRequestException("Connection refused")));

        var result = await LoadUnavailable();

        Assert.That(result, Is.EqualTo(new BotProfileLoadResult.Unavailable(
            StoredBotId,
            new BotProfileFailure(BotProfileFailureKind.Unreachable, null, null))));
    }

    [Test]
    public async Task LoadAsync_RequestTimeout_IsUnreachable()
    {
        UseHandler(new NeverAnsweringHandler(), TimeSpan.FromMilliseconds(100));

        var result = await LoadUnavailable();

        Assert.That(result.Failure, Is.EqualTo(new BotProfileFailure(BotProfileFailureKind.Unreachable, null, null)));
    }

    [Test]
    public async Task LoadAsync_AnswerThatIsNotFromTelegram_IsUnreachable()
    {
        AnswerEveryMethodWith(() => new HttpResponseMessage(HttpStatusCode.BadGateway)
        {
            Content = new StringContent("<html><body>502 Bad Gateway</body></html>", Encoding.UTF8, "text/html")
        });

        var result = await LoadUnavailable();

        Assert.That(result.Failure.Kind, Is.EqualTo(BotProfileFailureKind.Unreachable));
    }

    [Test]
    public async Task LoadAsync_TelegramError_IsRefusedByTelegramWithItsCode()
    {
        AnswerEveryMethodWith(() => TelegramError(401, "Unauthorized"));

        var result = await LoadUnavailable();

        Assert.That(result, Is.EqualTo(new BotProfileLoadResult.Unavailable(
            StoredBotId,
            new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 401, null))));
    }

    [TestCase("getMe")]
    [TestCase("getMyName")]
    [TestCase("getMyShortDescription")]
    [TestCase("getMyDescription")]
    public async Task LoadAsync_OneRefusedRequest_IsUnavailable(string method)
    {
        _answers[method] = () => TelegramError(400, "Bad Request");

        var result = await LoadUnavailable();

        Assert.That(result.Failure, Is.EqualTo(new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null)));
    }

    [Test]
    public async Task LoadAsync_TooManyRequests_IsRateLimitedWithTheWait()
    {
        // Longer than the wait the client sits out by itself.
        AnswerEveryMethodWith(() => TelegramError(429, "Too Many Requests: retry after 3600", retryAfter: 3600));

        var result = await LoadUnavailable();

        Assert.That(result, Is.EqualTo(new BotProfileLoadResult.Unavailable(
            StoredBotId,
            new BotProfileFailure(BotProfileFailureKind.RateLimited, 429, TimeSpan.FromHours(1)))));
    }

    [Test]
    public async Task LoadAsync_TooManyRequestsWithoutAWait_IsRateLimitedWithoutOne()
    {
        AnswerEveryMethodWith(() => TelegramError(429, "Too Many Requests"));

        var result = await LoadUnavailable();

        Assert.That(result.Failure, Is.EqualTo(new BotProfileFailure(BotProfileFailureKind.RateLimited, 429, null)));
    }

    [Test]
    public async Task LoadAsync_Refused_LogsOneErrorWithTheExceptionBotNameAndErrorCode()
    {
        AnswerEveryMethodWith(() => TelegramError(401, "Unauthorized"));

        await _service.LoadAsync(TestBotName, string.Empty);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Error));
            Assert.That(entry.Exception, Is.InstanceOf<Telegram.Bot.Exceptions.ApiRequestException>());
            Assert.That(entry.GetStructuredStateValue("BotName"), Is.EqualTo(TestBotName));
            Assert.That(entry.GetStructuredStateValue("ErrorCode"), Is.EqualTo("401"));
            Assert.That($"{entry.Message} {entry.Exception}", Does.Not.Contain(SecretPart));
        }
    }

    [Test]
    public async Task LoadAsync_Unreachable_LogsOneErrorWithTheExceptionAndNoErrorCode()
    {
        UseHandler(new FakeHttpMessageHandler(_ => throw new HttpRequestException("Connection refused")));

        await _service.LoadAsync(TestBotName, string.Empty);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Error));
            Assert.That(entry.Exception?.ToString(), Does.Contain("Connection refused"));
            Assert.That(entry.GetStructuredStateValue("BotName"), Is.EqualTo(TestBotName));
            Assert.That(entry.GetStructuredStateValue("ErrorCode"), Is.Null);
            Assert.That($"{entry.Message} {entry.Exception}", Does.Not.Contain(SecretPart));
        }
    }

    [Test]
    public async Task LoadAsync_Loaded_LogsNoWarningOrError()
    {
        await _service.LoadAsync(TestBotName, string.Empty);

        Assert.That(_logger.Collector.GetSnapshot().Where(entry => entry.Level >= LogLevel.Warning), Is.Empty);
    }

    [Test]
    public async Task LoadAsync_CancelledByTheCaller_ThrowsAndLogsNothing()
    {
        var handler = new NeverAnsweringHandler();
        UseHandler(handler);
        using var cancellation = new CancellationTokenSource();

        var load = _service.LoadAsync(TestBotName, string.Empty, cancellation.Token);
        await handler.FirstRequest;
        await cancellation.CancelAsync();

        Assert.That(async () => await load, Throws.InstanceOf<OperationCanceledException>());
        Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
    }

    private sealed class NeverAnsweringHandler : HttpMessageHandler
    {
        private readonly TaskCompletionSource _firstRequest =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task FirstRequest => _firstRequest.Task;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            _firstRequest.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("The request was not cancelled.");
        }
    }
}
