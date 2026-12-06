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
        _context.Services.AddSingleton(new BackupRetention(
            Options.Create(new BackupRetentionOptions { KeepOnServer = 5, KeepRemote = 40 })));
    }

    [TearDown]
    public async Task TearDown()
    {
        _snackbar.Dispose();
        await _context.DisposeAsync();
    }

    [Test]
    public void WhenNotSetUp_NamesTheMissingSettingAndTheReadmeSectionAndOffersNoCheck()
    {
        _statusService.GetView(Arg.Any<CancellationToken>()).Returns(new RemoteStorageView
        {
            Setup = new RemoteStorageSetup { MissingSetting = "Sftp:HostKeyFingerprint" }
        });

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".backup-copies-not-configured").TextContent,
                Does.Contain("Sftp:HostKeyFingerprint").And.Contain("\"SFTP backup copies\""));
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

    private void SetUpConfigured() =>
        _statusService.GetView(Arg.Any<CancellationToken>()).Returns(new RemoteStorageView
        {
            Setup = new RemoteStorageSetup { IsConfigured = true, Target = Target }
        });

    private IRenderedComponent<BackupCopiesCard> Render() =>
        _context.Render<BackupCopiesCard>(parameters =>
            parameters.AddCascadingValue(DisplayTimeZone.ServerLocal));

    /// <summary>
    /// The value shown in the row labelled <paramref name="label"/>.
    /// </summary>
    private static string StatValue(IRenderedComponent<BackupCopiesCard> cut, string label) =>
        cut.FindAll(".stat-row")
            .Single(row => row.QuerySelector(".stat-label")?.TextContent.Trim() == label)
            .QuerySelector(".stat-value")!.TextContent.Trim();
}
