using BotFarm.Core.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace BotFarm.Shared.Components;

/// <summary>
/// Asks which of the places holding a backup to delete it from. Closes with the chosen <see cref="BackupLocations"/> as
/// its result.
/// </summary>
public partial class DeleteBackupDialog : ComponentBase
{
    private static readonly DialogOptions DialogOptions = new()
    {
        MaxWidth = MaxWidth.Small,
        CloseButton = true,
        CloseOnEscapeKey = true,
    };

    private bool _fromServer = true;
    private bool _fromRemote = true;

    [CascadingParameter]
    protected IMudDialogInstance MudDialog { get; set; } = default!;

    /// <summary>
    /// The name of the backup to delete.
    /// </summary>
    [Parameter, EditorRequired]
    public string BackupName { get; set; } = string.Empty;

    /// <summary>
    /// Where the backup is stored: the places offered for deleting.
    /// </summary>
    [Parameter, EditorRequired]
    public BackupLocations Stored { get; set; }

    [Inject] protected IStringLocalizer<DeleteBackupDialog> L { get; set; } = default!;

    /// <summary>
    /// Opens the dialog for the backup <paramref name="backupName"/>, stored in <paramref name="stored"/>.
    /// </summary>
    /// <returns>The places chosen, or <see cref="BackupLocations.None"/> when the dialog was cancelled.</returns>
    public static async Task<BackupLocations> ShowAsync(
        IDialogService dialogService,
        IStringLocalizer localizer,
        string backupName,
        BackupLocations stored)
    {
        var parameters = new DialogParameters<DeleteBackupDialog>
        {
            { x => x.BackupName, backupName },
            { x => x.Stored, stored },
        };

        var dialog = await dialogService.ShowAsync<DeleteBackupDialog>(
            localizer["Backups.Delete.Title"],
            parameters,
            DialogOptions);
        var result = await dialog.Result;
        return result is { Canceled: false, Data: BackupLocations chosen } ? chosen : BackupLocations.None;
    }

    private bool StoredInBothPlaces => Stored == (BackupLocations.Server | BackupLocations.Remote);

    private BackupLocations Chosen => StoredInBothPlaces
        ? (_fromServer ? BackupLocations.Server : BackupLocations.None) | (_fromRemote ? BackupLocations.Remote : BackupLocations.None)
        : Stored;

    private string ConfirmText => Stored == BackupLocations.Remote
        ? L["Backups.Delete.ConfirmRemote", BackupName]
        : L["Backups.Delete.ConfirmServer", BackupName];

    internal void Confirm()
    {
        if (Chosen == BackupLocations.None)
        {
            return;
        }

        MudDialog.Close(DialogResult.Ok(Chosen));
    }

    private void Cancel() => MudDialog.Cancel();
}
