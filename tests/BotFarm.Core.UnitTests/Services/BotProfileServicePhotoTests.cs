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
public class BotProfileServicePhotoTests
{
    private const string TestBotName = "TestBot";
    private const string Administrator = "alice";
    private const string Token = "123456:TEST-TOKEN-SECRET-PART-abcdefghijklmnop";
    private const string SecretPart = "TEST-TOKEN-SECRET-PART";

    // The name requests that download a file are recorded and answered under.
    private const string Download = "download";

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x01, 0x02];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
    private static readonly byte[] StoredPhoto = [0xFF, 0xD8, 0xFF, 0xDB, 0x11, 0x22, 0x33];
    private static readonly byte[] NewerPhoto = [0xFF, 0xD8, 0xFF, 0xDB, 0x44, 0x55, 0x66, 0x77];

    private ConcurrentQueue<Request> _requests = default!;
    private Dictionary<string, Func<CancellationToken, Task<HttpResponseMessage>>> _answers = default!;
    private IBotService _botService = default!;
    private FakeLogger<BotProfileService> _logger = default!;
    private BotProfileService _service = default!;
    private IAdminHistory _history = null!;
    private List<AdminHistoryEntry> _entries = null!;

    [SetUp]
    public void SetUp()
    {
        _requests = new ConcurrentQueue<Request>();
        _answers = new Dictionary<string, Func<CancellationToken, Task<HttpResponseMessage>>>();
        AnswerPhotoSizes(("tiny", 90), ("small", 160), ("medium", 320), ("large", 640));
        Answer("getFile", () => Result("""{"file_id":"small","file_unique_id":"u","file_size":7,"file_path":"photos/file_1.jpg"}"""));
        Answer(Download, () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(StoredPhoto) });
        Answer("setMyProfilePhoto", () => Result("true"));
        Answer("removeMyProfilePhoto", () => Result("true"));

        _botService = Substitute.For<IBotService>();
        var httpClient = new HttpClient(new RecordingHandler(this)) { Timeout = TimeSpan.FromSeconds(5) };
        _botService.Client.Returns(new TelegramBotClient(new TelegramBotClientOptions(Token), httpClient));

        var botRegistry = Substitute.For<IBotRegistry>();
        botRegistry.GetService<IBotService>(TestBotName).Returns(_botService);

        _logger = new FakeLogger<BotProfileService>();
        _history = Substitute.For<IAdminHistory>();
        _entries = [];
        _history.RecordAsync(Arg.Do<AdminHistoryEntry>(_entries.Add));
        _service = new BotProfileService(
            botRegistry,
            Substitute.For<IBotSettingsService>(),
            Substitute.For<ILocalizationService>(),
            new ManualTimeProvider(),
            _history,
            _logger);
    }

    private void Answer(string method, Func<HttpResponseMessage> answer) =>
        _answers[method] = _ => Task.FromResult(answer());

    private void AnswerPhotoSizes(params (string FileId, int Width)[] sizes)
    {
        var json = string.Join(',', sizes.Select(size =>
            $$"""{"file_id":"{{size.FileId}}","file_unique_id":"u-{{size.FileId}}","width":{{size.Width}},"height":{{size.Width}}}"""));
        Answer("getUserProfilePhotos", () => Result($$"""{"total_count":1,"photos":[[{{json}}]]}"""));
    }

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

    private List<Request> Requests(string method) => _requests.Where(request => request.Method == method).ToList();

    private static JsonElement Json(Request request) => JsonDocument.Parse(request.Body).RootElement;

    private static BotProfileFieldOutcome Outcome(BotProfileChangeResult result)
    {
        Assert.That(result, Is.InstanceOf<BotProfileChangeResult.Completed>());
        return ((BotProfileChangeResult.Completed)result).Outcome;
    }

    private static string Everything(FakeLogRecord entry) =>
        $"{entry.Message} {string.Join(' ', entry.StructuredState?.Select(pair => pair.Value) ?? [])} {entry.Exception}";

    [Test]
    public async Task LoadPhotoAsync_BotWithAPhoto_ReturnsTheBytesOfTheSmallestSizeOfAtLeast160Pixels()
    {
        var photo = await _service.LoadPhotoAsync(TestBotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(photo?.Jpeg, Is.EqualTo(StoredPhoto));
            Assert.That(Json(Requests("getFile").Single()).GetProperty("file_id").GetString(), Is.EqualTo("small"));
            Assert.That(Requests(Download).Single().Path, Does.EndWith("/photos/file_1.jpg"));
        }
    }

    [Test]
    public async Task LoadPhotoAsync_AsksForTheNewestPhotoOfTheBotsOwnAccount()
    {
        await _service.LoadPhotoAsync(TestBotName);

        var request = Json(Requests("getUserProfilePhotos").Single());
        using (Assert.EnterMultipleScope())
        {
            Assert.That(request.GetProperty("user_id").GetInt64(), Is.EqualTo(123456));
            Assert.That(request.GetProperty("limit").GetInt32(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task LoadPhotoAsync_NoSizeOf160Pixels_DownloadsTheLargest()
    {
        AnswerPhotoSizes(("tiny", 60), ("largest", 120), ("smaller", 90));

        var photo = await _service.LoadPhotoAsync(TestBotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(photo?.Jpeg, Is.EqualTo(StoredPhoto));
            Assert.That(Json(Requests("getFile").Single()).GetProperty("file_id").GetString(), Is.EqualTo("largest"));
        }
    }

    [Test]
    public async Task LoadPhotoAsync_BotWithoutAPhoto_ReturnsNothingDownloadsNothingAndLogsNothing()
    {
        Answer("getUserProfilePhotos", () => Result("""{"total_count":0,"photos":[]}"""));

        var photo = await _service.LoadPhotoAsync(TestBotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(photo, Is.Null);
            Assert.That(_requests.Select(request => request.Method), Is.EqualTo(new[] { "getUserProfilePhotos" }));
            Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
        }
    }

    [TestCase("getUserProfilePhotos")]
    [TestCase("getFile")]
    public async Task LoadPhotoAsync_RefusedRequest_ReturnsNothingAndLogsAWarningWithTheException(string method)
    {
        Answer(method, () => TelegramError(400, "Bad Request"));

        var photo = await _service.LoadPhotoAsync(TestBotName);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(photo, Is.Null);
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(entry.Exception, Is.InstanceOf<ApiRequestException>());
            Assert.That(entry.GetStructuredStateValue("BotName"), Is.EqualTo(TestBotName));
            Assert.That(entry.GetStructuredStateValue("ErrorCode"), Is.EqualTo("400"));
            Assert.That(Requests(Download), Is.Empty);
        }
    }

    [Test]
    public async Task LoadPhotoAsync_FailedDownload_ReturnsNothingAndLogsAWarningWithTheExceptionAndNoToken()
    {
        Answer(Download, () => new HttpResponseMessage(HttpStatusCode.NotFound));

        var photo = await _service.LoadPhotoAsync(TestBotName);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(photo, Is.Null);
            Assert.That(Requests(Download), Has.Count.EqualTo(1));
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(entry.Exception, Is.Not.Null);
            Assert.That(Everything(entry), Does.Not.Contain(SecretPart));
        }
    }

    [Test]
    public async Task LoadPhotoAsync_TelegramCannotBeReached_ReturnsNothingAndLogsAWarningWithTheException()
    {
        _answers["getUserProfilePhotos"] = _ => throw new HttpRequestException("Connection refused");

        var photo = await _service.LoadPhotoAsync(TestBotName);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(photo, Is.Null);
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(entry.Exception?.ToString(), Does.Contain("Connection refused"));
            Assert.That(entry.GetStructuredStateValue("ErrorCode"), Is.Null);
        }
    }

    [Test]
    public async Task LoadPhotoAsync_BotWithoutAUsableToken_ReturnsNothingAndSendsNothing()
    {
        _botService.Client.Returns(_ => throw new BotNotConfiguredException(TestBotName));

        var photo = await _service.LoadPhotoAsync(TestBotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(photo, Is.Null);
            Assert.That(_requests, Is.Empty);
        }
    }

    [Test]
    public async Task LoadPhotoAsync_CancelledByTheCaller_ThrowsAndLogsNothing()
    {
        var arrived = NeverAnswer(Download);
        using var cancellation = new CancellationTokenSource();

        var load = _service.LoadPhotoAsync(TestBotName, cancellation.Token);
        await arrived;
        await cancellation.CancelAsync();

        Assert.That(async () => await load, Throws.InstanceOf<OperationCanceledException>());
        Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
    }

    [Test]
    public async Task LoadPhotoAsync_SamePhotoAsLastTime_ReturnsItWithoutDownloadingItAgain()
    {
        await _service.LoadPhotoAsync(TestBotName);

        var photo = await _service.LoadPhotoAsync(TestBotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(photo?.Jpeg, Is.EqualTo(StoredPhoto));
            Assert.That(Requests("getUserProfilePhotos"), Has.Count.EqualTo(2));
            Assert.That(Requests("getFile"), Has.Count.EqualTo(1));
            Assert.That(Requests(Download), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task LoadPhotoAsync_AnotherPhotoThanLastTime_DownloadsIt()
    {
        await _service.LoadPhotoAsync(TestBotName);
        AnswerPhotoSizes(("newer", 160));
        Answer(Download, () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(NewerPhoto) });

        var photo = await _service.LoadPhotoAsync(TestBotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(photo?.Jpeg, Is.EqualTo(NewerPhoto));
            Assert.That(Json(Requests("getFile").Last()).GetProperty("file_id").GetString(), Is.EqualTo("newer"));
            Assert.That(_service.GetKnownPhoto(TestBotName)?.Jpeg, Is.EqualTo(NewerPhoto));
        }
    }

    [Test]
    public async Task LoadPhotoAsync_TelegramCannotBeReached_ReturnsThePhotoReadBeforeAndLogsAWarning()
    {
        await _service.LoadPhotoAsync(TestBotName);
        _answers["getUserProfilePhotos"] = _ => throw new HttpRequestException("Connection refused");

        var photo = await _service.LoadPhotoAsync(TestBotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(photo?.Jpeg, Is.EqualTo(StoredPhoto));
            Assert.That(_logger.Collector.GetSnapshot().Select(entry => entry.Level), Is.EqualTo(new[] { LogLevel.Warning }));
        }
    }

    [Test]
    public void GetKnownPhoto_NoPhotoReadYet_IsNothingAndSendsNothing()
    {
        var photo = _service.GetKnownPhoto(TestBotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(photo, Is.Null);
            Assert.That(_requests, Is.Empty);
        }
    }

    [Test]
    public async Task GetKnownPhoto_AfterARead_IsThatPhotoWithoutAnotherRequest()
    {
        await _service.LoadPhotoAsync(TestBotName);
        var requestsOfTheRead = _requests.Count;

        var photo = _service.GetKnownPhoto(TestBotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(photo?.Jpeg, Is.EqualTo(StoredPhoto));
            Assert.That(_requests, Has.Count.EqualTo(requestsOfTheRead));
        }
    }

    [Test]
    public async Task GetKnownPhoto_AfterAReadThatFoundNoPhoto_IsNothing()
    {
        await _service.LoadPhotoAsync(TestBotName);
        Answer("getUserProfilePhotos", () => Result("""{"total_count":0,"photos":[]}"""));
        await _service.LoadPhotoAsync(TestBotName);

        Assert.That(_service.GetKnownPhoto(TestBotName), Is.Null);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task GetKnownPhoto_AfterThePhotoWasSetOrRemoved_IsNothingUntilItIsReadAgain(bool removed)
    {
        await _service.LoadPhotoAsync(TestBotName);

        if (removed)
        {
            await _service.RemovePhotoAsync(TestBotName, Administrator);
        }
        else
        {
            await _service.SetPhotoAsync(TestBotName, Png, Administrator);
        }

        Assert.That(_service.GetKnownPhoto(TestBotName), Is.Null);
    }

    [Test]
    public async Task GetKnownPhoto_AfterAChangeTelegramRefused_IsStillThePhotoReadBefore()
    {
        await _service.LoadPhotoAsync(TestBotName);
        Answer("setMyProfilePhoto", () => TelegramError(400, "Bad Request: PHOTO_INVALID_DIMENSIONS"));

        await _service.SetPhotoAsync(TestBotName, Png, Administrator);

        Assert.That(_service.GetKnownPhoto(TestBotName)?.Jpeg, Is.EqualTo(StoredPhoto));
    }

    [Test]
    public async Task GetKnownPhoto_TokenOfAnotherTelegramAccount_IsNothing()
    {
        await _service.LoadPhotoAsync(TestBotName);
        var httpClient = new HttpClient(new RecordingHandler(this)) { Timeout = TimeSpan.FromSeconds(5) };
        _botService.Client.Returns(
            new TelegramBotClient(new TelegramBotClientOptions("654321:ANOTHER-TOKEN-abcdefghijklmnop"), httpClient));

        Assert.That(_service.GetKnownPhoto(TestBotName), Is.Null);
    }

    [Test]
    public async Task GetKnownPhoto_BotWithoutAUsableToken_IsNothing()
    {
        await _service.LoadPhotoAsync(TestBotName);
        _botService.Client.Returns(_ => throw new BotNotConfiguredException(TestBotName));

        Assert.That(_service.GetKnownPhoto(TestBotName), Is.Null);
    }

    [Test]
    public async Task SetPhotoAsync_Jpeg_IsUploadedUnchangedAsANewFile()
    {
        var result = await _service.SetPhotoAsync(TestBotName, Jpeg, Administrator);

        var request = _requests.Single();
        var file = request.Files.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Outcome(result), Is.EqualTo(new BotProfileFieldOutcome(BotProfileField.Photo, true, null)));
            Assert.That(request.Method, Is.EqualTo("setMyProfilePhoto"));
            Assert.That(file.Bytes, Is.EqualTo(Jpeg));
            Assert.That(file.FileName, Is.EqualTo("photo.jpg"));
            Assert.That(request.Body, Does.Contain("static").And.Contain("attach://"));
        }
    }

    [Test]
    public async Task SetPhotoAsync_Png_IsUploadedUnchangedAsANewFile()
    {
        var result = await _service.SetPhotoAsync(TestBotName, Png, Administrator);

        var file = _requests.Single().Files.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Outcome(result).Saved, Is.True);
            Assert.That(file.Bytes, Is.EqualTo(Png));
            Assert.That(file.FileName, Is.EqualTo("photo.png"));
        }
    }

    [Test]
    public async Task SetPhotoAsync_FileOfExactly10Mb_IsUploaded()
    {
        var photo = new byte[BotProfileRules.MaxPhotoBytes];
        Jpeg.CopyTo(photo, 0);

        var result = await _service.SetPhotoAsync(TestBotName, photo, Administrator);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Outcome(result).Saved, Is.True);
            Assert.That(_requests.Single().Files.Single().Bytes, Has.Length.EqualTo(BotProfileRules.MaxPhotoBytes));
        }
    }

    [Test]
    public async Task SetPhotoAsync_FileOver10Mb_IsRejectedWithoutARequest()
    {
        var photo = new byte[BotProfileRules.MaxPhotoBytes + 1];
        Jpeg.CopyTo(photo, 0);

        var result = await _service.SetPhotoAsync(TestBotName, photo, Administrator);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new BotProfileChangeResult.Rejected()));
            Assert.That(_requests, Is.Empty);
        }
    }

    [TestCase(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 0x01, 0x00 }, TestName = "SetPhotoAsync_Gif_IsRejectedWithoutARequest")]
    [TestCase(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37 }, TestName = "SetPhotoAsync_Pdf_IsRejectedWithoutARequest")]
    [TestCase(new byte[] { 0xFF, 0xD8 }, TestName = "SetPhotoAsync_CutOffJpegSignature_IsRejectedWithoutARequest")]
    [TestCase(new byte[0], TestName = "SetPhotoAsync_EmptyFile_IsRejectedWithoutARequest")]
    public async Task SetPhotoAsync_NeitherJpegNorPng_IsRejectedWithoutARequest(byte[] photo)
    {
        var result = await _service.SetPhotoAsync(TestBotName, photo, Administrator);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new BotProfileChangeResult.Rejected()));
            Assert.That(_requests, Is.Empty);
        }
    }

    [Test]
    public async Task SetPhotoAsync_FileOver10Mb_LogsTheTooLargeProblem()
    {
        var photo = new byte[BotProfileRules.MaxPhotoBytes + 1];
        Jpeg.CopyTo(photo, 0);

        await _service.SetPhotoAsync(TestBotName, photo, Administrator);

        Assert.That(_logger.Collector.GetSnapshot().Single().GetStructuredStateValue("Problems"), Is.EqualTo("TooLarge"));
    }

    [Test]
    public async Task SetPhotoAsync_Rejected_LogsOneWarningWithBotFieldProblemAndAdministrator()
    {
        await _service.SetPhotoAsync(TestBotName, [0x47, 0x49, 0x46], Administrator);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(entry.GetStructuredStateValue("BotName"), Is.EqualTo(TestBotName));
            Assert.That(entry.GetStructuredStateValue("Fields"), Is.EqualTo(nameof(BotProfileField.Photo)));
            Assert.That(entry.GetStructuredStateValue("Problems"), Is.EqualTo("UnsupportedFormat"));
            Assert.That(entry.GetStructuredStateValue("ChangedBy"), Is.EqualTo(Administrator));
        }
    }

    [Test]
    public async Task SetPhotoAsync_Refused_IsReportedInTheOutcomeWithTheErrorCode()
    {
        Answer("setMyProfilePhoto", () => TelegramError(400, "Bad Request: PHOTO_INVALID_DIMENSIONS"));

        var result = await _service.SetPhotoAsync(TestBotName, Jpeg, Administrator);

        Assert.That(Outcome(result), Is.EqualTo(new BotProfileFieldOutcome(
            BotProfileField.Photo,
            false,
            new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null))));
    }

    [Test]
    public async Task SetPhotoAsync_TooManyRequests_IsRateLimitedWithTheWait()
    {
        // Longer than the wait the client sits out by itself.
        Answer("setMyProfilePhoto", () => TelegramError(429, "Too Many Requests: retry after 3600", retryAfter: 3600));

        var result = await _service.SetPhotoAsync(TestBotName, Jpeg, Administrator);

        Assert.That(Outcome(result), Is.EqualTo(new BotProfileFieldOutcome(
            BotProfileField.Photo,
            false,
            new BotProfileFailure(BotProfileFailureKind.RateLimited, 429, TimeSpan.FromHours(1)))));
    }

    [Test]
    public async Task SetPhotoAsync_TelegramCannotBeReached_IsReportedAsUnreachable()
    {
        _answers["setMyProfilePhoto"] = _ => throw new HttpRequestException("Connection refused");

        var result = await _service.SetPhotoAsync(TestBotName, Jpeg, Administrator);

        Assert.That(Outcome(result), Is.EqualTo(new BotProfileFieldOutcome(
            BotProfileField.Photo,
            false,
            new BotProfileFailure(BotProfileFailureKind.Unreachable, null, null))));
    }

    [Test]
    public async Task SetPhotoAsync_BotWithoutAUsableToken_IsNotConfiguredAndSendsNothing()
    {
        _botService.Client.Returns(_ => throw new BotNotConfiguredException(TestBotName));

        var result = await _service.SetPhotoAsync(TestBotName, Jpeg, Administrator);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.InstanceOf<BotProfileChangeResult.NotConfigured>());
            Assert.That(_requests, Is.Empty);
        }
    }

    [Test]
    public async Task SetPhotoAsync_Accepted_LogsOneInformationEntryWithBotFieldAndAdministrator()
    {
        await _service.SetPhotoAsync(TestBotName, Jpeg, Administrator);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(entry.Exception, Is.Null);
            Assert.That(entry.GetStructuredStateValue("BotName"), Is.EqualTo(TestBotName));
            Assert.That(entry.GetStructuredStateValue("Fields"), Is.EqualTo(nameof(BotProfileField.Photo)));
            Assert.That(entry.GetStructuredStateValue("Change"), Is.EqualTo("set"));
            Assert.That(entry.GetStructuredStateValue("ChangedBy"), Is.EqualTo(Administrator));
            Assert.That(Everything(entry), Does.Not.Contain(SecretPart));
        }
    }

    [Test]
    public async Task SetPhotoAsync_Refused_LogsAWarningWithTheExceptionBotFieldFailureAndAdministratorAndNoToken()
    {
        Answer("setMyProfilePhoto", () => TelegramError(429, "Too Many Requests: retry after 3600", retryAfter: 3600));

        await _service.SetPhotoAsync(TestBotName, Jpeg, Administrator);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(entry.Exception, Is.InstanceOf<ApiRequestException>());
            Assert.That(entry.GetStructuredStateValue("BotName"), Is.EqualTo(TestBotName));
            Assert.That(entry.GetStructuredStateValue("Fields"), Is.EqualTo(nameof(BotProfileField.Photo)));
            Assert.That(entry.GetStructuredStateValue("FailureKind"), Is.EqualTo(nameof(BotProfileFailureKind.RateLimited)));
            Assert.That(entry.GetStructuredStateValue("ErrorCode"), Is.EqualTo("429"));
            Assert.That(entry.GetStructuredStateValue("ChangedBy"), Is.EqualTo(Administrator));
            Assert.That(Everything(entry), Does.Not.Contain(SecretPart));
        }
    }

    [Test]
    public async Task SetPhotoAsync_CancelledByTheCaller_ThrowsAndLogsNothing()
    {
        var arrived = NeverAnswer("setMyProfilePhoto");
        using var cancellation = new CancellationTokenSource();

        var upload = _service.SetPhotoAsync(TestBotName, Jpeg, Administrator, cancellation.Token);
        await arrived;
        await cancellation.CancelAsync();

        Assert.That(async () => await upload, Throws.InstanceOf<OperationCanceledException>());
        Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
    }

    [Test]
    public async Task RemovePhotoAsync_AsksTelegramToRemoveThePhoto()
    {
        var result = await _service.RemovePhotoAsync(TestBotName, Administrator);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Outcome(result), Is.EqualTo(new BotProfileFieldOutcome(BotProfileField.Photo, true, null)));
            Assert.That(_requests.Select(request => request.Method), Is.EqualTo(new[] { "removeMyProfilePhoto" }));
        }
    }

    [Test]
    public async Task RemovePhotoAsync_Refused_IsReportedInTheOutcomeAndLoggedAsAWarningWithTheException()
    {
        Answer("removeMyProfilePhoto", () => TelegramError(400, "Bad Request"));

        var result = await _service.RemovePhotoAsync(TestBotName, Administrator);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Outcome(result), Is.EqualTo(new BotProfileFieldOutcome(
                BotProfileField.Photo,
                false,
                new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null))));
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(entry.Exception, Is.InstanceOf<ApiRequestException>());
            Assert.That(entry.GetStructuredStateValue("Fields"), Is.EqualTo(nameof(BotProfileField.Photo)));
            Assert.That(entry.GetStructuredStateValue("ChangedBy"), Is.EqualTo(Administrator));
        }
    }

    [Test]
    public async Task RemovePhotoAsync_TooManyRequests_IsRateLimitedWithTheWait()
    {
        Answer("removeMyProfilePhoto", () => TelegramError(429, "Too Many Requests: retry after 3600", retryAfter: 3600));

        var result = await _service.RemovePhotoAsync(TestBotName, Administrator);

        Assert.That(
            Outcome(result).Failure,
            Is.EqualTo(new BotProfileFailure(BotProfileFailureKind.RateLimited, 429, TimeSpan.FromHours(1))));
    }

    [Test]
    public async Task RemovePhotoAsync_Accepted_LogsOneInformationEntryWithBotFieldAndAdministrator()
    {
        await _service.RemovePhotoAsync(TestBotName, Administrator);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(entry.GetStructuredStateValue("BotName"), Is.EqualTo(TestBotName));
            Assert.That(entry.GetStructuredStateValue("Fields"), Is.EqualTo(nameof(BotProfileField.Photo)));
            Assert.That(entry.GetStructuredStateValue("Change"), Is.EqualTo("removed"));
            Assert.That(entry.GetStructuredStateValue("ChangedBy"), Is.EqualTo(Administrator));
        }
    }

    [Test]
    public async Task RemovePhotoAsync_BotWithoutAUsableToken_IsNotConfiguredAndSendsNothing()
    {
        _botService.Client.Returns(_ => throw new BotNotConfiguredException(TestBotName));

        var result = await _service.RemovePhotoAsync(TestBotName, Administrator);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.InstanceOf<BotProfileChangeResult.NotConfigured>());
            Assert.That(_requests, Is.Empty);
        }
    }

    [Test]
    public async Task RemovePhotoAsync_CancelledByTheCaller_ThrowsAndLogsNothing()
    {
        var arrived = NeverAnswer("removeMyProfilePhoto");
        using var cancellation = new CancellationTokenSource();

        var removal = _service.RemovePhotoAsync(TestBotName, Administrator, cancellation.Token);
        await arrived;
        await cancellation.CancelAsync();

        Assert.That(async () => await removal, Throws.InstanceOf<OperationCanceledException>());
        Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
    }

    [Test]
    public async Task PhotoOperations_SendNoRequestThatChangesTheBotOrItsWebhook()
    {
        await _service.LoadPhotoAsync(TestBotName);
        await _service.SetPhotoAsync(TestBotName, Jpeg, Administrator);
        await _service.RemovePhotoAsync(TestBotName, Administrator);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                _requests.Select(request => request.Method),
                Is.EqualTo(new[] { "getUserProfilePhotos", "getFile", Download, "setMyProfilePhoto", "removeMyProfilePhoto" }));
            await _botService.DidNotReceiveWithAnyArgs().InitializeWebHook(default!);
            await _botService.DidNotReceiveWithAnyArgs().Pause();
            await _botService.DidNotReceiveWithAnyArgs().DropPendingUpdates();
            _botService.DidNotReceive().ReloadClient();
        }
    }

    private sealed record Request(
        string Method,
        string Path,
        string Body,
        IReadOnlyList<(string? FileName, byte[] Bytes)> Files);

    [TestCase(false, AdminActions.ProfilePhotoSet)]
    [TestCase(true, AdminActions.ProfilePhotoRemove)]
    public async Task PhotoChange_Accepted_IsRecordedAsDone(bool remove, string action)
    {
        await (remove
            ? _service.RemovePhotoAsync(TestBotName, "alice")
            : _service.SetPhotoAsync(TestBotName, Jpeg, "alice"));

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Administrator, Is.EqualTo("alice"));
            Assert.That(entry.BotName, Is.EqualTo(TestBotName));
            Assert.That(entry.Action, Is.EqualTo(action));
            Assert.That(entry.Target, Is.Null);
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Done));
            Assert.That(entry.Reason, Is.Null);
            Assert.That(entry.Details, Is.Empty);
        }
    }

    [TestCase(false, "setMyProfilePhoto")]
    [TestCase(true, "removeMyProfilePhoto")]
    public async Task PhotoChange_Refused_IsRecordedAsFailedWithTheTelegramError(bool remove, string method)
    {
        Answer(method, () => TelegramError(400, "Bad Request"));

        await (remove
            ? _service.RemovePhotoAsync(TestBotName, "alice")
            : _service.SetPhotoAsync(TestBotName, Jpeg, "alice"));

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Failed));
            Assert.That(entry.Reason, Is.EqualTo("RefusedByTelegram"));
            Assert.That(entry.Details, Is.EqualTo(new[] { new AdminHistoryDetail("telegram-error", "400") }));
        }
    }

    [Test]
    public async Task SetPhotoAsync_CancelledByTheCaller_RecordsNothing()
    {
        var requested = NeverAnswer("setMyProfilePhoto");
        using var cancellation = new CancellationTokenSource();

        var change = _service.SetPhotoAsync(TestBotName, Jpeg, "alice", cancellation.Token);
        await requested;
        await cancellation.CancelAsync();

        Assert.That(async () => await change, Throws.InstanceOf<OperationCanceledException>());
        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task PhotoChange_WithARejectedPhotoOrWithoutAUsableToken_RecordsNothing()
    {
        await _service.SetPhotoAsync(TestBotName, [1, 2, 3], "alice");
        _botService.Client.Returns(_ => throw new BotNotConfiguredException(TestBotName));
        await _service.SetPhotoAsync(TestBotName, Jpeg, "alice");
        await _service.RemovePhotoAsync(TestBotName, "alice");

        Assert.That(_entries, Is.Empty);
    }

    private sealed class RecordingHandler(BotProfileServicePhotoTests fixture) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var method = path.StartsWith("/file/", StringComparison.Ordinal) ? Download : request.RequestUri.Segments[^1];
            var body = new StringBuilder();
            var files = new List<(string? FileName, byte[] Bytes)>();
            if (request.Content is MultipartFormDataContent multipart)
            {
                foreach (var part in multipart)
                {
                    if (part.Headers.ContentDisposition?.FileName is { } fileName)
                    {
                        files.Add((fileName.Trim('"'), await part.ReadAsByteArrayAsync(cancellationToken)));
                    }
                    else
                    {
                        body.Append(await part.ReadAsStringAsync(cancellationToken)).Append('\n');
                    }
                }
            }
            else if (request.Content is not null)
            {
                body.Append(await request.Content.ReadAsStringAsync(cancellationToken));
            }

            fixture._requests.Enqueue(new Request(method, path, body.ToString(), files));

            return fixture._answers.TryGetValue(method, out var answer)
                ? await answer(cancellationToken)
                : TelegramError(404, "Not Found");
        }
    }
}
