using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Logging;
using BotFarm.Pages;
using BotFarm.TestKit;
using Bunit;
using Bunit.TestDoubles;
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
/// Renders the Dashboard page and checks the Logs card's edit button and "Log level" row.
/// </summary>
[TestFixture]
public class DashboardLogsRenderTests : AdminUiTestFixture
{
    private BunitContext _context = default!;
    private TempDirectoryScope _data = default!;
    private IAppDataPaths _dataPaths = default!;

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();

        _data = new TempDirectoryScope();
        _dataPaths = Substitute.For<IAppDataPaths>();
        _dataPaths.Logs.Returns(_data.GetPath("logs"));
        _dataPaths.Settings.Returns(_data.GetPath("settings"));
        var controlService = Substitute.For<IBotControlService>();
        controlService.GetStatuses().Returns([]);
        var healthChecks = Substitute.For<HealthCheckService>();
        healthChecks.CheckHealthAsync(Arg.Any<Func<HealthCheckRegistration, bool>?>(), Arg.Any<CancellationToken>())
            .Returns(new HealthReport(new Dictionary<string, HealthReportEntry>(), TimeSpan.Zero));
        var settingsService = Substitute.For<IAppSettingsService>();
        settingsService.IsLoaded.Returns(true);
        settingsService.GetSettings(AppSettingsGroup.Backups).Returns(new BackupSettingsDocument());
        settingsService.GetSettings(AppSettingsGroup.App).Returns(new AppGroupSettingsDocument());
        settingsService.GetSettings(AppSettingsGroup.Logging).Returns(new LoggingSettingsDocument());

        _context.Services.AddSingleton(healthChecks);
        _context.Services.AddSingleton(Substitute.For<IHostApplicationLifetime>());
        _context.Services.AddSingleton(Substitute.For<ILogger<Dashboard>>());
        _context.Services.AddSingleton(_dataPaths);
        _context.Services.AddSingleton(controlService);
        _context.Services.AddSingleton(Substitute.For<IBotSettingsService>());
        _context.Services.AddSingleton(Substitute.For<IRemoteStorageStatusService>());
        _context.Services.AddSingleton(Substitute.For<IMetricsLinks>());
        _context.Services.AddSingleton<IOptionsMonitor<BackupRetentionOptions>>(new TestOptionsMonitor<BackupRetentionOptions>(new BackupRetentionOptions()));
        _context.Services.AddSingleton(settingsService);
        _context.Services.AddSingleton(Substitute.For<IAdminHistory>());
        _context.AddAuthorization().SetAuthorized("admin");
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
        _data.Dispose();
        NLog.GlobalDiagnosticsContext.Clear();
    }

    [Test]
    public void LogsCard_HasAPencilButtonNextToRefresh()
    {
        AddController();

        var cut = _context.Render<Dashboard>();

        var buttons = cut.FindAll(".card-header")
            .Single(header => header.TextContent.Contains("Logs"))
            .QuerySelectorAll("button")
            .Select(button => button.GetAttribute("aria-label"))
            .ToList();
        Assert.That(buttons, Is.EqualTo(new[] { "Refresh logs", "Edit log settings" }));
    }

    [Test]
    public void LogLevelRow_WithNothingSaved_ShowsTheSettingsFileLevelWithoutHighlight()
    {
        AddController(defaultLevel: "Warning");

        var cut = _context.Render<Dashboard>();

        var value = LogLevelValue(cut);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(value.TextContent.Trim(), Is.EqualTo("Warning"));
            Assert.That(value.ClassList, Does.Not.Contain("logs-level-saved"));
        }
    }

    [Test]
    public void LogLevelRow_WithALevelSaved_ShowsItHighlighted()
    {
        Directory.CreateDirectory(_data.GetPath("settings"));
        File.WriteAllText(_data.GetPath("settings", "log-level.json"), """{ "minimumLevel": "Debug" }""");
        AddController(defaultLevel: "Warning");

        var cut = _context.Render<Dashboard>();

        var value = LogLevelValue(cut);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(value.TextContent.Trim(), Is.EqualTo("Debug"));
            Assert.That(value.ClassList, Does.Contain("logs-level-saved"));
            Assert.That(value.ClassList, Does.Contain("mud-warning-text"));
        }
    }

    [Test]
    public void LogLevelRow_FollowsTheUiLanguage()
    {
        using var culture = new CultureScope("ru-RU");
        AddController();

        var cut = _context.Render<Dashboard>();

        Assert.That(cut.Markup, Does.Contain("Уровень журнала"));
    }

    [Test]
    public void Pencil_OpensTheLogSettingsDialog()
    {
        AddController();
        var provider = _context.Render<MudDialogProvider>();
        var cut = _context.Render<Dashboard>();

        cut.Find("button[aria-label='Edit log settings']").Click();

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".log-level-select"), Has.Count.EqualTo(1)));
    }

    private void AddController(string? defaultLevel = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Logging:LogLevel:Default"] = defaultLevel })
            .Build();
        _context.Services.AddSingleton(new LogLevelController(configuration, _dataPaths));
    }

    private static AngleSharp.Dom.IElement LogLevelValue(IRenderedComponent<Dashboard> cut) =>
        cut.FindAll(".stat-row")
            .Single(row => row.QuerySelector(".stat-label")?.TextContent.Trim() is "Log level" or "Уровень журнала")
            .QuerySelector(".stat-value")!;
}
