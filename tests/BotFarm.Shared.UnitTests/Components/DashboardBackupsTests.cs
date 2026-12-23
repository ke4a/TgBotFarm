using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Shared.Components;
using BotFarm.Shared.Utilities;
using BotFarm.TestKit;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BotFarm.Shared.UnitTests.Components;

/// <summary>
/// Renders <see cref="DashboardBackups"/> over substitute services and drives the card's and each backup's buttons.
/// </summary>
[TestFixture]
public class DashboardBackupsTests : AdminUiTestFixture
{
    private const string TestBotName = "TestBot";
    private const string UserName = "admin";
    private const string BackupName = "20261128050000.zip";
    /// <summary>A failure reason that has no localized text.</summary>

    private BunitContext _context = default!;
    private IBackupService _backupService = default!;
    private ILocalBackupHelperService _localBackupService = default!;
    private IBackupCatalog _catalog = default!;
    private IBackupCopyQueue _copyQueue = default!;
    private IDialogService _dialogService = default!;
    private BunitJSModuleInterop _downloadModule = default!;
    private BackupList _list = default!;
    private BackupRetentionOptions _retention = default!;
    private List<AdminHistoryEntry> _entries = default!;

    [SetUp]
    public void SetUp()
    {
        _backupService = Substitute.For<IBackupService>();
        _localBackupService = Substitute.For<ILocalBackupHelperService>();
        _list = List(Entry(BackupName));
        _catalog = Substitute.For<IBackupCatalog>();
        _catalog.List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ => _list);
        _copyQueue = Substitute.For<IBackupCopyQueue>();
        _dialogService = Substitute.For<IDialogService>();

        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _downloadModule = _context.JSInterop.SetupModule(BrowserFile.ModulePath);
        _downloadModule.SetupVoid("download", _ => true).SetVoidResult();
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddSingleton(Substitute.For<ILogger<DashboardBackups>>());
        _context.AddAuthorization().SetAuthorized(UserName);
        _context.Services.AddSingleton(_backupService);
        _context.Services.AddSingleton(_localBackupService);
        _context.Services.AddSingleton(_catalog);
        _context.Services.AddSingleton(_copyQueue);
        _retention = new BackupRetentionOptions();
        _context.Services.AddSingleton<IOptionsMonitor<BackupRetentionOptions>>(new TestOptionsMonitor<BackupRetentionOptions>(_retention));
        _context.Services.AddSingleton(_dialogService);
        var history = Substitute.For<IAdminHistory>();
        _entries = [];
        history.RecordAsync(Arg.Do<AdminHistoryEntry>(_entries.Add));
        _context.Services.AddSingleton(history);
        _context.Render<MudPopoverProvider>();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public async Task Render_LoadsBackupsThroughTheCatalog()
    {
        _list = List(Entry("backup1.zip"));

        var cut = RenderCard();

        cut.WaitForNUnitAssertion(() => Assert.That(BackupNames(cut), Is.EqualTo(new[] { "backup1.zip" })));
        await _catalog.Received(1).List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>());
        _localBackupService.DidNotReceiveWithAnyArgs().GetBackupsList(default!);
    }

    [Test]
    public async Task CreateBackup_WhenSuccess_ShowsSuccessSnackbarAndReloadsBackups()
    {
        var fileName = "backup_test.zip";
        _backupService.BackupDatabase(TestBotName).Returns(fileName);
        var cut = RenderWithRows(1);
        _list = List(Entry(fileName), Entry(BackupName));

        await CreateButton(cut).ClickAsync(new MouseEventArgs());

        await _backupService.Received(1).BackupDatabase(TestBotName);
        Assert.That(Snackbars(), Is.EqualTo(new[] { ($"{Text("Backups.Create.Done")}\n{fileName}", Severity.Success) }));
        await _catalog.Received(2).List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>());
        cut.WaitForNUnitAssertion(() => Assert.That(BackupNames(cut), Is.EqualTo(new[] { fileName, BackupName })));
    }

    [TestCase("ru-RU")]
    [TestCase("uk-UA")]
    public async Task CreateBackup_WhenSuccess_ShowsTheTranslatedDoneTextAndTheFileName(string culture)
    {
        using var _ = new CultureScope(culture);
        var fileName = "20261202050000.zip";
        _backupService.BackupDatabase(TestBotName).Returns(fileName);
        var doneText = Text("Backups.Create.Done");
        var cut = RenderWithRows(1);

        await CreateButton(cut).ClickAsync(new MouseEventArgs());

        Assert.That(doneText, Is.Not.EqualTo(Text("Backups.Create.Done", "en-US")));
        Assert.That(Snackbars(), Is.EqualTo(new[] { ($"{doneText}\n{fileName}", Severity.Success) }));
    }

    [TestCase(BackupOperationFailure.NoDatabase)]
    [TestCase(BackupOperationFailure.UpdatesNotPaused)]
    [TestCase(BackupOperationFailure.BackupFailed)]
    public async Task CreateBackup_WhenItFails_ShowsTheReasonsText(BackupOperationFailure reason)
    {
        _backupService.BackupDatabase(TestBotName)
            .ThrowsAsync(new BackupException(reason));
        var cut = RenderWithRows(1);

        await CreateButton(cut).ClickAsync(new MouseEventArgs());

        Assert.That(Snackbars(), Is.EqualTo(new[] { (ExpectedReasonText(reason), Severity.Error) }));
        await _catalog.Received(1).List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task CreateBackup_WhileInProgress_ShowsProgressDisablesActionsAndIgnoresAnotherRequest()
    {
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var callCount = 0;
        _backupService.BackupDatabase(TestBotName)
            .Returns(_ =>
            {
                callCount++;
                return pending.Task;
            });
        var cut = RenderWithRows(1);

        var first = CreateButton(cut).ClickAsync(new MouseEventArgs());

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(CreateButton(cut).GetAttribute("aria-label"), Is.EqualTo(Text("Backups.Create.InProgress")));
            Assert.That(CreateButton(cut).HasAttribute("disabled"), Is.True);
            Assert.That(RowButtonsDisabled(cut, BackupName), Is.EqualTo(new[] { true, true }));
        });
        // The disabled button swallows a click, so the second request goes to the handler the click would reach.
        var second = cut.InvokeAsync(() => cut.Instance.CreateBackup());
        pending.SetResult("backup_test.zip");
        await Task.WhenAll(first, second);

        Assert.That(callCount, Is.EqualTo(1));
        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(CreateButton(cut).GetAttribute("aria-label"), Is.EqualTo(Text("Backups.Create.Action")));
            Assert.That(CreateButton(cut).HasAttribute("disabled"), Is.False);
            Assert.That(RowButtonsDisabled(cut, BackupName), Is.EqualTo(new[] { false, false }));
        });
    }

    [Test]
    public async Task CreateBackup_WhenException_ShowsErrorSnackbarAndEnablesTheActionsAgain()
    {
        _backupService.BackupDatabase(TestBotName).Throws(new Exception("Test exception"));
        var cut = RenderWithRows(1);

        await CreateButton(cut).ClickAsync(new MouseEventArgs());

        Assert.That(Snackbars(), Is.EqualTo(new[] { (Text("Backups.Create.Error"), Severity.Error) }));
        AssertActionsEnabled(cut);
        Assert.That(CreateButton(cut).GetAttribute("aria-label"), Is.EqualTo(Text("Backups.Create.Action")));
    }

    [Test]
    public void Render_WithBackups_KeepsTheCatalogsOrderAndRemoteStatus()
    {
        _list = List(Entry("backup3.zip"), Entry("backup2.zip"), Entry("backup1.zip"))
            with { RemoteStatus = RemoteListStatus.Unavailable };

        var cut = RenderWithRows(3);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(BackupNames(cut), Is.EqualTo(new[] { "backup3.zip", "backup2.zip", "backup1.zip" }));
            Assert.That(
                cut.FindAll("td[data-label='#']").Select(cell => cell.TextContent.Trim()),
                Is.EqualTo(new[] { "1", "2", "3" }));
            Assert.That(cut.Markup, Does.Contain(Text("Backups.RemoteUnavailable")));
        }
    }

    [Test]
    public async Task Refresh_ShowsSnackbar()
    {
        var cut = RenderWithRows(1);

        await RefreshButton(cut).ClickAsync(new MouseEventArgs());

        Assert.That(Snackbars(), Is.EqualTo(new[] { (Text("Backups.Load.Done"), Severity.Success) }));
    }

    [Test]
    public void Render_DoesNotShowSnackbar()
    {
        RenderWithRows(1);

        Assert.That(Snackbars(), Is.Empty);
    }

    [TestCase(1, 1)]
    [TestCase(7, 7)]
    [TestCase(30, 10)]
    public void Render_WhileTheListIsReadForTheFirstTime_ShowsAPlaceholderRowPerBackupKeptUpToAPage(
        int keptOnServer,
        int expectedRows)
    {
        _retention.KeepOnServer = keptOnServer;
        var pending = new TaskCompletionSource<BackupList>(TaskCreationOptions.RunContinuationsAsynchronously);
        _catalog.List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(pending.Task);

        var cut = RenderCard();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".table-loading").GetAttribute("aria-label"), Is.EqualTo("Loading..."));
            Assert.That(cut.FindAll(".table-loading-row .mud-skeleton"), Has.Count.EqualTo(expectedRows));
            Assert.That(cut.Markup, Does.Not.Contain(Text("Backups.Empty")));
        }

        pending.SetResult(List(Entry("new.zip")));

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(cut.FindAll(".table-loading"), Is.Empty);
            Assert.That(BackupNames(cut), Is.EqualTo(new[] { "new.zip" }));
        });
    }

    [Test]
    public void Refresh_OfAnEmptyList_ShowsNoPlaceholderRows()
    {
        _list = List();
        var cut = RenderCard();
        cut.WaitForNUnitAssertion(() => Assert.That(cut.Markup, Does.Contain(Text("Backups.Empty"))));
        var pending = new TaskCompletionSource<BackupList>(TaskCreationOptions.RunContinuationsAsynchronously);
        _catalog.List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(pending.Task);

        RefreshButton(cut).Click();

        cut.WaitForNUnitAssertion(() => Assert.That(RefreshButton(cut).HasAttribute("disabled"), Is.True));
        Assert.That(cut.FindAll(".table-loading-row"), Is.Empty);
        pending.SetResult(List());
    }

    [Test]
    public void Refresh_WhileLoading_ShowsTheTableLoadingAndDisablesRefresh()
    {
        var cut = RenderWithRows(1);
        var pending = new TaskCompletionSource<BackupList>(TaskCreationOptions.RunContinuationsAsynchronously);
        _catalog.List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(pending.Task);

        RefreshButton(cut).Click();

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(RefreshButton(cut).HasAttribute("disabled"), Is.True);
            Assert.That(cut.FindAll(".mud-table-loading"), Is.Not.Empty);
            Assert.That(BackupNames(cut), Is.EqualTo(new[] { BackupName }));
            Assert.That(cut.FindAll(".table-loading-row"), Is.Empty);
        });

        pending.SetResult(List(Entry("new.zip")));

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(RefreshButton(cut).HasAttribute("disabled"), Is.False);
            Assert.That(cut.FindAll(".mud-table-loading"), Is.Empty);
            Assert.That(BackupNames(cut), Is.EqualTo(new[] { "new.zip" }));
        });
    }

    [Test]
    public async Task Refresh_ReadsTheSftpServerAgainWhileOpeningTheCardDoesNot()
    {
        var cut = RenderWithRows(1);
        await _catalog.Received(1).List(TestBotName, false, Arg.Any<CancellationToken>());

        await RefreshButton(cut).ClickAsync(new MouseEventArgs());

        await _catalog.Received(1).List(TestBotName, true, Arg.Any<CancellationToken>());
    }

    [TestCase("Backups.Restore.Action")]
    [TestCase("Common.Download")]
    public async Task RemoteAction_WhenTheCopyIsGone_ReadsTheSftpServerAgain(string action)
    {
        ConfirmDialogs();
        _list = List(Entry(BackupName, BackupLocation.RemoteOnly));
        var gone = new BackupException(BackupOperationFailure.NotFound);
        _backupService.RestoreFromRemote(BackupName, TestBotName, UserName).ThrowsAsync(gone);
        _catalog.DownloadFromRemote(TestBotName, BackupName, UserName, Arg.Any<CancellationToken>()).ThrowsAsync(gone);
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text(action)).ClickAsync(new MouseEventArgs());

        await _catalog.Received(1).List(TestBotName, true, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Refresh_WhenTheServerArchivesCannotBeRead_ShowsTheLoadErrorAndNoRows()
    {
        var cut = RenderWithRows(1);
        _catalog.List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.Unexpected));

        await RefreshButton(cut).ClickAsync(new MouseEventArgs());

        Assert.That(Snackbars(), Is.EqualTo(new[] { (Text("Backups.Load.Error"), Severity.Error) }));
        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(BackupNames(cut), Is.Empty);
            Assert.That(RefreshButton(cut).HasAttribute("disabled"), Is.False);
        });
    }

    [Test]
    public async Task Refresh_WhenException_ShowsErrorSnackbarAndEnablesRefresh()
    {
        var cut = RenderWithRows(1);
        _catalog.List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Throws(new Exception("Load failed"));

        await RefreshButton(cut).ClickAsync(new MouseEventArgs());

        Assert.That(Snackbars(), Is.EqualTo(new[] { (Text("Backups.Load.Error"), Severity.Error) }));
        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(RefreshButton(cut).HasAttribute("disabled"), Is.False);
            Assert.That(cut.FindAll(".mud-table-loading"), Is.Empty);
        });
    }

    [TestCase(BackupLocation.ServerAndRemote, BackupLocations.Server | BackupLocations.Remote)]
    [TestCase(BackupLocation.ServerOnly, BackupLocations.Server)]
    [TestCase(BackupLocation.Copying, BackupLocations.Server)]
    [TestCase(BackupLocation.CopyFailed, BackupLocations.Server)]
    [TestCase(BackupLocation.RemoteOnly, BackupLocations.Remote)]
    public async Task Delete_OpensTheDeleteDialogWithTheRowsPlaces(BackupLocation location, BackupLocations expected)
    {
        _list = List(Entry(BackupName, location));
        DialogParameters? shown = null;
        SetupDeleteDialog(DialogResult.Cancel(), parameters => shown = parameters);
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Delete")).ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown![nameof(DeleteBackupDialog.BackupName)], Is.EqualTo(BackupName));
            Assert.That(shown[nameof(DeleteBackupDialog.Stored)], Is.EqualTo(expected));
        }
    }

    [Test]
    public async Task Delete_WhenConfirmed_DeletesTheChosenPlacesAsTheSignedInUserAndReloads()
    {
        _list = List(Entry(BackupName, BackupLocation.ServerAndRemote));
        SetupDeleteDialog(DialogResult.Ok(BackupLocations.Remote));
        _catalog.Delete(TestBotName, BackupName, BackupLocations.Remote, UserName).Returns(new BackupDeleteResult
        {
            Remote = BackupDeleteOutcome.Deleted
        });
        var cut = RenderWithRows(1);
        _list = List(Entry(BackupName, BackupLocation.ServerOnly));

        await RowButton(cut, BackupName, Text("Common.Delete")).ClickAsync(new MouseEventArgs());

        await _catalog.Received(1).Delete(TestBotName, BackupName, BackupLocations.Remote, UserName);
        await _catalog.Received(2).List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>());
        Assert.That(Snackbars(), Is.EqualTo(new[] { ("Backup deleted", Severity.Success) }));
        cut.WaitForNUnitAssertion(() => Assert.That(StoredIn(cut), Is.EqualTo(new[] { "Server" })));
        AssertActionsEnabled(cut);
    }

    [Test]
    public async Task Delete_WhileDeleting_DisablesTheActions()
    {
        SetupDeleteDialog(DialogResult.Ok(BackupLocations.Server));
        var pending = new TaskCompletionSource<BackupDeleteResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _catalog.Delete(TestBotName, BackupName, BackupLocations.Server, UserName).Returns(pending.Task);
        var cut = RenderWithRows(1);

        var delete = RowButton(cut, BackupName, Text("Common.Delete")).ClickAsync(new MouseEventArgs());

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(CreateButton(cut).HasAttribute("disabled"), Is.True);
            Assert.That(RowButtonsDisabled(cut, BackupName), Is.EqualTo(new[] { true, true }));
        });

        pending.SetResult(new BackupDeleteResult { Server = BackupDeleteOutcome.Deleted });
        await delete;

        cut.WaitForNUnitAssertion(() => AssertActionsEnabled(cut));
    }

    [Test]
    public async Task Delete_WhenAlreadyGoneFromTheChosenPlace_ReportsItDeleted()
    {
        SetupDeleteDialog(DialogResult.Ok(BackupLocations.Server));
        _catalog.Delete(TestBotName, BackupName, BackupLocations.Server, UserName).Returns(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.NotFound
        });
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Delete")).ClickAsync(new MouseEventArgs());

        Assert.That(Snackbars(), Is.EqualTo(new[] { ("Backup deleted", Severity.Success) }));
    }

    [Test]
    public async Task Delete_WhenCancelled_DeletesNothing()
    {
        SetupDeleteDialog(DialogResult.Cancel());
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Delete")).ClickAsync(new MouseEventArgs());

        await _dialogService.Received(1).ShowAsync<DeleteBackupDialog>(
            Arg.Any<string?>(), Arg.Any<DialogParameters>(), Arg.Any<DialogOptions?>());
        await _catalog.DidNotReceiveWithAnyArgs().Delete(default!, default!, default, default!);
        _localBackupService.DidNotReceiveWithAnyArgs().RemoveBackup(default!, default!);
    }

    [TestCaseSource(nameof(AllFailures))]
    public async Task Delete_WhenTheRemoteCopyRemains_ShowsAWarningWithTheReason(BackupOperationFailure reason)
    {
        _list = List(Entry(BackupName, BackupLocation.ServerAndRemote));
        SetupDeleteDialog(DialogResult.Ok(BackupLocations.Server | BackupLocations.Remote));
        _catalog.Delete(TestBotName, BackupName, BackupLocations.Server | BackupLocations.Remote, UserName)
            .Returns(new BackupDeleteResult
            {
                Server = BackupDeleteOutcome.Deleted,
                Remote = BackupDeleteOutcome.Failed,
                RemoteFailure = reason
            });
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Delete")).ClickAsync(new MouseEventArgs());

        Assert.That(
            Snackbars(),
            Is.EqualTo(new[] { ($"The copy on the SFTP server remains: {ExpectedReasonText(reason)}", Severity.Warning) }));
        await _catalog.Received(2).List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Delete_WhenTheServerArchiveRemains_ShowsAWarningWithTheReason()
    {
        _list = List(Entry(BackupName, BackupLocation.ServerAndRemote));
        SetupDeleteDialog(DialogResult.Ok(BackupLocations.Server | BackupLocations.Remote));
        _catalog.Delete(TestBotName, BackupName, BackupLocations.Server | BackupLocations.Remote, UserName)
            .Returns(new BackupDeleteResult
            {
                Server = BackupDeleteOutcome.Failed,
                ServerFailure = BackupOperationFailure.Busy,
                Remote = BackupDeleteOutcome.Failed,
                RemoteFailure = BackupOperationFailure.Busy
            });
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Delete")).ClickAsync(new MouseEventArgs());

        Assert.That(Snackbars(), Is.EqualTo(new[]
        {
            ($"The backup remains on the server: {ExpectedReasonText(BackupOperationFailure.Busy)}", Severity.Warning),
            ($"The copy on the SFTP server remains: {ExpectedReasonText(BackupOperationFailure.Busy)}", Severity.Warning),
        }));
    }

    [Test]
    public async Task Delete_WhenException_ShowsErrorSnackbarAndEnablesTheActionsAgain()
    {
        SetupDeleteDialog(DialogResult.Ok(BackupLocations.Server));
        _catalog.Delete(TestBotName, BackupName, BackupLocations.Server, UserName).Throws(new Exception("Delete failed"));
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Delete")).ClickAsync(new MouseEventArgs());

        Assert.That(Snackbars(), Is.EqualTo(new[] { (Text("Backups.Delete.Error"), Severity.Error) }));
        cut.WaitForNUnitAssertion(() => AssertActionsEnabled(cut));
    }

    [Test]
    public async Task Restore_WhenUserConfirms_RestoresBackup()
    {
        ConfirmDialogs();
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Backups.Restore.Action")).ClickAsync(new MouseEventArgs());

        await _backupService.Received(1).RestoreBackup(BackupName, TestBotName);
        await _backupService.DidNotReceiveWithAnyArgs().RestoreFromRemote(default!, default!, default!);
        Assert.That(Snackbars(), Is.EqualTo(new[] { (Text("Backups.Restore.Done"), Severity.Success) }));
        await _catalog.Received(2).List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Restore_WhileRestoring_DisablesTheActions()
    {
        ConfirmDialogs();
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _backupService.RestoreBackup(BackupName, TestBotName).Returns(pending.Task);
        var cut = RenderWithRows(1);

        var restore = RowButton(cut, BackupName, Text("Backups.Restore.Action")).ClickAsync(new MouseEventArgs());

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(CreateButton(cut).HasAttribute("disabled"), Is.True);
            Assert.That(RowButtonsDisabled(cut, BackupName), Is.EqualTo(new[] { true, true }));
        });

        pending.SetResult();
        await restore;

        cut.WaitForNUnitAssertion(() => AssertActionsEnabled(cut));
    }

    [TestCase(BackupOperationFailure.UpdatesNotPaused)]
    [TestCase(BackupOperationFailure.RestoreFailed)]
    public async Task Restore_WhenItFails_ShowsTheReasonsText(BackupOperationFailure reason)
    {
        ConfirmDialogs();
        _backupService.RestoreBackup(BackupName, TestBotName)
            .ThrowsAsync(new BackupException(reason));
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Backups.Restore.Action")).ClickAsync(new MouseEventArgs());

        Assert.That(Snackbars(), Is.EqualTo(new[] { (ExpectedReasonText(reason), Severity.Error) }));
    }

    [Test]
    public async Task Restore_WhenUserCancels_DoesNotRestoreBackup()
    {
        SetupConfirmation(null);
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Backups.Restore.Action")).ClickAsync(new MouseEventArgs());

        await _dialogService.Received(1).ShowMessageBoxAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DialogOptions>());
        await _backupService.DidNotReceive().RestoreBackup(Arg.Any<string>(), Arg.Any<string>());
    }

    [Test]
    public async Task Restore_WhenException_ShowsErrorSnackbarAndEnablesTheActionsAgain()
    {
        ConfirmDialogs();
        _backupService.RestoreBackup(BackupName, TestBotName).Throws(new Exception("Restore failed"));
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Backups.Restore.Action")).ClickAsync(new MouseEventArgs());

        Assert.That(Snackbars(), Is.EqualTo(new[] { (Text("Backups.Restore.Error"), Severity.Error) }));
        cut.WaitForNUnitAssertion(() => AssertActionsEnabled(cut));
    }

    [Test]
    public async Task Download_WithValidFile_DownloadsFile()
    {
        using var tempDirectory = new TempDirectoryScope(nameof(DashboardBackupsTests));
        var filePath = tempDirectory.GetPath(BackupName);
        File.WriteAllText(filePath, "test content");
        _localBackupService.FindArchivePath(TestBotName, BackupName).Returns(filePath);
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Download")).ClickAsync(new MouseEventArgs());

        AssertDownloaded(BackupName, filePath);
        await _catalog.DidNotReceiveWithAnyArgs().DownloadFromRemote(default!, default!, default!, default);
    }

    [Test]
    public async Task Download_WithMissingFile_ShowsSnackbar()
    {
        _localBackupService.FindArchivePath(TestBotName, BackupName).Returns((string?)null);
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Download")).ClickAsync(new MouseEventArgs());

        Assert.That(Snackbars(), Is.EqualTo(new[] { (Text("Backups.NotFound"), Severity.Error) }));
        Assert.That(_context.JSInterop.Invocations.Where(i => i.Identifier is "import" or "download"), Is.Empty);
    }

    [Test]
    public async Task CopyNow_QueuesTheArchiveAndReloadsTheList()
    {
        _list = List(Entry(BackupName) with { CanCopyToRemote = true });
        _copyQueue.When(queue => queue.QueueArchive(TestBotName, BackupName))
            .Do(_ => _list = List(Entry(BackupName, BackupLocation.Copying)));
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Backups.CopyNow")).ClickAsync(new MouseEventArgs());

        _copyQueue.Received(1).QueueArchive(TestBotName, BackupName);
        await _catalog.Received(2).List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>());
        cut.WaitForNUnitAssertion(() => Assert.That(StoredIn(cut), Is.EqualTo(new[] { "Copying…" })));
    }

    [Test]
    public async Task RestoreFromRemote_WhenUserConfirms_NamesTheSftpServerAndRestoresAsTheSignedInUser()
    {
        _list = List(Entry(BackupName, BackupLocation.RemoteOnly));
        _dialogService.ShowMessageBoxAsync(
            Arg.Any<string>(),
            Arg.Is<string>(message => message.Contains("SFTP server") && message.Contains(BackupName)),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<DialogOptions>()).Returns(true);
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Backups.Restore.Action")).ClickAsync(new MouseEventArgs());

        await _backupService.Received(1).RestoreFromRemote(BackupName, TestBotName, UserName);
        await _backupService.DidNotReceiveWithAnyArgs().RestoreBackup(default!, default!);
        await _catalog.Received(2).List(TestBotName, Arg.Any<bool>(), Arg.Any<CancellationToken>());
        Assert.That(Snackbars(), Is.EqualTo(new[] { (Text("Backups.Restore.Done"), Severity.Success) }));
        cut.WaitForNUnitAssertion(() => AssertActionsEnabled(cut));
    }

    [Test]
    public async Task RestoreFromRemote_WhenUserCancels_DoesNotRestore()
    {
        _list = List(Entry(BackupName, BackupLocation.RemoteOnly));
        SetupConfirmation(null);
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Backups.Restore.Action")).ClickAsync(new MouseEventArgs());

        await _dialogService.Received(1).ShowMessageBoxAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DialogOptions>());
        await _backupService.DidNotReceiveWithAnyArgs().RestoreFromRemote(default!, default!, default!);
    }

    [TestCaseSource(nameof(AllFailures))]
    public async Task RestoreFromRemote_WhenItFails_ShowsTheReasonsText(BackupOperationFailure reason)
    {
        _list = List(Entry(BackupName, BackupLocation.RemoteOnly));
        ConfirmDialogs();
        _backupService.RestoreFromRemote(BackupName, TestBotName, UserName)
            .ThrowsAsync(new BackupException(reason));
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Backups.Restore.Action")).ClickAsync(new MouseEventArgs());

        Assert.That(Snackbars(), Is.EqualTo(new[] { (ExpectedReasonText(reason), Severity.Error) }));
    }

    [Test]
    public async Task DownloadFromRemote_DownloadsAsTheSignedInUserThenStreamsTheReturnedFile()
    {
        _list = List(Entry(BackupName, BackupLocation.RemoteOnly));
        using var tempDirectory = new TempDirectoryScope(nameof(DashboardBackupsTests));
        var filePath = tempDirectory.GetPath(BackupName);
        File.WriteAllText(filePath, "test content");
        _catalog.DownloadFromRemote(TestBotName, BackupName, UserName, Arg.Any<CancellationToken>())
            .Returns(filePath);
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Download")).ClickAsync(new MouseEventArgs());

        await _catalog.Received(1).DownloadFromRemote(TestBotName, BackupName, UserName, Arg.Any<CancellationToken>());
        AssertDownloaded(BackupName, filePath);
        _localBackupService.DidNotReceiveWithAnyArgs().FindArchivePath(default!, default!);
        cut.WaitForNUnitAssertion(() => AssertActionsEnabled(cut));
    }

    [Test]
    public async Task DownloadFromRemote_WhileDownloading_DisablesTheActions()
    {
        _list = List(Entry(BackupName, BackupLocation.RemoteOnly));
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _catalog.DownloadFromRemote(TestBotName, BackupName, UserName, Arg.Any<CancellationToken>())
            .Returns(pending.Task);
        var cut = RenderWithRows(1);

        var download = RowButton(cut, BackupName, Text("Common.Download")).ClickAsync(new MouseEventArgs());

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(CreateButton(cut).HasAttribute("disabled"), Is.True);
            Assert.That(RowButton(cut, BackupName, Text("Common.Download")).HasAttribute("disabled"), Is.True);
            Assert.That(RowButtonsDisabled(cut, BackupName), Is.EqualTo(new[] { true, true }));
        });

        pending.SetException(new BackupException(BackupOperationFailure.Network));
        await download;

        cut.WaitForNUnitAssertion(() => AssertActionsEnabled(cut));
    }

    [TestCaseSource(nameof(AllFailures))]
    public async Task DownloadFromRemote_WhenItFails_ShowsTheReasonsTextAndStreamsNothing(BackupOperationFailure reason)
    {
        _list = List(Entry(BackupName, BackupLocation.RemoteOnly));
        _catalog.DownloadFromRemote(TestBotName, BackupName, UserName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(reason));
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Download")).ClickAsync(new MouseEventArgs());

        Assert.That(Snackbars(), Is.EqualTo(new[] { (ExpectedReasonText(reason), Severity.Error) }));
        Assert.That(_context.JSInterop.Invocations.Where(i => i.Identifier is "import" or "download"), Is.Empty);
        cut.WaitForNUnitAssertion(() => AssertActionsEnabled(cut));
    }

    [Test]
    public void Render_WithMoreBackupsThanFitOnAPage_ShowsTheFirstPage()
    {
        _list = List(Entries(25));

        var cut = RenderWithRows(10);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(BackupNames(cut), Is.EqualTo(Names(1, 10)));
            Assert.That(RowNumbers(cut), Is.EqualTo(Enumerable.Range(1, 10)));
            Assert.That(PagerInfo(cut), Is.EqualTo("1-10 of 25"));
        }
    }

    [Test]
    public void NextPage_ShowsTheBackupsOnThatPageWithTheirListNumbers()
    {
        _list = List(Entries(25));
        var cut = RenderWithRows(10);

        PagerButton(cut, "Next page").Click();

        cut.WaitForNUnitAssertion(() => Assert.That(BackupNames(cut), Is.EqualTo(Names(11, 10))));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(RowNumbers(cut), Is.EqualTo(Enumerable.Range(11, 10)));
            Assert.That(PagerInfo(cut), Is.EqualTo("11-20 of 25"));
        }
    }

    [Test]
    public void LastPage_ShowsTheRemainingBackups()
    {
        _list = List(Entries(25));
        var cut = RenderWithRows(10);

        PagerButton(cut, "Last page").Click();

        cut.WaitForNUnitAssertion(() => Assert.That(BackupNames(cut), Is.EqualTo(Names(21, 5))));
        Assert.That(PagerInfo(cut), Is.EqualTo("21-25 of 25"));
    }

    [Test]
    public void Refresh_OnALaterPage_StaysOnThatPage()
    {
        _list = List(Entries(25));
        var cut = RenderWithRows(10);
        PagerButton(cut, "Next page").Click();
        cut.WaitForNUnitAssertion(() => Assert.That(BackupNames(cut), Is.EqualTo(Names(11, 10))));
        _list = List(Entries(26));

        RefreshButton(cut).Click();

        cut.WaitForNUnitAssertion(() => Assert.That(PagerInfo(cut), Is.EqualTo("11-20 of 26")));
        Assert.That(BackupNames(cut), Is.EqualTo(Names(11, 10)));
    }

    [Test]
    public async Task Delete_OfTheOnlyBackupOnTheLastPage_ShowsThePageBeforeIt()
    {
        _list = List(Entries(11));
        SetupDeleteDialog(DialogResult.Ok(BackupLocations.Server));
        _catalog.Delete(TestBotName, Name(11), BackupLocations.Server, UserName).Returns(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.Deleted
        });
        var cut = RenderWithRows(10);
        PagerButton(cut, "Next page").Click();
        cut.WaitForNUnitAssertion(() => Assert.That(BackupNames(cut), Is.EqualTo(Names(11, 1))));
        _list = List(Entries(10));

        await RowButton(cut, Name(11), Text("Common.Delete")).ClickAsync(new MouseEventArgs());

        cut.WaitForNUnitAssertion(() => Assert.That(BackupNames(cut), Is.EqualTo(Names(1, 10))));
        Assert.That(PagerInfo(cut), Is.EqualTo("1-10 of 10"));
    }

    [Test]
    public async Task CreateBackup_IsRecordedWithTheNewBackupsName()
    {
        _backupService.BackupDatabase(TestBotName).Returns("new.zip");
        var cut = RenderWithRows(1);

        await CreateButton(cut).ClickAsync(new MouseEventArgs());

        AssertRecorded("backup.create", "new.zip", AdminHistoryResult.Done, null);
    }

    [TestCase(true, "NoDatabase")]
    [TestCase(false, "Unexpected")]
    public async Task CreateBackup_WhenItFails_IsRecordedWithoutATarget(bool backupFailure, string reason)
    {
        Exception failure = backupFailure
            ? new BackupException(BackupOperationFailure.NoDatabase)
            : new InvalidOperationException("boom");
        _backupService.BackupDatabase(TestBotName).ThrowsAsync(failure);
        var cut = RenderWithRows(1);

        await CreateButton(cut).ClickAsync(new MouseEventArgs());

        AssertRecorded("backup.create", null, AdminHistoryResult.Failed, reason);
    }

    [Test]
    public async Task CopyNow_IsRecordedAsRequested()
    {
        _list = List(Entry(BackupName) with { CanCopyToRemote = true });
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Backups.CopyNow")).ClickAsync(new MouseEventArgs());

        AssertRecorded("backup.copy", BackupName, AdminHistoryResult.Requested, null);
    }

    [TestCaseSource(nameof(Deletes))]
    public async Task Delete_IsRecordedWithThePlaces(
        BackupDeleteResult outcome,
        AdminHistoryResult result,
        string? reason,
        AdminHistoryDetail[] places)
    {
        _list = List(Entry(BackupName, BackupLocation.ServerAndRemote));
        SetupDeleteDialog(DialogResult.Ok(BackupLocations.Server | BackupLocations.Remote));
        _catalog.Delete(TestBotName, BackupName, BackupLocations.Server | BackupLocations.Remote, UserName)
            .Returns(outcome);
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Delete")).ClickAsync(new MouseEventArgs());

        AssertRecorded("backup.delete", BackupName, result, reason, places);
    }

    private static IEnumerable<TestCaseData> Deletes()
    {
        yield return new TestCaseData(
            new BackupDeleteResult { Server = BackupDeleteOutcome.Deleted, Remote = BackupDeleteOutcome.Deleted },
            AdminHistoryResult.Done,
            null,
            new[] { Detail("deleted-from", "Server"), Detail("deleted-from", "Sftp") }).SetArgDisplayNames("both");
        yield return new TestCaseData(
            new BackupDeleteResult { Server = BackupDeleteOutcome.NotFound, Remote = BackupDeleteOutcome.NotFound },
            AdminHistoryResult.Done,
            null,
            new[] { Detail("deleted-from", "Server"), Detail("deleted-from", "Sftp") }).SetArgDisplayNames("already gone");
        yield return new TestCaseData(
            new BackupDeleteResult
            {
                Server = BackupDeleteOutcome.Deleted,
                Remote = BackupDeleteOutcome.Failed,
                RemoteFailure = BackupOperationFailure.Network
            },
            AdminHistoryResult.Partial,
            "Network",
            new[] { Detail("deleted-from", "Server"), Detail("not-deleted-from", "Sftp") }).SetArgDisplayNames("server only");
        yield return new TestCaseData(
            new BackupDeleteResult
            {
                Server = BackupDeleteOutcome.Failed,
                ServerFailure = BackupOperationFailure.Unexpected,
                Remote = BackupDeleteOutcome.Deleted
            },
            AdminHistoryResult.Partial,
            "Unexpected",
            new[] { Detail("deleted-from", "Sftp"), Detail("not-deleted-from", "Server") }).SetArgDisplayNames("SFTP only");
        yield return new TestCaseData(
            new BackupDeleteResult
            {
                Server = BackupDeleteOutcome.Failed,
                ServerFailure = BackupOperationFailure.Unexpected,
                Remote = BackupDeleteOutcome.Failed,
                RemoteFailure = BackupOperationFailure.Network
            },
            AdminHistoryResult.Failed,
            "Unexpected",
            new[] { Detail("not-deleted-from", "Server"), Detail("not-deleted-from", "Sftp") }).SetArgDisplayNames("neither");
    }

    [Test]
    public async Task Delete_WhenItThrows_IsRecordedAsFailed()
    {
        SetupDeleteDialog(DialogResult.Ok(BackupLocations.Server));
        _catalog.Delete(TestBotName, BackupName, BackupLocations.Server, UserName).Throws(new Exception("Delete failed"));
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Delete")).ClickAsync(new MouseEventArgs());

        AssertRecorded("backup.delete", BackupName, AdminHistoryResult.Failed, "Unexpected");
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Delete_WhenCancelledOrBusy_RecordsNothing(bool cancelled)
    {
        SetupDeleteDialog(cancelled ? DialogResult.Cancel() : DialogResult.Ok(BackupLocations.Server));
        _catalog.Delete(TestBotName, BackupName, BackupLocations.Server, UserName).Returns(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.Failed,
            ServerFailure = BackupOperationFailure.Busy
        });
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Delete")).ClickAsync(new MouseEventArgs());

        Assert.That(_entries, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Restore_IsRecordedWithItsSource(bool fromRemote)
    {
        ConfirmDialogs();
        _list = List(Entry(BackupName, fromRemote ? BackupLocation.RemoteOnly : BackupLocation.ServerOnly));
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Backups.Restore.Action")).ClickAsync(new MouseEventArgs());

        AssertRecorded("backup.restore", BackupName, AdminHistoryResult.Done, null, Source(fromRemote));
    }

    [TestCase(false, BackupOperationFailure.RestoreFailed)]
    [TestCase(true, BackupOperationFailure.ChecksumMismatch)]
    public async Task Restore_WhenItFails_IsRecordedAsFailedWithTheReason(bool fromRemote, BackupOperationFailure failure)
    {
        ConfirmDialogs();
        _list = List(Entry(BackupName, fromRemote ? BackupLocation.RemoteOnly : BackupLocation.ServerOnly));
        _backupService.RestoreBackup(BackupName, TestBotName).ThrowsAsync(new BackupException(failure));
        _backupService.RestoreFromRemote(BackupName, TestBotName, UserName).ThrowsAsync(new BackupException(failure));
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Backups.Restore.Action")).ClickAsync(new MouseEventArgs());

        AssertRecorded("backup.restore", BackupName, AdminHistoryResult.Failed, failure.ToString(), Source(fromRemote));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Restore_WhenCancelledOrBusy_RecordsNothing(bool cancelled)
    {
        SetupConfirmation(cancelled ? null : true);
        _backupService.RestoreBackup(BackupName, TestBotName)
            .ThrowsAsync(new BackupException(BackupOperationFailure.Busy));
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Backups.Restore.Action")).ClickAsync(new MouseEventArgs());

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task Download_IsRecordedOnceTheFileIsSent()
    {
        using var tempDirectory = new TempDirectoryScope(nameof(DashboardBackupsTests));
        var filePath = tempDirectory.GetPath(BackupName);
        File.WriteAllText(filePath, "test content");
        _localBackupService.FindArchivePath(TestBotName, BackupName).Returns(filePath);
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Download")).ClickAsync(new MouseEventArgs());

        AssertRecorded("backup.download", BackupName, AdminHistoryResult.Done, null);
    }

    [Test]
    public async Task Download_OfAMissingArchive_IsRecordedAsNotFound()
    {
        _localBackupService.FindArchivePath(TestBotName, BackupName).Returns((string?)null);
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Download")).ClickAsync(new MouseEventArgs());

        AssertRecorded("backup.download", BackupName, AdminHistoryResult.Failed, "NotFound");
    }

    [Test]
    public void Download_WhenSendingFails_IsRecordedAsFailedAndStillThrows()
    {
        using var tempDirectory = new TempDirectoryScope(nameof(DashboardBackupsTests));
        _localBackupService.FindArchivePath(TestBotName, BackupName).Returns(tempDirectory.GetPath("missing.zip"));
        var cut = RenderWithRows(1);

        Assert.That(
            async () => await RowButton(cut, BackupName, Text("Common.Download")).ClickAsync(new MouseEventArgs()),
            Throws.InstanceOf<FileNotFoundException>());

        AssertRecorded("backup.download", BackupName, AdminHistoryResult.Failed, "Unexpected");
    }

    [Test]
    public async Task DownloadFromRemote_IsRecordedWithItsSource()
    {
        _list = List(Entry(BackupName, BackupLocation.RemoteOnly));
        using var tempDirectory = new TempDirectoryScope(nameof(DashboardBackupsTests));
        var filePath = tempDirectory.GetPath(BackupName);
        File.WriteAllText(filePath, "test content");
        _catalog.DownloadFromRemote(TestBotName, BackupName, UserName, Arg.Any<CancellationToken>())
            .Returns(filePath);
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Download")).ClickAsync(new MouseEventArgs());

        AssertRecorded("backup.download", BackupName, AdminHistoryResult.Done, null, Source(fromRemote: true));
    }

    [TestCase(true, "Network")]
    [TestCase(false, "Unexpected")]
    public async Task DownloadFromRemote_WhenItFails_IsRecordedAsFailedWithTheReason(bool backupFailure, string reason)
    {
        _list = List(Entry(BackupName, BackupLocation.RemoteOnly));
        Exception failure = backupFailure
            ? new BackupException(BackupOperationFailure.Network)
            : new InvalidOperationException("boom");
        _catalog.DownloadFromRemote(TestBotName, BackupName, UserName, Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Download")).ClickAsync(new MouseEventArgs());

        AssertRecorded("backup.download", BackupName, AdminHistoryResult.Failed, reason, Source(fromRemote: true));
    }

    [Test]
    public async Task DownloadFromRemote_WhenTheBackupIsBusy_RecordsNothing()
    {
        _list = List(Entry(BackupName, BackupLocation.RemoteOnly));
        _catalog.DownloadFromRemote(TestBotName, BackupName, UserName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.Busy));
        var cut = RenderWithRows(1);

        await RowButton(cut, BackupName, Text("Common.Download")).ClickAsync(new MouseEventArgs());

        Assert.That(_entries, Is.Empty);
    }

    private static AdminHistoryDetail Detail(string code, string value) => new(code, value);

    private static AdminHistoryDetail[] Source(bool fromRemote) => fromRemote ? [Detail("from", "Sftp")] : [];

    private void AssertRecorded(
        string action,
        string? target,
        AdminHistoryResult result,
        string? reason,
        params AdminHistoryDetail[] details)
    {
        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Administrator, Is.EqualTo(UserName));
            Assert.That(entry.BotName, Is.EqualTo(TestBotName));
            Assert.That(entry.Action, Is.EqualTo(action));
            Assert.That(entry.Target, Is.EqualTo(target));
            Assert.That(entry.Result, Is.EqualTo(result));
            Assert.That(entry.Reason, Is.EqualTo(reason));
            Assert.That(entry.Details, Is.EqualTo(details));
        }
    }

    private static IEnumerable<BackupOperationFailure> AllFailures() => Enum.GetValues<BackupOperationFailure>();

    private static string ExpectedReasonText(BackupOperationFailure reason) => Text($"BackupFailure.{reason}");

    private static string Text(string key) => AdminLocalizationTestExtensions.CreateAdminLocalizer<DashboardBackups>()[key];

    private static string Text(string key, string culture)
    {
        using var _ = new CultureScope(culture);
        return Text(key);
    }

    private IRenderedComponent<DashboardBackups> RenderCard() =>
        _context.Render<DashboardBackups>(parameters => parameters
            .Add(x => x.BotName, TestBotName)
            .Add(x => x.Title, "Backups"));

    private IRenderedComponent<DashboardBackups> RenderWithRows(int count)
    {
        var cut = RenderCard();
        cut.WaitForNUnitAssertion(() => Assert.That(BackupNames(cut), Has.Count.EqualTo(count)));
        return cut;
    }

    private static List<string> BackupNames(IRenderedComponent<DashboardBackups> cut) =>
        cut.FindAll("td.cell-mono").Select(cell => cell.TextContent.Trim()).ToList();

    private static List<int> RowNumbers(IRenderedComponent<DashboardBackups> cut) =>
        cut.FindAll("td[data-label='#']").Select(cell => int.Parse(cell.TextContent.Trim())).ToList();

    private static AngleSharp.Dom.IElement PagerButton(IRenderedComponent<DashboardBackups> cut, string label) =>
        cut.Find($".mud-table-pagination button[aria-label='{label}']");

    private static string PagerInfo(IRenderedComponent<DashboardBackups> cut) =>
        cut.Find(".mud-table-page-number-information").TextContent.Trim();

    // The position is 1-based.
    private static string Name(int number) => $"backup{number:00}.zip";

    private static List<string> Names(int first, int count) => Enumerable.Range(first, count).Select(Name).ToList();

    private static BackupEntry[] Entries(int count) =>
        Enumerable.Range(1, count).Select(number => Entry(Name(number))).ToArray();

    private static List<string> StoredIn(IRenderedComponent<DashboardBackups> cut) =>
        cut.FindAll("td[data-label='Stored in']").Select(cell => cell.TextContent.Trim()).ToList();

    private static AngleSharp.Dom.IElement CreateButton(IRenderedComponent<DashboardBackups> cut) =>
        cut.FindAll(".card-header button")
            .Single(button => button.GetAttribute("aria-label") is { } label
                && (label == Text("Backups.Create.Action") || label == Text("Backups.Create.InProgress")));

    private static AngleSharp.Dom.IElement RefreshButton(IRenderedComponent<DashboardBackups> cut) =>
        cut.Find($".card-header button[aria-label='{Text("Common.Refresh")}']");

    private static AngleSharp.Dom.IElement RowButton(IRenderedComponent<DashboardBackups> cut, string backupName, string label) =>
        cut.FindAll("tbody tr")
            .Single(row => row.QuerySelector("td.cell-mono")?.TextContent.Trim() == backupName)
            .QuerySelector($"button[aria-label='{label}']")!;

    // The delete button, then the restore button.
    private static List<bool> RowButtonsDisabled(IRenderedComponent<DashboardBackups> cut, string backupName) =>
    [
        RowButton(cut, backupName, Text("Common.Delete")).HasAttribute("disabled"),
        RowButton(cut, backupName, Text("Backups.Restore.Action")).HasAttribute("disabled"),
    ];

    private static void AssertActionsEnabled(IRenderedComponent<DashboardBackups> cut)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(CreateButton(cut).HasAttribute("disabled"), Is.False);
            foreach (var name in BackupNames(cut))
            {
                Assert.That(RowButtonsDisabled(cut, name), Is.EqualTo(new[] { false, false }), name);
            }
        }
    }

    private void AssertDownloaded(string downloadName, string filePath)
    {
        var imports = _context.JSInterop.Invocations.Where(i => i.Identifier == "import").ToList();
        var download = _downloadModule.VerifyInvoke("download");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(imports, Has.Count.EqualTo(1));
            Assert.That(imports.Single().Arguments, Is.EqualTo(new object?[] { BrowserFile.ModulePath }));
            Assert.That(download.Arguments, Has.Count.EqualTo(2));
            Assert.That(download.Arguments[0], Is.EqualTo(downloadName));
            Assert.That(download.Arguments[1], Is.InstanceOf<DotNetStreamReference>());
            Assert.That(
                ((download.Arguments[1] as DotNetStreamReference)?.Stream as FileStream)?.Name,
                Is.EqualTo(filePath));
        }
    }

    private IEnumerable<(string? Message, Severity Severity)> Snackbars() =>
        _context.Services.GetRequiredService<ISnackbar>().ShownSnackbars.Select(s => (s.Message, s.Severity));

    private void ConfirmDialogs() => SetupConfirmation(true);

    private void SetupConfirmation(bool? answer) =>
        _dialogService.ShowMessageBoxAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<DialogOptions>()).Returns(answer);

    private static BackupList List(params BackupEntry[] entries) =>
        new() { Entries = entries, RemoteStatus = RemoteListStatus.Available };

    private static BackupEntry Entry(string name, BackupLocation location = BackupLocation.ServerOnly) =>
        new() { Name = name, Date = DateTime.UtcNow, Location = location };

    private void SetupDeleteDialog(DialogResult result, Action<DialogParameters>? onShown = null)
    {
        var reference = Substitute.For<IDialogReference>();
        reference.Result.Returns(result);
        _dialogService.ShowAsync<DeleteBackupDialog>(
                Arg.Any<string?>(),
                Arg.Do<DialogParameters>(parameters => onShown?.Invoke(parameters)),
                Arg.Any<DialogOptions?>())
            .Returns(reference);
    }
}
