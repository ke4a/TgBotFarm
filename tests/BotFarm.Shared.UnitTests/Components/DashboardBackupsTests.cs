using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Shared.Components;
using BotFarm.Shared.Utilities;
using BotFarm.TestKit;
using FluentResults;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Microsoft.JSInterop.Infrastructure;
using MudBlazor;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System.Security.Claims;

namespace BotFarm.Shared.UnitTests.Components;

[TestFixture]
public class DashboardBackupsTests : AdminUiTestFixture
{
    private TestableDashboardBackups _component = default!;
    private IBackupService _backupService = default!;
    private ILocalBackupHelperService _localBackupService = default!;
    private IBackupCatalog _catalog = default!;
    private IBackupCopyQueue _copyQueue = default!;
    private ILogger<DashboardBackups> _logger = default!;
    private IJSRuntime _jsRuntime = default!;
    private IJSObjectReference _downloadModule = default!;
    private ISnackbar _snackbar = default!;
    private IDialogService _dialogService = default!;
    private AuthenticationStateProvider _authenticationStateProvider = default!;
    private const string TestBotName = "TestBot";
    private const string UserName = "admin";
    private const string BackupName = "20261128050000.zip";

    private class TestableDashboardBackups : DashboardBackups
    {
        private readonly InstanceFieldAccessor<bool> _workingBackupField;
        private readonly InstanceFieldAccessor<bool> _creatingBackupField;
        private readonly InstanceFieldAccessor<bool> _loadingBackupsField;
        private readonly InstanceFieldAccessor<List<BackupRow>> _backupsField;
        private readonly InstanceFieldAccessor<CloudListStatus> _cloudStatusField;

        public TestableDashboardBackups(string botName, string title)
        {
            BotName = botName;
            Title = title;
            _workingBackupField = ReflectionTestHelper.CreateInstanceFieldAccessor<DashboardBackups, bool>("_workingBackup");
            _creatingBackupField = ReflectionTestHelper.CreateInstanceFieldAccessor<DashboardBackups, bool>("_creatingBackup");
            _loadingBackupsField = ReflectionTestHelper.CreateInstanceFieldAccessor<DashboardBackups, bool>("_loadingBackups");
            _backupsField = ReflectionTestHelper.CreateInstanceFieldAccessor<DashboardBackups, List<BackupRow>>("_backups");
            _cloudStatusField = ReflectionTestHelper.CreateInstanceFieldAccessor<DashboardBackups, CloudListStatus>("_cloudStatus");
        }

        public void SetDependencies(
            IBackupService backupService,
            ILocalBackupHelperService localBackupService,
            IBackupCatalog catalog,
            IBackupCopyQueue copyQueue,
            ILogger<DashboardBackups> logger,
            IJSRuntime jsRuntime,
            ISnackbar snackbar,
            IDialogService dialogService,
            AuthenticationStateProvider authenticationStateProvider)
        {
            L = AdminLocalizationTestExtensions.CreateAdminLocalizer<DashboardBackups>();
            BackupService = backupService;
            LocalBackupService = localBackupService;
            Catalog = catalog;
            CopyQueue = copyQueue;
            Logger = logger;
            JSRuntime = jsRuntime;
            Snackbar = snackbar;
            DialogService = dialogService;
            AuthenticationStateProvider = authenticationStateProvider;
        }

        public Task InvokeOnInitialized() => OnInitializedAsync();
        public Task InvokeCreateBackup() => CreateBackup();
        public Task InvokeLoadBackups(bool noToast) => LoadBackups(noToast);
        public Task InvokeDeleteBackup(BackupEntry backup) => DeleteBackup(backup);
        public Task InvokeRestoreBackup(string fileName) => RestoreBackup(fileName);
        public Task InvokeDownloadBackup(string fileName) => DownloadBackup(fileName);
        public Task InvokeCopyToCloud(string fileName) => CopyToCloud(fileName);
        public Task InvokeRestoreFromCloud(string fileName) => RestoreFromCloud(fileName);
        public Task InvokeDownloadFromCloud(string fileName) => DownloadFromCloud(fileName);
        
        public bool IsWorkingBackup => _workingBackupField.Get(this);
        public bool IsCreatingBackup => _creatingBackupField.Get(this);
        public bool IsLoadingBackups => _loadingBackupsField.Get(this);
        public IReadOnlyList<BackupEntry> Backups => [.. _backupsField.Get(this).Select(r => r.Backup)];
        public CloudListStatus CloudStatus => _cloudStatusField.Get(this);
    }

    [SetUp]
    public void SetUp()
    {
        _backupService = Substitute.For<IBackupService>();
        _localBackupService = Substitute.For<ILocalBackupHelperService>();
        _catalog = Substitute.For<IBackupCatalog>();
        _catalog.List(TestBotName, Arg.Any<CancellationToken>()).Returns(new BackupList());
        _copyQueue = Substitute.For<IBackupCopyQueue>();
        _logger = Substitute.For<ILogger<DashboardBackups>>();
        _jsRuntime = Substitute.For<IJSRuntime>();
        _downloadModule = Substitute.For<IJSObjectReference>();
        _jsRuntime.InvokeAsync<IJSObjectReference>("import", Arg.Any<object?[]?>()).Returns(_downloadModule);
        _snackbar = Substitute.For<ISnackbar>();
        _dialogService = Substitute.For<IDialogService>();
        _authenticationStateProvider = Substitute.For<AuthenticationStateProvider>();
        _authenticationStateProvider.GetAuthenticationStateAsync().Returns(new AuthenticationState(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, UserName)], "test"))));

        _component = new TestableDashboardBackups(TestBotName, "Backups");
        _component.SetDependencies(_backupService, _localBackupService, _catalog, _copyQueue, _logger, _jsRuntime, _snackbar, _dialogService, _authenticationStateProvider);
    }

    [TearDown]
    public void TearDown()
    {
        _snackbar?.Dispose();
    }

    [Test]
    public async Task OnInitialized_LoadsBackupsThroughTheCatalog()
    {
        // Arrange
        _catalog.List(TestBotName, Arg.Any<CancellationToken>()).Returns(List(Entry("backup1.zip")));

        // Act
        await _component.InvokeOnInitialized();

        // Assert
        await _catalog.Received(1).List(TestBotName, Arg.Any<CancellationToken>());
        await _localBackupService.DidNotReceiveWithAnyArgs().GetBackupsList(default!);
        Assert.That(_component.Backups, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task CreateBackup_WhenSuccess_ShowsSuccessSnackbarAndReloadsBackups()
    {
        // Arrange
        var fileName = "backup_test.zip";
        _backupService.BackupDatabase(TestBotName).Returns(Result.Ok(fileName));

        // Act
        await _component.InvokeCreateBackup();

        // Assert
        await _backupService.Received(1).BackupDatabase(TestBotName);
        _snackbar.Received(1).Add(
            $"{Text("Backups.Create.Done")}\n{fileName}",
            Severity.Success,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
        await _catalog.Received(1).List(TestBotName, Arg.Any<CancellationToken>());
    }

    [TestCase("ru-RU")]
    [TestCase("uk-UA")]
    public async Task CreateBackup_WhenSuccess_ShowsTheTranslatedDoneTextAndTheFileName(string culture)
    {
        // Arrange
        using var _ = new CultureScope(culture);
        var fileName = "20261202050000.zip";
        _backupService.BackupDatabase(TestBotName).Returns(Result.Ok(fileName).WithSuccess(RawMessage));
        var doneText = Text("Backups.Create.Done");

        // Act
        await _component.InvokeCreateBackup();

        // Assert
        Assert.That(doneText, Is.Not.EqualTo(Text("Backups.Create.Done", "en-US")));
        _snackbar.Received(1).Add(
            $"{doneText}\n{fileName}",
            Severity.Success,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
    }

    [TestCase(BackupOperationFailure.NoDatabase)]
    [TestCase(BackupOperationFailure.UpdatesNotPaused)]
    [TestCase(BackupOperationFailure.BackupFailed)]
    public async Task CreateBackup_WhenItFails_ShowsTheReasonsText(BackupOperationFailure reason)
    {
        // Arrange
        _backupService.BackupDatabase(TestBotName)
            .Returns(Result.Fail(new ReasonError<BackupOperationFailure>(reason, RawMessage)));

        // Act
        await _component.InvokeCreateBackup();

        // Assert
        _snackbar.Received(1).Add(FailureText(reason), Severity.Error, Arg.Any<Action<SnackbarOptions>>(), Arg.Any<string>());
        await _catalog.DidNotReceiveWithAnyArgs().List(default!, default);
    }

    [Test]
    public async Task CreateBackup_WhenItFailsWithoutAReason_ShowsTheGenericTextAndNotTheMessage()
    {
        // Arrange
        _backupService.BackupDatabase(TestBotName).Returns(Result.Fail(RawMessage));

        // Act
        await _component.InvokeCreateBackup();

        // Assert
        _snackbar.Received(1).Add(Text("Backups.Create.Failed"), Severity.Error, Arg.Any<Action<SnackbarOptions>>(), Arg.Any<string>());
    }

    [Test]
    public async Task CreateBackup_WhenAlreadyWorking_DoesNothing()
    {
        // Arrange
        var tcs = new TaskCompletionSource<Result<string>>();
        var callCount = 0;
        _backupService.BackupDatabase(TestBotName)
            .Returns(callInfo => 
            {
                callCount++;
                return tcs.Task;
            });

        // Act
        var task1 = _component.InvokeCreateBackup();
        Assert.That(_component.IsCreatingBackup, Is.True);
        var task2 = _component.InvokeCreateBackup();
        tcs.SetResult(Result.Ok("backup_test.zip"));
        await Task.WhenAll(task1, task2);

        // Assert
        Assert.That(callCount, Is.EqualTo(1));
        Assert.That(_component.IsCreatingBackup, Is.False);
    }

    [Test]
    public async Task CreateBackup_WhenException_ShowsErrorSnackbarAndResetsWorkingFlag()
    {
        // Arrange
        _backupService.BackupDatabase(TestBotName).Throws(new Exception("Test exception"));

        // Act
        await _component.InvokeCreateBackup();

        // Assert
        _snackbar.Received(1).Add(
            Text("Backups.Create.Error"),
            Severity.Error,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
        Assert.That(_component.IsWorkingBackup, Is.False);
        Assert.That(_component.IsCreatingBackup, Is.False);
    }

    [Test]
    public async Task LoadBackups_WithBackups_KeepsTheCatalogsOrderAndCloudStatus()
    {
        // Arrange
        _catalog.List(TestBotName, Arg.Any<CancellationToken>()).Returns(List(
            Entry("backup3.zip"),
            Entry("backup2.zip"),
            Entry("backup1.zip")) with { CloudStatus = CloudListStatus.Unavailable });

        // Act
        await _component.InvokeLoadBackups(true);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_component.Backups.Select(backup => backup.Name),
                Is.EqualTo(new[] { "backup3.zip", "backup2.zip", "backup1.zip" }));
            Assert.That(_component.CloudStatus, Is.EqualTo(CloudListStatus.Unavailable));
        }
    }

    [Test]
    public async Task LoadBackups_WithNoToastFalse_ShowsSnackbar()
    {
        // Arrange

        // Act
        await _component.InvokeLoadBackups(false);

        // Assert
        _snackbar.Received(1).Add(
            Arg.Any<string>(),
            Arg.Any<Severity>(),
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
    }

    [Test]
    public async Task LoadBackups_WithNoToastTrue_DoesNotShowSnackbar()
    {
        // Arrange

        // Act
        await _component.InvokeLoadBackups(true);

        // Assert
        _snackbar.DidNotReceive().Add(
            Arg.Any<string>(),
            Arg.Any<Severity>(),
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
    }

    [Test]
    public async Task LoadBackups_WhenException_ShowsErrorSnackbarAndResetsLoadingFlag()
    {
        // Arrange
        _catalog.List(TestBotName, Arg.Any<CancellationToken>()).Throws(new Exception("Load failed"));

        // Act
        await _component.InvokeLoadBackups(false);

        // Assert
        _snackbar.Received(1).Add(
            Text("Backups.Load.Error"),
            Severity.Error,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
        Assert.That(_component.IsLoadingBackups, Is.False);
    }

    [TestCase(BackupLocation.ServerAndCloud, BackupLocations.Server | BackupLocations.Cloud)]
    [TestCase(BackupLocation.ServerOnly, BackupLocations.Server)]
    [TestCase(BackupLocation.Copying, BackupLocations.Server)]
    [TestCase(BackupLocation.CopyFailed, BackupLocations.Server)]
    [TestCase(BackupLocation.CloudOnly, BackupLocations.Cloud)]
    public async Task DeleteBackup_OpensTheDeleteDialogWithTheRowsPlaces(BackupLocation location, BackupLocations expected)
    {
        // Arrange
        DialogParameters? shown = null;
        SetupDeleteDialog(DialogResult.Cancel(), parameters => shown = parameters);

        // Act
        await _component.InvokeDeleteBackup(Entry(BackupName, location));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown![nameof(DeleteBackupDialog.BotName)], Is.EqualTo(TestBotName));
            Assert.That(shown[nameof(DeleteBackupDialog.BackupName)], Is.EqualTo(BackupName));
            Assert.That(shown[nameof(DeleteBackupDialog.Stored)], Is.EqualTo(expected));
        }
    }

    [Test]
    public async Task DeleteBackup_WhenConfirmed_DeletesTheChosenPlacesAsTheSignedInUserAndReloads()
    {
        // Arrange
        SetupDeleteDialog(DialogResult.Ok(BackupLocations.Cloud));
        _catalog.Delete(TestBotName, BackupName, BackupLocations.Cloud, UserName).Returns(new BackupDeleteResult
        {
            Cloud = BackupDeleteOutcome.Deleted
        });

        // Act
        await _component.InvokeDeleteBackup(Entry(BackupName, BackupLocation.ServerAndCloud));

        // Assert
        await _catalog.Received(1).Delete(TestBotName, BackupName, BackupLocations.Cloud, UserName);
        await _catalog.Received(1).List(TestBotName, Arg.Any<CancellationToken>());
        _snackbar.Received(1).Add("Backup deleted", Severity.Success, Arg.Any<Action<SnackbarOptions>>(), Arg.Any<string>());
        Assert.That(_component.IsWorkingBackup, Is.False);
    }

    [Test]
    public async Task DeleteBackup_WhenAlreadyGoneFromTheChosenPlace_ReportsItDeleted()
    {
        // Arrange
        SetupDeleteDialog(DialogResult.Ok(BackupLocations.Server));
        _catalog.Delete(TestBotName, BackupName, BackupLocations.Server, UserName).Returns(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.NotFound
        });

        // Act
        await _component.InvokeDeleteBackup(Entry(BackupName, BackupLocation.ServerOnly));

        // Assert
        _snackbar.Received(1).Add("Backup deleted", Severity.Success, Arg.Any<Action<SnackbarOptions>>(), Arg.Any<string>());
    }

    [Test]
    public async Task DeleteBackup_WhenCancelled_DeletesNothing()
    {
        // Arrange
        SetupDeleteDialog(DialogResult.Cancel());

        // Act
        await _component.InvokeDeleteBackup(Entry(BackupName, BackupLocation.ServerOnly));

        // Assert
        await _catalog.DidNotReceiveWithAnyArgs().Delete(default!, default!, default, default!);
        await _localBackupService.DidNotReceiveWithAnyArgs().RemoveBackup(default!, default!);
    }

    [TestCaseSource(nameof(AllFailures))]
    public async Task DeleteBackup_WhenTheCloudCopyRemains_ShowsAWarningWithTheReason(BackupOperationFailure reason)
    {
        // Arrange
        SetupDeleteDialog(DialogResult.Ok(BackupLocations.Server | BackupLocations.Cloud));
        _catalog.Delete(TestBotName, BackupName, BackupLocations.Server | BackupLocations.Cloud, UserName)
            .Returns(new BackupDeleteResult
            {
                Server = BackupDeleteOutcome.Deleted,
                Cloud = BackupDeleteOutcome.Failed,
                CloudFailure = reason
            });

        // Act
        await _component.InvokeDeleteBackup(Entry(BackupName, BackupLocation.ServerAndCloud));

        // Assert
        _snackbar.Received(1).Add(
            $"The copy on the SFTP server remains: {FailureText(reason)}",
            Severity.Warning,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
        _snackbar.DidNotReceive().Add(Arg.Any<string>(), Severity.Success, Arg.Any<Action<SnackbarOptions>>(), Arg.Any<string>());
        await _catalog.Received(1).List(TestBotName, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task DeleteBackup_WhenTheServerArchiveRemains_ShowsAWarningWithTheReason()
    {
        // Arrange
        SetupDeleteDialog(DialogResult.Ok(BackupLocations.Server | BackupLocations.Cloud));
        _catalog.Delete(TestBotName, BackupName, BackupLocations.Server | BackupLocations.Cloud, UserName)
            .Returns(new BackupDeleteResult
            {
                Server = BackupDeleteOutcome.Failed,
                ServerFailure = BackupOperationFailure.Busy,
                Cloud = BackupDeleteOutcome.Failed,
                CloudFailure = BackupOperationFailure.Busy
            });

        // Act
        await _component.InvokeDeleteBackup(Entry(BackupName, BackupLocation.ServerAndCloud));

        // Assert
        _snackbar.Received(1).Add(
            $"The backup remains on the server: {FailureText(BackupOperationFailure.Busy)}",
            Severity.Warning,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
        _snackbar.Received(1).Add(
            $"The copy on the SFTP server remains: {FailureText(BackupOperationFailure.Busy)}",
            Severity.Warning,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
    }

    [Test]
    public async Task DeleteBackup_WhenException_ShowsErrorSnackbarAndResetsWorkingFlag()
    {
        // Arrange
        SetupDeleteDialog(DialogResult.Ok(BackupLocations.Server));
        _catalog.Delete(TestBotName, BackupName, BackupLocations.Server, UserName).Throws(new Exception("Delete failed"));

        // Act
        await _component.InvokeDeleteBackup(Entry(BackupName, BackupLocation.ServerOnly));

        // Assert
        _snackbar.Received(1).Add(
            Text("Backups.Delete.Error"),
            Severity.Error,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
        Assert.That(_component.IsWorkingBackup, Is.False);
    }

    [Test]
    public async Task RestoreBackup_WhenUserConfirms_RestoresBackup()
    {
        // Arrange
        var fileName = "backup_test.zip";
        _dialogService.ShowMessageBoxAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<DialogOptions>()).Returns(true);
        _backupService.RestoreBackup(fileName, TestBotName).Returns(Result.Ok().WithSuccess(RawMessage));

        // Act
        await _component.InvokeRestoreBackup(fileName);

        // Assert
        await _backupService.Received(1).RestoreBackup(fileName, TestBotName);
        _snackbar.Received(1).Add(
            Text("Backups.Restore.Done"),
            Severity.Success,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
        await _catalog.Received(1).List(TestBotName, Arg.Any<CancellationToken>());
    }

    [TestCase(BackupOperationFailure.UpdatesNotPaused)]
    [TestCase(BackupOperationFailure.RestoreFailed)]
    public async Task RestoreBackup_WhenItFails_ShowsTheReasonsText(BackupOperationFailure reason)
    {
        // Arrange
        var fileName = "backup_test.zip";
        ConfirmDialogs();
        _backupService.RestoreBackup(fileName, TestBotName)
            .Returns(Result.Fail(new ReasonError<BackupOperationFailure>(reason, RawMessage)));

        // Act
        await _component.InvokeRestoreBackup(fileName);

        // Assert
        _snackbar.Received(1).Add(FailureText(reason), Severity.Error, Arg.Any<Action<SnackbarOptions>>(), Arg.Any<string>());
    }

    [Test]
    public async Task RestoreBackup_WhenItFailsWithoutAReason_ShowsTheGenericTextAndNotTheMessage()
    {
        // Arrange
        var fileName = "backup_test.zip";
        ConfirmDialogs();
        _backupService.RestoreBackup(fileName, TestBotName).Returns(Result.Fail(RawMessage));

        // Act
        await _component.InvokeRestoreBackup(fileName);

        // Assert
        _snackbar.Received(1).Add(Text("Backups.Restore.Failed"), Severity.Error, Arg.Any<Action<SnackbarOptions>>(), Arg.Any<string>());
    }

    [Test]
    public async Task RestoreBackup_WhenUserCancels_DoesNotRestoreBackup()
    {
        // Arrange
        var fileName = "backup_test.zip";
        _dialogService.ShowMessageBoxAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<DialogOptions>()).Returns((bool?)null);

        // Act
        await _component.InvokeRestoreBackup(fileName);

        // Assert
        await _backupService.DidNotReceive().RestoreBackup(Arg.Any<string>(), Arg.Any<string>());
    }

    [Test]
    public async Task RestoreBackup_WhenException_ShowsErrorSnackbarAndResetsWorkingFlag()
    {
        // Arrange
        var fileName = "backup_test.zip";
        _dialogService.ShowMessageBoxAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<DialogOptions>()).Returns(true);
        _backupService.RestoreBackup(fileName, TestBotName).Throws(new Exception("Restore failed"));

        // Act
        await _component.InvokeRestoreBackup(fileName);

        // Assert
        _snackbar.Received(1).Add(
            Text("Backups.Restore.Error"),
            Severity.Error,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
        Assert.That(_component.IsWorkingBackup, Is.False);
    }

    [Test]
    public async Task DownloadBackup_WithValidFile_DownloadsFile()
    {
        // Arrange
        var fileName = "backup_test.zip";
        using var tempDirectory = new TempDirectoryScope(nameof(DashboardBackupsTests));
        var filePath = tempDirectory.GetPath(fileName);
        File.WriteAllText(filePath, "test content");
        _localBackupService.FindArchivePath(TestBotName, fileName).Returns(filePath);

        // Act
        await _component.InvokeDownloadBackup(fileName);

        // Assert
        await _jsRuntime.Received(1).InvokeAsync<IJSObjectReference>(
            "import",
            Arg.Is<object?[]?>(args => args != null && args[0] as string == BrowserFile.ModulePath));
        await _downloadModule.Received(1).InvokeAsync<IJSVoidResult>(
            "download",
            Arg.Is<object?[]?>(args => args != null && args.Length == 2 && args[0] as string == fileName && args[1] is DotNetStreamReference));
    }

    [Test]
    public async Task DownloadBackup_WithMissingFile_ShowsSnackbar()
    {
        // Arrange
        var fileName = "backup_test.zip";
        _localBackupService.FindArchivePath(TestBotName, fileName).Returns((string?)null);

        // Act
        await _component.InvokeDownloadBackup(fileName);

        // Assert
        _snackbar.Received(1).Add(
            Text("Backups.NotFound"),
            Severity.Error,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
        await _jsRuntime.DidNotReceiveWithAnyArgs().InvokeAsync<IJSObjectReference>(default!, default(object?[]));
    }

    [Test]
    public async Task CopyToCloud_QueuesTheArchiveAndReloadsTheList()
    {
        // Act
        await _component.InvokeCopyToCloud("backup_test.zip");

        // Assert
        Received.InOrder(() =>
        {
            _copyQueue.QueueArchive(TestBotName, "backup_test.zip");
            _catalog.List(TestBotName, Arg.Any<CancellationToken>());
        });
    }

    [Test]
    public async Task RestoreFromCloud_WhenUserConfirms_NamesTheSftpServerAndRestoresAsTheSignedInUser()
    {
        // Arrange
        var fileName = "20261128050000.zip";
        _dialogService.ShowMessageBoxAsync(
            Arg.Any<string>(),
            Arg.Is<string>(message => message.Contains("SFTP server") && message.Contains(fileName)),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<DialogOptions>()).Returns(true);
        _backupService.RestoreFromCloud(fileName, TestBotName, UserName).Returns(Result.Ok());

        // Act
        await _component.InvokeRestoreFromCloud(fileName);

        // Assert
        await _backupService.Received(1).RestoreFromCloud(fileName, TestBotName, UserName);
        await _backupService.DidNotReceiveWithAnyArgs().RestoreBackup(default!, default!);
        await _catalog.Received(1).List(TestBotName, Arg.Any<CancellationToken>());
        _snackbar.Received(1).Add(Arg.Any<string>(), Severity.Success, Arg.Any<Action<SnackbarOptions>>(), Arg.Any<string>());
        Assert.That(_component.IsWorkingBackup, Is.False);
    }

    [Test]
    public async Task RestoreFromCloud_WhenUserCancels_DoesNotRestore()
    {
        // Arrange
        _dialogService.ShowMessageBoxAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<DialogOptions>()).Returns((bool?)null);

        // Act
        await _component.InvokeRestoreFromCloud("20261128050000.zip");

        // Assert
        await _backupService.DidNotReceiveWithAnyArgs().RestoreFromCloud(default!, default!, default!);
    }

    [TestCaseSource(nameof(AllFailures))]
    public async Task RestoreFromCloud_WhenItFails_ShowsTheReasonsText(BackupOperationFailure reason)
    {
        // Arrange
        var fileName = "20261128050000.zip";
        _dialogService.ShowMessageBoxAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<DialogOptions>()).Returns(true);
        _backupService.RestoreFromCloud(fileName, TestBotName, UserName)
            .Returns(Result.Fail(new ReasonError<BackupOperationFailure>(reason, RawMessage)));

        // Act
        await _component.InvokeRestoreFromCloud(fileName);

        // Assert
        _snackbar.Received(1).Add(FailureText(reason), Severity.Error, Arg.Any<Action<SnackbarOptions>>(), Arg.Any<string>());
    }

    [Test]
    public async Task RestoreFromCloud_WhenItFailsWithoutAReason_ShowsTheGenericTextAndNotTheMessage()
    {
        // Arrange
        var fileName = "20261128050000.zip";
        ConfirmDialogs();
        _backupService.RestoreFromCloud(fileName, TestBotName, UserName).Returns(Result.Fail(RawMessage));

        // Act
        await _component.InvokeRestoreFromCloud(fileName);

        // Assert
        _snackbar.Received(1).Add(Text("Backups.Restore.Failed"), Severity.Error, Arg.Any<Action<SnackbarOptions>>(), Arg.Any<string>());
    }

    [Test]
    public async Task DownloadFromCloud_DownloadsAsTheSignedInUserThenStreamsTheReturnedFile()
    {
        // Arrange
        var fileName = "20261128050000.zip";
        using var tempDirectory = new TempDirectoryScope(nameof(DashboardBackupsTests));
        var filePath = tempDirectory.GetPath(fileName);
        File.WriteAllText(filePath, "test content");
        _catalog.DownloadFromCloud(TestBotName, fileName, UserName, Arg.Any<CancellationToken>())
            .Returns(Result.Ok(filePath));

        // Act
        await _component.InvokeDownloadFromCloud(fileName);

        // Assert
        Received.InOrder(() =>
        {
            _catalog.DownloadFromCloud(TestBotName, fileName, UserName, Arg.Any<CancellationToken>());
            _downloadModule.InvokeAsync<IJSVoidResult>(
                "download",
                Arg.Is<object?[]?>(args => args != null && args.Length == 2 && args[0] as string == fileName && args[1] is DotNetStreamReference));
        });
        _localBackupService.DidNotReceiveWithAnyArgs().FindArchivePath(default!, default!);
        Assert.That(_component.IsWorkingBackup, Is.False);
    }

    [TestCaseSource(nameof(AllFailures))]
    public async Task DownloadFromCloud_WhenItFails_ShowsTheReasonsTextAndStreamsNothing(BackupOperationFailure reason)
    {
        // Arrange
        var fileName = "20261128050000.zip";
        _catalog.DownloadFromCloud(TestBotName, fileName, UserName, Arg.Any<CancellationToken>())
            .Returns(Result.Fail<string>(new ReasonError<BackupOperationFailure>(reason, RawMessage)));

        // Act
        await _component.InvokeDownloadFromCloud(fileName);

        // Assert
        _snackbar.Received(1).Add(FailureText(reason), Severity.Error, Arg.Any<Action<SnackbarOptions>>(), Arg.Any<string>());
        await _jsRuntime.DidNotReceiveWithAnyArgs().InvokeAsync<IJSObjectReference>(default!, default(object?[]));
        Assert.That(_component.IsWorkingBackup, Is.False);
    }

    [Test]
    public async Task DownloadFromCloud_WhenItFailsWithoutAReason_ShowsTheUnexpectedText()
    {
        // Arrange
        var fileName = "20261128050000.zip";
        _catalog.DownloadFromCloud(TestBotName, fileName, UserName, Arg.Any<CancellationToken>())
            .Returns(Result.Fail<string>(RawMessage));

        // Act
        await _component.InvokeDownloadFromCloud(fileName);

        // Assert
        _snackbar.Received(1).Add(
            FailureText(BackupOperationFailure.Unexpected),
            Severity.Error,
            Arg.Any<Action<SnackbarOptions>>(),
            Arg.Any<string>());
    }

    private const string RawMessage = "[MongoDbBackupService] Raw English log text.";

    private static IEnumerable<BackupOperationFailure> AllFailures() => Enum.GetValues<BackupOperationFailure>();

    private static string FailureText(BackupOperationFailure reason) => Text($"BackupFailure.{reason}");

    private static string Text(string key) => AdminLocalizationTestExtensions.CreateAdminLocalizer<DashboardBackups>()[key];

    private static string Text(string key, string culture)
    {
        using var _ = new CultureScope(culture);
        return Text(key);
    }

    private void ConfirmDialogs() =>
        _dialogService.ShowMessageBoxAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<DialogOptions>()).Returns(true);

    private static BackupList List(params BackupEntry[] entries) =>
        new() { Entries = entries, CloudStatus = CloudListStatus.Available };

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
