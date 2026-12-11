using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Shared;
using BotFarm.Shared.Utilities;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace BotFarm.Components;

/// <summary>
/// Shows whether backups are copied to the SFTP server, the nightly backup schedule and the retention limits. A pencil
/// button opens the dialog that edits them and the SFTP connection.
/// </summary>
public partial class BackupCopiesCard
{
    private RemoteStorageView? _view;
    private bool _loading;
    private bool _checking;

    /// <summary>
    /// The time zone times are shown in, cascaded by <see cref="MainLayout"/>.
    /// </summary>
    [CascadingParameter] private DisplayTimeZone DisplayTimeZone { get; set; } = DisplayTimeZone.ServerLocal;

    [Inject] private IRemoteStorageStatusService StatusService { get; set; } = default!;
    [Inject] private BackupRetention Retention { get; set; } = default!;
    [Inject] private IAppSettingsService SettingsService { get; set; } = default!;
    [Inject] private IDialogService DialogService { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthenticationStateProvider { get; set; } = default!;
    [Inject] private ILogger<BackupCopiesCard> Logger { get; set; } = default!;
    [Inject] private IStringLocalizer<BackupCopiesCard> L { get; set; } = default!;
    [Inject] private IStringLocalizer<SharedResources> SharedL { get; set; } = default!;

    private BackupSettingsDocument Schedule =>
        (BackupSettingsDocument)SettingsService.GetSettings(AppSettingsGroup.Backups);

    private LocalizedString StatusText => _view?.Setup.IsConfigured == true
        ? L["BackupCopies.Status.Configured"]
        : L["BackupCopies.Status.NotConfigured"];

    protected override Task OnInitializedAsync() => LoadView();

    private async Task LoadView()
    {
        _loading = true;
        try
        {
            _view = await StatusService.GetView();
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "Backup copy status could not be loaded.");
            _view = null;
        }
        finally
        {
            _loading = false;
        }
    }

    private string MissingSettingName(string? setting) => setting switch
    {
        nameof(SftpOptions.Host) => L["BackupCopies.Missing.Host"],
        nameof(SftpOptions.UserName) => L["BackupCopies.Missing.UserName"],
        SftpOptions.PasswordOrPrivateKeySetting => L["BackupCopies.Missing.PasswordOrPrivateKey"],
        nameof(SftpOptions.HostKeyFingerprint) => L["BackupCopies.Missing.HostKeyFingerprint"],
        _ => setting ?? string.Empty
    };

    private async Task EditSettings()
    {
        if (await BackupSettingsDialog.ShowAsync(DialogService, L, DisplayTimeZone))
        {
            await LoadView();
        }
    }

    private async Task CheckConnection()
    {
        _checking = true;
        try
        {
            await StatusService.CheckConnection(await AuthenticationStateProvider.GetUserNameAsync());
            Snackbar.Add(L["BackupCopies.CheckConnection.Succeeded"], Severity.Success);
        }
        catch (BackupException exception)
        {
            var reason = SharedL.ReasonText(exception.Reason);
            Snackbar.Add(L["BackupCopies.CheckConnection.Failed", reason], Severity.Error);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "The connection to the backup copy storage could not be checked.");
            Snackbar.Add(L["BackupCopies.CheckConnection.Error"], Severity.Error);
        }
        finally
        {
            _checking = false;
        }

        await LoadView();
    }
}
