using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using Telegram.Bot;
using Telegram.Bot.Exceptions;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class BotProfileServiceSettingsTests
{
    private const string TestBotName = "TestBot";
    private const string Administrator = "alice";
    private const string Token = "123456:TEST-TOKEN-SECRET-PART-abcdefghijklmnop";
    private const string SecretPart = "TEST-TOKEN-SECRET-PART";

    private ConcurrentQueue<(string Method, string Body)> _requests = default!;
    private Dictionary<string, Func<CancellationToken, Task<HttpResponseMessage>>> _answers = default!;
    private IBotService _botService = default!;
    private FakeLogger<BotProfileService> _logger = default!;
    private BotProfileService _service = default!;
    private IAdminHistory _history = null!;
    private List<AdminHistoryEntry> _entries = null!;

    [SetUp]
    public void SetUp()
    {
        _requests = new ConcurrentQueue<(string Method, string Body)>();
        _answers = new Dictionary<string, Func<CancellationToken, Task<HttpResponseMessage>>>();
        AnswerGetMe(""","can_join_groups":true,"can_read_all_group_messages":false,"supports_inline_queries":false""");
        Answer("getMyName", () => Result("""{"name":"My bot"}"""));
        Answer("getMyShortDescription", () => Result("""{"short_description":"Short text"}"""));
        Answer("getMyDescription", () => Result("""{"description":"Long text"}"""));
        Answer("setMySettings", () => Result("true"));

        _botService = Substitute.For<IBotService>();
        var httpClient = new HttpClient(new RecordingHandler(this)) { Timeout = TimeSpan.FromSeconds(5) };
        _botService.Client.Returns(new TelegramBotClient(new TelegramBotClientOptions(Token), httpClient));

        var botRegistry = Substitute.For<IBotRegistry>();
        botRegistry.GetService<IBotService>(TestBotName).Returns(_botService);

        var localizationService = Substitute.For<ILocalizationService>();
        localizationService.GetAvailableLanguages(TestBotName).Returns(["en-US", "uk-UA"]);

        _logger = new FakeLogger<BotProfileService>();
        _history = Substitute.For<IAdminHistory>();
        _entries = [];
        _history.RecordAsync(Arg.Do<AdminHistoryEntry>(_entries.Add));
        _service = new BotProfileService(
            botRegistry,
            Substitute.For<IBotSettingsService>(),
            localizationService,
            new ManualTimeProvider(),
            _history,
            _logger);
    }

    private void Answer(string method, Func<HttpResponseMessage> answer) =>
        _answers[method] = _ => Task.FromResult(answer());

    // settingsJson holds the settings as JSON members with a leading comma, or nothing.
    private void AnswerGetMe(string settingsJson) =>
        Answer("getMe", () => Result(
            $$"""{"id":987654321,"is_bot":true,"first_name":"My bot","username":"my_test_bot"{{settingsJson}}}"""));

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

    private List<string> SettingsRequests =>
        _requests.Where(request => request.Method == "setMySettings").Select(request => request.Body).ToList();

    private async Task<BotProfileSettings> LoadSettings(string languageCode = "")
    {
        var result = await _service.LoadAsync(TestBotName, languageCode);

        Assert.That(result, Is.InstanceOf<BotProfileLoadResult.Loaded>());
        return ((BotProfileLoadResult.Loaded)result).View.Settings;
    }

    private static BotProfileFieldOutcome Outcome(BotProfileChangeResult result)
    {
        Assert.That(result, Is.InstanceOf<BotProfileChangeResult.Completed>());
        return ((BotProfileChangeResult.Completed)result).Outcome;
    }

    private static string Everything(FakeLogRecord entry) =>
        $"{entry.Message} {string.Join(' ', entry.StructuredState?.Select(pair => pair.Value) ?? [])} {entry.Exception}";

    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    [TestCase(false, false, true)]
    [TestCase(true, true, true)]
    public async Task LoadAsync_CarriesTheThreeSettingsFromGetMe(
        bool canJoinGroups,
        bool canReadAllGroupMessages,
        bool supportsInlineQueries)
    {
        AnswerGetMe(
            $",\"can_join_groups\":{Json(canJoinGroups)},\"can_read_all_group_messages\":{Json(canReadAllGroupMessages)}"
            + $",\"supports_inline_queries\":{Json(supportsInlineQueries)}");

        var settings = await LoadSettings();

        Assert.That(
            settings,
            Is.EqualTo(new BotProfileSettings(canJoinGroups, canReadAllGroupMessages, supportsInlineQueries)));
    }

    [Test]
    public async Task LoadAsync_SettingsGetMeDoesNotCarry_AreOff()
    {
        AnswerGetMe(""","can_read_all_group_messages":true""");

        var settings = await LoadSettings();

        Assert.That(settings, Is.EqualTo(new BotProfileSettings(false, true, false)));
    }

    [Test]
    public async Task LoadAsync_Language_CarriesTheSameSettingsWithOneGetMeRequest()
    {
        AnswerGetMe(""","can_join_groups":true,"supports_inline_queries":true""");

        var settings = await LoadSettings("uk");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(settings, Is.EqualTo(new BotProfileSettings(true, false, true)));
            Assert.That(_requests.Count(request => request.Method == "getMe"), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task SaveSettingsAsync_SendsOnlyTheSettingsInTheChangeInOneRequest()
    {
        var result = await _service.SaveSettingsAsync(TestBotName, new BotProfileSettingsChange
        {
            SupportsInlineQueries = true,
            ChangedBy = Administrator
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Outcome(result), Is.EqualTo(new BotProfileFieldOutcome(BotProfileField.Settings, true, null)));
            Assert.That(_requests.Select(request => request.Method), Is.EqualTo(new[] { "setMySettings" }));
            Assert.That(SettingsRequests, Is.EqualTo(new[] { """{"supports_inline_queries":true}""" }));
        }
    }

    [Test]
    public async Task SaveSettingsAsync_SettingSwitchedOff_IsSentAsFalseAndTheOthersAreNotInTheRequest()
    {
        await _service.SaveSettingsAsync(TestBotName, new BotProfileSettingsChange
        {
            CanJoinGroups = false,
            ChangedBy = Administrator
        });

        Assert.That(SettingsRequests, Is.EqualTo(new[] { """{"can_join_groups":false}""" }));
    }

    [Test]
    public async Task SaveSettingsAsync_EverySettingChanged_SendsAllThreeInOneRequest()
    {
        await _service.SaveSettingsAsync(TestBotName, new BotProfileSettingsChange
        {
            CanJoinGroups = false,
            CanReadAllGroupMessages = true,
            SupportsInlineQueries = false,
            ChangedBy = Administrator
        });

        var body = JsonNode.Parse(SettingsRequests.Single())!.AsObject();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                body.Select(member => member.Key),
                Is.EquivalentTo(new[] { "can_join_groups", "can_read_all_group_messages", "supports_inline_queries" }));
            Assert.That(body["can_join_groups"]!.GetValue<bool>(), Is.False);
            Assert.That(body["can_read_all_group_messages"]!.GetValue<bool>(), Is.True);
            Assert.That(body["supports_inline_queries"]!.GetValue<bool>(), Is.False);
        }
    }

    [Test]
    public async Task SaveSettingsAsync_ChangeWithoutASetting_SendsNothingAndLogsNothing()
    {
        var result = await _service.SaveSettingsAsync(
            TestBotName,
            new BotProfileSettingsChange { ChangedBy = Administrator });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Outcome(result), Is.EqualTo(new BotProfileFieldOutcome(BotProfileField.Settings, true, null)));
            Assert.That(_requests, Is.Empty);
            Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
        }
    }

    [Test]
    public async Task SaveSettingsAsync_Refused_IsReportedInTheOutcomeWithTheErrorCode()
    {
        Answer("setMySettings", () => TelegramError(400, "Bad Request: SETTINGS_INVALID"));

        var result = await _service.SaveSettingsAsync(
            TestBotName,
            new BotProfileSettingsChange { CanJoinGroups = false, ChangedBy = Administrator });

        Assert.That(Outcome(result), Is.EqualTo(new BotProfileFieldOutcome(
            BotProfileField.Settings,
            false,
            new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null))));
    }

    [Test]
    public async Task SaveSettingsAsync_TooManyRequests_IsRateLimitedWithTheWait()
    {
        // Longer than the wait the client sits out by itself.
        Answer("setMySettings", () => TelegramError(429, "Too Many Requests: retry after 3600", retryAfter: 3600));

        var result = await _service.SaveSettingsAsync(
            TestBotName,
            new BotProfileSettingsChange { CanJoinGroups = false, ChangedBy = Administrator });

        Assert.That(Outcome(result), Is.EqualTo(new BotProfileFieldOutcome(
            BotProfileField.Settings,
            false,
            new BotProfileFailure(BotProfileFailureKind.RateLimited, 429, TimeSpan.FromHours(1)))));
    }

    [Test]
    public async Task SaveSettingsAsync_TelegramCannotBeReached_IsReportedAsUnreachable()
    {
        _answers["setMySettings"] = _ => throw new HttpRequestException("Connection refused");

        var result = await _service.SaveSettingsAsync(
            TestBotName,
            new BotProfileSettingsChange { CanJoinGroups = false, ChangedBy = Administrator });

        Assert.That(Outcome(result), Is.EqualTo(new BotProfileFieldOutcome(
            BotProfileField.Settings,
            false,
            new BotProfileFailure(BotProfileFailureKind.Unreachable, null, null))));
    }

    [Test]
    public async Task SaveSettingsAsync_BotWithoutAUsableToken_IsNotConfiguredAndSendsNothing()
    {
        _botService.Client.Returns(_ => throw new BotNotConfiguredException(TestBotName));

        var result = await _service.SaveSettingsAsync(
            TestBotName,
            new BotProfileSettingsChange { CanJoinGroups = false, ChangedBy = Administrator });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.InstanceOf<BotProfileChangeResult.NotConfigured>());
            Assert.That(_requests, Is.Empty);
            Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
        }
    }

    [Test]
    public async Task SaveSettingsAsync_Accepted_LogsOneInformationEntryWithBotAdministratorAndTheChangedSettings()
    {
        await _service.SaveSettingsAsync(TestBotName, new BotProfileSettingsChange
        {
            CanJoinGroups = false,
            SupportsInlineQueries = true,
            ChangedBy = Administrator
        });

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(entry.Exception, Is.Null);
            Assert.That(entry.GetStructuredStateValue("BotName"), Is.EqualTo(TestBotName));
            Assert.That(entry.GetStructuredStateValue("ChangedBy"), Is.EqualTo(Administrator));
            Assert.That(entry.GetStructuredStateValue("Fields"), Is.EqualTo(nameof(BotProfileField.Settings)));
            Assert.That(
                entry.GetStructuredStateValue("Settings"),
                Is.EqualTo("CanJoinGroups=False, SupportsInlineQueries=True"));
            Assert.That(Everything(entry), Does.Not.Contain(SecretPart));
        }
    }

    [Test]
    public async Task SaveSettingsAsync_Refused_LogsAWarningWithTheExceptionBotAdministratorSettingsAndFailureAndNoToken()
    {
        Answer("setMySettings", () => TelegramError(429, "Too Many Requests: retry after 3600", retryAfter: 3600));

        await _service.SaveSettingsAsync(TestBotName, new BotProfileSettingsChange
        {
            CanReadAllGroupMessages = true,
            ChangedBy = Administrator
        });

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(entry.Exception, Is.InstanceOf<ApiRequestException>());
            Assert.That(entry.GetStructuredStateValue("BotName"), Is.EqualTo(TestBotName));
            Assert.That(entry.GetStructuredStateValue("ChangedBy"), Is.EqualTo(Administrator));
            Assert.That(entry.GetStructuredStateValue("Fields"), Is.EqualTo(nameof(BotProfileField.Settings)));
            Assert.That(entry.GetStructuredStateValue("Settings"), Is.EqualTo("CanReadAllGroupMessages=True"));
            Assert.That(entry.GetStructuredStateValue("FailureKind"), Is.EqualTo(nameof(BotProfileFailureKind.RateLimited)));
            Assert.That(entry.GetStructuredStateValue("ErrorCode"), Is.EqualTo("429"));
            Assert.That(Everything(entry), Does.Not.Contain(SecretPart));
        }
    }

    [Test]
    public async Task SaveSettingsAsync_Unreachable_LogsAWarningWithTheExceptionAndNoToken()
    {
        var failure = new HttpRequestException("Connection refused");
        _answers["setMySettings"] = _ => throw failure;

        await _service.SaveSettingsAsync(
            TestBotName,
            new BotProfileSettingsChange { CanJoinGroups = false, ChangedBy = Administrator });

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(entry.Exception, Is.Not.Null);
            Assert.That(entry.GetStructuredStateValue("FailureKind"), Is.EqualTo(nameof(BotProfileFailureKind.Unreachable)));
            Assert.That(entry.GetStructuredStateValue("Settings"), Is.EqualTo("CanJoinGroups=False"));
            Assert.That(Everything(entry), Does.Not.Contain(SecretPart));
        }
    }

    [Test]
    public async Task SaveSettingsAsync_CancelledByTheCaller_ThrowsAndLogsNothing()
    {
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _answers["setMySettings"] = async cancellationToken =>
        {
            arrived.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("The request was not cancelled.");
        };
        using var cancellation = new CancellationTokenSource();

        var save = _service.SaveSettingsAsync(
            TestBotName,
            new BotProfileSettingsChange { CanJoinGroups = false, ChangedBy = Administrator },
            cancellation.Token);
        await arrived.Task;
        await cancellation.CancelAsync();

        Assert.That(async () => await save, Throws.InstanceOf<OperationCanceledException>());
        Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
    }

    [Test]
    public async Task SaveSettingsAsync_SendsNoRequestThatChangesTheBotOrItsWebhook()
    {
        await _service.SaveSettingsAsync(TestBotName, new BotProfileSettingsChange
        {
            CanJoinGroups = false,
            CanReadAllGroupMessages = true,
            SupportsInlineQueries = true,
            ChangedBy = Administrator
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_requests.Select(request => request.Method), Is.EqualTo(new[] { "setMySettings" }));
            await _botService.DidNotReceiveWithAnyArgs().InitializeWebHook(default!);
            await _botService.DidNotReceiveWithAnyArgs().Pause();
            await _botService.DidNotReceiveWithAnyArgs().DropPendingUpdates();
            _botService.DidNotReceive().ReloadClient();
        }
    }

    [Test]
    public async Task SaveSettingsAsync_Accepted_RecordsTheSentSettingsWithoutTheirValues()
    {
        await _service.SaveSettingsAsync(TestBotName, new BotProfileSettingsChange
        {
            CanJoinGroups = false,
            CanReadAllGroupMessages = true,
            SupportsInlineQueries = true,
            ChangedBy = Administrator
        });

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Administrator, Is.EqualTo(Administrator));
            Assert.That(entry.BotName, Is.EqualTo(TestBotName));
            Assert.That(entry.Action, Is.EqualTo(AdminActions.ProfileSettings));
            Assert.That(entry.Target, Is.Null);
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Done));
            Assert.That(entry.Reason, Is.Null);
            Assert.That(entry.Details, Is.EqualTo(new[]
            {
                new AdminHistoryDetail("changed", "CanJoinGroups"),
                new AdminHistoryDetail("changed", "CanReadAllGroupMessages"),
                new AdminHistoryDetail("changed", "SupportsInlineQueries")
            }));
        }
    }

    [Test]
    public async Task SaveSettingsAsync_Refused_IsRecordedAsFailed()
    {
        Answer("setMySettings", () => TelegramError(400, "Bad Request"));

        await _service.SaveSettingsAsync(TestBotName, new BotProfileSettingsChange { CanJoinGroups = true });

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Failed));
            Assert.That(entry.Reason, Is.EqualTo("RefusedByTelegram"));
            Assert.That(entry.Details, Is.EqualTo(new[]
            {
                new AdminHistoryDetail("not-changed", "CanJoinGroups"),
                new AdminHistoryDetail("telegram-error", "400")
            }));
        }
    }

    [Test]
    public async Task SaveSettingsAsync_WithNothingToSendOrWithoutAUsableToken_RecordsNothing()
    {
        await _service.SaveSettingsAsync(TestBotName, new BotProfileSettingsChange());
        _botService.Client.Returns(_ => throw new BotNotConfiguredException(TestBotName));
        await _service.SaveSettingsAsync(TestBotName, new BotProfileSettingsChange { CanJoinGroups = true });

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task SaveSettingsAsync_CancelledByTheCaller_RecordsNothing()
    {
        using var cancellation = new CancellationTokenSource();
        _answers["setMySettings"] = async token =>
        {
            await cancellation.CancelAsync();
            token.ThrowIfCancellationRequested();
            return Result("true");
        };

        Assert.That(
            async () => await _service.SaveSettingsAsync(
                TestBotName, new BotProfileSettingsChange { CanJoinGroups = true }, cancellation.Token),
            Throws.InstanceOf<OperationCanceledException>());
        Assert.That(_entries, Is.Empty);
    }

    private static string Json(bool value) => value ? "true" : "false";

    private sealed class RecordingHandler(BotProfileServiceSettingsTests fixture) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var method = request.RequestUri!.Segments[^1];
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            fixture._requests.Enqueue((method, body));

            return fixture._answers.TryGetValue(method, out var answer)
                ? await answer(cancellationToken)
                : TelegramError(404, "Not Found");
        }
    }
}
