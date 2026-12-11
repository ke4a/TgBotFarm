using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.HostedServices;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using static BotFarm.UnitTests.HostedServices.HostedServiceTestHelpers;

namespace BotFarm.UnitTests.HostedServices;

[TestFixture]
public class AppSettingsStartupServiceTests
{
    private IAppSettingsStore _store = null!;
    private AppSettingsProvider _provider = null!;
    private ManualTimeProvider _timeProvider = null!;
    private int _reads;
    private int _failuresBeforeSuccess;

    [SetUp]
    public void SetUp()
    {
        _reads = 0;
        _failuresBeforeSuccess = 0;
        _store = Substitute.For<IAppSettingsStore>();
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var read = Interlocked.Increment(ref _reads);
            if (read <= _failuresBeforeSuccess)
            {
                throw new PersistenceException("The store is down.");
            }

            return Task.FromResult(
                StoredAppSettingsFactory.Of(new BackupSettingsDocument { Version = 1, KeepOnServer = 12 }));
        });
        var validator = Substitute.For<IAppSettingsValidator>();
        validator.Validate(Arg.Any<AppSettingsDocument>(), Arg.Any<SftpSecrets>()).Returns([]);
        _provider = new AppSettingsProvider(_store, validator, TestAppSettingsProtector.Create(), NullLogger<AppSettingsProvider>.Instance);
        _timeProvider = new ManualTimeProvider();
    }

    private AppSettingsStartupService CreateService() =>
        new(_provider, _timeProvider, NullLogger<AppSettingsStartupService>.Instance);

    [Test]
    public async Task ExecuteAsync_LoadsTheSettingsOnceAtStart()
    {
        using var service = CreateService();

        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_reads, Is.EqualTo(1));
            Assert.That(_provider.IsLoaded, Is.True);
            Assert.That(((BackupSettingsDocument)_provider.GetSettings(AppSettingsGroup.Backups)).KeepOnServer, Is.EqualTo(12));
            Assert.That(_timeProvider.ActiveTimerCount, Is.Zero);
        }
    }

    [Test]
    public async Task ExecuteAsync_AfterFailures_RetriesWithDoublingDelaysFromFiveSecondsToFiveMinutesUntilALoadSucceeds()
    {
        _failuresBeforeSuccess = 8;
        using var service = CreateService();
        await service.StartAsync(CancellationToken.None);

        var expectedDelays = new[] { 5, 10, 20, 40, 80, 160, 300, 300 };
        foreach (var (seconds, attempt) in expectedDelays.Select((seconds, index) => (seconds, index + 1)))
        {
            await WaitUntilAsync(() => _reads == attempt && _timeProvider.ActiveTimerCount == 1, $"attempt {attempt} failed");
            Assert.That(
                _timeProvider.NextTimerDueAt,
                Is.EqualTo(_timeProvider.GetUtcNow() + TimeSpan.FromSeconds(seconds)),
                $"delay after attempt {attempt}");
            Assert.That(_provider.IsLoaded, Is.False);

            _timeProvider.Advance(TimeSpan.FromSeconds(seconds));
        }

        await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_reads, Is.EqualTo(9));
            Assert.That(_provider.IsLoaded, Is.True);
            Assert.That(_timeProvider.ActiveTimerCount, Is.Zero);
        }
    }

    [Test]
    public async Task ExecuteAsync_WhenStoppedWhileWaitingToRetry_EndsQuietlyWithoutAnotherAttempt()
    {
        _failuresBeforeSuccess = int.MaxValue;
        using var service = CreateService();
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => _timeProvider.ActiveTimerCount == 1, "the first retry is scheduled");

        await service.StopAsync(CancellationToken.None);
        _timeProvider.Advance(TimeSpan.FromMinutes(10));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(service.ExecuteTask!.IsCompletedSuccessfully, Is.True);
            Assert.That(_reads, Is.EqualTo(1));
            Assert.That(_provider.IsLoaded, Is.False);
        }
    }

    [Test]
    public async Task ExecuteAsync_WhenStoppedDuringALoad_EndsQuietly()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(async call =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>());
            return (IReadOnlyList<StoredAppSettings>)[];
        });
        using var service = CreateService();
        await service.StartAsync(CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await service.StopAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(service.ExecuteTask!.IsCompletedSuccessfully, Is.True);
            Assert.That(_provider.IsLoaded, Is.False);
            Assert.That(_timeProvider.ActiveTimerCount, Is.Zero);
        }
    }
}
