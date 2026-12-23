using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Payments;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class PaymentsServiceSettingsTests
{
    private const string BotName = "TestBot";

    private IPaymentSettingsStore _store = null!;
    private FakeLogger<PaymentsService> _logger = null!;
    private PaymentsService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _store = Substitute.For<IPaymentSettingsStore>();
        _logger = new FakeLogger<PaymentsService>();
        _service = new PaymentsService(_store, Substitute.For<IBotRegistry>(), new JsonLocalizationService(), new ManualTimeProvider(), Substitute.For<IAdminHistory>(), _logger);
    }

    [Test]
    public async Task GetSettingsAsync_ForABotWithoutStoredSettings_ReturnsTheDefaults()
    {
        _store.GetAsync(BotName, Arg.Any<CancellationToken>()).Returns((PaymentSettings?)null);

        var settings = await _service.GetSettingsAsync(BotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(settings.BotName, Is.EqualTo(BotName));
            Assert.That(settings.DonationsEnabled, Is.False);
            Assert.That(settings.PaymentSupportEnabled, Is.False);
            Assert.That(settings.DonationAmounts, Is.EqualTo(new[] { 10, 50, 100 }));
            Assert.That(settings.SupportContact, Is.Null);
            Assert.That(settings.Terms, Is.Empty);
        }
    }

    [Test]
    public async Task GetSettingsAsync_ForABotWithStoredSettings_ReturnsThem()
    {
        var stored = new PaymentSettings { BotName = BotName, DonationsEnabled = true, DonationAmounts = [7] };
        _store.GetAsync(BotName, Arg.Any<CancellationToken>()).Returns(stored);

        Assert.That(await _service.GetSettingsAsync(BotName), Is.SameAs(stored));
    }

    [Test]
    public async Task GetSettingsAsync_AfterTheFirstRead_ServesTheCachedSettingsWithoutReadingAgain()
    {
        _store.GetAsync(BotName, Arg.Any<CancellationToken>()).Returns((PaymentSettings?)null);

        var first = await _service.GetSettingsAsync(BotName);
        var second = await _service.GetSettingsAsync(BotName);

        Assert.That(second, Is.SameAs(first));
        await _store.Received(1).GetAsync(BotName, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task GetSettingsAsync_KeepsEachBotsSettingsApart()
    {
        _store.GetAsync("OtherBot", Arg.Any<CancellationToken>())
            .Returns(new PaymentSettings { BotName = "OtherBot", DonationsEnabled = true });
        _store.GetAsync(BotName, Arg.Any<CancellationToken>()).Returns((PaymentSettings?)null);

        var other = await _service.GetSettingsAsync("OtherBot");
        var own = await _service.GetSettingsAsync(BotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(other.DonationsEnabled, Is.True);
            Assert.That(own.DonationsEnabled, Is.False);
        }
    }

    [Test]
    public async Task GetSettingsAsync_WhenTheReadFails_ThrowsAndLogsTheExceptionOnce()
    {
        var failure = new PersistenceException("Could not read.");
        _store.GetAsync(BotName, Arg.Any<CancellationToken>()).ThrowsAsync(failure);

        var thrown = await Assert.ThrowsAsync<PersistenceException>(() => _service.GetSettingsAsync(BotName));

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(thrown, Is.SameAs(failure));
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Error));
            Assert.That(entry.Exception, Is.SameAs(failure));
            Assert.That(entry.Message, Does.Contain(BotName));
        }
    }

    [Test]
    public async Task GetSettingsAsync_AfterAFailedRead_ReadsAgainOnTheNextCall()
    {
        var stored = new PaymentSettings { BotName = BotName, DonationsEnabled = true };
        _store.GetAsync(BotName, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PaymentSettings?>(new PersistenceException("Could not read.")),
                Task.FromResult<PaymentSettings?>(stored));

        await Assert.ThrowsAsync<PersistenceException>(() => _service.GetSettingsAsync(BotName));
        var settings = await _service.GetSettingsAsync(BotName);

        Assert.That(settings, Is.SameAs(stored));
    }

    [Test]
    public async Task GetCachedSettings_BeforeAnyRead_HasEverythingOffWithoutReading()
    {
        var settings = _service.GetCachedSettings(BotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(settings.DonationsEnabled, Is.False);
            Assert.That(settings.PaymentSupportEnabled, Is.False);
        }

        await _store.DidNotReceiveWithAnyArgs().GetAsync(default!, default);
    }

    [Test]
    public async Task GetCachedSettings_AfterARead_ReturnsTheReadSettings()
    {
        _store.GetAsync(BotName, Arg.Any<CancellationToken>())
            .Returns(new PaymentSettings { BotName = BotName, DonationsEnabled = true, PaymentSupportEnabled = true });
        await _service.GetSettingsAsync(BotName);

        var settings = _service.GetCachedSettings(BotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(settings.DonationsEnabled, Is.True);
            Assert.That(settings.PaymentSupportEnabled, Is.True);
        }
    }

    [Test]
    public async Task GetCachedSettings_AfterAFailedRead_StillHasEverythingOff()
    {
        _store.GetAsync(BotName, Arg.Any<CancellationToken>()).ThrowsAsync(new PersistenceException("Could not read."));
        await Assert.ThrowsAsync<PersistenceException>(() => _service.GetSettingsAsync(BotName));

        Assert.That(_service.GetCachedSettings(BotName).DonationsEnabled, Is.False);
    }
}
