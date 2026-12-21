using System.Security.Claims;
using BotFarm.Components;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Shared;
using BotFarm.TestKit;
using Bunit;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BotFarm.UnitTests.Components;

/// <summary>
/// Renders the backup copies card and checks what it shows when copies are not set up and when they are, and how it
/// checks the connection.
/// </summary>
[TestFixture]
public class BackupCopiesCardTests : AdminUiTestFixture
{
    private const string UserName = "admin";
    private const string Target = "botfarm@sftp.example.com:22/botfarm-backups";
    private static readonly DateTime SuccessAt = new(2026, 11, 28, 5, 0, 0, DateTimeKind.Utc);

    private BunitContext _context = default!;
    private IRemoteStorageStatusService _statusService = default!;
    private ISnackbar _snackbar = default!;
    private IAppSettingsService _settingsService = default!;
    private BackupSettingsDocument _backupSettings = new();

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();

        _statusService = Substitute.For<IRemoteStorageStatusService>();
        _snackbar = Substitute.For<ISnackbar>();
        var authentication = Substitute.For<AuthenticationStateProvider>();
        authentication.GetAuthenticationStateAsync().Returns(new AuthenticationState(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, UserName)], "test"))));

        _context.Services.AddSingleton(_statusService);
        _context.Services.AddSingleton(_snackbar);
        _context.Services.AddSingleton(authentication);
        _context.Services.AddSingleton<IOptionsMonitor<BackupRetentionOptions>>(new TestOptionsMonitor<BackupRetentionOptions>(
            new BackupRetentionOptions { KeepOnServer = 5, KeepRemote = 40 }));
        _settingsService = Substitute.For<IAppSettingsService>();
        _settingsService.IsLoaded.Returns(true);
        _backupSettings = new BackupSettingsDocument();
        _settingsService.GetSettings(AppSettingsGroup.Backups).Returns(_ => _backupSettings);
        _settingsService.GetSettings(AppSettingsGroup.Sftp).Returns(_ => new SftpSettingsDocument());
        _context.Services.AddSingleton(_settingsService);
    }

    [TearDown]
    public async Task TearDown()
    {
        _snackbar.Dispose();
        await _context.DisposeAsync();
    }

    [Test]
    public void WhenNotSetUp_NamesTheMissingHostAndPointsToTheBackupSettingsAndOffersNoCheck()
    {
        _statusService.GetView(Arg.Any<CancellationToken>()).Returns(new RemoteStorageView
        {
            Setup = new RemoteStorageSetup()
        });

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".backup-copies-not-configured").TextContent,
                Does.Contain("the SFTP host is missing").And.Contain("in the backup settings"));
            Assert.That(cut.Markup, Does.Contain("Not set up"));
            Assert.That(cut.FindAll(".backup-copies-check"), Is.Empty);
            Assert.That(cut.FindAll(".backup-copies-target"), Is.Empty);
            Assert.That(cut.Find(".backup-copies-keep-server").TextContent, Is.EqualTo("5 per bot"));
            Assert.That(cut.Find(".backup-copies-keep-remote").TextContent, Is.EqualTo("40 per bot"));
        }
    }

    [Test]
    public void WhenSetUp_ShowsTheTargetTheOutcomesAndBothLimits()
    {
        _statusService.GetView(Arg.Any<CancellationToken>()).Returns(new RemoteStorageView
        {
            Setup = new RemoteStorageSetup { IsConfigured = true, Target = Target },
            LastSuccessAt = SuccessAt,
            LastFailure = new LastCopyFailure
            {
                At = SuccessAt.AddHours(1),
                BotName = "TestBot",
                BackupName = "20261128060000.zip",
                Reason = BackupOperationFailure.HostKeyMismatch
            }
        });

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Markup, Does.Contain("Set up"));
            Assert.That(cut.Find(".backup-copies-target").TextContent, Is.EqualTo(Target));
            Assert.That(StatValue(cut, "Last successful copy"),
                Is.EqualTo(DisplayTimeZone.ServerLocal.FormatDateTime(SuccessAt)));
            Assert.That(StatValue(cut, "Last failed copy"),
                Is.EqualTo(DisplayTimeZone.ServerLocal.FormatDateTime(SuccessAt.AddHours(1))));
            Assert.That(cut.Markup, Does.Contain("Kept on the SFTP server"));
            Assert.That(cut.Find(".backup-copies-last-failure").TextContent,
                Does.Contain("TestBot").And.Contain("20261128060000.zip")
                    .And.Contain("host key does not match the configured fingerprint"));
            Assert.That(cut.FindAll(".backup-copies-check"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll(".backup-copies-not-configured"), Is.Empty);
        }
    }

    [Test]
    public void WhenTheStatusCannotBeLoaded_SaysSoAndStillShowsTheLimits()
    {
        _statusService.GetView(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("down"));

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Markup, Does.Contain("Backup copy status could not be loaded."));
            Assert.That(cut.Find(".backup-copies-keep-remote").TextContent, Is.EqualTo("40 per bot"));
        }
    }

    [Test]
    public async Task CheckConnection_AsTheSignedInAdministrator_ReportsSuccess()
    {
        SetUpConfigured();
        var cut = Render();

        await cut.Find(".backup-copies-check").ClickAsync(new());

        await _statusService.Received(1).CheckConnection(UserName, Arg.Any<CancellationToken>());
        _snackbar.Received(1).Add(
            Arg.Is<string>(text => text.Contains("Connected to the SFTP server")),
            Severity.Success,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
        await _statusService.Received(2).GetView(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task CheckConnection_WhenItFails_ReportsTheReason()
    {
        SetUpConfigured();
        _statusService.CheckConnection(UserName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.AccessRejected));
        var cut = Render();

        await cut.Find(".backup-copies-check").ClickAsync(new());

        _snackbar.Received(1).Add(
            Arg.Is<string>(text => text.Contains("The SFTP server connection failed")
                && text.Contains("rejected the sign-in or denied access")),
            Severity.Error,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
    }

    [Test]
    public async Task CheckConnection_WhenNotSetUp_ReportsTheNotConfiguredText()
    {
        SetUpConfigured();
        _statusService.CheckConnection(UserName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.NotConfigured));
        var cut = Render();

        await cut.Find(".backup-copies-check").ClickAsync(new());

        _snackbar.Received(1).Add(
            Arg.Is<string>(text => text.Contains("The SFTP server connection failed")
                && text.Contains("Backup copies to the SFTP server are not set up.")),
            Severity.Error,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
    }

    [Test]
    public async Task CheckConnection_WhenItThrows_ReportsAnError()
    {
        SetUpConfigured();
        _statusService.CheckConnection(UserName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));
        var cut = Render();

        await cut.Find(".backup-copies-check").ClickAsync(new());

        _snackbar.Received(1).Add(
            Arg.Is<string>(text => text.Contains("could not be checked")),
            Severity.Error,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
    }

    [Test]
    public void HasAPencilButtonNextToRefresh()
    {
        var cut = Render();

        var buttons = cut.FindAll(".card-header button").Select(button => button.GetAttribute("aria-label")).ToList();
        Assert.That(buttons, Is.EqualTo(new[] { "Refresh backup copy status", "Edit backup settings" }));
    }

    [Test]
    public void WhenSetUp_HasTheConnectionCheckInTheHeader()
    {
        SetUpConfigured();

        var cut = Render();

        var buttons = cut.FindAll(".card-header button").Select(button => button.GetAttribute("aria-label")).ToList();
        Assert.That(buttons, Is.EqualTo(new[] { "Check connection", "Refresh backup copy status", "Edit backup settings" }));
    }

    [Test]
    public void NightlyBackupRow_ShowsTheTimeAndTimeZone()
    {
        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(StatValue(cut, "Nightly backup"), Is.EqualTo("05:00 UTC"));
            Assert.That(cut.FindAll(".backup-copies-nightly-off"), Is.Empty);
        }
    }

    [Test]
    public void NightlyBackupRow_ShowsTheSavedTimeAndTimeZone()
    {
        _backupSettings = new BackupSettingsDocument { BackupTime = "03:30", TimeZone = "Europe/Berlin" };

        var cut = Render();

        Assert.That(StatValue(cut, "Nightly backup"), Is.EqualTo("03:30 Europe/Berlin"));
    }

    [Test]
    public void NightlyBackupRow_WhileTheBackupIsOff_ShowsAHighlightedOffThatSaysNoBackupsAreMade()
    {
        _backupSettings = new BackupSettingsDocument { NightlyBackupEnabled = false };

        var cut = Render();

        var off = cut.Find(".backup-copies-nightly-off");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(off.TextContent.Trim(), Is.EqualTo("Off: no automatic backups are made"));
            Assert.That(off.ClassList, Does.Contain("mud-warning-text"));
            Assert.That(cut.Markup, Does.Not.Contain("05:00 UTC"));
        }
    }

    [Test]
    public void Pencil_OpensTheBackupSettingsDialog()
    {
        var provider = _context.Render<MudDialogProvider>();
        var cut = Render();

        cut.Find("button[aria-label='Edit backup settings']").Click();

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".backup-time-input input"), Has.Count.EqualTo(1)));
    }

    [Test]
    public async Task AfterASaveInTheDialog_TheCardShowsTheNewScheduleAndReloadsTheStatus()
    {
        var provider = _context.Render<MudDialogProvider>();
        var cut = Render();
        var saved = new BackupSettingsDocument { Version = 1, BackupTime = "02:45" };
        _settingsService.SaveAsync(Arg.Any<BackupSettingsDocument>(), UserName, Arg.Any<SftpSecretChanges?>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                _backupSettings = saved;
                return new AppSettingsSaveResult.Saved(saved);
            });
        cut.Find("button[aria-label='Edit backup settings']").Click();
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".backup-time-input input"), Has.Count.EqualTo(1)));
        provider.Find(".backup-time-input input").Change("02:45");

        provider.FindAll("button").Single(button => button.TextContent.Trim() == "Save").Click();

        cut.WaitForNUnitAssertion(() => Assert.That(StatValue(cut, "Nightly backup"), Is.EqualTo("02:45 UTC")));
        await _statusService.Received(2).GetView(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task AfterAnSftpSaveInTheDialog_TheCardShowsTheNewTargetAndOffersTheConnectionCheck()
    {
        var provider = _context.Render<MudDialogProvider>();
        _statusService.GetView(Arg.Any<CancellationToken>()).Returns(
            new RemoteStorageView { Setup = new RemoteStorageSetup() },
            new RemoteStorageView { Setup = new RemoteStorageSetup { IsConfigured = true, Target = Target } });
        var cut = Render();
        Assert.That(cut.FindAll(".backup-copies-check"), Is.Empty);
        _settingsService.SaveAsync(Arg.Any<SftpSettingsDocument>(), UserName, Arg.Any<SftpSecretChanges?>(), Arg.Any<CancellationToken>())
            .Returns(call => new AppSettingsSaveResult.Saved(new SftpSettingsDocument { Version = 1 }));
        cut.Find("button[aria-label='Edit backup settings']").Click();
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".sftp-host-input input"), Has.Count.EqualTo(1)));
        provider.Find(".sftp-host-input input").Change("sftp.example.com");

        provider.FindAll("button").Single(button => button.TextContent.Trim() == "Save").Click();

        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll(".backup-copies-check"), Has.Count.EqualTo(1)));
        Assert.That(cut.Find(".backup-copies-target").TextContent, Does.Contain(Target));
        await _statusService.Received(2).GetView(Arg.Any<CancellationToken>());
        await cut.Find(".backup-copies-check").ClickAsync(new());
        await _statusService.Received(1).CheckConnection(UserName, Arg.Any<CancellationToken>());
    }

    private void SetUpConfigured() =>
        _statusService.GetView(Arg.Any<CancellationToken>()).Returns(new RemoteStorageView
        {
            Setup = new RemoteStorageSetup { IsConfigured = true, Target = Target }
        });

    private IRenderedComponent<BackupCopiesCard> Render() =>
        _context.Render<BackupCopiesCard>(parameters =>
            parameters.AddCascadingValue(DisplayTimeZone.ServerLocal));

    private static string StatValue(IRenderedComponent<BackupCopiesCard> cut, string label) =>
        cut.FindAll(".stat-row")
            .Single(row => row.QuerySelector(".stat-label")?.TextContent.Trim() == label)
            .QuerySelector(".stat-value")!.TextContent.Trim();
}
