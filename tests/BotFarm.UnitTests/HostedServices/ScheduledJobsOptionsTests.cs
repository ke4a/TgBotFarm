using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.HostedServices;
using BotFarm.TestKit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using static BotFarm.UnitTests.HostedServices.HostedServiceTestHelpers;

namespace BotFarm.UnitTests.HostedServices;

/// <summary>
/// Checks that <see cref="ScheduledJobsOptions"/> comes from the saved app settings, not from
/// configuration, and follow them when they change.
/// </summary>
[TestFixture]
public class ScheduledJobsOptionsTests
{
    private IAppSettingsStore _store = null!;
    private AppSettingsProvider _provider = null!;

    [SetUp]
    public void SetUp()
    {
        _store = Substitute.For<IAppSettingsStore>();
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        _provider = CreateSettingsProvider(_store);
    }

    [Test]
    public void BeforeAnySettingsAreLoaded_TheBackupFieldsAreTheDefaults()
    {
        using var services = ScheduledJobsServices(_provider);

        var options = services.GetRequiredService<IOptionsMonitor<ScheduledJobsOptions>>().CurrentValue;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.NightlyBackupEnabled, Is.True);
            Assert.That(options.BackupTime, Is.EqualTo("05:00"));
            Assert.That(options.TimeZone, Is.EqualTo("UTC"));
        }
    }

    [Test]
    public async Task AfterTheSavedSettingsLoad_TheBackupFieldsAreTheSavedValues()
    {
        using var services = ScheduledJobsServices(_provider);
        var monitor = services.GetRequiredService<IOptionsMonitor<ScheduledJobsOptions>>();
        _ = monitor.CurrentValue;
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(
            new BackupSettingsDocument
            {
                Version = 1,
                NightlyBackupEnabled = false,
                BackupTime = "03:30",
                TimeZone = "Europe/Berlin"
            }));

        await _provider.LoadAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(monitor.CurrentValue.NightlyBackupEnabled, Is.False);
            Assert.That(monitor.CurrentValue.BackupTime, Is.EqualTo("03:30"));
            Assert.That(monitor.CurrentValue.TimeZone, Is.EqualTo("Europe/Berlin"));
        }
    }

    [Test]
    public async Task AfterEachLoad_TheBackupFieldsChangeAndOnChangeIsRaised()
    {
        using var services = ScheduledJobsServices(_provider);
        var monitor = services.GetRequiredService<IOptionsMonitor<ScheduledJobsOptions>>();
        await _provider.LoadAsync();
        var changes = new List<(bool Enabled, string Time, string Zone)>();
        using var subscription = monitor.OnChange(
            (options, _) => changes.Add((options.NightlyBackupEnabled, options.BackupTime, options.TimeZone)));

        await Load(new BackupSettingsDocument { Version = 1, BackupTime = "02:15", TimeZone = "Asia/Tokyo" });
        await Load(new BackupSettingsDocument { Version = 2, NightlyBackupEnabled = false });

        Assert.That(changes, Is.EqualTo(new[] { (true, "02:15", "Asia/Tokyo"), (false, "05:00", "UTC") }));
    }

    [Test]
    public void BeforeAnySettingsAreLoaded_TheRestartIntervalIsOff()
    {
        using var services = ScheduledJobsServices(_provider);

        Assert.That(services.GetRequiredService<IOptionsMonitor<ScheduledJobsOptions>>().CurrentValue.ShutdownEveryHours, Is.Zero);
    }

    [Test]
    public async Task ASavedRestartInterval_IsTheShutdownIntervalAndOnChangeIsRaised()
    {
        using var services = ScheduledJobsServices(_provider);
        var monitor = services.GetRequiredService<IOptionsMonitor<ScheduledJobsOptions>>();
        await _provider.LoadAsync();
        var raised = new List<int>();
        using var subscription = monitor.OnChange((options, _) => raised.Add(options.ShutdownEveryHours));

        await Load(new AppGroupSettingsDocument { Version = 1, RestartEveryHours = 12 });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(raised, Is.EqualTo(new[] { 12 }));
            Assert.That(monitor.CurrentValue.ShutdownEveryHours, Is.EqualTo(12));
            Assert.That(monitor.CurrentValue.BackupTime, Is.EqualTo("05:00"));
        }
    }

    [Test]
    public async Task ARestartIntervalThatIsNotSaved_IsOff()
    {
        using var services = ScheduledJobsServices(_provider);
        var monitor = services.GetRequiredService<IOptionsMonitor<ScheduledJobsOptions>>();
        await Load(new AppGroupSettingsDocument { Version = 1, RestartEveryHours = 12 });

        await Load(new AppGroupSettingsDocument { Version = 2, MemoryThresholdMb = 800 });

        Assert.That(monitor.CurrentValue.ShutdownEveryHours, Is.Zero);
    }

    [Test]
    public async Task ASavedBackupSetting_KeepsTheRestartInterval()
    {
        using var services = ScheduledJobsServices(_provider);
        var monitor = services.GetRequiredService<IOptionsMonitor<ScheduledJobsOptions>>();
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(
            new AppGroupSettingsDocument { Version = 1, RestartEveryHours = 12 },
            new BackupSettingsDocument { Version = 1, BackupTime = "03:30" }));

        await _provider.LoadAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(monitor.CurrentValue.ShutdownEveryHours, Is.EqualTo(12));
            Assert.That(monitor.CurrentValue.BackupTime, Is.EqualTo("03:30"));
        }
    }

    [Test]
    public void BackupSettingsInConfiguration_AreIgnored()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ScheduledJobs:NightlyBackupEnabled"] = "false",
                ["ScheduledJobs:BackupTime"] = "03:30",
                ["ScheduledJobs:TimeZone"] = "Europe/Berlin"
            })
            .Build();

        using var services = ScheduledJobsServices(_provider, configuration);

        var options = services.GetRequiredService<IOptionsMonitor<ScheduledJobsOptions>>().CurrentValue;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.NightlyBackupEnabled, Is.True);
            Assert.That(options.BackupTime, Is.EqualTo("05:00"));
            Assert.That(options.TimeZone, Is.EqualTo("UTC"));
        }
    }

    [Test]
    public void TheRestartIntervalInConfiguration_IsIgnored()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ScheduledJobs:ShutdownEveryHours"] = "12" })
            .Build();
        using var provider = ScheduledJobsServices(_provider, configuration);

        Assert.That(provider.GetRequiredService<IOptionsMonitor<ScheduledJobsOptions>>().CurrentValue.ShutdownEveryHours, Is.Zero);
    }

    private async Task Load(AppSettingsDocument document)
    {
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(document));
        await _provider.LoadAsync();
    }
}
