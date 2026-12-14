using AngleSharp.Dom;
using BotFarm.Components;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Shared;
using BotFarm.TestKit;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;

namespace BotFarm.UnitTests.Components;

/// <summary>
/// Opens <see cref="BackupSettingsDialog"/> in a dialog provider and saves through a substitute settings service.
/// </summary>
[TestFixture]
public class BackupSettingsDialogTests : AdminUiTestFixture
{
    private const string UserName = "admin";
    private const string InvalidSavedMessage = "The saved settings were invalid; the defaults apply.";

    private BunitContext _context = default!;
    private IAppSettingsService _settingsService = default!;
    private BackupSettingsDocument _backups = default!;
    private SftpSettingsDocument _sftp = default!;
    private HashSet<AppSettingsGroup> _invalidGroups = default!;
    private bool _isLoaded;

    private static AppSettingsDocument AnyDocument => Arg.Any<AppSettingsDocument>();

    private static AppSettingsDocument ScheduleDocument => Arg.Is<AppSettingsDocument>(document => document.Group == AppSettingsGroup.Backups);

    private static AppSettingsDocument ConnectionDocument => Arg.Is<AppSettingsDocument>(document => document.Group == AppSettingsGroup.Sftp);

    private List<(AppSettingsDocument Settings, SftpSecretChanges? Secrets)> AllSaves => _settingsService.ReceivedCalls()
        .Where(call => call.GetMethodInfo().Name == nameof(IAppSettingsService.SaveAsync))
        .Select(call => ((AppSettingsDocument)call.GetArguments()[0]!, (SftpSecretChanges?)call.GetArguments()[2]))
        .ToList();

    private List<BackupSettingsDocument> SavedBackups => AllSaves.Select(save => save.Settings).OfType<BackupSettingsDocument>().ToList();

    private List<(SftpSettingsDocument Settings, SftpSecretChanges Secrets)> SavedSftp => AllSaves
        .Where(save => save.Settings is SftpSettingsDocument)
        .Select(save => ((SftpSettingsDocument)save.Settings, save.Secrets!))
        .ToList();

    private List<(AppSettingsGroup Group, long Version)> Resets => _settingsService.ReceivedCalls()
        .Where(call => call.GetMethodInfo().Name == nameof(IAppSettingsService.ResetAsync))
        .Select(call => ((AppSettingsGroup)call.GetArguments()[0]!, (long)call.GetArguments()[1]!))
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

        _backups = new BackupSettingsDocument();
        _sftp = new SftpSettingsDocument();
        _invalidGroups = [];
        _isLoaded = true;
        _settingsService = Substitute.For<IAppSettingsService>();
        _settingsService.IsLoaded.Returns(_ => _isLoaded);
        _settingsService.IsInvalid(Arg.Any<AppSettingsGroup>()).Returns(call => _invalidGroups.Contains(call.Arg<AppSettingsGroup>()));
        _settingsService.GetSettings(AppSettingsGroup.Backups).Returns(_ => _backups);
        _settingsService.GetSettings(AppSettingsGroup.Sftp).Returns(_ => _sftp);
        WhenSaving(AnyDocument).Returns(call =>
        {
            var settings = call.Arg<AppSettingsDocument>();
            _invalidGroups.Remove(settings.Group);
            return new AppSettingsSaveResult.Saved(settings);
        });
        _settingsService.ResetAsync(Arg.Any<AppSettingsGroup>(), Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _invalidGroups.Remove(call.Arg<AppSettingsGroup>());
                return new AppSettingsSaveResult.Saved(
                    call.Arg<AppSettingsGroup>() == AppSettingsGroup.Sftp ? new SftpSettingsDocument() : new BackupSettingsDocument());
            });
        _context.Services.AddSingleton(_settingsService);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public async Task WithNothingSaved_EveryFieldShowsItsDefaultMarkedAsDefault()
    {
        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(NightlySwitch(provider).HasAttribute("checked"), Is.True);
            Assert.That(provider.Find(".backup-time-input input").GetAttribute("value"), Is.EqualTo("05:00"));
            Assert.That(provider.Find(".backup-timezone-input input").GetAttribute("value"), Is.EqualTo("UTC"));
            Assert.That(provider.Find(".keep-on-server-input input").GetAttribute("value"), Is.EqualTo("7"));
            Assert.That(provider.Find(".keep-remote-input input").GetAttribute("value"), Is.EqualTo("30"));
            Assert.That(provider.FindAll(".settings-field-default"), Has.Count.EqualTo(7));
            Assert.That(provider.FindAll(".settings-field-default").Select(chip => chip.TextContent.Trim()), Is.All.EqualTo("Default"));
            Assert.That(provider.FindAll(".settings-field-use-default"), Is.Empty);
            Assert.That(provider.FindAll(".settings-last-saved"), Is.Empty);
            Assert.That(provider.FindAll(".settings-invalid-saved"), Is.Empty);
        }
    }

    [Test]
    public async Task WithSomeSettingsSaved_OnlyThoseOfferUseDefaultAndTheLastSaveIsShown()
    {
        _backups = new BackupSettingsDocument
        {
            Version = 3,
            UpdatedBy = "alice",
            UpdatedAtUtc = new DateTime(2026, 11, 28, 5, 0, 0, DateTimeKind.Utc),
            BackupTime = "03:30",
            KeepRemote = 40
        };

        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".backup-time-input input").GetAttribute("value"), Is.EqualTo("03:30"));
            Assert.That(provider.Find(".keep-remote-input input").GetAttribute("value"), Is.EqualTo("40"));
            Assert.That(provider.FindAll(".settings-field-default"), Has.Count.EqualTo(5));
            Assert.That(provider.FindAll(".settings-field-use-default"), Has.Count.EqualTo(2));
            Assert.That(
                provider.Find(".settings-last-saved").TextContent,
                Is.EqualTo($"Last saved by alice on {DisplayTimeZone.ServerLocal.Format(_backups.UpdatedAtUtc, "dd MMM yyyy HH:mm")}"));
        }
    }

    [Test]
    public async Task Save_SendsTheEditedCopyWholeWithItsVersionAndTheSignedInUser()
    {
        _backups = _backups with { Version = 2, KeepRemote = 40 };
        var provider = await OpenAsync();

        provider.Find(".backup-time-input input").Change("03:30");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedBackups, Has.Count.EqualTo(1)));
        var expected = new BackupSettingsDocument { Version = 2, KeepRemote = 40, BackupTime = "03:30" };
        Assert.That(SavedBackups[0], Is.EqualTo(expected));
        await _settingsService.Received(1).SaveAsync(expected, UserName, null, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Save_WithTheRetentionCountsAndTheTimeZoneEdited_SendsThem()
    {
        var provider = await OpenAsync();

        provider.Find(".keep-on-server-input input").Change("12");
        provider.Find(".keep-remote-input input").Change("90");
        await PickTimeZoneAsync(provider, "Europe/Berlin");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedBackups, Has.Count.EqualTo(1)));
        Assert.That(SavedBackups[0], Is.EqualTo(new BackupSettingsDocument { KeepOnServer = 12, KeepRemote = 90, TimeZone = "Europe/Berlin" }));
    }

    [Test]
    public async Task Save_WithADefaultFieldTypedBackToItsDefault_LeavesItNotSaved()
    {
        var provider = await OpenAsync();

        provider.Find(".backup-time-input input").Change("03:30");
        provider.Find(".backup-time-input input").Change("05:00");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedBackups, Has.Count.EqualTo(1)));
        Assert.That(SavedBackups[0].BackupTime, Is.Null);
    }

    [TestCase(".backup-time-input input", "05:00")]
    [TestCase(".keep-on-server-input input", "7")]
    public async Task ADefaultField_Emptied_ShowsTheDefaultAgain(string input, string expected)
    {
        var provider = await OpenAsync();

        provider.Find(input).Change("");

        Assert.That(provider.Find(input).GetAttribute("value"), Is.EqualTo(expected));
    }

    [Test]
    public async Task UseDefault_OnASavedField_ShowsTheDefaultAndSavesItAsNotSaved()
    {
        _backups = new BackupSettingsDocument { Version = 1, BackupTime = "03:30", KeepRemote = 40 };
        var provider = await OpenAsync();

        provider.Find("button.settings-field-use-default").Click();
        var shown = provider.Find(".backup-time-input input").GetAttribute("value");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedBackups, Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown, Is.EqualTo("05:00"));
            Assert.That(SavedBackups[0], Is.EqualTo(new BackupSettingsDocument { Version = 1, KeepRemote = 40 }));
        }
    }

    [Test]
    public async Task ASuccessfulSave_ClosesTheDialogAndSaysSo()
    {
        var snackbars = _context.Render<MudSnackbarProvider>();
        var provider = await OpenAsync();

        provider.Find(".keep-on-server-input input").Change("9");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".backup-time-input"), Is.Empty));
        snackbars.WaitForNUnitAssertion(() => Assert.That(snackbars.Markup, Does.Contain("Settings saved.")));
    }

    [Test]
    public async Task InvalidFields_ShowTheirMessagesUnderEachFieldAndKeepTheDialogOpen()
    {
        WhenSaving(AnyDocument).Returns(new AppSettingsSaveResult.Invalid(
        [
            new AppSettingsFieldFailure(nameof(BackupSettingsDocument.BackupTime), "Backup time must be a 24-hour time in HH:mm form, for example 05:00."),
            new AppSettingsFieldFailure(nameof(BackupSettingsDocument.KeepRemote), "Copies kept on the SFTP server must be a whole number from 1 to 365.")
        ]));
        var provider = await OpenAsync();

        provider.Find(".backup-time-input input").Change("25:00");
        provider.Find(".keep-remote-input input").Change("400");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".backup-time-input").TextContent, Does.Contain("Use 24-hour HH:mm, for example 05:00")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".keep-remote-input").TextContent, Does.Contain("Use a whole number from 1 to 365"));
            Assert.That(provider.Find(".keep-on-server-input").TextContent, Does.Not.Contain("Use a whole number from 1 to 365"));
            Assert.That(provider.Find(".backup-timezone-input").TextContent, Does.Not.Contain("Choose a time zone from the list"));
            Assert.That(provider.Find(".backup-time-input input").GetAttribute("value"), Is.EqualTo("25:00"));
            Assert.That(provider.Markup, Does.Not.Contain("must be a"));
        }
    }

    [Test]
    public async Task InvalidFields_ShowTheirMessagesInTheLanguageOfTheAdministrator()
    {
        using var culture = new CultureScope("ru-RU");
        WhenSaving(AnyDocument).Returns(new AppSettingsSaveResult.Invalid(
        [
            new AppSettingsFieldFailure(nameof(BackupSettingsDocument.TimeZone), "Time zone must be an IANA time zone ID known to this system, for example Europe/Berlin or UTC."),
            new AppSettingsFieldFailure(nameof(BackupSettingsDocument.KeepOnServer), "Archives kept on the server must be a whole number from 1 to 365.")
        ]));
        var provider = await OpenAsync();
        provider.Find(".keep-on-server-input input").Change("9");

        ClickButton(provider, "Сохранить");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".backup-timezone-input").TextContent, Does.Contain("Выберите часовой пояс из списка")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".keep-on-server-input").TextContent, Does.Contain("Укажите целое число от 1 до 365"));
            Assert.That(provider.Markup, Does.Not.Contain("must be a"));
        }
    }

    [Test]
    public async Task TheTimeZoneField_OffersTheSystemTimeZonesThatMatchWhatIsTyped()
    {
        var popovers = _context.Render<MudPopoverProvider>();
        var provider = await OpenAsync();

        await provider.Find(".backup-timezone-input input").InputAsync(new() { Value = "Berl" });

        popovers.WaitForNUnitAssertion(() =>
            Assert.That(popovers.Markup, Does.Contain("Europe/Berlin")));
        Assert.That(
            popovers.FindAll(".timezone-option-name").Select(name => name.TextContent),
            Does.Contain(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin").DisplayName));
    }

    [TestCase("sofia", new[] { "FLE Standard Time" })]
    [TestCase(" FLE ", new[] { "FLE Standard Time" })]
    [TestCase("utc", new[] { "UTC", "FLE Standard Time", "GTB Standard Time" })]
    [TestCase("", new[] { "FLE Standard Time", "GTB Standard Time", "UTC" })]
    [TestCase(null, new[] { "FLE Standard Time", "GTB Standard Time", "UTC" })]
    [TestCase("Nowhere", new string[0])]
    public void MatchTimeZones_WithWindowsZones_FindsThemByIdOrCityWithIdMatchesFirst(string? text, string[] expected)
    {
        TimeZoneInfo[] zones =
        [
            WindowsZone("GTB Standard Time", 2, "(UTC+02:00) Athens, Bucharest"),
            WindowsZone("FLE Standard Time", 2, "(UTC+02:00) Helsinki, Kyiv, Riga, Sofia, Tallinn, Vilnius"),
            WindowsZone("UTC", 0, "(UTC) Coordinated Universal Time")
        ];

        Assert.That(BackupSettingsDialog.MatchTimeZones(zones, text), Is.EqualTo(expected));

        static TimeZoneInfo WindowsZone(string id, int offsetHours, string displayName) =>
            TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromHours(offsetHours), displayName, id);
    }

    [Test]
    public async Task TurningTheNightlyBackupOff_AsksForConfirmationNamingTheConsequence()
    {
        var provider = await OpenAsync();

        SetNightly(provider, false);
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Markup, Does.Contain("No automatic backups will be made.")));
        Assert.That(SavedBackups, Is.Empty);
    }

    [Test]
    public async Task TurningTheNightlyBackupOff_AndConfirming_Saves()
    {
        var provider = await OpenAsync();
        SetNightly(provider, false);
        ClickButton(provider, "Save");
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain("No automatic backups will be made")));

        ClickButton(provider, "Turn off");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedBackups, Has.Count.EqualTo(1)));
        Assert.That(SavedBackups[0].NightlyBackupEnabled, Is.False);
    }

    [Test]
    public async Task TurningTheNightlyBackupOff_AndDeclining_SavesNothingAndKeepsTheDialogOpen()
    {
        var provider = await OpenAsync();
        SetNightly(provider, false);
        ClickButton(provider, "Save");
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain("No automatic backups will be made")));

        provider.FindAll("button").Last(button => button.TextContent.Trim() == "Cancel").Click();

        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Not.Contain("No automatic backups will be made")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(SavedBackups, Is.Empty);
            Assert.That(provider.FindAll(".backup-time-input"), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task TurningTheNightlyBackupOn_NeedsNoConfirmation()
    {
        _backups = new BackupSettingsDocument { Version = 1, NightlyBackupEnabled = false };
        var provider = await OpenAsync();

        SetNightly(provider, true);
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedBackups, Has.Count.EqualTo(1)));
        Assert.That(SavedBackups[0].NightlyBackupEnabled, Is.True);
    }

    [Test]
    public async Task SavingOtherFieldsWhileTheBackupStaysOff_NeedsNoConfirmation()
    {
        _backups = new BackupSettingsDocument { Version = 1, NightlyBackupEnabled = false };
        var provider = await OpenAsync();

        provider.Find(".keep-on-server-input input").Change("9");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedBackups, Has.Count.EqualTo(1)));
        Assert.That(SavedBackups[0], Is.EqualTo(new BackupSettingsDocument { Version = 1, NightlyBackupEnabled = false, KeepOnServer = 9 }));
    }

    [Test]
    public async Task ResetOfTheSchedule_AsksForConfirmationThenResetsOnlyTheScheduleAndKeepsTheDialogOpen()
    {
        _backups = new BackupSettingsDocument { Version = 4, BackupTime = "03:30" };
        _sftp = new SftpSettingsDocument { Version = 2, Host = "sftp.example.com" };
        var snackbars = _context.Render<MudSnackbarProvider>();
        var provider = await OpenAsync();
        provider.Find(".sftp-user-input input").Change("typed-not-saved");

        provider.Find(".schedule-section .settings-reset").Click();
        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Markup, Does.Contain("Reset the schedule and retention to their defaults?")));
        await _settingsService.DidNotReceiveWithAnyArgs().ResetAsync(default, default, default!, default);
        ClickButton(provider, "Reset");

        provider.WaitForNUnitAssertion(() => Assert.That(Resets, Is.EqualTo(new[] { (AppSettingsGroup.Backups, 4L) })));
        snackbars.WaitForNUnitAssertion(() => Assert.That(snackbars.Markup, Does.Contain("Settings reset to the defaults.")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.FindAll(".backup-time-input"), Has.Count.EqualTo(1));
            Assert.That(provider.Find(".backup-time-input input").GetAttribute("value"), Is.EqualTo("05:00"));
            Assert.That(provider.Find(".sftp-user-input input").GetAttribute("value"), Is.EqualTo("typed-not-saved"));
            Assert.That(provider.Find(".sftp-host-input input").GetAttribute("value"), Is.EqualTo("sftp.example.com"));
        }

        provider.Find(".sftp-host-input input").Change("other.example.com");
        ClickButton(provider, "Save");
        provider.WaitForNUnitAssertion(() => Assert.That(SavedSftp, Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(SavedSftp[0].Settings.UserName, Is.EqualTo("typed-not-saved"));
            Assert.That(SavedBackups, Is.Empty);
        }
    }

    [Test]
    public async Task ResetOfTheConnection_NamesTheStoredCredentialsThenResetsOnlyTheConnectionAndKeepsTheDialogOpen()
    {
        _backups = new BackupSettingsDocument { Version = 4, KeepRemote = 40 };
        _sftp = new SftpSettingsDocument { Version = 2, Host = "sftp.example.com", ProtectedPassword = string.Empty };
        var snackbars = _context.Render<MudSnackbarProvider>();
        var provider = await OpenAsync();
        provider.Find(".keep-on-server-input input").Change("9");

        provider.Find(".sftp-section .settings-reset").Click();
        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Markup, Does.Contain("along with the stored credentials: the password, the private key and its passphrase")));
        Assert.That(Resets, Is.Empty);
        ClickButton(provider, "Reset");

        provider.WaitForNUnitAssertion(() => Assert.That(Resets, Is.EqualTo(new[] { (AppSettingsGroup.Sftp, 2L) })));
        snackbars.WaitForNUnitAssertion(() => Assert.That(snackbars.Markup, Does.Contain("Settings reset to the defaults.")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.FindAll(".backup-time-input"), Has.Count.EqualTo(1));
            Assert.That(provider.Find(".sftp-host-input input").GetAttribute("value"), Is.Null.Or.Empty);
            Assert.That(provider.FindAll(".secret-field-stored"), Is.Empty);
            Assert.That(provider.Find(".keep-on-server-input input").GetAttribute("value"), Is.EqualTo("9"));
        }
    }

    [Test]
    public async Task ResetOfTheSchedule_AfterARejectedConnection_KeepsTheConnectionsRejectionMessages()
    {
        _backups = new BackupSettingsDocument { Version = 4, KeepRemote = 40 };
        RejectTheConnection(new AppSettingsFieldFailure(nameof(SftpSettingsDocument.UserName), "The SFTP user name is required when a host is set."));
        var provider = await OpenAsync();
        provider.Find(".sftp-host-input input").Change("sftp.example.com");
        ClickButton(provider, "Save");
        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".sftp-user-input").TextContent, Does.Contain("Enter the user name")));

        ResetSection(provider, ".schedule-section .settings-reset", "Reset the schedule and retention to their defaults?");

        provider.WaitForNUnitAssertion(() => Assert.That(Resets, Is.EqualTo(new[] { (AppSettingsGroup.Backups, 4L) })));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".sftp-user-input").TextContent, Does.Contain("Enter the user name"));
            Assert.That(provider.Find(".sftp-host-input input").GetAttribute("value"), Is.EqualTo("sftp.example.com"));
        }
    }

    [Test]
    public async Task ResetOfTheConnection_AfterARejectedSchedule_KeepsTheSchedulesRejectionMessages()
    {
        _sftp = new SftpSettingsDocument { Version = 2, Host = "sftp.example.com" };
        WhenSaving(ScheduleDocument).Returns(new AppSettingsSaveResult.Invalid(
            [new AppSettingsFieldFailure(nameof(BackupSettingsDocument.KeepRemote), "Copies kept on the SFTP server must be a whole number from 1 to 365.")]));
        var provider = await OpenAsync();
        provider.Find(".keep-remote-input input").Change("400");
        ClickButton(provider, "Save");
        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".keep-remote-input").TextContent, Does.Contain("Use a whole number from 1 to 365")));

        ResetSection(provider, ".sftp-section .settings-reset", "Reset the SFTP connection to its defaults?");

        provider.WaitForNUnitAssertion(() => Assert.That(Resets, Is.EqualTo(new[] { (AppSettingsGroup.Sftp, 2L) })));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".keep-remote-input").TextContent, Does.Contain("Use a whole number from 1 to 365"));
            Assert.That(provider.Find(".keep-remote-input input").GetAttribute("value"), Is.EqualTo("400"));
        }
    }

    [Test]
    public async Task ResetOfTheConnection_ClearsTheConnectionsOwnRejectionMessages()
    {
        _sftp = new SftpSettingsDocument { Version = 2, Host = "sftp.example.com" };
        RejectTheConnection(new AppSettingsFieldFailure(nameof(SftpSettingsDocument.UserName), "The SFTP user name is required when a host is set."));
        var provider = await OpenAsync();
        provider.Find(".sftp-host-input input").Change("other.example.com");
        ClickButton(provider, "Save");
        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".sftp-user-input").TextContent, Does.Contain("Enter the user name")));

        ResetSection(provider, ".sftp-section .settings-reset", "Reset the SFTP connection to its defaults?");

        provider.WaitForNUnitAssertion(() => Assert.That(Resets, Is.EqualTo(new[] { (AppSettingsGroup.Sftp, 2L) })));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".sftp-user-input").TextContent, Does.Not.Contain("Enter the user name"));
        }
    }

    [Test]
    public async Task ResetOfTheSchedule_AfterAFailedOrThrowingConnectionSave_KeepsTheConnectionsProblem([Values] bool throws)
    {
        _backups = new BackupSettingsDocument { Version = 4, KeepRemote = 40 };
        var save = WhenSaving(ConnectionDocument);
        if (throws)
        {
            save.Returns<AppSettingsSaveResult>(_ => throw new InvalidOperationException("down"));
        }
        else
        {
            save.Returns(new AppSettingsSaveResult.Failed("The settings could not be saved."));
        }

        var provider = await OpenAsync();
        provider.Find(".sftp-host-input input").Change("sftp.example.com");
        ClickButton(provider, "Save");
        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".settings-problems").TextContent, Does.Contain("The change could not be stored")));

        ResetSection(provider, ".schedule-section .settings-reset", "Reset the schedule and retention to their defaults?");

        provider.WaitForNUnitAssertion(() => Assert.That(Resets, Is.EqualTo(new[] { (AppSettingsGroup.Backups, 4L) })));
        Assert.That(provider.Find(".settings-problems").TextContent, Does.Contain("The change could not be stored"));
    }

    [Test]
    public async Task ResetOfTheConnection_ClearsAFailedConnectionSavesProblem()
    {
        _sftp = new SftpSettingsDocument { Version = 2, Host = "sftp.example.com" };
        WhenSaving(ConnectionDocument).Returns(new AppSettingsSaveResult.Failed("The settings could not be saved."));
        var provider = await OpenAsync();
        provider.Find(".sftp-host-input input").Change("other.example.com");
        ClickButton(provider, "Save");
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".settings-problems"), Has.Count.EqualTo(1)));

        ResetSection(provider, ".sftp-section .settings-reset", "Reset the SFTP connection to its defaults?");

        provider.WaitForNUnitAssertion(() => Assert.That(Resets, Is.EqualTo(new[] { (AppSettingsGroup.Sftp, 2L) })));
        Assert.That(provider.FindAll(".settings-problems"), Is.Empty);
    }

    [Test]
    public async Task ResetOfTheSchedule_AfterAConnectionConflict_KeepsTheConflictMessage()
    {
        _backups = new BackupSettingsDocument { Version = 4, KeepRemote = 40 };
        WhenSaving(ConnectionDocument).Returns(new AppSettingsSaveResult.Conflict(new SftpSettingsDocument { Version = 5 }));
        var provider = await OpenAsync();
        provider.Find(".sftp-host-input input").Change("sftp.example.com");
        ClickButton(provider, "Save");
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".settings-conflict"), Has.Count.EqualTo(1)));

        ResetSection(provider, ".schedule-section .settings-reset", "Reset the schedule and retention to their defaults?");

        provider.WaitForNUnitAssertion(() => Assert.That(Resets, Is.EqualTo(new[] { (AppSettingsGroup.Backups, 4L) })));
        Assert.That(provider.FindAll(".settings-conflict"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ResetOfTheConnection_AfterAScheduleConflict_KeepsTheConflictMessage()
    {
        _sftp = new SftpSettingsDocument { Version = 2, Host = "sftp.example.com" };
        WhenSaving(ScheduleDocument).Returns(new AppSettingsSaveResult.Conflict(new BackupSettingsDocument { Version = 6 }));
        var provider = await OpenAsync();
        provider.Find(".keep-on-server-input input").Change("9");
        ClickButton(provider, "Save");
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".settings-conflict"), Has.Count.EqualTo(1)));

        ResetSection(provider, ".sftp-section .settings-reset", "Reset the SFTP connection to its defaults?");

        provider.WaitForNUnitAssertion(() => Assert.That(Resets, Is.EqualTo(new[] { (AppSettingsGroup.Sftp, 2L) })));
        Assert.That(provider.FindAll(".settings-conflict"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ResetOfTheScheduleAfterAConflictOnTheSchedule_ClearsTheConflictMessage()
    {
        _backups = new BackupSettingsDocument { Version = 4, KeepRemote = 40 };
        WhenSaving(ScheduleDocument).Returns(new AppSettingsSaveResult.Conflict(_backups with { Version = 5 }));
        var provider = await OpenAsync();
        provider.Find(".keep-on-server-input input").Change("9");
        ClickButton(provider, "Save");
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".settings-conflict"), Has.Count.EqualTo(1)));

        ResetSection(provider, ".schedule-section .settings-reset", "Reset the schedule and retention to their defaults?");

        provider.WaitForNUnitAssertion(() => Assert.That(Resets, Is.EqualTo(new[] { (AppSettingsGroup.Backups, 5L) })));
        Assert.That(provider.FindAll(".settings-conflict"), Is.Empty);
    }

    [Test]
    public async Task ResetOfTheSchedule_AfterAPartialSave_KeepsTheLineThatTheConnectionWasNotSaved()
    {
        _backups = new BackupSettingsDocument { Version = 4, KeepRemote = 40 };
        RejectTheConnection(new AppSettingsFieldFailure(nameof(SftpSettingsDocument.UserName), "The SFTP user name is required when a host is set."));
        var provider = await OpenPartiallySavedAsync();

        ResetSection(provider, ".schedule-section .settings-reset", "Reset the schedule and retention to their defaults?");

        provider.WaitForNUnitAssertion(() => Assert.That(Resets, Has.Count.EqualTo(1)));
        Assert.That(provider.FindAll(".settings-partially-saved"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ResetOfTheConnection_AfterAPartialSave_ClearsTheLineThatTheConnectionWasNotSaved()
    {
        _backups = new BackupSettingsDocument { Version = 4, KeepRemote = 40 };
        _sftp = new SftpSettingsDocument { Version = 2, Host = "sftp.example.com" };
        RejectTheConnection(new AppSettingsFieldFailure(nameof(SftpSettingsDocument.UserName), "The SFTP user name is required when a host is set."));
        var provider = await OpenPartiallySavedAsync();

        ResetSection(provider, ".sftp-section .settings-reset", "Reset the SFTP connection to its defaults?");

        provider.WaitForNUnitAssertion(() => Assert.That(Resets, Is.EqualTo(new[] { (AppSettingsGroup.Sftp, 2L) })));
        Assert.That(provider.FindAll(".settings-partially-saved"), Is.Empty);
    }

    [Test]
    public async Task AFailedScheduleReset_AfterAPartialSave_ShowsItsOwnProblem()
    {
        _backups = new BackupSettingsDocument { Version = 4, KeepRemote = 40 };
        RejectTheConnection(new AppSettingsFieldFailure(nameof(SftpSettingsDocument.UserName), "The SFTP user name is required when a host is set."));
        _settingsService.ResetAsync(AppSettingsGroup.Backups, Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new AppSettingsSaveResult.Failed("The settings could not be reset."));
        var provider = await OpenPartiallySavedAsync();

        ResetSection(provider, ".schedule-section .settings-reset", "Reset the schedule and retention to their defaults?");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".settings-problems").TextContent, Does.Contain("The change could not be stored")));
    }

    [Test]
    public async Task ResetOfASection_WhenDeclined_ResetsNothing()
    {
        _backups = new BackupSettingsDocument { Version = 4 };
        _sftp = new SftpSettingsDocument { Version = 2 };
        var provider = await OpenAsync();
        provider.Find(".sftp-section .settings-reset").Click();
        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Markup, Does.Contain("Reset the SFTP connection to its defaults?")));

        provider.FindAll("button").Last(button => button.TextContent.Trim() == "Cancel").Click();

        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Not.Contain("Reset the SFTP connection")));
        await _settingsService.DidNotReceiveWithAnyArgs().ResetAsync(default, default, default!, default);
        Assert.That(provider.FindAll(".backup-time-input"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ResetOfASectionWithNothingSaved_ResetsAtVersionZeroAndDropsItsEdits()
    {
        var provider = await OpenAsync();
        provider.Find(".sftp-host-input input").Change("typed.example.com");
        provider.Find(".keep-on-server-input input").Change("9");

        provider.Find(".sftp-section .settings-reset").Click();
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain("Reset the SFTP connection")));
        ClickButton(provider, "Reset");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".sftp-host-input input").GetAttribute("value"), Is.Null.Or.Empty));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Resets, Is.EqualTo(new[] { (AppSettingsGroup.Sftp, 0L) }));
            Assert.That(provider.Find(".keep-on-server-input input").GetAttribute("value"), Is.EqualTo("9"));
        }
    }

    [Test]
    public async Task ResetOfASection_WhenTheSettingsChangedMeanwhile_ReloadsThatSectionWithAMessage()
    {
        _sftp = new SftpSettingsDocument { Version = 2 };
        _settingsService.ResetAsync(AppSettingsGroup.Sftp, 2, UserName, Arg.Any<CancellationToken>())
            .Returns(new AppSettingsSaveResult.Conflict(new SftpSettingsDocument { Version = 6, Host = "other.example.com" }));
        var provider = await OpenAsync();

        provider.Find(".sftp-section .settings-reset").Click();
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain("Reset the SFTP connection")));
        ClickButton(provider, "Reset");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".settings-conflict"), Has.Count.EqualTo(1)));
        Assert.That(provider.Find(".sftp-host-input input").GetAttribute("value"), Is.EqualTo("other.example.com"));
    }

    [Test]
    public async Task CancelAfterASectionReset_ReportsAChangeSoTheCardReloads()
    {
        _sftp = new SftpSettingsDocument { Version = 2 };
        var provider = _context.Render<MudDialogProvider>();
        var result = ShowDialog(provider);
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".backup-time-input input"), Has.Count.EqualTo(1)));
        provider.Find(".sftp-section .settings-reset").Click();
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain("Reset the SFTP connection")));
        ClickButton(provider, "Reset");
        provider.WaitForNUnitAssertion(() => Assert.That(Resets, Has.Count.EqualTo(1)));

        provider.FindAll("button").Single(button => button.TextContent.Trim() == "Cancel").Click();

        Assert.That(await result, Is.True);
    }

    [Test]
    public async Task ClosingWithTheCloseButtonAfterASectionReset_ReportsAChangeSoTheCardReloads()
    {
        _sftp = new SftpSettingsDocument { Version = 2 };
        var provider = _context.Render<MudDialogProvider>();
        var result = ShowDialog(provider);
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".backup-time-input input"), Has.Count.EqualTo(1)));
        provider.Find(".sftp-section .settings-reset").Click();
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain("Reset the SFTP connection")));
        ClickButton(provider, "Reset");
        provider.WaitForNUnitAssertion(() => Assert.That(Resets, Has.Count.EqualTo(1)));

        provider.Find(".mud-dialog-title .mud-button-root").Click();

        Assert.That(await result, Is.True);
    }

    [Test]
    public async Task CancelWithoutAnythingSavedOrReset_ReportsNoChange()
    {
        var provider = _context.Render<MudDialogProvider>();
        var result = ShowDialog(provider);
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".backup-time-input input"), Has.Count.EqualTo(1)));

        provider.FindAll("button").Single(button => button.TextContent.Trim() == "Cancel").Click();

        Assert.That(await result, Is.False);
    }

    [Test]
    public async Task ARejectedConnectionAfterASavedSchedule_SaysTheScheduleWasSavedAndTheConnectionWasNot()
    {
        RejectTheConnection(new AppSettingsFieldFailure(nameof(SftpSettingsDocument.UserName), "The SFTP user name is required when a host is set."));
        var provider = await OpenAsync();
        provider.Find(".keep-on-server-input input").Change("9");
        provider.Find(".sftp-host-input input").Change("sftp.example.com");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".settings-partially-saved").TextContent,
                Does.Contain("Schedule and retention were saved; the SFTP connection was not.")));
        Assert.That(provider.FindAll(".settings-problems"), Is.Empty);
    }

    [Test]
    public async Task AFailedConnectionAfterASavedSchedule_SaysSoInsteadOfTheGenericFailure()
    {
        WhenSaving(ConnectionDocument).Returns(new AppSettingsSaveResult.Failed("The settings could not be saved."));
        var provider = await OpenAsync();
        provider.Find(".keep-on-server-input input").Change("9");
        provider.Find(".sftp-host-input input").Change("sftp.example.com");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".settings-partially-saved"), Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.FindAll(".settings-problems"), Is.Empty);
            Assert.That(provider.Markup, Does.Not.Contain("could not be stored"));
        }
    }

    [Test]
    public async Task AnExceptionOnTheConnectionAfterASavedSchedule_SaysSoInsteadOfTheGenericFailure()
    {
        WhenSaving(ConnectionDocument).Returns<AppSettingsSaveResult>(_ => throw new InvalidOperationException("down"));
        var provider = await OpenAsync();
        provider.Find(".keep-on-server-input input").Change("9");
        provider.Find(".sftp-host-input input").Change("sftp.example.com");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".settings-partially-saved"), Has.Count.EqualTo(1)));
        Assert.That(provider.FindAll(".settings-problems"), Is.Empty);
    }

    [Test]
    public async Task AConflictOnTheConnectionAfterASavedSchedule_ShowsBothMessages()
    {
        WhenSaving(ConnectionDocument).Returns(new AppSettingsSaveResult.Conflict(new SftpSettingsDocument { Version = 5 }));
        var provider = await OpenAsync();
        provider.Find(".keep-on-server-input input").Change("9");
        provider.Find(".sftp-host-input input").Change("sftp.example.com");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".settings-partially-saved"), Has.Count.EqualTo(1)));
        Assert.That(provider.FindAll(".settings-conflict"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task AFailureWithNothingSavedBefore_ShowsTheGenericFailureWithoutThePartialSaveLine()
    {
        WhenSaving(AnyDocument).Returns(new AppSettingsSaveResult.Failed("The settings could not be saved."));
        var provider = await OpenAsync();
        provider.Find(".keep-on-server-input input").Change("9");
        provider.Find(".sftp-host-input input").Change("sftp.example.com");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".settings-problems").TextContent, Does.Contain("could not be stored")));
        Assert.That(provider.FindAll(".settings-partially-saved"), Is.Empty);
    }

    [Test]
    public async Task ARejectedConnectionAfterASavedSchedule_ThenCancel_ReportsAChangeSoTheCardReloads()
    {
        RejectTheConnection(new AppSettingsFieldFailure(nameof(SftpSettingsDocument.UserName), "The SFTP user name is required when a host is set."));
        var provider = _context.Render<MudDialogProvider>();
        var result = ShowDialog(provider);
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".backup-time-input input"), Has.Count.EqualTo(1)));
        provider.Find(".keep-on-server-input input").Change("9");
        provider.Find(".sftp-host-input input").Change("sftp.example.com");
        ClickButton(provider, "Save");
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".settings-partially-saved"), Has.Count.EqualTo(1)));

        provider.FindAll("button").Single(button => button.TextContent.Trim() == "Cancel").Click();

        Assert.That(await result, Is.True);
    }

    [Test]
    public async Task AFieldWithoutADefault_ClearedWithTheButtonInItsInput_IsSavedAsNotSaved()
    {
        _sftp = new SftpSettingsDocument
        {
            Version = 2,
            Host = "sftp.example.com",
            UserName = "botfarm",
            HostKeyFingerprint = TestHostKeyFingerprints.Prefixed
        };
        var provider = await OpenAsync();

        provider.Find(".sftp-host-input button").Click();
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedSftp, Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(SavedSftp[0].Settings.Host, Is.Null);
            Assert.That(SavedSftp[0].Settings.UserName, Is.EqualTo("botfarm"));
        }
    }

    [Test]
    public async Task AMissingFingerprint_ShowsTheRequiredMessage()
    {
        WhenSaving(AnyDocument).Returns(new AppSettingsSaveResult.Invalid(
            [new AppSettingsFieldFailure(nameof(SftpSettingsDocument.HostKeyFingerprint), "The SFTP host key fingerprint is required when a host is set.")]));
        var provider = await OpenAsync();
        provider.Find(".sftp-host-input input").Change("sftp.example.com");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".sftp-fingerprint-input").TextContent, Does.Contain("Enter the host key fingerprint")));
    }

    [Test]
    public async Task AnInvalidFingerprint_ShowsTheMessageThatAsksForTheSha256Fingerprint()
    {
        WhenSaving(AnyDocument).Returns(new AppSettingsSaveResult.Invalid(
            [new AppSettingsFieldFailure(nameof(SftpSettingsDocument.HostKeyFingerprint), "The SFTP host key fingerprint must be the SHA256 fingerprint of the server's host key.")]));
        var provider = await OpenAsync();
        provider.Find(".sftp-fingerprint-input input").Change("MD5:16:27:ac:a5");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".sftp-fingerprint-input").TextContent, Does.Contain("Use the SHA256 fingerprint of the host key")));
        Assert.That(provider.Find(".sftp-fingerprint-input").TextContent, Does.Not.Contain("Enter the host key fingerprint"));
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
            Assert.That(provider.Find(".schedule-section .settings-reset").HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find(".sftp-section .settings-reset").HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find(".backup-time-input input").HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find(".keep-on-server-input input").HasAttribute("disabled"), Is.True);
            Assert.That(NightlySwitch(provider).HasAttribute("disabled"), Is.True);
        }
    }

    [Test]
    public async Task WhenLoaded_ShowsNoNotLoadedMessage()
    {
        var provider = await OpenAsync();

        Assert.That(provider.FindAll(".settings-not-loaded"), Is.Empty);
    }

    [Test]
    public async Task AConflict_ShowsAMessageAndReloadsTheFieldsFromTheCurrentSettings()
    {
        var current = new BackupSettingsDocument
        {
            Version = 3,
            UpdatedBy = "bob",
            UpdatedAtUtc = new DateTime(2026, 11, 28, 5, 0, 0, DateTimeKind.Utc),
            BackupTime = "06:00"
        };
        WhenSaving(AnyDocument).Returns(new AppSettingsSaveResult.Conflict(current));
        var provider = await OpenAsync();
        provider.Find(".keep-on-server-input input").Change("9");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.Find(".settings-conflict").TextContent, Does.Contain("changed by someone else")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".backup-time-input input").GetAttribute("value"), Is.EqualTo("06:00"));
            Assert.That(provider.Find(".keep-on-server-input input").GetAttribute("value"), Is.EqualTo("7"));
            Assert.That(provider.Find(".settings-last-saved").TextContent, Does.Contain("bob"));
        }

        WhenSaving(AnyDocument).Returns(new AppSettingsSaveResult.Saved(current));
        provider.Find(".keep-remote-input input").Change("50");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedBackups, Has.Count.EqualTo(2)));
        Assert.That(SavedBackups[1], Is.EqualTo(current with { KeepRemote = 50 }));
    }

    [Test]
    public async Task ASaveBeforeTheSettingsAreLoaded_ShowsTheNotLoadedMessage()
    {
        var provider = await OpenAsync();
        _isLoaded = false;
        WhenSaving(AnyDocument).Returns(new AppSettingsSaveResult.NotLoaded());

        provider.Find(".keep-on-server-input input").Change("9");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".settings-not-loaded"), Has.Count.EqualTo(1)));
        Assert.That(provider.FindAll(".backup-time-input"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task AFailedSave_ShowsAGenericErrorAndCanBeRetried()
    {
        WhenSaving(AnyDocument).Returns(new AppSettingsSaveResult.Failed("The settings could not be saved."), new AppSettingsSaveResult.Saved(_backups));
        var provider = await OpenAsync();
        provider.Find(".keep-on-server-input input").Change("9");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".settings-problems").TextContent, Does.Contain("could not be stored")));

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".backup-time-input"), Is.Empty));
        Assert.That(SavedBackups, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task ASaveThatThrows_ShowsAnErrorAndLogsTheException()
    {
        var failure = new InvalidOperationException("The service is down.");
        WhenSaving(AnyDocument).Returns<AppSettingsSaveResult>(_ => throw failure);
        var logger = Substitute.For<ILogger<BackupSettingsDialog>>();
        _context.Services.AddSingleton(logger);
        var provider = await OpenAsync();
        provider.Find(".keep-on-server-input input").Change("9");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".settings-problems").TextContent, Does.Contain("could not be stored")));
        Assert.That(
            logger.LoggedEntries().Select(entry => (entry.Level, entry.Exception)),
            Is.EqualTo(new[] { (LogLevel.Error, (Exception?)failure) }));
    }

    [Test]
    public async Task ASectionWhoseSavedSettingsWereInvalid_SaysTheDefaultsApplyAndOnlyThatSection()
    {
        _backups = new BackupSettingsDocument
        {
            Version = 1,
            UpdatedBy = "alice",
            UpdatedAtUtc = new DateTime(2026, 11, 28, 5, 0, 0, DateTimeKind.Utc)
        };
        _invalidGroups.Add(AppSettingsGroup.Backups);

        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".settings-invalid-schedule").TextContent, Does.Contain(InvalidSavedMessage));
            Assert.That(provider.FindAll(".settings-invalid-sftp"), Is.Empty);
            Assert.That(provider.Find(".settings-last-saved").TextContent, Does.Contain("Last saved by alice on 28 Nov 2026"));
        }
    }

    [Test]
    public async Task ASftpSectionWhoseSavedSettingsWereInvalid_SaysTheDefaultsApplyAndOnlyThatSection()
    {
        _sftp = new SftpSettingsDocument { Version = 2 };
        _invalidGroups.Add(AppSettingsGroup.Sftp);

        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".settings-invalid-sftp").TextContent, Does.Contain(InvalidSavedMessage));
            Assert.That(provider.FindAll(".settings-invalid-schedule"), Is.Empty);
            Assert.That(provider.FindAll(".sftp-section .settings-last-saved"), Is.Empty);
        }
    }

    [Test]
    public async Task TheInvalidWarning_GoesAwayAfterTheSectionIsSavedOrReset()
    {
        _backups = new BackupSettingsDocument { Version = 1 };
        _sftp = new SftpSettingsDocument { Version = 2 };
        _invalidGroups.Add(AppSettingsGroup.Backups);
        _invalidGroups.Add(AppSettingsGroup.Sftp);
        var provider = await OpenAsync();

        ResetSection(provider, ".sftp-section .settings-reset", "Reset the SFTP connection to its defaults?");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".settings-invalid-sftp"), Is.Empty));
        Assert.That(provider.FindAll(".settings-invalid-schedule"), Has.Count.EqualTo(1));

        provider.Find(".keep-on-server-input input").Change("9");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".settings-invalid-schedule"), Is.Empty));
    }

    [Test]
    public async Task TheInvalidWarning_FollowsTheUiLanguage()
    {
        using var language = new CultureScope("ru-RU");
        _invalidGroups.Add(AppSettingsGroup.Backups);

        var provider = await OpenAsync();

        Assert.That(
            provider.Find(".settings-invalid-schedule").TextContent,
            Does.Contain("Сохранённые настройки были недопустимы; действуют значения по умолчанию."));
    }

    [Test]
    public async Task TheDialogFollowsTheUiLanguage()
    {
        using var language = new CultureScope("ru-RU");

        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Markup, Does.Contain("Расписание и хранение"));
            Assert.That(provider.Markup, Does.Contain("Время резервного копирования"));
            Assert.That(provider.Find(".settings-field-default").TextContent.Trim(), Is.EqualTo("По умолчанию"));
        }
    }

    [Test]
    public async Task TheTimeZoneField_EmptiedLetterByLetter_StaysEmptyWhileTyping()
    {
        var provider = await OpenAsync();

        foreach (var text in new[] { "UT", "U", "" })
        {
            await TypeTimeZoneAsync(provider, text);

            Assert.That(provider.Find(".backup-timezone-input input").GetAttribute("value") ?? "", Is.EqualTo(text));
        }
    }

    [TestCase("")]
    [TestCase("Berl")]
    [TestCase("Nowhere")]
    public async Task TheTimeZoneField_LeftWithoutPickingAZone_ShowsTheZoneItHadAndSavesNothing(string typed)
    {
        var provider = await OpenAsync();

        await TypeTimeZoneAsync(provider, typed);
        await provider.Find(".backup-timezone-input input").KeyDownAsync(Key.Tab);
        await provider.Find(".backup-timezone-input input").BlurAsync(new());

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".backup-timezone-input input").GetAttribute("value"), Is.EqualTo("UTC")));
        provider.Find(".keep-on-server-input input").Change("9");
        ClickButton(provider, "Save");
        provider.WaitForNUnitAssertion(() => Assert.That(SavedBackups, Has.Count.EqualTo(1)));
        Assert.That(SavedBackups[0].TimeZone, Is.Null);
    }

    [Test]
    public async Task TheTimeZoneField_WithTheDefaultPickedBackAfterAnEdit_StaysNotSaved()
    {
        var provider = await OpenAsync();
        await PickTimeZoneAsync(provider, "Europe/Berlin");
        await PickTimeZoneAsync(provider, "UTC");
        provider.Find(".keep-on-server-input input").Change("9");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedBackups, Has.Count.EqualTo(1)));
        Assert.That(SavedBackups[0].TimeZone, Is.Null);
    }

    [Test]
    public async Task TheTimeZoneField_UseDefaultOnASavedZone_ShowsTheDefaultAndSavesItAsNotSaved()
    {
        _backups = new BackupSettingsDocument { Version = 2, TimeZone = "Europe/Berlin" };
        var provider = await OpenAsync();

        FieldOf(provider, ".backup-timezone-input").QuerySelector(".settings-field-use-default")!.Click();
        var shown = provider.Find(".backup-timezone-input input").GetAttribute("value");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedBackups, Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown, Is.EqualTo("UTC"));
            Assert.That(SavedBackups[0], Is.EqualTo(new BackupSettingsDocument { Version = 2 }));
        }
    }

    [Test]
    public async Task SftpSection_WithNothingSaved_ShowsTheDefaultPortAndFolderAndEmptyOtherFields()
    {
        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Markup, Does.Contain("SFTP connection"));
            Assert.That(provider.Find(".sftp-host-input input").GetAttribute("value"), Is.Null.Or.Empty);
            Assert.That(provider.Find(".sftp-port-input input").GetAttribute("value"), Is.EqualTo("22"));
            Assert.That(provider.Find(".sftp-user-input input").GetAttribute("value"), Is.Null.Or.Empty);
            Assert.That(provider.Find(".sftp-folder-input input").GetAttribute("value"), Is.EqualTo("botfarm-backups"));
            Assert.That(provider.Find(".sftp-fingerprint-input input").GetAttribute("value"), Is.Null.Or.Empty);
            Assert.That(FieldOf(provider, ".sftp-port-input").QuerySelector(".settings-field-default"), Is.Not.Null);
            Assert.That(FieldOf(provider, ".sftp-folder-input").QuerySelector(".settings-field-default"), Is.Not.Null);
            Assert.That(FieldOf(provider, ".sftp-host-input").QuerySelector(".settings-field-default"), Is.Null);
            Assert.That(FieldOf(provider, ".sftp-user-input").QuerySelector(".settings-field-default"), Is.Null);
            Assert.That(FieldOf(provider, ".sftp-fingerprint-input").QuerySelector(".settings-field-default"), Is.Null);
            Assert.That(provider.FindAll(".secret-field-stored"), Is.Empty);
            Assert.That(provider.Find(".sftp-private-key textarea"), Is.Not.Null);
        }
    }

    [Test]
    public async Task SecretInputs_AreNotOfferedForSavingAndMaskTheSingleLineSecrets()
    {
        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            foreach (var selector in new[] { ".sftp-password input", ".sftp-private-key textarea", ".sftp-passphrase input" })
            {
                var input = provider.Find(selector);
                Assert.That(input.GetAttribute("type"), Is.Not.EqualTo("password"), selector);
                Assert.That(input.GetAttribute("autocomplete"), Is.EqualTo("off"), selector);
                Assert.That(input.HasAttribute("data-1p-ignore"), Is.True, selector);
                Assert.That(input.HasAttribute("data-lpignore"), Is.True, selector);
                Assert.That(input.HasAttribute("data-bwignore"), Is.True, selector);
            }

            Assert.That(provider.FindAll(".sftp-password .secret-field-input--masked input"), Has.Count.EqualTo(1));
            Assert.That(provider.FindAll(".sftp-passphrase .secret-field-input--masked input"), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task SavingOnlySftpFields_SendsTheConnectionCopyWholeWithoutSecretChangesAndNotTheSchedule()
    {
        _sftp = new SftpSettingsDocument { Version = 3 };
        var provider = await OpenAsync();

        provider.Find(".sftp-host-input input").Change("sftp.example.com");
        provider.Find(".sftp-user-input input").Change("botfarm");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedSftp, Has.Count.EqualTo(1)));
        var (settings, secrets) = SavedSftp[0];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(settings, Is.EqualTo(new SftpSettingsDocument { Version = 3, Host = "sftp.example.com", UserName = "botfarm" }));
            Assert.That(secrets, Is.EqualTo(new SftpSecretChanges()));
            Assert.That(SavedBackups, Is.Empty);
        }

        await _settingsService.Received(1).SaveAsync(settings, UserName, secrets, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Save_TrimsTheEnteredHostUserNameFolderAndFingerprint()
    {
        var provider = await OpenAsync();

        provider.Find(".sftp-host-input input").Change("  sftp.example.com ");
        provider.Find(".sftp-user-input input").Change(" botfarm");
        provider.Find(".sftp-folder-input input").Change("copies/ ");
        provider.Find(".sftp-fingerprint-input input").Change(" SHA256:abc\n");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedSftp, Has.Count.EqualTo(1)));
        Assert.That(
            SavedSftp[0].Settings,
            Is.EqualTo(new SftpSettingsDocument
            {
                Host = "sftp.example.com",
                UserName = "botfarm",
                RemoteFolder = "copies/",
                HostKeyFingerprint = "SHA256:abc"
            }));
    }

    [Test]
    public async Task Save_WithThePortEdited_SendsIt()
    {
        var provider = await OpenAsync();

        provider.Find(".sftp-port-input input").Change("2222");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedSftp, Has.Count.EqualTo(1)));
        Assert.That(SavedSftp[0].Settings.Port, Is.EqualTo(2222));
    }

    [Test]
    public async Task UseDefault_OnASavedPortAndFolder_ShowsTheDefaultsAndSavesThemAsNotSaved()
    {
        _sftp = new SftpSettingsDocument { Version = 2, Host = "sftp.example.com", Port = 2222, RemoteFolder = "copies" };
        var provider = await OpenAsync();
        Assert.That(provider.Find(".sftp-port-input input").GetAttribute("value"), Is.EqualTo("2222"));

        FieldOf(provider, ".sftp-port-input").QuerySelector(".settings-field-use-default")!.Click();
        FieldOf(provider, ".sftp-folder-input").QuerySelector(".settings-field-use-default")!.Click();
        var port = provider.Find(".sftp-port-input input").GetAttribute("value");
        var folder = provider.Find(".sftp-folder-input input").GetAttribute("value");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedSftp, Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(port, Is.EqualTo("22"));
            Assert.That(folder, Is.EqualTo("botfarm-backups"));
            Assert.That(SavedSftp[0].Settings, Is.EqualTo(new SftpSettingsDocument { Version = 2, Host = "sftp.example.com" }));
        }
    }

    [Test]
    public async Task EnteredSecrets_AreSentAsReplace()
    {
        var provider = await OpenAsync();

        provider.Find(".sftp-password input").Change("the-password");
        provider.Find(".sftp-private-key textarea").Change("-----BEGIN OPENSSH PRIVATE KEY-----\nbody\n-----END OPENSSH PRIVATE KEY-----");
        provider.Find(".sftp-passphrase input").Change("the-passphrase");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedSftp, Has.Count.EqualTo(1)));
        var secrets = SavedSftp[0].Secrets;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(secrets.Password, Is.EqualTo(SecretChange.Replace("the-password")));
            Assert.That(secrets.PrivateKey.Kind, Is.EqualTo(SecretChangeKind.Replace));
            Assert.That(secrets.PrivateKey.Value, Does.StartWith("-----BEGIN OPENSSH PRIVATE KEY-----\nbody"));
            Assert.That(secrets.PrivateKeyPassphrase, Is.EqualTo(SecretChange.Replace("the-passphrase")));
        }
    }

    [Test]
    public async Task StoredSecrets_ShowStoredWithReplaceAndClearAndNoInput()
    {
        StoreAllSecrets();

        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.FindAll(".secret-field-stored").Select(chip => chip.TextContent.Trim()), Is.All.EqualTo("Stored"));
            Assert.That(provider.FindAll(".secret-field-stored"), Has.Count.EqualTo(3));
            Assert.That(provider.FindAll(".secret-field-replace").Select(button => button.TextContent.Trim()), Is.All.EqualTo("Replace"));
            Assert.That(provider.FindAll(".secret-field-clear").Select(button => button.TextContent.Trim()), Is.All.EqualTo("Clear"));
            Assert.That(provider.FindAll(".secret-field-replace"), Has.Count.EqualTo(3));
            Assert.That(provider.FindAll(".secret-field-clear"), Has.Count.EqualTo(3));
            Assert.That(provider.FindAll(".sftp-password input"), Is.Empty);
            Assert.That(provider.FindAll(".sftp-private-key textarea"), Is.Empty);
            Assert.That(provider.FindAll(".sftp-passphrase input"), Is.Empty);
        }
    }

    [Test]
    public async Task SavingWithoutTouchingStoredSecrets_SendsKeepForEach()
    {
        StoreAllSecrets();
        var provider = await OpenAsync();

        provider.Find(".sftp-host-input input").Change("other.example.com");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedSftp, Has.Count.EqualTo(1)));
        Assert.That(SavedSftp[0].Secrets, Is.EqualTo(new SftpSecretChanges(SecretChange.Keep, SecretChange.Keep, SecretChange.Keep)));
    }

    [Test]
    public async Task ReplaceOnAStoredSecret_ShowsAnEmptyInputAndSavesTheEnteredValueAsReplace()
    {
        StoreAllSecrets();
        var provider = await OpenAsync();

        provider.Find(".sftp-password .secret-field-replace").Click();
        var shown = provider.Find(".sftp-password input").GetAttribute("value");
        provider.Find(".sftp-password input").Change("new-password");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedSftp, Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown, Is.Null.Or.Empty);
            Assert.That(SavedSftp[0].Secrets.Password, Is.EqualTo(SecretChange.Replace("new-password")));
            Assert.That(SavedSftp[0].Secrets.PrivateKey, Is.EqualTo(SecretChange.Keep));
        }
    }

    [Test]
    public async Task ReplaceOnAStoredSecretWithNothingEntered_KeepsTheSecret()
    {
        StoreAllSecrets();
        var provider = await OpenAsync();
        provider.Find(".sftp-password .secret-field-replace").Click();
        provider.Find(".sftp-host-input input").Change("other.example.com");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedSftp, Has.Count.EqualTo(1)));
        Assert.That(SavedSftp[0].Secrets.Password, Is.EqualTo(SecretChange.Keep));
    }

    [Test]
    public async Task KeepStored_AfterEnteringAReplacement_DropsItAndShowsStoredAgain()
    {
        StoreAllSecrets();
        var provider = await OpenAsync();
        provider.Find(".sftp-password .secret-field-replace").Click();
        provider.Find(".sftp-password input").Change("typed-by-mistake");

        provider.Find(".sftp-password .secret-field-keep").Click();
        provider.Find(".sftp-host-input input").Change("other.example.com");
        var storedAgain = provider.FindAll(".sftp-password .secret-field-stored").Count;
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedSftp, Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(storedAgain, Is.EqualTo(1));
            Assert.That(SavedSftp[0].Secrets.Password, Is.EqualTo(SecretChange.Keep));
        }
    }

    [Test]
    public async Task ClearOnAStoredSecret_ShowsItWillBeRemovedAndSavesAsClear()
    {
        StoreAllSecrets();
        var provider = await OpenAsync();

        provider.Find(".sftp-private-key .secret-field-clear").Click();
        var note = provider.Find(".sftp-private-key .secret-field-cleared").TextContent.Trim();
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedSftp, Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(note, Is.EqualTo("Will be removed when saved"));
            Assert.That(SavedSftp[0].Secrets.PrivateKey, Is.EqualTo(SecretChange.Clear));
            Assert.That(SavedSftp[0].Secrets.Password, Is.EqualTo(SecretChange.Keep));
        }
    }

    [Test]
    public async Task UndoAfterClear_KeepsTheStoredSecret()
    {
        StoreAllSecrets();
        var provider = await OpenAsync();
        provider.Find(".sftp-private-key .secret-field-clear").Click();

        provider.Find(".sftp-private-key .secret-field-undo").Click();
        provider.Find(".sftp-host-input input").Change("other.example.com");
        var storedAgain = provider.FindAll(".sftp-private-key .secret-field-stored").Count;
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(SavedSftp, Has.Count.EqualTo(1)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(storedAgain, Is.EqualTo(1));
            Assert.That(SavedSftp[0].Secrets.PrivateKey, Is.EqualTo(SecretChange.Keep));
        }
    }

    [Test]
    public async Task ReplacingTheStoredPrivateKey_OffersAMultiLineInput()
    {
        StoreAllSecrets();
        var provider = await OpenAsync();

        provider.Find(".sftp-private-key .secret-field-replace").Click();

        Assert.That(provider.FindAll(".sftp-private-key textarea"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task InvalidSftpFields_ShowTheirMessagesUnderEachFieldAndKeepTheDialogOpen()
    {
        WhenSaving(AnyDocument).Returns(new AppSettingsSaveResult.Invalid(
        [
            new AppSettingsFieldFailure(nameof(SftpSettingsDocument.Port), "SFTP port must be a whole number from 1 to 65535."),
            new AppSettingsFieldFailure(nameof(SftpSettingsDocument.UserName), "The SFTP user name is required when a host is set."),
            new AppSettingsFieldFailure(nameof(SftpSettingsDocument.HostKeyFingerprint), "The SFTP host key fingerprint is required when a host is set."),
            new AppSettingsFieldFailure(nameof(SftpSecretChanges.Password), "A password or a private key is required when a host is set."),
            new AppSettingsFieldFailure(nameof(SftpSecretChanges.PrivateKey), "The private key could not be read. Check the key text and, when it is encrypted, its passphrase.")
        ]));
        var provider = await OpenAsync();

        provider.Find(".sftp-host-input input").Change("sftp.example.com");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".sftp-port-input").TextContent, Does.Contain("Use a whole number from 1 to 65535")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".sftp-user-input").TextContent, Does.Contain("Enter the user name; it is required when a host is set"));
            Assert.That(provider.Find(".sftp-fingerprint-input").TextContent, Does.Contain("Enter the host key fingerprint"));
            Assert.That(provider.Find(".sftp-password").TextContent, Does.Contain("Enter a password or a private key"));
            Assert.That(provider.Find(".sftp-private-key").TextContent, Does.Contain("The private key could not be read"));
            Assert.That(provider.Find(".sftp-host-input").TextContent, Does.Not.Contain("required"));
            Assert.That(provider.Find(".sftp-host-input input").GetAttribute("value"), Is.EqualTo("sftp.example.com"));
            Assert.That(provider.Markup, Does.Not.Contain("must be a"));
            Assert.That(provider.Markup, Does.Not.Contain("could not be read. Check the key text and, when"));
        }
    }

    [Test]
    public async Task InvalidSftpFields_ShowTheirMessagesInTheLanguageOfTheAdministrator()
    {
        using var culture = new CultureScope("ru-RU");
        WhenSaving(AnyDocument).Returns(new AppSettingsSaveResult.Invalid(
        [
            new AppSettingsFieldFailure(nameof(SftpSettingsDocument.UserName), "The SFTP user name is required when a host is set."),
            new AppSettingsFieldFailure(nameof(SftpSecretChanges.PrivateKey), "The private key could not be read.")
        ]));
        var provider = await OpenAsync();
        provider.Find(".sftp-host-input input").Change("sftp.example.com");

        ClickButton(provider, "Сохранить");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".sftp-user-input").TextContent, Does.Contain("Укажите имя пользователя")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".sftp-private-key").TextContent, Does.Contain("Не удалось прочитать закрытый ключ"));
            Assert.That(provider.Markup, Does.Not.Contain("is required when"));
        }
    }

    [Test]
    public async Task ARejectionOfAStoredSecret_ShowsTheMessageNextToItsStoredMarker()
    {
        StoreAllSecrets();
        WhenSaving(AnyDocument).Returns(new AppSettingsSaveResult.Invalid(
            [new AppSettingsFieldFailure(nameof(SftpSecretChanges.PrivateKey), "The private key could not be read.")]));
        var provider = await OpenAsync();

        provider.Find(".sftp-passphrase .secret-field-clear").Click();
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".sftp-private-key .secret-field-error").TextContent, Does.Contain("The private key could not be read")));
    }

    [Test]
    public async Task SavingBothSections_SavesTheScheduleThenTheConnectionAndClosesTheDialog()
    {
        var provider = await OpenAsync();

        provider.Find(".keep-on-server-input input").Change("9");
        provider.Find(".sftp-host-input input").Change("sftp.example.com");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".backup-time-input"), Is.Empty));
        Assert.That(AllSaves.Select(save => save.Settings.Group), Is.EqualTo(new[] { AppSettingsGroup.Backups, AppSettingsGroup.Sftp }));
    }

    [Test]
    public async Task ARejectedSchedule_LeavesTheConnectionUnsavedAndSendsNothingForIt()
    {
        WhenSaving(ScheduleDocument).Returns(new AppSettingsSaveResult.Invalid(
            [new AppSettingsFieldFailure(nameof(BackupSettingsDocument.KeepOnServer), "Archives kept on the server must be a whole number from 1 to 365.")]));
        var provider = await OpenAsync();
        provider.Find(".keep-on-server-input input").Change("400");
        provider.Find(".sftp-host-input input").Change("sftp.example.com");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".keep-on-server-input").TextContent, Does.Contain("Use a whole number from 1 to 365")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(SavedSftp, Is.Empty);
            Assert.That(provider.Find(".sftp-host-input input").GetAttribute("value"), Is.EqualTo("sftp.example.com"));
        }
    }

    [Test]
    public async Task ARejectedConnectionAfterASavedSchedule_KeepsTheDialogOpenAndDoesNotSendTheScheduleAgain()
    {
        _backups = new BackupSettingsDocument { Version = 1 };
        WhenSaving(ConnectionDocument).Returns(
            new AppSettingsSaveResult.Invalid(
                [new AppSettingsFieldFailure(nameof(SftpSettingsDocument.UserName), "The SFTP user name is required when a host is set.")]),
            new AppSettingsSaveResult.Saved(_sftp));
        var provider = await OpenAsync();
        provider.Find(".keep-on-server-input input").Change("9");
        provider.Find(".sftp-host-input input").Change("sftp.example.com");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".sftp-user-input").TextContent, Does.Contain("Enter the user name")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.FindAll(".backup-time-input"), Has.Count.EqualTo(1));
            Assert.That(provider.Find(".keep-on-server-input input").GetAttribute("value"), Is.EqualTo("9"));
        }

        provider.Find(".sftp-user-input input").Change("botfarm");
        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".backup-time-input"), Is.Empty));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(SavedBackups, Has.Count.EqualTo(1));
            Assert.That(SavedSftp, Has.Count.EqualTo(2));
            Assert.That(SavedSftp[1].Settings.Host, Is.EqualTo("sftp.example.com"));
            Assert.That(SavedSftp[1].Settings.UserName, Is.EqualTo("botfarm"));
        }
    }

    [Test]
    public async Task AConflictOnTheConnection_ShowsAMessageAndReloadsItsFields()
    {
        var current = new SftpSettingsDocument
        {
            Version = 5,
            UpdatedBy = "bob",
            UpdatedAtUtc = new DateTime(2026, 11, 28, 5, 0, 0, DateTimeKind.Utc),
            Host = "other.example.com",
            ProtectedPassword = string.Empty
        };
        WhenSaving(AnyDocument).Returns(new AppSettingsSaveResult.Conflict(current));
        var provider = await OpenAsync();
        provider.Find(".sftp-host-input input").Change("sftp.example.com");

        ClickButton(provider, "Save");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Find(".settings-conflict").TextContent, Does.Contain("changed by someone else")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".sftp-host-input input").GetAttribute("value"), Is.EqualTo("other.example.com"));
            Assert.That(provider.FindAll(".sftp-password .secret-field-stored"), Has.Count.EqualTo(1));
            Assert.That(provider.Find(".sftp-section .settings-last-saved").TextContent, Does.Contain("bob"));
        }
    }

    [Test]
    public async Task TheLastSaveOfTheConnection_IsShownInItsSection()
    {
        _sftp = new SftpSettingsDocument
        {
            Version = 2,
            UpdatedBy = "carol",
            UpdatedAtUtc = new DateTime(2026, 11, 29, 6, 0, 0, DateTimeKind.Utc),
            Host = "sftp.example.com"
        };

        var provider = await OpenAsync();

        Assert.That(
            provider.Find(".sftp-section .settings-last-saved").TextContent,
            Is.EqualTo($"Last saved by carol on {DisplayTimeZone.ServerLocal.Format(_sftp.UpdatedAtUtc, "dd MMM yyyy HH:mm")}"));
    }

    [Test]
    public async Task WhileTheSavedSettingsAreNotLoaded_TheSftpFieldsAndSecretButtonsAreReadOnly()
    {
        _sftp = new SftpSettingsDocument { Version = 2, ProtectedPassword = string.Empty };
        _isLoaded = false;

        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".sftp-host-input input").HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find(".sftp-port-input input").HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find(".sftp-private-key textarea").HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find(".sftp-password .secret-field-replace").HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find(".sftp-password .secret-field-clear").HasAttribute("disabled"), Is.True);
        }
    }

    [Test]
    public async Task TheSftpSectionFollowsTheUiLanguage()
    {
        using var language = new CultureScope("ru-RU");

        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Markup, Does.Contain("SFTP-подключение"));
            Assert.That(provider.Markup, Does.Contain("Отпечаток ключа хоста"));
            Assert.That(provider.Markup, Does.Contain("Закрытый ключ"));
        }
    }

    [Test]
    public async Task TheSecretButtonsFollowTheUiLanguage()
    {
        using var language = new CultureScope("uk-UA");
        _sftp = new SftpSettingsDocument { Version = 2, ProtectedPassword = string.Empty };

        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".sftp-password .secret-field-stored").TextContent.Trim(), Is.EqualTo("Збережено"));
            Assert.That(provider.Find(".sftp-password .secret-field-replace").TextContent.Trim(), Is.EqualTo("Замінити"));
            Assert.That(provider.Find(".sftp-password .secret-field-clear").TextContent.Trim(), Is.EqualTo("Видалити"));
        }
    }

    private void StoreAllSecrets() =>
        _sftp = new SftpSettingsDocument
        {
            Version = 2,
            Host = "sftp.example.com",
            ProtectedPassword = string.Empty,
            ProtectedPrivateKey = string.Empty,
            ProtectedPrivateKeyPassphrase = string.Empty
        };

    private Task<AppSettingsSaveResult> WhenSaving(AppSettingsDocument matching) =>
        _settingsService.SaveAsync(matching, Arg.Any<string>(), Arg.Any<SftpSecretChanges?>(), Arg.Any<CancellationToken>());

    private void RejectTheConnection(AppSettingsFieldFailure failure) =>
        WhenSaving(ConnectionDocument).Returns(new AppSettingsSaveResult.Invalid([failure]));

    // The connection is rejected after the schedule was saved.
    private async Task<IRenderedComponent<MudDialogProvider>> OpenPartiallySavedAsync()
    {
        var provider = await OpenAsync();
        provider.Find(".keep-on-server-input input").Change("9");
        provider.Find(".sftp-host-input input").Change("other.example.com");
        ClickButton(provider, "Save");
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".settings-partially-saved"), Has.Count.EqualTo(1)));
        return provider;
    }

    private static void ResetSection(IRenderedComponent<MudDialogProvider> provider, string resetButton, string confirmation)
    {
        provider.Find(resetButton).Click();
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain(confirmation)));
        ClickButton(provider, "Reset");
    }

    private static IElement FieldOf(IRenderedComponent<MudDialogProvider> provider, string inputClass) =>
        provider.FindAll(".settings-field").Single(field => field.QuerySelector(inputClass) is not null);

    private async Task<IRenderedComponent<MudDialogProvider>> OpenAsync()
    {
        var provider = _context.Render<MudDialogProvider>();
        var dialogService = _context.Services.GetRequiredService<IDialogService>();
        await provider.InvokeAsync(() => dialogService.ShowAsync<BackupSettingsDialog>("Backup settings"));
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".backup-time-input input"), Has.Count.EqualTo(1)));

        return provider;
    }

    // Waits out the pause after which the field reacts to typing.
    private static async Task TypeTimeZoneAsync(IRenderedComponent<MudDialogProvider> provider, string text)
    {
        await provider.Find(".backup-timezone-input input").InputAsync(new() { Value = text });
        await Task.Delay(300);
    }

    private static Task PickTimeZoneAsync(IRenderedComponent<MudDialogProvider> provider, string timeZone) =>
        provider.InvokeAsync(() => provider.FindComponent<MudAutocomplete<string>>().Instance.SelectOptionAsync(timeZone));

    private static IElement NightlySwitch(IRenderedComponent<MudDialogProvider> provider) =>
        provider.Find(".nightly-backup-switch input");

    private static void SetNightly(IRenderedComponent<MudDialogProvider> provider, bool on) =>
        NightlySwitch(provider).Change(on);

    private Task<bool> ShowDialog(IRenderedComponent<MudDialogProvider> provider)
    {
        var dialogService = _context.Services.GetRequiredService<IDialogService>();
        var localizer = _context.Services.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<BackupSettingsDialog>>();
        return provider.InvokeAsync(() => BackupSettingsDialog.ShowAsync(dialogService, localizer, DisplayTimeZone.ServerLocal));
    }

    private static void ClickButton(IRenderedComponent<MudDialogProvider> provider, string text) =>
        provider.FindAll("button").Single(button => button.TextContent.Trim() == text).Click();
}
