using BotFarm.HostedServices;
using BotFarm.TestKit;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using static BotFarm.UnitTests.HostedServices.HostedServiceTestHelpers;

namespace BotFarm.UnitTests.HostedServices;

[TestFixture]
public class PeriodicShutdownServiceTests
{
    private static readonly DateTimeOffset Start = new(2024, 01, 01, 04, 00, 00, TimeSpan.Zero);

    private IHostApplicationLifetime _appLifetime = null!;
    private ILogger<PeriodicShutdownService> _logger = null!;
    private ManualTimeProvider _timeProvider = null!;
    private TestOptionsMonitor<ScheduledJobsOptions> _options = null!;

    [SetUp]
    public void SetUp()
    {
        _appLifetime = Substitute.For<IHostApplicationLifetime>();
        _logger = Substitute.For<ILogger<PeriodicShutdownService>>();
        _timeProvider = new ManualTimeProvider(Start);
        _options = new TestOptionsMonitor<ScheduledJobsOptions>(new ScheduledJobsOptions());
    }

    private PeriodicShutdownService CreateService(int shutdownEveryHours)
    {
        _options.Set(new ScheduledJobsOptions { ShutdownEveryHours = shutdownEveryHours });
        return new PeriodicShutdownService(_appLifetime, _options, _timeProvider, _logger);
    }

    private void SetInterval(int hours) => _options.Set(new ScheduledJobsOptions { ShutdownEveryHours = hours });

    private Task WaitForTimerDueAt(DateTimeOffset dueAt) =>
        WaitUntilAsync(() => _timeProvider.ActiveTimerCount == 1 && _timeProvider.NextTimerDueAt == dueAt, $"the timer is due at {dueAt:u}");

    [Test]
    public async Task ExecuteAsync_DisabledInterval_WaitsWithoutTimerOrShutdown()
    {
        using var service = CreateService(0);

        await service.StartAsync(CancellationToken.None);
        await Task.Delay(50);
        _timeProvider.Advance(TimeSpan.FromDays(30));
        await Task.Delay(50);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_timeProvider.ActiveTimerCount, Is.Zero);
            Assert.That(service.ExecuteTask!.IsCompleted, Is.False);
        }

        _appLifetime.DidNotReceive().StopApplication();
    }

    [Test]
    public async Task ExecuteAsync_PositiveInterval_StopsApplicationAfterInterval()
    {
        using var service = CreateService(6);
        await service.StartAsync(CancellationToken.None);
        await WaitForTimerDueAt(Start + TimeSpan.FromHours(6));
        _appLifetime.DidNotReceive().StopApplication();

        _timeProvider.Advance(TimeSpan.FromHours(6));
        await WaitUntilAsync(() => _appLifetime.ReceivedCalls().Any(), "the application is stopped");
        await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));

        _appLifetime.Received(1).StopApplication();
        var entries = _logger.LoggedEntries();
        Assert.That(entries, Has.Count.EqualTo(1));
        Assert.That(entries[0].Level, Is.EqualTo(LogLevel.Warning));
        Assert.That(entries[0].Message, Is.EqualTo("Scheduled shutdown."));
    }

    [Test]
    public async Task ExecuteAsync_StoppedBeforeInterval_EndsWithoutShutdown()
    {
        using var service = CreateService(6);
        await service.StartAsync(CancellationToken.None);
        await WaitForTimerDueAt(Start + TimeSpan.FromHours(6));

        await service.StopAsync(CancellationToken.None);

        Assert.That(service.ExecuteTask!.IsCompletedSuccessfully, Is.True);
        _appLifetime.DidNotReceive().StopApplication();
    }

    [Test]
    public async Task AnIntervalSavedLater_CountsFromTheSave()
    {
        using var service = CreateService(0);
        await service.StartAsync(CancellationToken.None);
        _timeProvider.Advance(TimeSpan.FromHours(2));

        SetInterval(6);

        await WaitForTimerDueAt(Start + TimeSpan.FromHours(8));
        _timeProvider.Advance(TimeSpan.FromHours(5));
        _appLifetime.DidNotReceive().StopApplication();
        _timeProvider.Advance(TimeSpan.FromHours(1));
        await WaitUntilAsync(() => _appLifetime.ReceivedCalls().Any(), "the application is stopped");
    }

    [Test]
    public async Task AShorterIntervalAlreadyElapsedSinceStart_DoesNotStopImmediately()
    {
        using var service = CreateService(12);
        await service.StartAsync(CancellationToken.None);
        await WaitForTimerDueAt(Start + TimeSpan.FromHours(12));
        _timeProvider.Advance(TimeSpan.FromHours(5));
        await WaitForTimerDueAt(Start + TimeSpan.FromHours(12));

        SetInterval(3);

        await WaitForTimerDueAt(Start + TimeSpan.FromHours(8));
        _appLifetime.DidNotReceive().StopApplication();
        _timeProvider.Advance(TimeSpan.FromHours(3));
        await WaitUntilAsync(() => _appLifetime.ReceivedCalls().Any(), "the application is stopped");
    }

    [Test]
    public async Task ALongerInterval_CountsFromTheSave()
    {
        using var service = CreateService(2);
        await service.StartAsync(CancellationToken.None);
        await WaitForTimerDueAt(Start + TimeSpan.FromHours(2));
        _timeProvider.Advance(TimeSpan.FromHours(1));

        SetInterval(4);

        await WaitForTimerDueAt(Start + TimeSpan.FromHours(5));
        _timeProvider.Advance(TimeSpan.FromHours(3));
        await WaitForTimerDueAt(Start + TimeSpan.FromHours(5));
        _appLifetime.DidNotReceive().StopApplication();
    }

    [Test]
    public async Task ChangingTheIntervalToZero_NeverStops()
    {
        using var service = CreateService(6);
        await service.StartAsync(CancellationToken.None);
        await WaitForTimerDueAt(Start + TimeSpan.FromHours(6));

        SetInterval(0);
        await WaitUntilAsync(() => _timeProvider.ActiveTimerCount == 0, "the timer is cancelled");
        _timeProvider.Advance(TimeSpan.FromDays(30));
        await Task.Delay(50);

        _appLifetime.DidNotReceive().StopApplication();
        Assert.That(service.ExecuteTask!.IsCompleted, Is.False);
    }

    [Test]
    public async Task AChangeThatLeavesTheIntervalAlone_DoesNotRestartIt()
    {
        using var service = CreateService(6);
        await service.StartAsync(CancellationToken.None);
        await WaitForTimerDueAt(Start + TimeSpan.FromHours(6));
        _timeProvider.Advance(TimeSpan.FromHours(2));

        _options.Set(new ScheduledJobsOptions { ShutdownEveryHours = 6, BackupTime = "03:30" });
        await Task.Delay(50);

        _timeProvider.Advance(TimeSpan.FromHours(4));

        await WaitUntilAsync(() => _appLifetime.ReceivedCalls().Any(), "the application is stopped");
    }
}
