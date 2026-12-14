using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Shared.Utilities;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudBlazor;

namespace BotFarm.Shared.Components;

/// <summary>
/// Lists the selected bot's backups on the server and on the SFTP server, and manages their creation, copying, restore,
/// deletion and download.
/// </summary>
public partial class DashboardBackups : DashboardComponentBase, IDisposable
{
    /// <summary>
    /// The card title. Defaults to the localized "Backups".
    /// </summary>
    [Parameter] public string? Title { get; set; }

    private readonly List<BackupRow> _backups = [];
    private readonly int[] _pageSizeOptions = [10, 25, 50];
    private bool _loadingBackups;
    private bool _listed;
    private bool _workingBackup;
    private bool _creatingBackup;
    private RemoteListStatus _remoteStatus;
    private bool _subscribed;

    [Inject] protected IBackupService BackupService { get; set; } = default!;
    [Inject] protected ILocalBackupHelperService LocalBackupService { get; set; } = default!;
    [Inject] protected IBackupCatalog Catalog { get; set; } = default!;
    [Inject] protected IBackupCopyQueue CopyQueue { get; set; } = default!;
    [Inject] protected IOptionsMonitor<BackupRetentionOptions> Retention { get; set; } = default!;
    [Inject] protected AuthenticationStateProvider AuthenticationStateProvider { get; set; } = default!;
    [Inject] protected ILogger<DashboardBackups> Logger { get; set; } = default!;
    [Inject] protected IStringLocalizer<DashboardBackups> L { get; set; } = default!;

    /// <inheritdoc />
    protected override IStringLocalizer Localizer => L;

    private int PlaceholderRows => Math.Clamp(Retention.CurrentValue.KeepOnServer, 1, _pageSizeOptions[0]);

    private string CreateBackupLabel => _creatingBackup ? L["Backups.Create.InProgress"] : L["Backups.Create.Action"];

    protected override async Task OnInitializedAsync()
    {
        CopyQueue.CopyFinished += OnCopyFinished;
        _subscribed = true;
        await LoadBackups(true);
    }

    /// <summary>
    /// Stops listening for finished copies.
    /// </summary>
    public void Dispose()
    {
        if (_subscribed)
        {
            CopyQueue.CopyFinished -= OnCopyFinished;
            _subscribed = false;
        }

        GC.SuppressFinalize(this);
    }

    private void OnCopyFinished(string botName, string backupName)
    {
        if (!string.Equals(botName, BotName, StringComparison.Ordinal))
        {
            return;
        }

        _ = InvokeInPageCultureAsync(async () =>
        {
            await LoadBackups(true);
            StateHasChanged();
        });
    }

    protected internal async Task CreateBackup()
    {
        if (_workingBackup)
        {
            return;
        }

        _workingBackup = true;
        _creatingBackup = true;
        try
        {
            var fileName = await BackupService.BackupDatabase(BotName);
            Snackbar.Add($"{L["Backups.Create.Done"]}\n{fileName}", Severity.Success);
            await LoadBackups(true);
        }
        catch (BackupException ex)
        {
            Snackbar.Add(L.ReasonText(ex.Reason), Severity.Error);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to create backup");
            Snackbar.Add(L["Backups.Create.Error"], Severity.Error);
        }
        finally
        {
            _workingBackup = false;
            _creatingBackup = false;
        }
    }

    /// <summary>
    /// Reloads the list, reading the SFTP server again. Bound to the card's refresh button.
    /// </summary>
    protected Task RefreshBackups() => LoadBackups(false, refresh: true);

    /// <summary>
    /// Loads the list of backups.
    /// </summary>
    /// <param name="refresh">When true, reads the SFTP server even if its copies were listed recently.</param>
    protected async Task LoadBackups(bool noToast, bool refresh = false)
    {
        _loadingBackups = true;
        try
        {
            var list = await Catalog.List(BotName, refresh);
            _backups.Clear();
            _backups.AddRange(list.Entries.Select((backup, i) => new BackupRow(i + 1, backup)));
            _remoteStatus = list.RemoteStatus;

            if (!noToast)
            {
                Snackbar.Add(L["Backups.Load.Done"], Severity.Success);
            }
        }
        catch (BackupException)
        {
            _backups.Clear();
            Snackbar.Add(L["Backups.Load.Error"], Severity.Error);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load backups");
            Snackbar.Add(L["Backups.Load.Error"], Severity.Error);
        }
        finally
        {
            _loadingBackups = false;
            _listed = true;
        }
    }

    /// <summary>
    /// Requests a copy of the archive <paramref name="name"/> to the SFTP server and shows it as copying.
    /// </summary>
    protected async Task CopyToRemote(string name)
    {
        CopyQueue.QueueArchive(BotName, name);
        await LoadBackups(true);
    }

    /// <summary>
    /// Asks which places to delete <paramref name="backup"/> from, deletes it there and reports any copy that remains
    /// with its reason.
    /// </summary>
    protected async Task DeleteBackup(BackupEntry backup)
    {
        var stored = backup.Location switch
        {
            BackupLocation.ServerAndRemote => BackupLocations.Server | BackupLocations.Remote,
            BackupLocation.RemoteOnly => BackupLocations.Remote,
            _ => BackupLocations.Server
        };

        var chosen = await DeleteBackupDialog.ShowAsync(DialogService, L, backup.Name, stored);
        if (chosen == BackupLocations.None)
        {
            return;
        }

        _workingBackup = true;
        try
        {
            var result = await Catalog.Delete(
                BotName,
                backup.Name,
                chosen,
                await AuthenticationStateProvider.GetUserNameAsync());
            var remains = false;
            if (result.Server == BackupDeleteOutcome.Failed)
            {
                remains = true;
                Snackbar.Add(
                    L["Backups.Delete.RemainsOnServer", L.ReasonText(result.ServerFailure)],
                    Severity.Warning);
            }

            if (result.Remote == BackupDeleteOutcome.Failed)
            {
                remains = true;
                Snackbar.Add(
                    L["Backups.Delete.RemainsInRemote", L.ReasonText(result.RemoteFailure)],
                    Severity.Warning);
            }

            if (!remains)
            {
                Snackbar.Add(L["Backups.Delete.Done"], Severity.Success);
            }

            await LoadBackups(true);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to delete backup");
            Snackbar.Add(L["Backups.Delete.Error"], Severity.Error);
        }
        finally
        {
            _workingBackup = false;
        }
    }

    /// <summary>
    /// Asks for confirmation, then restores the server backup <paramref name="fileName"/>.
    /// </summary>
    protected Task RestoreBackup(string fileName) =>
        Restore(fileName, "Backups.Restore.Confirm", () => BackupService.RestoreBackup(fileName, BotName));

    protected async Task DownloadBackup(string fileName)
    {
        var filePath = LocalBackupService.FindArchivePath(BotName, fileName);

        if (filePath == null)
        {
            Snackbar.Add(L["Backups.NotFound"], Severity.Error);
            return;
        }

        await JSRuntime.DownloadAsync(filePath, fileName);
    }

    /// <summary>
    /// Asks for confirmation, then downloads the "SFTP only" backup <paramref name="fileName"/> to the server and
    /// restores it.
    /// </summary>
    protected Task RestoreFromRemote(string fileName) =>
        Restore(
            fileName,
            "Backups.Restore.ConfirmRemote",
            async () => await BackupService.RestoreFromRemote(
                fileName,
                BotName,
                await AuthenticationStateProvider.GetUserNameAsync()));

    private async Task Restore(string fileName, string confirmKey, Func<Task> restore)
    {
        var dialog = await DialogService.ShowMessageBoxAsync(
            L["Backups.Restore.Title"],
            L[confirmKey, fileName],
            yesText: L["Backups.Restore.Action"],
            noText: L["Common.Cancel"],
            options: new DialogOptions { CloseButton = true, MaxWidth = MaxWidth.Small });

        if (!dialog.HasValue || !dialog.Value)
        {
            return;
        }

        _workingBackup = true;
        try
        {
            await restore();
            Snackbar.Add(L["Backups.Restore.Done"], Severity.Success);
            await LoadBackups(true);
        }
        catch (BackupException ex)
        {
            Snackbar.Add(L.ReasonText(ex.Reason), Severity.Error);
            await LoadBackups(true, refresh: ex.Reason == BackupOperationFailure.NotFound);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to restore backup '{BackupName}'", fileName);
            Snackbar.Add(L["Backups.Restore.Error"], Severity.Error);
        }
        finally
        {
            _workingBackup = false;
        }
    }

    /// <summary>
    /// Downloads the "SFTP only" backup <paramref name="fileName"/> to the server, where it stays, then sends it to the
    /// browser.
    /// </summary>
    protected async Task DownloadFromRemote(string fileName)
    {
        _workingBackup = true;
        try
        {
            var archivePath = await Catalog.DownloadFromRemote(
                BotName,
                fileName,
                await AuthenticationStateProvider.GetUserNameAsync());
            await JSRuntime.DownloadAsync(archivePath, fileName);

            await LoadBackups(true);
        }
        catch (BackupException ex)
        {
            Snackbar.Add(L.ReasonText(ex.Reason), Severity.Error);
            if (ex.Reason == BackupOperationFailure.NotFound)
            {
                await LoadBackups(true, refresh: true);
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to download backup from the SFTP server");
            Snackbar.Add(L["Backups.Download.Error"], Severity.Error);
        }
        finally
        {
            _workingBackup = false;
        }
    }

    private string LocationText(BackupEntry backup) => backup.Location switch
    {
        BackupLocation.ServerAndRemote => L["Backups.Location.ServerAndRemote"],
        BackupLocation.ServerOnly => L["Backups.Location.ServerOnly"],
        BackupLocation.Copying => L["Backups.Location.Copying"],
        BackupLocation.CopyFailed => L["Backups.Location.CopyFailed",
            L.ReasonText(backup.FailureReason)],
        BackupLocation.RemoteOnly => L["Backups.Location.RemoteOnly"],
        _ => backup.Location.ToString()
    };

    /// <summary>
    /// A backup table row with its 1-based position in the list.
    /// </summary>
    protected sealed record BackupRow(int Number, BackupEntry Backup);
}