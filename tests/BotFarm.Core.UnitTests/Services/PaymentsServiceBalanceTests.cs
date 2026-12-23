using System.Net;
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
public class PaymentsServiceBalanceTests
{
    private const string BotName = "TestBot";
    private const string Token = "123456:TEST-TOKEN-SECRET-PART-abcdefghijklmnop";
    private const string SecretPart = "TEST-TOKEN-SECRET-PART";

    private IBotService _botService = null!;
    private FakeLogger<PaymentsService> _logger = null!;
    private PaymentsService _service = null!;
    private int _requests;

    [SetUp]
    public void SetUp()
    {
        _requests = 0;
        _botService = Substitute.For<IBotService>();
        var registry = Substitute.For<IBotRegistry>();
        registry.GetService<IBotService>(BotName).Returns(_botService);
        _logger = new FakeLogger<PaymentsService>();
        _service = new PaymentsService(
            Substitute.For<IPaymentSettingsStore>(),
            registry,
            new JsonLocalizationService(),
            new ManualTimeProvider(),
            Substitute.For<IAdminHistory>(),
            _logger);
    }

    private void UseTelegram(Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var handler = new FakeHttpMessageHandler(request =>
        {
            _requests++;
            Assert.That(request.RequestUri!.Segments[^1], Is.EqualTo("getMyStarBalance"));
            return answer(request);
        });
        _botService.Client.Returns(new TelegramBotClient(new TelegramBotClientOptions(Token), new HttpClient(handler)));
    }

    private static HttpResponseMessage Balance(string json) =>
        FakeHttpMessageHandler.JsonResponse($$"""{"ok":true,"result":{{json}}}""");

    private static HttpResponseMessage TelegramError(HttpStatusCode code, string description) =>
        new(code)
        {
            Content = new StringContent(
                $$"""{"ok":false,"error_code":{{(int)code}},"description":"{{description}}"}""",
                System.Text.Encoding.UTF8,
                "application/json")
        };

    [Test]
    public async Task GetStarBalanceAsync_ReturnsTheAmountTelegramReports()
    {
        UseTelegram(_ => Balance("""{"amount":1250}"""));

        var result = await _service.GetStarBalanceAsync(BotName);

        Assert.That(result, Is.EqualTo(new StarBalanceResult.Loaded(1250)));
        Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
    }

    [Test]
    public async Task GetStarBalanceAsync_AmountBeyondTheIntRange_IsReturnedWhole()
    {
        UseTelegram(_ => Balance("""{"amount":5000000000}"""));

        var result = await _service.GetStarBalanceAsync(BotName);

        Assert.That(result, Is.EqualTo(new StarBalanceResult.Loaded(5_000_000_000)));
    }

    [Test]
    public async Task GetStarBalanceAsync_FractionalPart_IsIgnored()
    {
        UseTelegram(_ => Balance("""{"amount":7,"nanostar_amount":999999999}"""));

        var result = await _service.GetStarBalanceAsync(BotName);

        Assert.That(result, Is.EqualTo(new StarBalanceResult.Loaded(7)));
    }

    [Test]
    public async Task GetStarBalanceAsync_BotWithoutAUsableToken_IsNotConfiguredAndSendsNothing()
    {
        _botService.Client.Returns(_ => throw new BotNotConfiguredException(BotName));

        var result = await _service.GetStarBalanceAsync(BotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new StarBalanceResult.NotConfigured()));
            Assert.That(_requests, Is.Zero);
            Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
        }
    }

    [Test]
    public async Task GetStarBalanceAsync_TelegramRefusesTheRequest_FailsAndLogsTheExceptionWithoutTheToken()
    {
        UseTelegram(_ => TelegramError(HttpStatusCode.Unauthorized, "Unauthorized"));

        var result = await _service.GetStarBalanceAsync(BotName);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new StarBalanceResult.Failed()));
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Error));
            Assert.That(entry.Exception, Is.InstanceOf<ApiRequestException>());
            Assert.That(entry.GetStructuredStateValue("BotName"), Is.EqualTo(BotName));
            Assert.That($"{entry.Message} {entry.Exception}", Does.Not.Contain(SecretPart));
        }
    }

    [Test]
    public async Task GetStarBalanceAsync_TelegramCannotBeReached_FailsAndLogsTheExceptionWithoutTheToken()
    {
        UseTelegram(_ => throw new HttpRequestException("Connection refused"));

        var result = await _service.GetStarBalanceAsync(BotName);

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new StarBalanceResult.Failed()));
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Error));
            Assert.That(entry.Exception?.ToString(), Does.Contain("Connection refused"));
            Assert.That($"{entry.Message} {entry.Exception}", Does.Not.Contain(SecretPart));
        }
    }

    [Test]
    public void GetStarBalanceAsync_RequestTheCallerCancelled_IsCancelledInsteadOfFailed()
    {
        using var cancellation = new CancellationTokenSource();
        UseTelegram(_ =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        });

        Assert.That(
            async () => await _service.GetStarBalanceAsync(BotName, cancellation.Token),
            Throws.InstanceOf<OperationCanceledException>());
        Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
    }
}
