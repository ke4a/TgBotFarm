using AngleSharp.Dom;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Logging;
using BotFarm.Pages;
using BotFarm.Shared;
using BotFarm.TestKit;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;

namespace BotFarm.UnitTests.Pages;

/// <summary>
/// Renders the Dashboard page and checks how the Application card shows memory use against the warning threshold.
/// </summary>
[TestFixture]
public class DashboardMemoryRenderTests : AdminUiTestFixture
{
    private const long Mb = 1024L * 1024L;

    private BunitContext _context = default!;
    private HealthCheckService _healthChecks = default!;
    private IAppSettingsService _settingsService = default!;
    private AppGroupSettingsDocument _app = new();
    private IHostApplicationLifetime _lifetime = default!;
    private IAdminHistory _history = default!;
    private IMetricsLinks _metricsLinks = default!;
    private List<AdminHistoryEntry> _entries = default!;

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();

        _healthChecks = Substitute.For<HealthCheckService>();
        var dataPaths = Substitute.For<IAppDataPaths>();
        dataPaths.Logs.Returns(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        var controlService = Substitute.For<IBotControlService>();
        controlService.GetStatuses().Returns([]);

        _context.Services.AddSingleton(_healthChecks);
        _lifetime = Substitute.For<IHostApplicationLifetime>();
        _context.Services.AddSingleton(_lifetime);
        _history = Substitute.For<IAdminHistory>();
        _entries = [];
        _history.RecordAsync(Arg.Do<AdminHistoryEntry>(_entries.Add));
        _context.Services.AddSingleton(_history);
        _context.AddAuthorization().SetAuthorized("admin");
        _context.Services.AddSingleton(Substitute.For<ILogger<Dashboard>>());
        _context.Services.AddSingleton(dataPaths);
        _context.Services.AddSingleton(new LogLevelController(new ConfigurationBuilder().Build(), dataPaths));
        _context.Services.AddSingleton(controlService);
        _context.Services.AddSingleton(Substitute.For<IBotSettingsService>());
        _context.Services.AddSingleton(Substitute.For<IRemoteStorageStatusService>());
        _metricsLinks = Substitute.For<IMetricsLinks>();
        _metricsLinks.ForAppMemory().Returns((string?)null);
        _context.Services.AddSingleton(_metricsLinks);
        _context.Services.AddSingleton<IOptionsMonitor<BackupRetentionOptions>>(new TestOptionsMonitor<BackupRetentionOptions>(new BackupRetentionOptions()));
        _app = new AppGroupSettingsDocument();
        _settingsService = Substitute.For<IAppSettingsService>();
        _settingsService.IsLoaded.Returns(true);
        _settingsService.GetSettings(AppSettingsGroup.Backups).Returns(new BackupSettingsDocument());
        _settingsService.GetSettings(AppSettingsGroup.App).Returns(_ => _app);
        _context.Services.AddSingleton(_settingsService);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [TestCase(100, "25%", "mud-progress-linear-color-success")]
    [TestCase(300, "75%", "mud-progress-linear-color-warning")]
    [TestCase(400, "100%", "mud-progress-linear-color-error")]
    public void MemoryCard_ShowsUsageWithGaugeAndShareOfThreshold(long usedMb, string percent, string colorClass)
    {
        ReturnMemory(new()
        {
            ["UsedBytes"] = usedMb * Mb,
            ["ThresholdBytes"] = 400 * Mb,
            ["GCHeapSizeBytes"] = 50 * Mb,
        });

        var cut = _context.Render<Dashboard>();

        var meter = cut.Find(".stat-meter");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(meter.QuerySelector(".stat-value")!.TextContent, Is.EqualTo($"{usedMb} MiB"));
            Assert.That(meter.TextContent, Does.Contain($"{percent} of the 400 MiB warning threshold"));
            Assert.That(meter.QuerySelector(".mud-progress-linear")!.ClassList, Does.Contain(colorClass));
            Assert.That(cut.Markup, Does.Not.Contain("GC heap"));
        }
    }

    [Test]
    public void MemoryCard_WithoutThreshold_ShowsUsageWithoutGauge()
    {
        ReturnMemory(new() { ["UsedBytes"] = 120 * Mb });

        var cut = _context.Render<Dashboard>();

        var meter = cut.Find(".stat-meter");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(meter.QuerySelector(".stat-value")!.TextContent, Is.EqualTo("120 MiB"));
            Assert.That(meter.TextContent, Does.Not.Contain("threshold"));
            Assert.That(meter.QuerySelector(".mud-progress-linear"), Is.Null);
        }
    }

    [Test]
    public void AppCard_ShowsItsButtonsInOrderWithShutdownLast()
    {
        ReturnMemory(new() { ["UsedBytes"] = 120 * Mb });

        var cut = _context.Render<Dashboard>();

        var buttons = AppCardHeader(cut)
            .QuerySelectorAll("button")
            .Select(button => button.GetAttribute("aria-label"))
            .ToList();
        Assert.That(buttons, Is.EqualTo(new[] { "Health checks", "Refresh application stats", "Edit app settings", "Shutdown" }));
    }

    [Test]
    public void AppCard_WithDashboardAddress_LinksToTheMemoryMetrics()
    {
        const string memoryPanelUrl = "http://localhost:3000/d/botfarm/botfarm?viewPanel=panel-5";
        _metricsLinks.ForAppMemory().Returns(memoryPanelUrl);
        ReturnMemory(new() { ["UsedBytes"] = 120 * Mb });

        var cut = _context.Render<Dashboard>();

        Assert.That(AppCardHeader(cut).QuerySelector("a.metrics-link")?.GetAttribute("href"), Is.EqualTo(memoryPanelUrl));
    }

    [Test]
    public void AppCard_WithoutDashboardAddress_ShowsNoMetricsLink()
    {
        ReturnMemory(new() { ["UsedBytes"] = 120 * Mb });

        var cut = _context.Render<Dashboard>();

        Assert.That(cut.FindAll("a.metrics-link"), Is.Empty);
    }

    [Test]
    public void HealthButton_OpensTheHealthChecksDialog()
    {
        ReturnMemory(new() { ["UsedBytes"] = 120 * Mb });
        var provider = _context.Render<MudDialogProvider>();
        var cut = _context.Render<Dashboard>();

        cut.Find("button[aria-label='Health checks']").Click();

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".health-table tbody").TextContent, Does.Contain("MemoryCheck")));
    }

    [Test]
    public void RestartsEveryRow_WithNothingSaved_ShowsOff()
    {
        ReturnMemory(new() { ["UsedBytes"] = 120 * Mb });

        var cut = _context.Render<Dashboard>();

        Assert.That(RestartsEvery(cut), Is.EqualTo("Off"));
    }

    [TestCase(1, "1 h")]
    [TestCase(24, "24 h")]
    public void RestartsEveryRow_WithAnIntervalSaved_ShowsTheHours(int hours, string shown)
    {
        _app = new AppGroupSettingsDocument { Version = 1, RestartEveryHours = hours };
        ReturnMemory(new() { ["UsedBytes"] = 120 * Mb });

        var cut = _context.Render<Dashboard>();

        Assert.That(RestartsEvery(cut), Is.EqualTo(shown));
    }

    [Test]
    public void RestartsEveryRow_AfterSavingZero_ShowsOff()
    {
        _app = new AppGroupSettingsDocument { Version = 2, RestartEveryHours = 0 };
        ReturnMemory(new() { ["UsedBytes"] = 120 * Mb });

        var cut = _context.Render<Dashboard>();

        Assert.That(RestartsEvery(cut), Is.EqualTo("Off"));
    }

    [Test]
    public void RestartsEveryRow_FollowsTheUiLanguage()
    {
        using var culture = new CultureScope("ru-RU");
        _app = new AppGroupSettingsDocument { Version = 1, RestartEveryHours = 6 };
        ReturnMemory(new() { ["UsedBytes"] = 120 * Mb });

        var cut = _context.Render<Dashboard>();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Markup, Does.Contain("Перезапуск каждые"));
            Assert.That(RestartsEvery(cut), Is.EqualTo("6 ч"));
        }
    }

    [Test]
    public void Pencil_OpensTheAppSettingsDialog()
    {
        ReturnMemory(new() { ["UsedBytes"] = 120 * Mb });
        var provider = _context.Render<MudDialogProvider>();
        var cut = _context.Render<Dashboard>();

        cut.Find("button[aria-label='Edit app settings']").Click();

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".memory-threshold-input input"), Has.Count.EqualTo(1)));
    }

    [Test]
    public async Task AfterASaveInTheDialog_TheCardShowsTheIntervalAndTheHealthChecksRunAgain()
    {
        ReturnMemory(new() { ["UsedBytes"] = 120 * Mb });
        _settingsService.SaveAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<string>(), Arg.Any<SftpSecretChanges?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _app = (AppGroupSettingsDocument)call.Arg<AppSettingsDocument>();
                return new AppSettingsSaveResult.Saved(_app);
            });
        var provider = _context.Render<MudDialogProvider>();
        var cut = _context.Render<Dashboard>();
        cut.Find("button[aria-label='Edit app settings']").Click();
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".restart-hours-input input"), Has.Count.EqualTo(1)));
        provider.Find(".restart-hours-input input").Change("12");

        provider.FindAll("button").Single(button => button.TextContent.Trim() == "Save").Click();

        cut.WaitForNUnitAssertion(() => Assert.That(RestartsEvery(cut), Is.EqualTo("12 h")));
        await _healthChecks.Received(2).CheckHealthAsync(Arg.Any<Func<HealthCheckRegistration, bool>?>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Shutdown_WhenConfirmed_IsRecordedBeforeTheApplicationStops()
    {
        ReturnMemory(new() { ["UsedBytes"] = 120 * Mb });
        var recording = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _history.RecordAsync(Arg.Any<AdminHistoryEntry>()).Returns(recording.Task);
        var provider = _context.Render<MudDialogProvider>();
        var cut = _context.Render<Dashboard>();

        var shutdown = AnswerShutdownAsync(cut, provider, "Shut down");

        // The entry is recorded without another render, so it is polled for.
        Assert.That(() => _entries.Count, Is.EqualTo(1).After(5000, 20));
        _lifetime.DidNotReceive().StopApplication();

        recording.SetResult();
        await shutdown;

        _lifetime.Received(1).StopApplication();
        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Administrator, Is.EqualTo("admin"));
            Assert.That(entry.BotName, Is.Null);
            Assert.That(entry.Action, Is.EqualTo("app.shutdown"));
            Assert.That(entry.Target, Is.Null);
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Requested));
            Assert.That(entry.Reason, Is.Null);
            Assert.That(entry.Details, Is.Empty);
        }
    }

    [Test]
    public async Task Shutdown_WhenCancelled_RecordsNothingAndKeepsRunning()
    {
        ReturnMemory(new() { ["UsedBytes"] = 120 * Mb });
        var provider = _context.Render<MudDialogProvider>();
        var cut = _context.Render<Dashboard>();

        await AnswerShutdownAsync(cut, provider, "Cancel");

        Assert.That(_entries, Is.Empty);
        _lifetime.DidNotReceive().StopApplication();
    }

    // The returned task completes once the page has handled the answer.
    private static Task AnswerShutdownAsync(
        IRenderedComponent<Dashboard> cut,
        IRenderedComponent<MudDialogProvider> provider,
        string answer)
    {
        var click = cut.Find("button[aria-label='Shutdown']").ClickAsync(new MouseEventArgs());
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain("shut down the application?")));
        provider.FindAll("button").Single(button => button.TextContent.Trim() == answer).Click();
        return click;
    }

    private static IElement AppCardHeader(IRenderedComponent<Dashboard> cut) =>
        cut.FindAll(".card-header").Single(header => header.TextContent.Contains("Application"));

    private static string RestartsEvery(IRenderedComponent<Dashboard> cut) =>
        cut.FindAll(".stat-row")
            .Single(row => row.QuerySelector(".stat-label")?.TextContent.Trim() is "Restarts every" or "Перезапуск каждые")
            .QuerySelector(".stat-value")!.TextContent.Trim();

    private void ReturnMemory(Dictionary<string, object> data)
    {
        var entry = new HealthReportEntry(HealthStatus.Healthy, null, TimeSpan.Zero, null, data);
        _healthChecks.CheckHealthAsync(Arg.Any<Func<HealthCheckRegistration, bool>?>(), Arg.Any<CancellationToken>())
            .Returns(new HealthReport(new Dictionary<string, HealthReportEntry> { ["MemoryCheck"] = entry }, TimeSpan.Zero));
    }
}
