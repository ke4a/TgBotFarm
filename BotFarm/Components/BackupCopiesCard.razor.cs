using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace BotFarm.Components;

/// <summary>
/// Shows whether backups are copied to the SFTP server: when not set up, the missing setting and where setup is
/// described; when set up, the target and the latest copy outcomes, with an action that checks the connection as the
/// signed-in administrator. Both retention limits are always shown.
/// </summary>
public partial class BackupCopiesCard
{
    private const string TimeFormat = "dd MMM yyyy HH:mm:ss";

    private CloudStorageView? _view;
    private bool _loading;
    private bool _checking;

    /// <summary>
    /// The time zone times are shown in, cascaded by <see cref="MainLayout"/>.
    /// </summary>
    [CascadingParameter] private DisplayTimeZone DisplayTimeZone { get; set; } = DisplayTimeZone.ServerLocal;

    [Inject] private ICloudStorageStatusService StatusService { get; set; } = default!;
    [Inject] private BackupRetention Retention { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthenticationStateProvider { get; set; } = default!;
    [Inject] private ILogger<BackupCopiesCard> Logger { get; set; } = default!;
    [Inject] private IStringLocalizer<BackupCopiesCard> L { get; set; } = default!;
    [Inject] private IStringLocalizer<SharedResources> SharedL { get; set; } = default!;

    private LocalizedString StatusText => _view?.Availability == CloudStorageAvailability.Configured
        ? L["BackupCopies.Status.Configured"]
        : L["BackupCopies.Status.NotConfigured"];

    protected override Task OnInitializedAsync() => LoadView();

    /// <summary>
    /// Reads the status of backup copies. If it can't be read, the card says so and still shows the retention limits.
    /// </summary>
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

    /// <summary>
    /// Checks the connection as the signed-in administrator, reports the outcome and reloads the status.
    /// </summary>
    private async Task CheckConnection()
    {
        _checking = true;
        try
        {
            var authenticationState = await AuthenticationStateProvider.GetAuthenticationStateAsync();
            var result = await StatusService.CheckConnection(authenticationState.User.Identity?.Name ?? string.Empty);
            if (result.IsSuccess)
            {
                Snackbar.Add(L["BackupCopies.CheckConnection.Succeeded"], Severity.Success);
            }
            else if (result.Errors.OfType<ReasonError<BackupOperationFailure>>().FirstOrDefault() is { } error)
            {
                Snackbar.Add(
                    L["BackupCopies.CheckConnection.Failed", SharedL[$"BackupFailure.{error.Reason}"]],
                    Severity.Error);
            }
            else
            {
                Snackbar.Add(L["BackupCopies.CheckConnection.Error"], Severity.Error);
            }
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
