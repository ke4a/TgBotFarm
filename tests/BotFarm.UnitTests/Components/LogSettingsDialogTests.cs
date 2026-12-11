using AngleSharp.Dom;
using BotFarm.Components;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Logging;
using BotFarm.Shared;
using BotFarm.TestKit;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BotFarm.UnitTests.Components;

/// <summary>
/// Opens <see cref="LogSettingsDialog"/> in a dialog provider and saves through a substitute settings service.
/// </summary>
[TestFixture]
public class LogSettingsDialogTests : AdminUiTestFixture
{
    private const string UserName = "admin";

    private BunitContext _context = default!;
    private TempDirectoryScope _data = default!;
    private IAppSettingsService _settingsService = default!;
    private IRenderedComponent<MudPopoverProvider> _popover = default!;
    private LoggingSettingsDocument _logging = default!;
    private bool _isInvalid;
    private bool _isLoaded;

    private List<LoggingSettingsDocument> Saves => _settingsService.ReceivedCalls()
        .Where(call => call.GetMethodInfo().Name == nameof(IAppSettingsService.SaveAsync))
        .Select(call => (LoggingSettingsDocument)call.GetArguments()[0]!)
        .ToList();

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();
        _context.AddAuthorization().SetAuthorized(UserName);
        _data = new TempDirectoryScope();
        var paths = Substitute.For<IAppDataPaths>();
        paths.Settings.Returns(_data.GetPath("settings"));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Logging:LogLevel:Default"] = "Warning" })
            .Build();
        _context.Services.AddSingleton(new LogLevelController(configuration, paths));

        _logging = new LoggingSettingsDocument();
        _isInvalid = false;
        _isLoaded = true;
        _settingsService = Substitute.For<IAppSettingsService>();
        _settingsService.IsLoaded.Returns(_ => _isLoaded);
        _settingsService.IsInvalid(AppSettingsGroup.Logging).Returns(_ => _isInvalid);
        _settingsService.GetSettings(AppSettingsGroup.Logging).Returns(_ => _logging);
        _settingsService.SaveAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<string>(), Arg.Any<SftpSecretChanges?>(), Arg.Any<CancellationToken>())
            .Returns(call => new AppSettingsSaveResult.Saved(call.Arg<AppSettingsDocument>()));
        _settingsService.ResetAsync(AppSettingsGroup.Logging, Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new AppSettingsSaveResult.Saved(new LoggingSettingsDocument()));
        _context.Services.AddSingleton(_settingsService);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
        _data.Dispose();
        NLog.GlobalDiagnosticsContext.Clear();
    }

    [Test]
    public async Task WithNothingSaved_ShowsTheSettingsFileLevelMarkedAsDefault()
    {
        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".log-level-select input").GetAttribute("value"), Is.EqualTo("Warning"));
            Assert.That(provider.FindAll(".settings-field-default"), Has.Count.EqualTo(1));
            Assert.That(provider.FindAll(".settings-field-use-default"), Is.Empty);
            Assert.That(provider.FindAll(".settings-last-saved"), Is.Empty);
            Assert.That(provider.FindAll(".settings-invalid-saved"), Is.Empty);
            Assert.That(provider.FindAll(".settings-not-loaded"), Is.Empty);
        }
    }

    [Test]
    public async Task OpeningTheSelect_ListsTheSixLevels()
    {
        var provider = await OpenAsync();

        provider.Find(".log-level-select").MouseDown();

        _popover.WaitForNUnitAssertion(() =>
            Assert.That(
                _popover.FindAll(".mud-list-item").Select(item => item.TextContent.Trim()),
                Is.EqualTo(new[] { "Trace", "Debug", "Information", "Warning", "Error", "Critical" })));
    }

    [Test]
    public async Task WithALevelSaved_ShowsItWithUseDefaultAndTheLastSave()
    {
        _logging = new LoggingSettingsDocument
        {
            Version = 3,
            UpdatedBy = "alice",
            UpdatedAtUtc = new DateTime(2026, 11, 28, 5, 0, 0, DateTimeKind.Utc),
            MinimumLevel = "Debug"
        };

        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".log-level-select input").GetAttribute("value"), Is.EqualTo("Debug"));
            Assert.That(provider.FindAll(".settings-field-default"), Is.Empty);
            Assert.That(provider.FindAll(".settings-field-use-default"), Has.Count.EqualTo(1));
            Assert.That(
                provider.Find(".settings-last-saved").TextContent,
                Is.EqualTo($"Last saved by alice on {DisplayTimeZone.ServerLocal.Format(_logging.UpdatedAtUtc, "dd MMM yyyy HH:mm")}"));
        }
    }

    [Test]
    public async Task Save_SendsTheEditedCopyWholeWithItsVersionAndTheSignedInUser()
    {
        _logging = new LoggingSettingsDocument { Version = 2, MinimumLevel = "Error" };
        var provider = await OpenAsync();

        ChooseLevel(provider, "Debug");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(Saves, Has.Count.EqualTo(1)));
        var expected = new LoggingSettingsDocument { Version = 2, MinimumLevel = "Debug" };
        Assert.That(Saves[0], Is.EqualTo(expected));
        await _settingsService.Received(1).SaveAsync(expected, UserName, null, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Save_WithTheDefaultLevelChosenOnAnUnsavedSetting_LeavesItNotSaved()
    {
        var provider = await OpenAsync();

        ChooseLevel(provider, "Debug");
        ChooseLevel(provider, "Warning");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(Saves, Has.Count.EqualTo(1)));
        Assert.That(Saves[0].MinimumLevel, Is.Null);
    }

    [Test]
    public async Task UseDefault_ShowsTheDefaultAndSavesTheLevelAsNotSaved()
    {
        _logging = new LoggingSettingsDocument { Version = 1, MinimumLevel = "Debug" };
        var provider = await OpenAsync();

        provider.Find(".settings-field-use-default").Click();
        var shown = provider.Find(".log-level-select input").GetAttribute("value");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(Saves, Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown, Is.EqualTo("Warning"));
            Assert.That(Saves[0], Is.EqualTo(new LoggingSettingsDocument { Version = 1 }));
        }
    }

    [Test]
    public async Task ASuccessfulSave_ClosesTheDialogSaysSoAndReportsAChange()
    {
        var snackbars = _context.Render<MudSnackbarProvider>();
        var provider = RenderDialogProvider();
        var result = ShowDialog(provider);
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".log-level-select input"), Has.Count.EqualTo(1)));

        ChooseLevel(provider, "Debug");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".log-level-select"), Is.Empty));
        snackbars.WaitForNUnitAssertion(() => Assert.That(snackbars.Markup, Does.Contain("Settings saved.")));
        Assert.That(await result, Is.True);
    }

    [Test]
    public async Task Cancel_ReportsNoChange()
    {
        var provider = RenderDialogProvider();
        var result = ShowDialog(provider);
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".log-level-select input"), Has.Count.EqualTo(1)));

        ClickButton(provider, "Cancel");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await result, Is.False);
            Assert.That(Saves, Is.Empty);
        }
    }

    [Test]
    public async Task AConflict_ShowsAMessageAndReloadsTheCurrentSettings()
    {
        var current = new LoggingSettingsDocument
        {
            Version = 3,
            UpdatedBy = "bob",
            UpdatedAtUtc = new DateTime(2026, 11, 28, 5, 0, 0, DateTimeKind.Utc),
            MinimumLevel = "Error"
        };
        _settingsService.SaveAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<string>(), Arg.Any<SftpSecretChanges?>(), Arg.Any<CancellationToken>())
            .Returns(new AppSettingsSaveResult.Conflict(current));
        var provider = await OpenAsync();
        ChooseLevel(provider, "Debug");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.Find(".settings-conflict").TextContent, Does.Contain("changed by someone else")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".log-level-select input").GetAttribute("value"), Is.EqualTo("Error"));
            Assert.That(provider.Find(".settings-last-saved").TextContent, Does.Contain("bob"));
        }
    }

    [Test]
    public async Task WhileTheSavedSettingsAreNotLoaded_SaysSoAndIsReadOnly()
    {
        _isLoaded = false;

        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".settings-not-loaded").TextContent, Does.Contain("could not be read"));
            Assert.That(provider.FindAll("button").Single(button => button.TextContent.Trim() == "Save").HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find(".settings-reset").HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find(".log-level-select input").HasAttribute("disabled"), Is.True);
        }
    }

    [Test]
    public async Task AFailedSave_ShowsAGenericErrorAndCanBeRetried()
    {
        _settingsService.SaveAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<string>(), Arg.Any<SftpSecretChanges?>(), Arg.Any<CancellationToken>())
            .Returns(new AppSettingsSaveResult.Failed("The settings could not be saved."), new AppSettingsSaveResult.Saved(_logging));
        var provider = await OpenAsync();
        ChooseLevel(provider, "Debug");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".settings-problems").TextContent, Does.Contain("could not be stored")));
        Assert.That(provider.Markup, Does.Not.Contain("The settings could not be saved."));

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".log-level-select"), Is.Empty));
    }

    [Test]
    public async Task ASaveThatThrows_ShowsAGenericErrorAndLogsTheException()
    {
        var logger = Substitute.For<ILogger<LogSettingsDialog>>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        _context.Services.AddSingleton(logger);
        var failure = new InvalidOperationException("boom");
        _settingsService.SaveAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<string>(), Arg.Any<SftpSecretChanges?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);
        var provider = await OpenAsync();
        ChooseLevel(provider, "Debug");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.Find(".settings-problems").TextContent, Does.Contain("could not be stored")));
        Assert.That(logger.LoggedEntries().Single().Exception, Is.SameAs(failure));
    }

    [Test]
    public async Task WhenTheSavedSettingsWereInvalid_ShowsAWarning()
    {
        _isInvalid = true;

        var provider = await OpenAsync();

        Assert.That(provider.Find(".settings-invalid-saved").TextContent, Does.Contain("The saved settings were invalid; the defaults apply."));
    }

    [Test]
    public async Task Reset_AsksForConfirmationThenResetsAtTheLoadedVersionAndCloses()
    {
        _logging = new LoggingSettingsDocument { Version = 4, MinimumLevel = "Debug" };
        var snackbars = _context.Render<MudSnackbarProvider>();
        var provider = RenderDialogProvider();
        var result = ShowDialog(provider);
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".log-level-select input"), Has.Count.EqualTo(1)));

        provider.Find(".settings-reset").Click();
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain("Reset every setting in this dialog")));
        await _settingsService.DidNotReceive().ResetAsync(Arg.Any<AppSettingsGroup>(), Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        ClickButton(provider, "Reset");

        provider.WaitForNUnitAssertion(() => _settingsService.Received(1).ResetAsync(AppSettingsGroup.Logging, 4, UserName, Arg.Any<CancellationToken>()));
        snackbars.WaitForNUnitAssertion(() => Assert.That(snackbars.Markup, Does.Contain("Settings reset to the defaults.")));
        Assert.That(await result, Is.True);
    }

    [Test]
    public async Task Reset_WhenDeclined_ChangesNothing()
    {
        var provider = await OpenAsync();
        provider.Find(".settings-reset").Click();
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain("Reset every setting in this dialog")));

        provider.FindAll("button").Last(button => button.TextContent.Trim() == "Cancel").Click();

        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Not.Contain("Reset every setting in this dialog")));
        await _settingsService.DidNotReceive().ResetAsync(Arg.Any<AppSettingsGroup>(), Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.That(provider.FindAll(".log-level-select input"), Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Renders the dialog provider and, for the select's list, the popover provider.
    /// </summary>
    private IRenderedComponent<MudDialogProvider> RenderDialogProvider()
    {
        _popover = _context.Render<MudPopoverProvider>();
        return _context.Render<MudDialogProvider>();
    }

    private async Task<IRenderedComponent<MudDialogProvider>> OpenAsync()
    {
        var provider = RenderDialogProvider();
        var dialogService = _context.Services.GetRequiredService<IDialogService>();
        await provider.InvokeAsync(() => dialogService.ShowAsync<LogSettingsDialog>("Log settings"));
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".log-level-select input"), Has.Count.EqualTo(1)));
        return provider;
    }

    /// <summary>
    /// Opens the dialog the way the dashboard does and returns the task that reports whether anything changed.
    /// </summary>
    private Task<bool> ShowDialog(IRenderedComponent<MudDialogProvider> provider)
    {
        var dialogService = _context.Services.GetRequiredService<IDialogService>();
        var localizer = _context.Services.GetRequiredService<IStringLocalizer<LogSettingsDialog>>();
        return provider.InvokeAsync(() => LogSettingsDialog.ShowAsync(dialogService, localizer, DisplayTimeZone.ServerLocal));
    }

    private void ChooseLevel(IRenderedComponent<MudDialogProvider> provider, string level)
    {
        provider.Find(".log-level-select").MouseDown();
        _popover.WaitForNUnitAssertion(() => Assert.That(_popover.FindAll(".mud-list-item"), Is.Not.Empty));
        _popover.FindAll(".mud-list-item").Single(item => item.TextContent.Trim() == level).Click();
    }

    private static void ClickButton(IRenderedComponent<MudDialogProvider> provider, string text) =>
        provider.FindAll("button").Single(button => button.TextContent.Trim() == text).Click();
}
