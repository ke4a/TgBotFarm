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
using Telegram.Bot.Exceptions;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class BotProfileServiceSaveTests
{
    private const string TestBotName = "TestBot";
    private const string Administrator = "alice";
    private const string Token = "123456:TEST-TOKEN-SECRET-PART-abcdefghijklmnop";
    private const string SecretPart = "TEST-TOKEN-SECRET-PART";
    private const string NewName = "Submitted name";
    private const string NewShortDescription = "Submitted short text";
    private const string NewDescription = "Submitted long text";

    private static readonly string[] ReadMethods = ["getMe", "getMyName", "getMyShortDescription", "getMyDescription"];
    private static readonly string[] WriteMethods = ["setMyName", "setMyShortDescription", "setMyDescription"];
    private static readonly BotProfileFailure TimedOut = new(BotProfileFailureKind.TimedOut, null, null);

    private ConcurrentQueue<(string Method, string Body)> _requests = default!;
    private Dictionary<string, Func<CancellationToken, Task<HttpResponseMessage>>> _answers = default!;
    private IBotService _botService = default!;
    private ManualTimeProvider _timeProvider = default!;
    private FakeLogger<BotProfileService> _logger = default!;
    private BotProfileService _service = default!;
    private IAdminHistory _history = null!;
    private List<AdminHistoryEntry> _entries = null!;

    [SetUp]
    public void SetUp()
    {
        _requests = new ConcurrentQueue<(string Method, string Body)>();
        _answers = new Dictionary<string, Func<CancellationToken, Task<HttpResponseMessage>>>();
        Answer("getMe", () => Result("""{"id":987654321,"is_bot":true,"first_name":"My bot","username":"my_test_bot"}"""));
        Answer("getMyName", () => Result("""{"name":"My bot"}"""));
        Answer("getMyShortDescription", () => Result("""{"short_description":"Short text"}"""));
        Answer("getMyDescription", () => Result("""{"description":"Long text"}"""));
        foreach (var method in WriteMethods)
        {
            Answer(method, () => Result("true"));
        }

        _botService = Substitute.For<IBotService>();
        var httpClient = new HttpClient(new RecordingHandler(this)) { Timeout = TimeSpan.FromSeconds(5) };
        _botService.Client.Returns(new TelegramBotClient(new TelegramBotClientOptions(Token), httpClient));

        var botRegistry = Substitute.For<IBotRegistry>();
        botRegistry.GetService<IBotService>(TestBotName).Returns(_botService);

        var settingsService = Substitute.For<IBotSettingsService>();
        settingsService.GetView(TestBotName).Returns(new BotSettingsView
        {
            BotName = TestBotName,
            HasToken = true,
            TelegramBotId = 123456
        });

        var localizationService = Substitute.For<ILocalizationService>();
        localizationService.GetAvailableLanguages(TestBotName).Returns(["en-US", "ru-RU", "uk-UA"]);

        _timeProvider = new ManualTimeProvider();
        _logger = new FakeLogger<BotProfileService>();
        _history = Substitute.For<IAdminHistory>();
        _entries = [];
        _history.RecordAsync(Arg.Do<AdminHistoryEntry>(_entries.Add));
        _service = new BotProfileService(botRegistry, settingsService, localizationService, _timeProvider, _history, _logger);
    }

    private void Answer(string method, Func<HttpResponseMessage> answer) =>
        _answers[method] = _ => Task.FromResult(answer());

    // The returned task completes when the first such request arrives.
    private Task NeverAnswer(string method)
    {
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _answers[method] = async cancellationToken =>
        {
            arrived.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("The request was not cancelled.");
        };
        return arrived.Task;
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

    private static BotProfileTextChange Change(
        string? name = null,
        string? shortDescription = null,
        string? description = null,
        string languageCode = "") =>
        new()
        {
            LanguageCode = languageCode,
            Name = name,
            ShortDescription = shortDescription,
            Description = description,
            ChangedBy = Administrator
        };

    private static BotProfileTextChange AllTexts() => Change(NewName, NewShortDescription, NewDescription);

    private async Task<BotProfileSaveResult.Completed> SaveCompleted(BotProfileTextChange change)
    {
        var result = await _service.SaveTextsAsync(TestBotName, change);

        Assert.That(result, Is.InstanceOf<BotProfileSaveResult.Completed>());
        return (BotProfileSaveResult.Completed)result;
    }

    private List<(string Method, string Body)> Writes() =>
        _requests.Where(request => WriteMethods.Contains(request.Method)).ToList();

    private static string? BodyValue(string body, string property) =>
        JsonDocument.Parse(body).RootElement.TryGetProperty(property, out var value) ? value.GetString() : null;

    private IReadOnlyList<FakeLogRecord> ChangeLog() =>
        _logger.Collector.GetSnapshot().Where(entry => entry.Level >= LogLevel.Information).ToList();

    private static string Everything(FakeLogRecord entry) =>
        $"{entry.Message} {string.Join(' ', entry.StructuredState?.Select(pair => pair.Value) ?? [])} {entry.Exception}";

    [Test]
    public async Task SaveTextsAsync_AllTexts_SendsThemTrimmedInTheOrderNameShortDescriptionDescription()
    {
        var result = await SaveCompleted(Change("  Submitted name \n", "\tSubmitted short text ", " Submitted long text  "));

        var writes = Writes();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(writes.Select(write => write.Method), Is.EqualTo(WriteMethods));
            Assert.That(BodyValue(writes[0].Body, "name"), Is.EqualTo(NewName));
            Assert.That(BodyValue(writes[1].Body, "short_description"), Is.EqualTo(NewShortDescription));
            Assert.That(BodyValue(writes[2].Body, "description"), Is.EqualTo(NewDescription));
            Assert.That(writes.Select(write => BodyValue(write.Body, "language_code")), Is.All.Null.Or.Empty);
            Assert.That(result.Outcomes, Is.EqualTo(new[]
            {
                new BotProfileFieldOutcome(BotProfileField.Name, true, null),
                new BotProfileFieldOutcome(BotProfileField.ShortDescription, true, null),
                new BotProfileFieldOutcome(BotProfileField.Description, true, null)
            }));
        }
    }

    [Test]
    public async Task SaveTextsAsync_OneText_SendsOnlyThatText()
    {
        var result = await SaveCompleted(Change(shortDescription: NewShortDescription));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Writes().Select(write => write.Method), Is.EqualTo(new[] { "setMyShortDescription" }));
            Assert.That(result.Outcomes, Is.EqualTo(new[]
            {
                new BotProfileFieldOutcome(BotProfileField.ShortDescription, true, null)
            }));
        }
    }

    [Test]
    public async Task SaveTextsAsync_EmptyDescription_SendsAnEmptyValue()
    {
        await SaveCompleted(Change(description: "   "));

        var write = Writes().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(write.Method, Is.EqualTo("setMyDescription"));
            Assert.That(BodyValue(write.Body, "description"), Is.Null.Or.Empty);
        }
    }

    [Test]
    public async Task SaveTextsAsync_NoTexts_SendsNoWriteRequestAndReturnsTheProfile()
    {
        var result = await SaveCompleted(Change());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Writes(), Is.Empty);
            Assert.That(result.Outcomes, Is.Empty);
            Assert.That(result.Profile, Is.InstanceOf<BotProfileLoadResult.Loaded>());
            Assert.That(ChangeLog(), Is.Empty);
        }
    }

    [Test]
    public async Task SaveTextsAsync_InvalidChange_SendsNothingAndReturnsTheProblems()
    {
        var change = Change(
            name: "  ",
            shortDescription: new string('s', BotProfileRules.MaxShortDescriptionLength + 1),
            description: NewDescription);

        var result = await _service.SaveTextsAsync(TestBotName, change);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.InstanceOf<BotProfileSaveResult.Rejected>());
            Assert.That((result as BotProfileSaveResult.Rejected)?.Problems, Is.EqualTo(new[]
            {
                new BotProfileProblem(BotProfileField.Name, BotProfileProblemKind.NameRequired),
                new BotProfileProblem(BotProfileField.ShortDescription, BotProfileProblemKind.TooLong)
            }));
            Assert.That(_requests, Is.Empty);
        }
    }

    [Test]
    public async Task SaveTextsAsync_LanguageTexts_AreSentWithTheLanguageCodeAfterTheDefaultTextsAreRead()
    {
        var result = await SaveCompleted(Change(" Ukrainian name ", "Ukrainian short text", "Ukrainian long text", "uk"));

        var beforeTheReload = _requests.Take(6).ToList();
        var writes = Writes();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                beforeTheReload.Take(3).Select(request => request.Method),
                Is.EquivalentTo(new[] { "getMyName", "getMyShortDescription", "getMyDescription" }));
            Assert.That(
                beforeTheReload.Take(3).Select(request => BodyValue(request.Body, "language_code")),
                Is.All.Null.Or.Empty);
            Assert.That(beforeTheReload.Skip(3).Select(request => request.Method), Is.EqualTo(WriteMethods));
            Assert.That(BodyValue(writes[0].Body, "name"), Is.EqualTo("Ukrainian name"));
            Assert.That(BodyValue(writes[1].Body, "short_description"), Is.EqualTo("Ukrainian short text"));
            Assert.That(BodyValue(writes[2].Body, "description"), Is.EqualTo("Ukrainian long text"));
            Assert.That(writes.Select(write => BodyValue(write.Body, "language_code")), Is.All.EqualTo("uk"));
            Assert.That(result.Outcomes.Select(outcome => outcome.Saved), Is.All.True);
        }
    }

    [Test]
    public async Task SaveTextsAsync_LanguageTextEqualToTheDefault_SendsAnEmptyValue()
    {
        var result = await SaveCompleted(Change(name: "  My bot ", description: "Long text", languageCode: "uk"));

        var writes = Writes();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(writes.Select(write => write.Method), Is.EqualTo(new[] { "setMyName", "setMyDescription" }));
            Assert.That(BodyValue(writes[0].Body, "name"), Is.Null.Or.Empty);
            Assert.That(BodyValue(writes[1].Body, "description"), Is.Null.Or.Empty);
            Assert.That(writes.Select(write => BodyValue(write.Body, "language_code")), Is.All.EqualTo("uk"));
            Assert.That(result.Outcomes, Is.EqualTo(new[]
            {
                new BotProfileFieldOutcome(BotProfileField.Name, true, null),
                new BotProfileFieldOutcome(BotProfileField.Description, true, null)
            }));
        }
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task SaveTextsAsync_ClearedLanguageName_IsAllowedAndSendsAnEmptyValue(string name)
    {
        var result = await SaveCompleted(Change(name: name, languageCode: "uk"));

        var write = Writes().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(write.Method, Is.EqualTo("setMyName"));
            Assert.That(BodyValue(write.Body, "name"), Is.Null.Or.Empty);
            Assert.That(BodyValue(write.Body, "language_code"), Is.EqualTo("uk"));
            Assert.That(result.Outcomes, Is.EqualTo(new[] { new BotProfileFieldOutcome(BotProfileField.Name, true, null) }));
        }
    }

    [Test]
    public async Task SaveTextsAsync_Language_ReturnsTheLanguagesProfileWithItsFallbackTexts()
    {
        var result = await SaveCompleted(Change(name: "Ukrainian name", languageCode: "uk"));

        // Telegram answers every entry with the default texts here, so every text falls back.
        Assert.That(result.Profile, Is.EqualTo(new BotProfileLoadResult.Loaded(new BotProfileView(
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
    public async Task SaveTextsAsync_LanguageChangeWithNoTexts_SendsNoWriteRequestAndDoesNotReadTheDefaultTextsFirst()
    {
        var result = await SaveCompleted(Change(languageCode: "uk"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Writes(), Is.Empty);
            Assert.That(result.Outcomes, Is.Empty);
            // Only the reload: one identity request and each text for the default entry and the language.
            Assert.That(_requests, Has.Count.EqualTo(7));
        }
    }

    [Test]
    public async Task SaveTextsAsync_DefaultTextsCannotBeRead_SendsNothingAndReportsEveryTextAsNotSaved()
    {
        Answer("getMyShortDescription", () => TelegramError(500, "Internal Server Error"));

        var result = await SaveCompleted(Change("Ukrainian name", "Ukrainian short text", "Ukrainian long text", "uk"));

        var refused = new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 500, null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Writes(), Is.Empty);
            Assert.That(result.Outcomes, Is.EqualTo(new[]
            {
                new BotProfileFieldOutcome(BotProfileField.Name, false, refused),
                new BotProfileFieldOutcome(BotProfileField.ShortDescription, false, refused),
                new BotProfileFieldOutcome(BotProfileField.Description, false, refused)
            }));
            Assert.That(result.Profile, Is.InstanceOf<BotProfileLoadResult.Unavailable>());
        }
    }

    [Test]
    public async Task SaveTextsAsync_DefaultTextsRateLimited_ReportsTheWaitForEveryText()
    {
        // Longer than the wait the client sits out by itself.
        Answer("getMyName", () => TelegramError(429, "Too Many Requests: retry after 3600", retryAfter: 3600));

        var result = await SaveCompleted(Change(name: "Ukrainian name", languageCode: "uk"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Writes(), Is.Empty);
            Assert.That(result.Outcomes, Is.EqualTo(new[]
            {
                new BotProfileFieldOutcome(
                    BotProfileField.Name,
                    false,
                    new BotProfileFailure(BotProfileFailureKind.RateLimited, 429, TimeSpan.FromHours(1)))
            }));
        }
    }

    [Test]
    public async Task SaveTextsAsync_DefaultTextsCannotBeRead_LogsAWarningWithTheExceptionForEachTextAndNoTextValue()
    {
        _answers["getMyName"] = _ => throw new HttpRequestException("Connection refused");

        await SaveCompleted(Change(name: "Ukrainian name", description: "Ukrainian long text", languageCode: "uk"));

        var warnings = ChangeLog().Where(entry => entry.Level == LogLevel.Warning).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ChangeLog().Where(entry => entry.Level == LogLevel.Information), Is.Empty);
            Assert.That(
                warnings.Select(entry => entry.GetStructuredStateValue("Fields")),
                Is.EqualTo(new[] { "Name", "Description" }));
            Assert.That(warnings.Select(entry => entry.Exception), Is.All.InstanceOf<Exception>());
            Assert.That(warnings.Select(entry => entry.GetStructuredStateValue("BotName")), Is.All.EqualTo(TestBotName));
            Assert.That(warnings.Select(entry => entry.GetStructuredStateValue("LanguageCode")), Is.All.EqualTo("uk"));
            Assert.That(warnings.Select(entry => entry.GetStructuredStateValue("ChangedBy")), Is.All.EqualTo(Administrator));
            Assert.That(
                warnings.Select(entry => entry.GetStructuredStateValue("FailureKind")),
                Is.All.EqualTo(nameof(BotProfileFailureKind.Unreachable)));
            Assert.That(
                warnings.Select(Everything),
                Is.All.Not.Contain("Ukrainian name").And.Not.Contain("Ukrainian long text").And.Not.Contain(SecretPart));
        }
    }

    [Test]
    public async Task SaveTextsAsync_CancelledByTheCallerWhileTheDefaultTextsAreRead_ThrowsSendsNothingAndLogsNothing()
    {
        var nameRequested = NeverAnswer("getMyName");
        using var cancellation = new CancellationTokenSource();

        var save = _service.SaveTextsAsync(
            TestBotName, Change(name: "Ukrainian name", languageCode: "uk"), cancellation.Token);
        await nameRequested;
        await cancellation.CancelAsync();

        Assert.That(async () => await save, Throws.InstanceOf<OperationCanceledException>());
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Writes(), Is.Empty);
            Assert.That(ChangeLog(), Is.Empty);
        }
    }

    [Test]
    public async Task SaveTextsAsync_Language_LogsTheLanguageCodeOfTheAcceptedChange()
    {
        await SaveCompleted(Change(name: "Ukrainian name", languageCode: "uk"));

        var entry = ChangeLog().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(entry.GetStructuredStateValue("Fields"), Is.EqualTo("Name"));
            Assert.That(entry.GetStructuredStateValue("LanguageCode"), Is.EqualTo("uk"));
        }
    }

    [Test]
    public async Task SaveTextsAsync_InvalidChange_LogsOneWarningWithBotFieldsAndAdministratorAndNoText()
    {
        var tooLong = new string('s', BotProfileRules.MaxShortDescriptionLength + 1);

        await _service.SaveTextsAsync(TestBotName, Change(name: NewName, shortDescription: tooLong));

        var entry = ChangeLog().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(entry.GetStructuredStateValue("BotName"), Is.EqualTo(TestBotName));
            Assert.That(entry.GetStructuredStateValue("ChangedBy"), Is.EqualTo(Administrator));
            Assert.That(entry.GetStructuredStateValue("Fields"), Is.EqualTo("Name, ShortDescription"));
            Assert.That(Everything(entry), Does.Not.Contain(NewName).And.Not.Contain(tooLong));
        }
    }

    [Test]
    public async Task SaveTextsAsync_BotWithoutAUsableToken_IsNotConfiguredAndSendsNothing()
    {
        _botService.Client.Returns(_ => throw new BotNotConfiguredException(TestBotName));

        var result = await _service.SaveTextsAsync(TestBotName, AllTexts());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new BotProfileSaveResult.NotConfigured()));
            Assert.That(_requests, Is.Empty);
        }
    }

    [Test]
    public async Task SaveTextsAsync_RefusedName_StillSavesTheDescriptionAndReportsBoth()
    {
        Answer("setMyName", () => TelegramError(400, "Bad Request: name is not acceptable"));

        var result = await SaveCompleted(Change(name: NewName, description: NewDescription));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Writes().Select(write => write.Method), Is.EqualTo(new[] { "setMyName", "setMyDescription" }));
            Assert.That(result.Outcomes, Is.EqualTo(new[]
            {
                new BotProfileFieldOutcome(
                    BotProfileField.Name,
                    false,
                    new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null)),
                new BotProfileFieldOutcome(BotProfileField.Description, true, null)
            }));
        }
    }

    [Test]
    public async Task SaveTextsAsync_TooManyRequestsOnTheName_IsRateLimitedWithTheWait()
    {
        // Longer than the wait the client sits out by itself.
        Answer("setMyName", () => TelegramError(429, "Too Many Requests: retry after 3600", retryAfter: 3600));

        var result = await SaveCompleted(Change(name: NewName));

        Assert.That(result.Outcomes, Is.EqualTo(new[]
        {
            new BotProfileFieldOutcome(
                BotProfileField.Name,
                false,
                new BotProfileFailure(BotProfileFailureKind.RateLimited, 429, TimeSpan.FromHours(1)))
        }));
    }

    [Test]
    public async Task SaveTextsAsync_UnreachableForOneText_ReportsItAndSendsTheNext()
    {
        _answers["setMyName"] = _ => throw new HttpRequestException("Connection refused");

        var result = await SaveCompleted(Change(name: NewName, shortDescription: NewShortDescription));

        Assert.That(result.Outcomes, Is.EqualTo(new[]
        {
            new BotProfileFieldOutcome(
                BotProfileField.Name,
                false,
                new BotProfileFailure(BotProfileFailureKind.Unreachable, null, null)),
            new BotProfileFieldOutcome(BotProfileField.ShortDescription, true, null)
        }));
    }

    [Test]
    public async Task SaveTextsAsync_ReturnsTheProfileTelegramReportsAfterTheLastWrite()
    {
        Answer("setMyDescription", () => TelegramError(400, "Bad Request"));

        var result = await SaveCompleted(AllTexts());

        var methods = _requests.Select(request => request.Method).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Profile, Is.EqualTo(new BotProfileLoadResult.Loaded(new BotProfileView(
                TestBotName,
                987654321,
                "my_test_bot",
                new BotProfileLanguage(string.Empty),
                new BotProfileText("My bot", false),
                new BotProfileText("Short text", false),
                new BotProfileText("Long text", false),
                new BotProfileSettings(false, false, false)))));
            Assert.That(methods.Take(3), Is.EqualTo(WriteMethods));
            Assert.That(methods.Skip(3), Is.EquivalentTo(ReadMethods));
        }
    }

    [Test]
    public async Task SaveTextsAsync_ProfileCannotBeReadAfterwards_ReturnsTheOutcomesWithAnUnavailableProfile()
    {
        Answer("getMyName", () => TelegramError(500, "Internal Server Error"));

        var result = await SaveCompleted(Change(name: NewName));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcomes, Is.EqualTo(new[] { new BotProfileFieldOutcome(BotProfileField.Name, true, null) }));
            Assert.That(result.Profile, Is.EqualTo(new BotProfileLoadResult.Unavailable(
                123456,
                new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 500, null))));
        }
    }

    [Test]
    public async Task SaveTextsAsync_DeadlinePasses_ReportsTheUnansweredAndUnsentTextsAsTimedOutAndReloadsTheProfile()
    {
        var started = _timeProvider.GetUtcNow();
        var shortDescriptionRequested = NeverAnswer("setMyShortDescription");

        var save = _service.SaveTextsAsync(TestBotName, AllTexts());
        await shortDescriptionRequested;
        var deadline = _timeProvider.NextTimerDueAt;
        _timeProvider.Advance(TimeSpan.FromSeconds(30));
        var result = (BotProfileSaveResult.Completed)await save;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(deadline, Is.EqualTo(started + TimeSpan.FromSeconds(30)));
            Assert.That(result.Outcomes, Is.EqualTo(new[]
            {
                new BotProfileFieldOutcome(BotProfileField.Name, true, null),
                new BotProfileFieldOutcome(BotProfileField.ShortDescription, false, TimedOut),
                new BotProfileFieldOutcome(BotProfileField.Description, false, TimedOut)
            }));
            Assert.That(Writes().Select(write => write.Method), Is.EqualTo(new[] { "setMyName", "setMyShortDescription" }));
            Assert.That(result.Profile, Is.InstanceOf<BotProfileLoadResult.Loaded>());
        }
    }

    [Test]
    public async Task SaveTextsAsync_DeadlinePasses_LogsTheSavedTextAndAWarningForEachTextThatWasNot()
    {
        var shortDescriptionRequested = NeverAnswer("setMyShortDescription");

        var save = _service.SaveTextsAsync(TestBotName, AllTexts());
        await shortDescriptionRequested;
        _timeProvider.Advance(TimeSpan.FromSeconds(30));
        await save;

        var warnings = ChangeLog().Where(entry => entry.Level == LogLevel.Warning).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                ChangeLog().Where(entry => entry.Level == LogLevel.Information).Select(entry => entry.GetStructuredStateValue("Fields")),
                Is.EqualTo(new[] { "Name" }));
            Assert.That(
                warnings.Select(entry => entry.GetStructuredStateValue("Fields")),
                Is.EqualTo(new[] { "ShortDescription", "Description" }));
            Assert.That(
                warnings.Select(entry => entry.GetStructuredStateValue("FailureKind")),
                Is.All.EqualTo(nameof(BotProfileFailureKind.TimedOut)));
            Assert.That(warnings[0].Exception, Is.InstanceOf<OperationCanceledException>());
        }
    }

    [Test]
    public async Task SaveTextsAsync_CancelledByTheCaller_ThrowsSendsNothingMoreAndStillLogsTheAcceptedText()
    {
        var shortDescriptionRequested = NeverAnswer("setMyShortDescription");
        using var cancellation = new CancellationTokenSource();

        var save = _service.SaveTextsAsync(TestBotName, AllTexts(), cancellation.Token);
        await shortDescriptionRequested;
        await cancellation.CancelAsync();

        Assert.That(async () => await save, Throws.InstanceOf<OperationCanceledException>());
        var entry = ChangeLog().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(entry.GetStructuredStateValue("Fields"), Is.EqualTo("Name"));
            Assert.That(entry.GetStructuredStateValue("ChangedBy"), Is.EqualTo(Administrator));
            Assert.That(
                _requests.Select(request => request.Method),
                Is.EqualTo(new[] { "setMyName", "setMyShortDescription" }));
        }
    }

    [Test]
    public async Task SaveTextsAsync_Accepted_LogsOneInformationEntryWithBotFieldsLanguageAndAdministrator()
    {
        await SaveCompleted(Change(name: NewName, description: NewDescription));

        var entry = ChangeLog().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(entry.Exception, Is.Null);
            Assert.That(entry.GetStructuredStateValue("BotName"), Is.EqualTo(TestBotName));
            Assert.That(entry.GetStructuredStateValue("Fields"), Is.EqualTo("Name, Description"));
            Assert.That(entry.GetStructuredStateValue("LanguageCode"), Is.EqualTo(string.Empty));
            Assert.That(entry.GetStructuredStateValue("ChangedBy"), Is.EqualTo(Administrator));
        }
    }

    [Test]
    public async Task SaveTextsAsync_Refused_LogsAWarningWithTheExceptionBotFieldLanguageFailureAndAdministrator()
    {
        Answer("setMyName", () => TelegramError(429, "Too Many Requests: retry after 3600", retryAfter: 3600));

        await SaveCompleted(Change(name: NewName, description: NewDescription));

        var warning = ChangeLog().Single(entry => entry.Level == LogLevel.Warning);
        var information = ChangeLog().Single(entry => entry.Level == LogLevel.Information);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(warning.Exception, Is.InstanceOf<ApiRequestException>());
            Assert.That(warning.GetStructuredStateValue("BotName"), Is.EqualTo(TestBotName));
            Assert.That(warning.GetStructuredStateValue("Fields"), Is.EqualTo("Name"));
            Assert.That(warning.GetStructuredStateValue("LanguageCode"), Is.EqualTo(string.Empty));
            Assert.That(warning.GetStructuredStateValue("FailureKind"), Is.EqualTo(nameof(BotProfileFailureKind.RateLimited)));
            Assert.That(warning.GetStructuredStateValue("ErrorCode"), Is.EqualTo("429"));
            Assert.That(warning.GetStructuredStateValue("ChangedBy"), Is.EqualTo(Administrator));
            Assert.That(information.GetStructuredStateValue("Fields"), Is.EqualTo("Description"));
        }
    }

    [Test]
    public async Task SaveTextsAsync_AcceptedRefusedAndUnreachable_LogsNoTextValueAndNoToken()
    {
        Answer("setMyName", () => TelegramError(400, "Bad Request"));
        _answers["setMyShortDescription"] = _ => throw new HttpRequestException("Connection refused");

        await SaveCompleted(AllTexts());

        var entries = _logger.Collector.GetSnapshot();
        Assert.That(entries, Has.Count.EqualTo(3));
        foreach (var entry in entries)
        {
            Assert.That(
                Everything(entry),
                Does.Not.Contain(NewName)
                    .And.Not.Contain(NewShortDescription)
                    .And.Not.Contain(NewDescription)
                    .And.Not.Contain(SecretPart));
        }
    }

    [Test]
    public async Task SaveTextsAsync_SendsNoRequestThatChangesTheBotOrItsWebhook()
    {
        await SaveCompleted(AllTexts());
        Answer("setMyName", () => TelegramError(400, "Bad Request"));
        await SaveCompleted(AllTexts());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                _requests.Select(request => request.Method).Distinct(),
                Is.EquivalentTo(WriteMethods.Concat(ReadMethods)));
            await _botService.DidNotReceiveWithAnyArgs().InitializeWebHook(default!);
            await _botService.DidNotReceiveWithAnyArgs().Pause();
            await _botService.DidNotReceiveWithAnyArgs().DropPendingUpdates();
            _botService.DidNotReceive().ReloadClient();
        }
    }

    [Test]
    public async Task SaveTextsAsync_AllSaved_RecordsTheTextsOfTheDefaultEntry()
    {
        await SaveCompleted(AllTexts());

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Administrator, Is.EqualTo(Administrator));
            Assert.That(entry.BotName, Is.EqualTo(TestBotName));
            Assert.That(entry.Action, Is.EqualTo(AdminActions.ProfileTexts));
            Assert.That(entry.Target, Is.Null);
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Done));
            Assert.That(entry.Reason, Is.Null);
            Assert.That(entry.Details, Is.EqualTo(new[]
            {
                new AdminHistoryDetail("changed", "Name"),
                new AdminHistoryDetail("changed", "ShortDescription"),
                new AdminHistoryDetail("changed", "Description")
            }));
        }
    }

    [Test]
    public async Task SaveTextsAsync_Language_RecordsTheLanguageCodeAsTheTarget()
    {
        await SaveCompleted(Change(name: NewName, languageCode: "ru"));

        Assert.That(_entries.Single().Target, Is.EqualTo("ru"));
    }

    [Test]
    public async Task SaveTextsAsync_SomeSaved_RecordsPartialWithTheFirstFailure()
    {
        Answer("setMyName", () => TelegramError(400, "Bad Request"));
        _answers["setMyDescription"] = _ => throw new HttpRequestException("Connection refused");

        await SaveCompleted(AllTexts());

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Partial));
            Assert.That(entry.Reason, Is.EqualTo("RefusedByTelegram"));
            Assert.That(entry.Details, Is.EqualTo(new[]
            {
                new AdminHistoryDetail("not-changed", "Name"),
                new AdminHistoryDetail("changed", "ShortDescription"),
                new AdminHistoryDetail("not-changed", "Description"),
                new AdminHistoryDetail("telegram-error", "400")
            }));
        }
    }

    [Test]
    public async Task SaveTextsAsync_NoneSaved_RecordsFailed()
    {
        _answers["setMyName"] = _ => throw new HttpRequestException("Connection refused");

        await SaveCompleted(Change(name: NewName));

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Failed));
            Assert.That(entry.Reason, Is.EqualTo("Unreachable"));
            Assert.That(entry.Details, Is.EqualTo(new[] { new AdminHistoryDetail("not-changed", "Name") }));
        }
    }

    [Test]
    public async Task SaveTextsAsync_DefaultTextsCannotBeRead_RecordsFailed()
    {
        Answer("getMyName", () => TelegramError(429, "Too Many Requests", retryAfter: 3600));

        await SaveCompleted(Change(name: NewName, languageCode: "ru"));

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Failed));
            Assert.That(entry.Reason, Is.EqualTo("RateLimited"));
            Assert.That(entry.Details, Does.Contain(new AdminHistoryDetail("telegram-error", "429")));
        }
    }

    [Test]
    public async Task SaveTextsAsync_CancelledByTheCaller_RecordsTheTextsSavedBefore()
    {
        var shortDescriptionRequested = NeverAnswer("setMyShortDescription");
        using var cancellation = new CancellationTokenSource();

        var save = _service.SaveTextsAsync(TestBotName, AllTexts(), cancellation.Token);
        await shortDescriptionRequested;
        await cancellation.CancelAsync();

        Assert.That(async () => await save, Throws.InstanceOf<OperationCanceledException>());
        Assert.That(_entries.Single().Details, Is.EqualTo(new[] { new AdminHistoryDetail("changed", "Name") }));
    }

    [Test]
    public async Task SaveTextsAsync_CancelledByTheCallerBeforeAnyOutcome_RecordsNothing()
    {
        var nameRequested = NeverAnswer("setMyName");
        using var cancellation = new CancellationTokenSource();

        var save = _service.SaveTextsAsync(TestBotName, AllTexts(), cancellation.Token);
        await nameRequested;
        await cancellation.CancelAsync();

        Assert.That(async () => await save, Throws.InstanceOf<OperationCanceledException>());
        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task SaveTextsAsync_EmptyOrRejectedChange_RecordsNothing()
    {
        await _service.SaveTextsAsync(TestBotName, Change());
        await _service.SaveTextsAsync(TestBotName, Change(name: "   "));

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task SaveTextsAsync_BotWithoutAUsableToken_RecordsNothing()
    {
        _botService.Client.Returns(_ => throw new BotNotConfiguredException(TestBotName));

        await _service.SaveTextsAsync(TestBotName, AllTexts());

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task SaveTextsAsync_RecordsNoProfileText()
    {
        Answer("setMyName", () => TelegramError(400, "Bad Request"));

        await SaveCompleted(AllTexts());

        Assert.That(
            JsonSerializer.Serialize(_entries.Single()),
            Does.Not.Contain(NewName)
                .And.Not.Contain(NewShortDescription)
                .And.Not.Contain(NewDescription)
                .And.Not.Contain(SecretPart));
    }

    private sealed class RecordingHandler(BotProfileServiceSaveTests fixture) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var method = request.RequestUri!.Segments[^1];
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            fixture._requests.Enqueue((method, body));

            return fixture._answers.TryGetValue(method, out var answer)
                ? await answer(cancellationToken)
                : TelegramError(404, "Not Found");
        }
    }
}
