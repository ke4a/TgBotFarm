using AngleSharp.Dom;
using BotFarm.Components;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Shared;
using BotFarm.TestKit;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BotFarm.UnitTests.Components;

/// <summary>
/// Opens <see cref="AppSettingsDialog"/> in a dialog provider and saves through a substitute settings service.
/// </summary>
[TestFixture]
public class AppSettingsDialogTests : AdminUiTestFixture
{
    private const string UserName = "admin";

    private BunitContext _context = default!;
    private IAppSettingsService _settingsService = default!;
    private AppGroupSettingsDocument _app = default!;
    private bool _isInvalid;
    private bool _isLoaded;

    private List<AppGroupSettingsDocument> Saves => _settingsService.ReceivedCalls()
        .Where(call => call.GetMethodInfo().Name == nameof(IAppSettingsService.SaveAsync))
        .Select(call => (AppGroupSettingsDocument)call.GetArguments()[0]!)
        .ToList();

    private List<long> ResetVersions => _settingsService.ReceivedCalls()
        .Where(call => call.GetMethodInfo().Name == nameof(IAppSettingsService.ResetAsync))
        .Select(call => (long)call.GetArguments()[1]!)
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

        _app = new AppGroupSettingsDocument();
        _isInvalid = false;
        _isLoaded = true;
        _settingsService = Substitute.For<IAppSettingsService>();
        _settingsService.IsLoaded.Returns(_ => _isLoaded);
        _settingsService.IsInvalid(AppSettingsGroup.App).Returns(_ => _isInvalid);
        _settingsService.GetSettings(AppSettingsGroup.App).Returns(_ => _app);
        _settingsService.SaveAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<string>(), Arg.Any<SftpSecretChanges?>(), Arg.Any<CancellationToken>())
            .Returns(call => new AppSettingsSaveResult.Saved(call.Arg<AppSettingsDocument>()));
        _settingsService.ResetAsync(AppSettingsGroup.App, Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new AppSettingsSaveResult.Saved(new AppGroupSettingsDocument()));
        _context.Services.AddSingleton(_settingsService);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public async Task WithNothingSaved_BothFieldsShowTheirDefaultsMarkedAsDefault()
    {
        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".memory-threshold-input input").GetAttribute("value"), Is.EqualTo("400"));
            Assert.That(provider.Find(".restart-hours-input input").GetAttribute("value"), Is.EqualTo("0"));
            Assert.That(provider.FindAll(".settings-field-default").Select(chip => chip.TextContent.Trim()), Is.EqualTo(new[] { "Default", "Default" }));
            Assert.That(provider.FindAll(".settings-field-use-default"), Is.Empty);
            Assert.That(provider.FindAll(".settings-last-saved"), Is.Empty);
            Assert.That(provider.FindAll(".settings-invalid-saved"), Is.Empty);
            Assert.That(provider.FindAll(".settings-not-loaded"), Is.Empty);
        }
    }

    [Test]
    public async Task WithSettingsSaved_ShowsThemWithUseDefaultAndTheLastSave()
    {
        _app = new AppGroupSettingsDocument
        {
            Version = 3,
            UpdatedBy = "alice",
            UpdatedAtUtc = new DateTime(2026, 11, 28, 5, 0, 0, DateTimeKind.Utc),
            MemoryThresholdMb = 1024
        };

        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".memory-threshold-input input").GetAttribute("value"), Is.EqualTo("1024"));
            Assert.That(provider.FindAll(".settings-field-default"), Has.Count.EqualTo(1));
            Assert.That(provider.FindAll(".settings-field-use-default"), Has.Count.EqualTo(1));
            Assert.That(
                provider.Find(".settings-last-saved").TextContent,
                Is.EqualTo($"Last saved by alice on {DisplayTimeZone.ServerLocal.Format(_app.UpdatedAtUtc, "dd MMM yyyy HH:mm")}"));
        }
    }

    [Test]
    public async Task Save_SendsTheEditedCopyWholeWithItsVersionAndTheSignedInUser()
    {
        _app = new AppGroupSettingsDocument { Version = 2, RestartEveryHours = 12 };
        var provider = await OpenAsync();

        provider.Find(".memory-threshold-input input").Change("800");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(Saves, Has.Count.EqualTo(1)));
        var expected = new AppGroupSettingsDocument { Version = 2, RestartEveryHours = 12, MemoryThresholdMb = 800 };
        Assert.That(Saves[0], Is.EqualTo(expected));
        await _settingsService.Received(1).SaveAsync(expected, UserName, null, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Save_WithTheRestartIntervalEdited_SendsIt()
    {
        var provider = await OpenAsync();

        provider.Find(".restart-hours-input input").Change("24");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(Saves, Has.Count.EqualTo(1)));
        Assert.That(Saves[0], Is.EqualTo(new AppGroupSettingsDocument { RestartEveryHours = 24 }));
    }

    [Test]
    public async Task Save_WithADefaultFieldTypedBackToItsDefault_LeavesItNotSaved()
    {
        var provider = await OpenAsync();

        provider.Find(".memory-threshold-input input").Change("800");
        provider.Find(".memory-threshold-input input").Change("400");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(Saves, Has.Count.EqualTo(1)));
        Assert.That(Saves[0].MemoryThresholdMb, Is.Null);
    }

    [Test]
    public async Task UseDefault_OnASavedField_ShowsTheDefaultAndSavesItAsNotSaved()
    {
        _app = new AppGroupSettingsDocument { Version = 1, MemoryThresholdMb = 1024, RestartEveryHours = 6 };
        var provider = await OpenAsync();

        FieldOf(provider, ".memory-threshold-input").QuerySelector(".settings-field-use-default")!.Click();
        var shown = provider.Find(".memory-threshold-input input").GetAttribute("value");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(Saves, Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown, Is.EqualTo("400"));
            Assert.That(Saves[0], Is.EqualTo(new AppGroupSettingsDocument { Version = 1, RestartEveryHours = 6 }));
        }
    }

    [Test]
    public async Task ASuccessfulSave_ClosesTheDialogSaysSoAndReportsAChange()
    {
        var snackbars = _context.Render<MudSnackbarProvider>();
        var provider = _context.Render<MudDialogProvider>();
        var result = ShowDialog(provider);
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".memory-threshold-input input"), Has.Count.EqualTo(1)));

        provider.Find(".memory-threshold-input input").Change("800");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".memory-threshold-input"), Is.Empty));
        snackbars.WaitForNUnitAssertion(() => Assert.That(snackbars.Markup, Does.Contain("Settings saved.")));
        Assert.That(await result, Is.True);
    }

    [Test]
    public async Task Cancel_ReportsNoChange()
    {
        var provider = _context.Render<MudDialogProvider>();
        var result = ShowDialog(provider);
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".memory-threshold-input input"), Has.Count.EqualTo(1)));

        ClickButton(provider, "Cancel");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await result, Is.False);
            Assert.That(Saves, Is.Empty);
        }
    }

    [Test]
    public async Task InvalidFields_ShowTheirMessagesUnderEachFieldAndKeepTheDialogOpen()
    {
        _settingsService.SaveAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<string>(), Arg.Any<SftpSecretChanges?>(), Arg.Any<CancellationToken>())
            .Returns(new AppSettingsSaveResult.Invalid(
            [
                new AppSettingsFieldFailure(nameof(AppGroupSettingsDocument.MemoryThresholdMb), "Memory threshold must be a whole number of megabytes from 1 to 1048576."),
                new AppSettingsFieldFailure(nameof(AppGroupSettingsDocument.RestartEveryHours), "Restart interval must be 0 (off) or a whole number of hours from 1 to 720.")
            ]));
        var provider = await OpenAsync();

        provider.Find(".memory-threshold-input input").Change("0");
        provider.Find(".restart-hours-input input").Change("721");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".memory-threshold-input").TextContent, Does.Contain("Use a whole number of megabytes from 1 to 1048576")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".restart-hours-input").TextContent, Does.Contain("Use 0 (off) or a whole number of hours from 1 to 720"));
            Assert.That(provider.Find(".memory-threshold-input input").GetAttribute("value"), Is.EqualTo("0"));
            Assert.That(provider.Markup, Does.Not.Contain("must be a"));
        }
    }

    [Test]
    public async Task InvalidFields_ShowTheirMessagesInTheLanguageOfTheAdministrator()
    {
        using var culture = new CultureScope("ru-RU");
        _settingsService.SaveAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<string>(), Arg.Any<SftpSecretChanges?>(), Arg.Any<CancellationToken>())
            .Returns(new AppSettingsSaveResult.Invalid(
                [new AppSettingsFieldFailure(nameof(AppGroupSettingsDocument.RestartEveryHours), "Restart interval must be 0 (off) or a whole number of hours from 1 to 720.")]));
        var provider = await OpenAsync();
        provider.Find(".restart-hours-input input").Change("721");

        ClickButton(provider, "Сохранить");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".restart-hours-input").TextContent, Does.Contain("Укажите 0 (выключено) или целое число часов от 1 до 720")));
        Assert.That(provider.Markup, Does.Not.Contain("must be a"));
    }

    [Test]
    public async Task AConflict_ShowsAMessageAndReloadsTheFieldsFromTheCurrentSettings()
    {
        var current = new AppGroupSettingsDocument
        {
            Version = 3,
            UpdatedBy = "bob",
            UpdatedAtUtc = new DateTime(2026, 11, 28, 5, 0, 0, DateTimeKind.Utc),
            RestartEveryHours = 6
        };
        _settingsService.SaveAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<string>(), Arg.Any<SftpSecretChanges?>(), Arg.Any<CancellationToken>())
            .Returns(new AppSettingsSaveResult.Conflict(current));
        var provider = await OpenAsync();
        provider.Find(".memory-threshold-input input").Change("800");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.Find(".settings-conflict").TextContent, Does.Contain("changed by someone else")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".restart-hours-input input").GetAttribute("value"), Is.EqualTo("6"));
            Assert.That(provider.Find(".memory-threshold-input input").GetAttribute("value"), Is.EqualTo("400"));
            Assert.That(provider.Find(".settings-last-saved").TextContent, Does.Contain("bob"));
        }

        provider.Find(".memory-threshold-input input").Change("900");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(Saves, Has.Count.EqualTo(2)));
        Assert.That(Saves[1], Is.EqualTo(current with { MemoryThresholdMb = 900 }));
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
            Assert.That(provider.Find(".memory-threshold-input input").HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find(".restart-hours-input input").HasAttribute("disabled"), Is.True);
        }
    }

    [Test]
    public async Task ASaveBeforeTheSettingsAreLoaded_ShowsTheNotLoadedMessage()
    {
        var provider = await OpenAsync();
        _isLoaded = false;
        _settingsService.SaveAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<string>(), Arg.Any<SftpSecretChanges?>(), Arg.Any<CancellationToken>())
            .Returns(new AppSettingsSaveResult.NotLoaded());

        provider.Find(".memory-threshold-input input").Change("800");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".settings-not-loaded"), Has.Count.EqualTo(1)));
    }

    [Test]
    public async Task AFailedSave_ShowsAGenericErrorAndCanBeRetried()
    {
        _settingsService.SaveAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<string>(), Arg.Any<SftpSecretChanges?>(), Arg.Any<CancellationToken>())
            .Returns(new AppSettingsSaveResult.Failed("The settings could not be saved."), new AppSettingsSaveResult.Saved(_app));
        var provider = await OpenAsync();
        provider.Find(".memory-threshold-input input").Change("800");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".settings-problems").TextContent, Does.Contain("could not be stored")));
        Assert.That(provider.Markup, Does.Not.Contain("The settings could not be saved."));

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".memory-threshold-input"), Is.Empty));
    }

    [Test]
    public async Task ASaveThatThrows_ShowsAGenericErrorAndLogsTheException()
    {
        var logger = Substitute.For<ILogger<AppSettingsDialog>>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        _context.Services.AddSingleton(logger);
        var failure = new InvalidOperationException("boom");
        _settingsService.SaveAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<string>(), Arg.Any<SftpSecretChanges?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);
        var provider = await OpenAsync();
        provider.Find(".memory-threshold-input input").Change("800");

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
        _app = new AppGroupSettingsDocument { Version = 4, MemoryThresholdMb = 1024 };
        var snackbars = _context.Render<MudSnackbarProvider>();
        var provider = _context.Render<MudDialogProvider>();
        var result = ShowDialog(provider);
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".memory-threshold-input input"), Has.Count.EqualTo(1)));

        provider.Find(".settings-reset").Click();
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain("Reset every setting in this dialog")));
        Assert.That(ResetVersions, Is.Empty);
        ClickButton(provider, "Reset");

        provider.WaitForNUnitAssertion(() => Assert.That(ResetVersions, Is.EqualTo(new long[] { 4 })));
        await _settingsService.Received(1).ResetAsync(AppSettingsGroup.App, 4, UserName, Arg.Any<CancellationToken>());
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
        Assert.That(ResetVersions, Is.Empty);
        Assert.That(provider.FindAll(".memory-threshold-input input"), Has.Count.EqualTo(1));
    }

    private async Task<IRenderedComponent<MudDialogProvider>> OpenAsync()
    {
        var provider = _context.Render<MudDialogProvider>();
        var dialogService = _context.Services.GetRequiredService<IDialogService>();
        await provider.InvokeAsync(() => dialogService.ShowAsync<AppSettingsDialog>("App settings"));
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".memory-threshold-input input"), Has.Count.EqualTo(1)));
        return provider;
    }

    /// <summary>
    /// Opens the dialog the way the dashboard does and returns the task that reports whether anything changed.
    /// </summary>
    private Task<bool> ShowDialog(IRenderedComponent<MudDialogProvider> provider)
    {
        var dialogService = _context.Services.GetRequiredService<IDialogService>();
        var localizer = _context.Services.GetRequiredService<IStringLocalizer<AppSettingsDialog>>();
        return provider.InvokeAsync(() => AppSettingsDialog.ShowAsync(dialogService, localizer, DisplayTimeZone.ServerLocal));
    }

    private static IElement FieldOf(IRenderedComponent<MudDialogProvider> provider, string inputClass) =>
        provider.FindAll(".settings-field").Single(field => field.QuerySelector(inputClass) is not null);

    private static void ClickButton(IRenderedComponent<MudDialogProvider> provider, string text) =>
        provider.FindAll("button").Single(button => button.TextContent.Trim() == text).Click();
}
