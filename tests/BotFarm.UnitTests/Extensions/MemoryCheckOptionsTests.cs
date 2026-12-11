using System.Diagnostics.Metrics;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Core.Telemetry;
using BotFarm.Extensions;
using BotFarm.Health;
using BotFarm.Telemetry;
using BotFarm.TestKit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using static BotFarm.UnitTests.HostedServices.HostedServiceTestHelpers;

namespace BotFarm.UnitTests.Extensions;

/// <summary>
/// Checks that the memory threshold comes from the saved app settings, not from configuration, and that its readers
/// see a saved value without a restart.
/// </summary>
[TestFixture]
public class MemoryCheckOptionsTests
{
    private const long Mb = 1024L * 1024L;

    private IAppSettingsStore _store = null!;
    private AppSettingsProvider _settings = null!;
    private ServiceProvider _services = null!;

    [SetUp]
    public void SetUp()
    {
        _store = Substitute.For<IAppSettingsStore>();
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        _settings = CreateSettingsProvider(_store);
        _services = BuildServices(_settings);
    }

    [TearDown]
    public void TearDown() => _services.Dispose();

    [Test]
    public void ThresholdMb_WhenNothingIsSaved_IsTheDefault()
    {
        var options = Monitor.Get(HealthCheckExtensions.MemoryCheckName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.ThresholdMb, Is.EqualTo(AppSettingsDefaults.MemoryThresholdMb));
            Assert.That(options.Threshold, Is.EqualTo(400L * Mb));
        }
    }

    [Test]
    public async Task ThresholdMb_AfterTheSavedSettingsLoad_IsTheSavedValueAndOnChangeIsRaised()
    {
        var raised = new List<long>();
        using var subscription = Monitor.OnChange((options, _) => raised.Add(options.ThresholdMb));

        await Load(new AppGroupSettingsDocument { Version = 1, MemoryThresholdMb = 1024 });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Monitor.Get(HealthCheckExtensions.MemoryCheckName).ThresholdMb, Is.EqualTo(1024));
            Assert.That(raised, Is.EqualTo(new[] { 1024L }));
        }
    }

    [Test]
    public async Task ThresholdMb_WhenTheSavedValueIsRemoved_IsTheDefaultAgain()
    {
        await Load(new AppGroupSettingsDocument { Version = 1, MemoryThresholdMb = 1024 });

        await Load(new AppGroupSettingsDocument { Version = 2, RestartEveryHours = 6 });

        Assert.That(Monitor.Get(HealthCheckExtensions.MemoryCheckName).ThresholdMb, Is.EqualTo(400));
    }

    [Test]
    public void ThresholdMb_InConfiguration_IsIgnored()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["HealthChecks:Memory:ThresholdMb"] = "1024" })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(_settings);
        services.ConfigureHealthChecks();
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptionsMonitor<MemoryCheckOptions>>()
            .Get(HealthCheckExtensions.MemoryCheckName);

        Assert.That(options.ThresholdMb, Is.EqualTo(400));
    }

    [Test]
    public async Task MemoryHealthCheck_AfterASave_ReportsTheNewThreshold()
    {
        var healthCheck = new MemoryHealthCheck(
            Monitor,
            [TestBotModules.Create("TestBot")],
            Substitute.For<ILogger<MemoryHealthCheck>>(),
            Substitute.For<INotificationService>());
        var context = new HealthCheckContext
        {
            Registration = new HealthCheckRegistration(
                HealthCheckExtensions.MemoryCheckName, _ => healthCheck, null, [])
        };
        await Load(new AppGroupSettingsDocument { Version = 1, MemoryThresholdMb = 1_000_000 });

        var result = await healthCheck.CheckHealthAsync(context);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Data["ThresholdBytes"], Is.EqualTo(1_000_000L * Mb));
            Assert.That(result.Status, Is.EqualTo(HealthStatus.Healthy));
        }
    }

    [Test]
    public async Task AppMemoryMetrics_AfterASave_ReportsTheNewThreshold()
    {
        var metrics = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meterFactory = metrics.GetRequiredService<IMeterFactory>();
        using var collector = new MetricCollector<long>(meterFactory, UpdateMetrics.MeterName, "botfarm.memory.threshold");
        _ = new AppMemoryMetrics(meterFactory, Monitor);
        collector.RecordObservableInstruments();
        await Load(new AppGroupSettingsDocument { Version = 1, MemoryThresholdMb = 2048 });

        collector.RecordObservableInstruments();

        Assert.That(collector.GetMeasurementSnapshot().Select(m => m.Value), Is.EqualTo(new[] { 400L * Mb, 2048L * Mb }));
        await metrics.DisposeAsync();
    }

    private IOptionsMonitor<MemoryCheckOptions> Monitor =>
        _services.GetRequiredService<IOptionsMonitor<MemoryCheckOptions>>();

    private async Task Load(AppSettingsDocument document)
    {
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(document));
        await _settings.LoadAsync();
    }

    private static ServiceProvider BuildServices(AppSettingsProvider settings)
    {
        var services = new ServiceCollection();
        services.AddSingleton(settings);
        services.ConfigureHealthChecks();
        return services.BuildServiceProvider();
    }
}
