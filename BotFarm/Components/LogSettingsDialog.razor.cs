using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Logging;
using BotFarm.Shared;
using BotFarm.Shared.Utilities;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace BotFarm.Components;

/// <summary>
/// Edits the minimum log level.
/// </summary>
/// <remarks>
/// The dialog edits a copy of the saved settings and sends it whole with the version it read. A successful save or
/// reset closes the dialog with a result of <see langword="true"/>.
/// </remarks>
public partial class LogSettingsDialog : ComponentBase
{
    private static readonly DialogOptions DialogOptions = new()
    {
        MaxWidth = MaxWidth.Small,
        FullWidth = true,
        CloseButton = true,
        CloseOnEscapeKey = true,
        BackdropClick = false,
    };

    private LoggingSettingsDocument _settings = new();
    private bool _invalid;
    private bool _loaded;
    private bool _busy;
    private bool _conflict;
    private bool _failed;
    private int _generation;

    [CascadingParameter]
    private IMudDialogInstance MudDialog { get; set; } = default!;

    /// <summary>
    /// The time zone the time of the last save is shown in.
    /// </summary>
    [Parameter]
    public DisplayTimeZone DisplayTimeZone { get; set; } = DisplayTimeZone.ServerLocal;

    [Inject] private IAppSettingsService SettingsService { get; set; } = default!;
    [Inject] private LogLevelController LogLevels { get; set; } = default!;
    [Inject] private IDialogService DialogService { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthenticationStateProvider { get; set; } = default!;
    [Inject] private ILogger<LogSettingsDialog> Logger { get; set; } = default!;
    [Inject] private IStringLocalizer<LogSettingsDialog> L { get; set; } = default!;

    private bool Locked => !_loaded || _busy;

    /// <summary>
    /// Opens the dialog.
    /// </summary>
    /// <param name="dialogService">Shows the dialog.</param>
    /// <param name="localizer">A localizer of the BotFarm texts, for the dialog title.</param>
    /// <param name="displayTimeZone">The time zone the time of the last save is shown in.</param>
    /// <returns><see langword="true"/> when the settings were saved or reset.</returns>
    public static async Task<bool> ShowAsync(
        IDialogService dialogService,
        IStringLocalizer localizer,
        DisplayTimeZone displayTimeZone)
    {
        var parameters = new DialogParameters<LogSettingsDialog> { { x => x.DisplayTimeZone, displayTimeZone } };
        var dialog = await dialogService.ShowAsync<LogSettingsDialog>(localizer["LogSettings.Title"], parameters, DialogOptions);
        return await dialog.Result is { Canceled: false };
    }

    protected override void OnInitialized() => Load((LoggingSettingsDocument)SettingsService.GetSettings(AppSettingsGroup.Logging));

    private void Load(LoggingSettingsDocument settings)
    {
        _settings = settings;
        _loaded = SettingsService.IsLoaded;
        _invalid = SettingsService.IsInvalid(AppSettingsGroup.Logging);
        _generation++;
    }

    private void Cancel() => MudDialog.Cancel();

    private Task Save() => Apply(userName => SettingsService.SaveAsync(_settings, userName), L["Settings.Saved"]);

    private async Task ConfirmReset()
    {
        var confirmed = await DialogService.ShowMessageBoxAsync(
            L["Settings.Reset.Title"],
            L["Settings.Reset.Message"],
            yesText: L["Settings.Reset.Confirm"],
            noText: L["Common.Cancel"],
            options: new DialogOptions { CloseButton = true, MaxWidth = MaxWidth.Small });
        if (confirmed == true)
        {
            await Apply(
                userName => SettingsService.ResetAsync(AppSettingsGroup.Logging, _settings.Version, userName),
                L["Settings.Reset.Done"]);
        }
    }

    /// <summary>
    /// Runs a save or reset as the signed-in administrator. A stored change closes the dialog, and a conflict reloads
    /// the current settings.
    /// </summary>
    private async Task Apply(Func<string, Task<AppSettingsSaveResult>> request, string successMessage)
    {
        _busy = true;
        _conflict = _failed = false;
        try
        {
            switch (await request(await AuthenticationStateProvider.GetUserNameAsync()))
            {
                case AppSettingsSaveResult.Saved:
                    Snackbar.Add(successMessage, Severity.Success);
                    MudDialog.Close(DialogResult.Ok(true));
                    break;
                case AppSettingsSaveResult.Conflict conflict:
                    Load((LoggingSettingsDocument)conflict.Settings);
                    _conflict = true;
                    break;
                case AppSettingsSaveResult.NotLoaded:
                    _loaded = false;
                    break;
                default:
                    _failed = true;
                    break;
            }
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Changing the log settings failed.");
            _failed = true;
        }
        finally
        {
            _busy = false;
        }
    }
}
