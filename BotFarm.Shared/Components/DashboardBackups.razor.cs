using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MudBlazor;

namespace BotFarm.Shared.Components;

/// <summary>
/// Lists the selected bot's backups on the server and on the SFTP server, shows where each one is stored, and manages
/// backup creation, copying to the SFTP server, restore, deletion and download.
/// </summary>
/// <remarks>
/// The list is reloaded, in the page's culture, whenever a copy of one of the bot's backups finishes.
/// </remarks>
public partial class DashboardBackups : DashboardComponentBase, IDisposable
{
    /// <summary>
    /// The card title. Defaults to the localized "Backups".
    /// </summary>
    [Parameter] public string? Title { get; set; }

    private readonly List<BackupRow> _backups = [];
    private bool _loadingBackups;
    private bool _workingBackup;
    private bool _creatingBackup;
    private CloudListStatus _cloudStatus;
    private bool _subscribed;

    [Inject] protected IBackupService BackupService { get; set; } = default!;
    [Inject] protected ILocalBackupHelperService LocalBackupService { get; set; } = default!;
    [Inject] protected IBackupCatalog Catalog { get; set; } = default!;
    [Inject] protected IBackupCopyQueue CopyQueue { get; set; } = default!;
    [Inject] protected AuthenticationStateProvider AuthenticationStateProvider { get; set; } = default!;
    [Inject] protected ILogger<DashboardBackups> Logger { get; set; } = default!;
    [Inject] protected IStringLocalizer<DashboardBackups> L { get; set; } = default!;

    /// <inheritdoc />
    protected override IStringLocalizer Localizer => L;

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
        if (!string.Equals(botName, BotName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _ = InvokeInPageCultureAsync(async () =>
        {
            await LoadBackups(true);
            StateHasChanged();
        });
    }

    protected async Task CreateBackup()
    {
        if (_workingBackup)
        {
            return;
        }

        _workingBackup = true;
        _creatingBackup = true;
        try
        {
            var result = await BackupService.BackupDatabase(BotName);
            var message = result.IsSuccess
                ? GetResultMessage(result, L["Backups.Create.Done"], L["Backups.Create.Failed"])
                : GetBackupFailureMessage(result, L["Backups.Create.Failed"]);
            var fileName = GetResultMetadata(result, "fileName");

            if (result.IsSuccess)
            {
                var toast = string.IsNullOrWhiteSpace(fileName) ? message : $"{message}\n{fileName}";
                Snackbar.Add(toast, Severity.Success);
                await LoadBackups(true);
            }
            else
            {
                Snackbar.Add(message, Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to create backup");
            Snackbar.Add(L["Backups.Create.Error", ex.Message], Severity.Error);
        }
        finally
        {
            _workingBackup = false;
            _creatingBackup = false;
        }
    }

    protected async Task LoadBackups(bool noToast)
    {
        _loadingBackups = true;
        try
        {
            var list = await Catalog.List(BotName);
            _backups.Clear();
            _backups.AddRange(list.Entries.Select((backup, i) => new BackupRow(i + 1, backup)));
            _cloudStatus = list.CloudStatus;

            if (!noToast)
            {
                Snackbar.Add(L["Backups.Load.Done"], Severity.Success);
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load backups");
            Snackbar.Add(L["Backups.Load.Error", ex.Message], Severity.Error);
        }
        finally
        {
            _loadingBackups = false;
        }
    }

    /// <summary>
    /// Requests a copy of the archive <paramref name="name"/> to the SFTP server and shows it as copying.
    /// </summary>
    protected async Task CopyToCloud(string name)
    {
        CopyQueue.QueueArchive(BotName, name);
        await LoadBackups(true);
    }

    /// <summary>
    /// Asks which of the places holding <paramref name="backup"/> to delete it from, deletes it from those places as
    /// the signed-in administrator, and reports any copy that remains with its reason.
    /// </summary>
    protected async Task DeleteBackup(BackupEntry backup)
    {
        var stored = backup.Location switch
        {
            BackupLocation.ServerAndCloud => BackupLocations.Server | BackupLocations.Cloud,
            BackupLocation.CloudOnly => BackupLocations.Cloud,
            _ => BackupLocations.Server
        };

        var chosen = await DeleteBackupDialog.ShowAsync(DialogService, L, BotName, backup.Name, stored);
        if (chosen == BackupLocations.None)
        {
            return;
        }

        _workingBackup = true;
        try
        {
            var result = await Catalog.Delete(BotName, backup.Name, chosen, await GetUserName());
            var remains = false;
            if (result.Server == BackupDeleteOutcome.Failed)
            {
                remains = true;
                Snackbar.Add(
                    L["Backups.Delete.RemainsOnServer", L[$"BackupFailure.{result.ServerFailure ?? BackupOperationFailure.Unexpected}"]],
                    Severity.Warning);
            }

            if (result.Cloud == BackupDeleteOutcome.Failed)
            {
                remains = true;
                Snackbar.Add(
                    L["Backups.Delete.RemainsInCloud", L[$"BackupFailure.{result.CloudFailure ?? BackupOperationFailure.Unexpected}"]],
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
            Snackbar.Add(L["Backups.Delete.Error", ex.Message], Severity.Error);
        }
        finally
        {
            _workingBackup = false;
        }
    }

    protected async Task RestoreBackup(string fileName)
    {
        var dialog = await DialogService.ShowMessageBoxAsync(
            L["Backups.Restore.Title"],
            L["Backups.Restore.Confirm", fileName],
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
            var result = await BackupService.RestoreBackup(fileName, BotName);
            var message = result.IsSuccess
                ? GetResultMessage(result, L["Backups.Restore.Done"], L["Backups.Restore.Failed"])
                : GetBackupFailureMessage(result, L["Backups.Restore.Failed"]);
            Snackbar.Add(message, result.IsSuccess ? Severity.Success : Severity.Error);
            await LoadBackups(true);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to restore backup");
            Snackbar.Add(L["Backups.Restore.Error", ex.Message], Severity.Error);
        }
        finally
        {
            _workingBackup = false;
        }
    }

    protected async Task DownloadBackup(string fileName)
    {
        var filePath = await LocalBackupService.GetBackupPath(fileName, BotName);

        if (string.IsNullOrWhiteSpace(filePath))
        {
            Snackbar.Add(L["Backups.NotFound"], Severity.Error);
            return;
        }

        using var reader = File.OpenRead(filePath);
        using var streamRef = new DotNetStreamReference(stream: reader);

        await JSRuntime.InvokeAsync<object>("downloadFileFromStream", [fileName, streamRef]);
    }

    /// <summary>
    /// Asks for confirmation naming the SFTP server, then downloads the "SFTP only" backup
    /// <paramref name="fileName"/> to the server and restores it as the signed-in administrator.
    /// </summary>
    protected async Task RestoreFromCloud(string fileName)
    {
        var dialog = await DialogService.ShowMessageBoxAsync(
            L["Backups.Restore.Title"],
            L["Backups.Restore.ConfirmCloud", fileName],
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
            var result = await BackupService.RestoreFromCloud(fileName, BotName, await GetUserName());
            var message = result.IsSuccess
                ? GetResultMessage(result, L["Backups.Restore.Done"], L["Backups.Restore.Failed"])
                : GetBackupFailureMessage(result, L["Backups.Restore.Failed"]);
            Snackbar.Add(message, result.IsSuccess ? Severity.Success : Severity.Error);
            await LoadBackups(true);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to restore backup from the SFTP server");
            Snackbar.Add(L["Backups.Restore.Error", ex.Message], Severity.Error);
        }
        finally
        {
            _workingBackup = false;
        }
    }

    /// <summary>
    /// Downloads the "SFTP only" backup <paramref name="fileName"/> to the server as the signed-in
    /// administrator, then sends it to the browser. The archive stays on the server.
    /// </summary>
    protected async Task DownloadFromCloud(string fileName)
    {
        _workingBackup = true;
        try
        {
            var result = await Catalog.DownloadFromCloud(BotName, fileName, await GetUserName());
            if (result.IsFailed)
            {
                Snackbar.Add(GetBackupFailureMessage(result, L["BackupFailure.Unexpected"]), Severity.Error);
                return;
            }

            await using (var reader = File.OpenRead(result.Value))
            using (var streamRef = new DotNetStreamReference(stream: reader))
            {
                await JSRuntime.InvokeAsync<object>("downloadFileFromStream", [fileName, streamRef]);
            }

            await LoadBackups(true);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to download backup from the SFTP server");
            Snackbar.Add(L["Backups.Download.Error", ex.Message], Severity.Error);
        }
        finally
        {
            _workingBackup = false;
        }
    }

    /// <summary>
    /// The localized <see cref="BackupOperationFailure"/> text of the failed <paramref name="result"/>, or
    /// <paramref name="fallback"/> when it names no reason.
    /// </summary>
    private string GetBackupFailureMessage(FluentResults.ResultBase result, string fallback) =>
        GetFailureMessage<BackupOperationFailure>(result, "BackupFailure", fallback);

    private async Task<string> GetUserName()
    {
        var authenticationState = await AuthenticationStateProvider.GetAuthenticationStateAsync();
        return authenticationState.User.Identity?.Name ?? string.Empty;
    }

    /// <summary>
    /// The "Stored in" text of <paramref name="backup"/>, with the failure reason for a failed copy.
    /// </summary>
    private string LocationText(BackupEntry backup) => backup.Location switch
    {
        BackupLocation.ServerAndCloud => L["Backups.Location.ServerAndCloud"],
        BackupLocation.ServerOnly => L["Backups.Location.ServerOnly"],
        BackupLocation.Copying => L["Backups.Location.Copying"],
        BackupLocation.CopyFailed => L["Backups.Location.CopyFailed",
            backup.FailureReason is { } reason ? L[$"BackupFailure.{reason}"] : L["BackupFailure.Unexpected"]],
        BackupLocation.CloudOnly => L["Backups.Location.CloudOnly"],
        _ => backup.Location.ToString()
    };

    /// <summary>
    /// A backup table row with its 1-based position in the list.
    /// </summary>
    protected sealed record BackupRow(int Number, BackupEntry Backup);
}