using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.HostedServices;
using BotFarm.TestKit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using static BotFarm.UnitTests.HostedServices.HostedServiceTestHelpers;

namespace BotFarm.UnitTests.HostedServices;

[TestFixture]
public class NightlyBackupServiceTests
{
    private static readonly DateTimeOffset Start = new(2024, 01, 01, 04, 00, 00, TimeSpan.Zero);

    private IBackupService _backupService = null!;
    private INotificationService _notificationService = null!;
    private ILogger<NightlyBackupService> _logger = null!;
    private ManualTimeProvider _timeProvider = null!;
    private TestOptionsMonitor<ScheduledJobsOptions> _options = null!;

    [SetUp]
    public void SetUp()
    {
        _backupService = Substitute.For<IBackupService>();
        _backupService.BackupDatabase(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns("backup.zip");
        _notificationService = Substitute.For<INotificationService>();
        _logger = Substitute.For<ILogger<NightlyBackupService>>();
        _timeProvider = new ManualTimeProvider(Start);
        _options = new TestOptionsMonitor<ScheduledJobsOptions>(new ScheduledJobsOptions());
    }

    private NightlyBackupService CreateService(IEnumerable<string>? botNames = null, IOptionsMonitor<ScheduledJobsOptions>? options = null) =>
        new(
            _backupService,
            (botNames ?? ["BotA"]).Select(TestBotModules.Create),
            _notificationService,
            options ?? _options,
            _timeProvider,
            _logger);

    private int BackupCallCount() =>
        _backupService.ReceivedCalls().Count(call => call.GetMethodInfo().Name == nameof(IBackupService.BackupDatabase));

    private int OffEntryCount() =>
        _logger.LoggedEntries().Count(entry => entry.Message.Contains("The nightly backup is off"));

    private async Task RunOnceAsync(NightlyBackupService service, int expectedBackupCalls)
    {
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => _timeProvider.ActiveTimerCount == 1, "the first run is scheduled");

        _timeProvider.Advance(TimeSpan.FromHours(1));

        await WaitUntilAsync(() => BackupCallCount() == expectedBackupCalls, "every bot is backed up");
        await WaitUntilAsync(() => _timeProvider.ActiveTimerCount == 1, "the next run is scheduled");
    }

    private static DateTimeOffset Utc(int year, int month, int day, int hour, int minute) =>
        new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    private static TimeZoneInfo Berlin => TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    [Test]
    public void GetNextRun_BeforeTodaysTime_ReturnsToday()
    {
        var next = NightlyBackupService.GetNextRun(Utc(2024, 1, 10, 3, 0), new TimeOnly(5, 0), TimeZoneInfo.Utc);

        Assert.That(next, Is.EqualTo(Utc(2024, 1, 10, 5, 0)));
    }

    [TestCase(5, 0)]
    [TestCase(6, 30)]
    public void GetNextRun_AtOrAfterTodaysTime_ReturnsTomorrow(int hour, int minute)
    {
        var next = NightlyBackupService.GetNextRun(Utc(2024, 1, 10, hour, minute), new TimeOnly(5, 0), TimeZoneInfo.Utc);

        Assert.That(next, Is.EqualTo(Utc(2024, 1, 11, 5, 0)));
    }

    [Test]
    public void GetNextRun_InOtherTimeZone_UsesThatZonesClock()
    {
        // 03:30 UTC is 04:30 in Berlin in winter (UTC+1), so 05:00 Berlin is 04:00 UTC the same day.
        var next = NightlyBackupService.GetNextRun(Utc(2024, 1, 10, 3, 30), new TimeOnly(5, 0), Berlin);

        Assert.That(next, Is.EqualTo(Utc(2024, 1, 10, 4, 0)));
    }

    [Test]
    public void GetNextRun_InOtherTimeZone_UsesThatZonesDate()
    {
        // 23:30 UTC on Jan 10 is already 00:30 on Jan 11 in Berlin, so 00:15 Berlin comes next on Jan 12.
        var next = NightlyBackupService.GetNextRun(Utc(2024, 1, 10, 23, 30), new TimeOnly(0, 15), Berlin);

        Assert.That(next, Is.EqualTo(Utc(2024, 1, 11, 23, 15)));
    }

    [Test]
    public void GetNextRun_OnDayClocksMoveForward_UsesNewOffset()
    {
        // Berlin switches to UTC+2 at 02:00 local on 2024-03-31.
        var next = NightlyBackupService.GetNextRun(Utc(2024, 3, 30, 12, 0), new TimeOnly(5, 0), Berlin);

        Assert.That(next, Is.EqualTo(Utc(2024, 3, 31, 3, 0)));
    }

    [Test]
    public void GetNextRun_TimeSkippedByClocksMovingForward_RunsRightAfterTheJump()
    {
        // 02:30 does not exist in Berlin on 2024-03-31; it runs at 03:30 local (01:30 UTC).
        var next = NightlyBackupService.GetNextRun(Utc(2024, 3, 30, 12, 0), new TimeOnly(2, 30), Berlin);

        Assert.That(next, Is.EqualTo(Utc(2024, 3, 31, 1, 30)));
    }

    [Test]
    public void GetNextRun_TimeRepeatedByClocksMovingBack_RunsOnlyAtFirstOccurrence()
    {
        // 02:30 happens twice in Berlin on 2024-10-27: at 00:30 UTC (UTC+2) and 01:30 UTC (UTC+1).
        var time = new TimeOnly(2, 30);

        var first = NightlyBackupService.GetNextRun(Utc(2024, 10, 26, 12, 0), time, Berlin);
        var afterFirst = NightlyBackupService.GetNextRun(first, time, Berlin);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.EqualTo(Utc(2024, 10, 27, 0, 30)));
            Assert.That(afterFirst, Is.EqualTo(Utc(2024, 10, 28, 1, 30)));
        }
    }

    [Test]
    public async Task ExecuteAsync_LogsNextRunAtStartupAndAfterEachRun()
    {
        using var service = CreateService();

        await RunOnceAsync(service, expectedBackupCalls: 1);
        await service.StopAsync(CancellationToken.None);

        var scheduleLogs = _logger.LoggedEntries()
            .Where(entry => entry.Level == LogLevel.Information && entry.Message.StartsWith("Next nightly backup"))
            .Select(entry => entry.Message)
            .ToList();
        Assert.That(scheduleLogs, Is.EqualTo(new[]
        {
            "Next nightly backup is scheduled for 2024-01-01 05:00 +00:00 (UTC).",
            "Next nightly backup is scheduled for 2024-01-02 05:00 +00:00 (UTC)."
        }));
    }

    [Test]
    public async Task ExecuteAsync_WhenOneBotThrows_BacksUpTheOthersAndAlertsOnce()
    {
        _backupService.BackupDatabase("BotB", Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("disk full"));
        using var service = CreateService(["BotA", "BotB", "BotC"]);

        await RunOnceAsync(service, expectedBackupCalls: 3);
        await service.StopAsync(CancellationToken.None);

        await _backupService.Received(1).BackupDatabase("BotA", Arg.Any<CancellationToken>());
        await _backupService.Received(1).BackupDatabase("BotC", Arg.Any<CancellationToken>());
        await _notificationService.Received(1).SendErrorNotification(Arg.Any<string>(), Arg.Any<string>());
        await _notificationService.Received(1).SendErrorNotification(
            Arg.Is<string>(text => text.Contains("disk full")), "BotB");
        Assert.That(
            _logger.LoggedEntries().Count(entry => entry.Level == LogLevel.Error && entry.Exception is InvalidOperationException),
            Is.EqualTo(1));
    }

    [Test]
    public async Task ExecuteAsync_WhenBackupReturnsFailure_LogsWarningWithoutAlert()
    {
        _backupService.BackupDatabase("BotA", Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.UpdatesNotPaused));
        using var service = CreateService();

        await RunOnceAsync(service, expectedBackupCalls: 1);
        await service.StopAsync(CancellationToken.None);

        await _notificationService.DidNotReceiveWithAnyArgs().SendErrorNotification(default!, default!);
        Assert.That(
            _logger.LoggedEntries().Any(entry => entry.Level == LogLevel.Warning && entry.Message.Contains(BackupOperationFailure.UpdatesNotPaused.ToEnglishText())),
            Is.True);
    }

    [Test]
    public async Task ExecuteAsync_StoppedDuringBackup_CancelsBackupAndEndsWithoutError()
    {
        var backupToken = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        _backupService.BackupDatabase("BotA", Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var token = call.ArgAt<CancellationToken>(1);
            backupToken.TrySetResult(token);
            await Task.Delay(Timeout.Infinite, token);
            return "backup.zip";
        });
        using var service = CreateService(["BotA", "BotB"]);
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => _timeProvider.ActiveTimerCount == 1, "the first run is scheduled");
        _timeProvider.Advance(TimeSpan.FromHours(1));
        var token = await backupToken.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await service.StopAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(token.IsCancellationRequested, Is.True);
            Assert.That(service.ExecuteTask!.IsCompletedSuccessfully, Is.True);
        }
        await _backupService.DidNotReceive().BackupDatabase("BotB", Arg.Any<CancellationToken>());
        await _notificationService.DidNotReceiveWithAnyArgs().SendErrorNotification(default!, default!);
        Assert.That(_logger.LoggedEntries().Any(entry => entry.Level >= LogLevel.Warning), Is.False);
    }

    [Test]
    public async Task ExecuteAsync_StoppedWhileWaiting_EndsWithoutBackingUp()
    {
        using var service = CreateService();
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => _timeProvider.ActiveTimerCount == 1, "the first run is scheduled");

        await service.StopAsync(CancellationToken.None);

        Assert.That(service.ExecuteTask!.IsCompletedSuccessfully, Is.True);
        Assert.That(BackupCallCount(), Is.Zero);
    }

    [Test]
    public async Task ExecuteAsync_WaitsForTheTimeAndZoneOfTheCurrentOptions()
    {
        _options.Set(new ScheduledJobsOptions { BackupTime = "05:30", TimeZone = "Europe/Berlin" });
        using var service = CreateService();

        await service.StartAsync(CancellationToken.None);
        // 05:30 in Berlin (UTC+1 in winter) is 04:30 UTC.
        await WaitUntilAsync(() => _timeProvider.NextTimerDueAt == Utc(2024, 1, 1, 4, 30), "the first run is scheduled for 04:30 UTC");
        await service.StopAsync(CancellationToken.None);

        var scheduled = _logger.LoggedEntries().Single(entry => entry.Message.StartsWith("Next nightly backup"));
        Assert.That(scheduled.Message, Is.EqualTo("Next nightly backup is scheduled for 2024-01-01 05:30 +01:00 (Europe/Berlin)."));
    }

    [Test]
    public async Task ExecuteAsync_WhenTheBackupTimeChanges_SchedulesTheNextRunAtTheNewTime()
    {
        using var service = CreateService();
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => _timeProvider.NextTimerDueAt == Utc(2024, 1, 1, 5, 0), "the run is scheduled for 05:00");

        _options.Set(new ScheduledJobsOptions { BackupTime = "07:00" });

        await WaitUntilAsync(() => _timeProvider.NextTimerDueAt == Utc(2024, 1, 1, 7, 0), "the run is moved to 07:00");
        _timeProvider.Advance(TimeSpan.FromHours(2));
        _timeProvider.Advance(TimeSpan.FromHours(1));
        await WaitUntilAsync(() => BackupCallCount() == 1, "the 07:00 run happens");
        await service.StopAsync(CancellationToken.None);

        Assert.That(BackupCallCount(), Is.EqualTo(1), "the old 05:00 run was dropped");
    }

    [Test]
    public async Task ExecuteAsync_WhenAnUnrelatedSettingChanges_DoesNotLogTheSameRunAgain()
    {
        using var service = CreateService();
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => _timeProvider.NextTimerDueAt == Utc(2024, 1, 1, 5, 0), "the run is scheduled for 05:00");

        _options.Set(new ScheduledJobsOptions { ShutdownEveryHours = 5 });
        await Task.Delay(50); // let the service replan before the next change
        _options.Set(new ScheduledJobsOptions { ShutdownEveryHours = 5, BackupTime = "07:00" });
        await WaitUntilAsync(() => _timeProvider.NextTimerDueAt == Utc(2024, 1, 1, 7, 0), "the run is moved to 07:00");
        await service.StopAsync(CancellationToken.None);

        var scheduled = _logger.LoggedEntries()
            .Where(entry => entry.Message.StartsWith("Next nightly backup"))
            .Select(entry => entry.Message);
        Assert.That(scheduled, Is.EqualTo(new[]
        {
            "Next nightly backup is scheduled for 2024-01-01 05:00 +00:00 (UTC).",
            "Next nightly backup is scheduled for 2024-01-01 07:00 +00:00 (UTC)."
        }));
    }

    [Test]
    public async Task ExecuteAsync_WhenTheTimeZoneChanges_SchedulesTheNextRunInTheNewZone()
    {
        using var service = CreateService();
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => _timeProvider.NextTimerDueAt == Utc(2024, 1, 1, 5, 0), "the run is scheduled for 05:00 UTC");

        _options.Set(new ScheduledJobsOptions { TimeZone = "America/New_York" });

        // 05:00 in New York (UTC-5 in winter) is 10:00 UTC.
        await WaitUntilAsync(() => _timeProvider.NextTimerDueAt == Utc(2024, 1, 1, 10, 0), "the run is moved to 05:00 New York time");
        await service.StopAsync(CancellationToken.None);
    }

    [Test]
    public async Task ExecuteAsync_WhenTheSettingsChangeDuringABackup_DoesNotCancelItAndPlansTheNextRunAfterward()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        _backupService.BackupDatabase("BotA", Arg.Any<CancellationToken>()).Returns(async call =>
        {
            started.TrySetResult(call.ArgAt<CancellationToken>(1));
            await release.Task;
            return "backup.zip";
        });
        using var service = CreateService(["BotA", "BotB"]);
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => _timeProvider.ActiveTimerCount == 1, "the first run is scheduled");
        _timeProvider.Advance(TimeSpan.FromHours(1));
        var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        _options.Set(new ScheduledJobsOptions { BackupTime = "09:00" });
        release.SetResult();

        await WaitUntilAsync(() => BackupCallCount() == 2, "the running backup finishes every bot");
        await WaitUntilAsync(() => _timeProvider.NextTimerDueAt == Utc(2024, 1, 1, 9, 0), "the next run uses the new time");
        var cancelledByTheChange = token.IsCancellationRequested;
        await service.StopAsync(CancellationToken.None);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cancelledByTheChange, Is.False);
            Assert.That(_logger.LoggedEntries().Any(entry => entry.Level >= LogLevel.Warning), Is.False);
        }
    }

    [Test]
    public async Task ExecuteAsync_WhenTurnedOff_RunsNoBackupAndWaitsOnlyForAChange()
    {
        using var service = CreateService();
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => _timeProvider.ActiveTimerCount == 1, "the first run is scheduled");

        _options.Set(new ScheduledJobsOptions { NightlyBackupEnabled = false });

        await WaitUntilAsync(() => _timeProvider.ActiveTimerCount == 0, "the scheduled run is dropped");
        _timeProvider.Advance(TimeSpan.FromDays(3));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(BackupCallCount(), Is.Zero);
            Assert.That(_timeProvider.ActiveTimerCount, Is.Zero);
        }

        await service.StopAsync(CancellationToken.None);
        Assert.That(service.ExecuteTask!.IsCompletedSuccessfully, Is.True);
    }

    [Test]
    public async Task ExecuteAsync_WhileOff_NotesItOnlyWhenItSwitchesOff()
    {
        _options.Set(new ScheduledJobsOptions { NightlyBackupEnabled = false });
        using var service = CreateService();
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => OffEntryCount() == 1, "the service notes the backup is off");

        _options.Set(new ScheduledJobsOptions { NightlyBackupEnabled = false, BackupTime = "06:00" });
        _options.Set(new ScheduledJobsOptions { NightlyBackupEnabled = false, ShutdownEveryHours = 5 });
        _options.Set(new ScheduledJobsOptions { NightlyBackupEnabled = true });
        await WaitUntilAsync(() => _timeProvider.ActiveTimerCount == 1, "the run is scheduled again");
        _options.Set(new ScheduledJobsOptions { NightlyBackupEnabled = false });
        await WaitUntilAsync(() => OffEntryCount() == 2, "the service notes the backup is off again");
        await service.StopAsync(CancellationToken.None);

        Assert.That(OffEntryCount(), Is.EqualTo(2));
    }

    [Test]
    public async Task ExecuteAsync_WhenTurnedBackOn_SchedulesTheNextRun()
    {
        _options.Set(new ScheduledJobsOptions { NightlyBackupEnabled = false });
        using var service = CreateService();
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => _logger.LoggedEntries().Any(entry => entry.Message.Contains("is off")), "the service notes the backup is off");
        Assert.That(_timeProvider.ActiveTimerCount, Is.Zero);

        _options.Set(new ScheduledJobsOptions { NightlyBackupEnabled = true, BackupTime = "06:15" });

        await WaitUntilAsync(() => _timeProvider.NextTimerDueAt == Utc(2024, 1, 1, 6, 15), "the next run is scheduled");
        _timeProvider.Advance(TimeSpan.FromHours(3));
        await WaitUntilAsync(() => BackupCallCount() == 1, "the backup runs");
        await service.StopAsync(CancellationToken.None);
    }

    [Test]
    public async Task ExecuteAsync_WhenTurnedOffDuringABackup_FinishesItAndRunsNoLaterBackup()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _backupService.BackupDatabase("BotA", Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            started.TrySetResult();
            await release.Task;
            return "backup.zip";
        });
        using var service = CreateService();
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => _timeProvider.ActiveTimerCount == 1, "the first run is scheduled");
        _timeProvider.Advance(TimeSpan.FromHours(1));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        _options.Set(new ScheduledJobsOptions { NightlyBackupEnabled = false });
        release.SetResult();

        await WaitUntilAsync(() => _logger.LoggedEntries().Any(entry => entry.Message.Contains("is off")), "the service notes the backup is off");
        _timeProvider.Advance(TimeSpan.FromDays(2));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(BackupCallCount(), Is.EqualTo(1));
            Assert.That(_timeProvider.ActiveTimerCount, Is.Zero);
        }

        await service.StopAsync(CancellationToken.None);
    }

    [Test]
    public async Task ExecuteAsync_WhenTheSavedSettingsLoadAfterTheServiceStarted_SchedulesTheRunFromThem()
    {
        var store = Substitute.For<IAppSettingsStore>();
        store.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        var provider = CreateSettingsProvider(store);
        using var services = ScheduledJobsServices(provider);
        using var service = CreateService(options: services.GetRequiredService<IOptionsMonitor<ScheduledJobsOptions>>());
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => _timeProvider.NextTimerDueAt == Utc(2024, 1, 1, 5, 0), "the run is scheduled from the defaults");
        store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(
            new BackupSettingsDocument { Version = 1, BackupTime = "08:00", TimeZone = "UTC" }));

        await provider.LoadAsync();

        await WaitUntilAsync(() => _timeProvider.NextTimerDueAt == Utc(2024, 1, 1, 8, 0), "the run is moved to the saved time");
        await service.StopAsync(CancellationToken.None);
    }

    [Test]
    public async Task ExecuteAsync_WhenTheSavedSettingsLoadTurnedOff_DropsTheScheduledRun()
    {
        var store = Substitute.For<IAppSettingsStore>();
        store.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        var provider = CreateSettingsProvider(store);
        using var services = ScheduledJobsServices(provider);
        using var service = CreateService(options: services.GetRequiredService<IOptionsMonitor<ScheduledJobsOptions>>());
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => _timeProvider.ActiveTimerCount == 1, "the run is scheduled from the defaults");
        store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(
            new BackupSettingsDocument { Version = 1, NightlyBackupEnabled = false }));

        await provider.LoadAsync();

        await WaitUntilAsync(() => _timeProvider.ActiveTimerCount == 0, "the scheduled run is dropped");
        await service.StopAsync(CancellationToken.None);
    }
}
