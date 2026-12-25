using BotFarm.Components;
using BotFarm.Shared;
using BotFarm.TestKit;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Localization;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;

namespace BotFarm.UnitTests.Components;

/// <summary>
/// Opens <see cref="HealthChecksDialog"/> in a dialog provider and checks how it lists health-check results.
/// </summary>
[TestFixture]
public class HealthChecksDialogTests : AdminUiTestFixture
{
    private BunitContext _context = default!;
    private HealthCheckService _healthChecks = default!;

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();

        _healthChecks = Substitute.For<HealthCheckService>();
        _context.Services.AddSingleton(_healthChecks);
        ReturnReport([]);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public async Task Open_ListsEveryCheckWithStatusDataAndError()
    {
        ReturnReport(new()
        {
            ["TestBot Stats"] = new(HealthStatus.Unhealthy, "Reports TestBot stats.", TimeSpan.FromMilliseconds(3),
                new InvalidOperationException("database offline"), new Dictionary<string, object>()),
            ["MemoryCheck"] = new(HealthStatus.Healthy, "Reports memory.", TimeSpan.FromMilliseconds(12), null,
                new Dictionary<string, object> { ["UsedBytes"] = 1024L })
        });

        var provider = await OpenAsync();

        var rows = provider.FindAll(".health-table tbody tr");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".health-overall").TextContent, Is.EqualTo("Unhealthy"));
            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(rows[0].TextContent, Does.Contain("MemoryCheck").And.Contain("Healthy").And.Contain("UsedBytes:"));
            Assert.That(rows[1].TextContent, Does.Contain("TestBot Stats").And.Contain("Unhealthy").And.Contain("database offline"));
        }
    }

    [Test]
    public async Task Open_WhenTheChecksCannotRun_ShowsTheTranslatedErrorWithoutTheExceptionText()
    {
        _healthChecks.CheckHealthAsync(Arg.Any<Func<HealthCheckRegistration, bool>?>(), Arg.Any<CancellationToken>())
            .Returns<Task<HealthReport>>(_ => throw new InvalidOperationException("driver internals"));

        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".health-failed").TextContent.Trim(), Is.EqualTo("Failed to run health checks."));
            Assert.That(provider.FindAll(".health-table"), Is.Empty);
            Assert.That(provider.Markup, Does.Not.Contain("driver internals"));
        }
    }

    [Test]
    public async Task Refresh_RunsChecksAgain()
    {
        var provider = await OpenAsync();

        provider.Find("button[aria-label='Run health checks again']").Click();

        provider.WaitForNUnitAssertion(() => _healthChecks.Received(2)
            .CheckHealthAsync(Arg.Any<Func<HealthCheckRegistration, bool>?>(), Arg.Any<CancellationToken>()));
    }

    private void ReturnReport(Dictionary<string, HealthReportEntry> entries) =>
        _healthChecks.CheckHealthAsync(Arg.Any<Func<HealthCheckRegistration, bool>?>(), Arg.Any<CancellationToken>())
            .Returns(new HealthReport(entries, TimeSpan.Zero));

    private async Task<IRenderedComponent<MudDialogProvider>> OpenAsync()
    {
        var provider = _context.Render<MudDialogProvider>();
        await provider.InvokeAsync(() => HealthChecksDialog.ShowAsync(
            _context.Services.GetRequiredService<IDialogService>(),
            _context.Services.GetRequiredService<IStringLocalizer<HealthChecksDialog>>(),
            DisplayTimeZone.ServerLocal));
        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.FindAll("button[aria-label='Run health checks again']"), Has.Count.EqualTo(1)));
        return provider;
    }
}
