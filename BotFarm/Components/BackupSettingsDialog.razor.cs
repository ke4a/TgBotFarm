using BotFarm.Core.Abstractions;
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
/// Edits the backup schedule and retention and the SFTP connection, each in its own section with its own save and
/// reset.
/// </summary>
/// <remarks>
/// A save sends a section's edited copy whole and stops at the first section that is not accepted. The dialog result
/// is <see langword="true"/> when something was saved or reset, so the card that opened it reads the settings again.
/// </remarks>
public partial class BackupSettingsDialog : ComponentBase
{
    private static readonly DialogOptions DialogOptions = new()
    {
        MaxWidth = MaxWidth.Small,
        FullWidth = true,
        CloseButton = true,
        CloseOnEscapeKey = true,
        BackdropClick = false,
    };

    private static readonly Lazy<string[]> TimeZoneIds = new(() => TimeZoneInfo.GetSystemTimeZones()
        .Select(zone => zone.Id)
        .Append(TimeZoneInfo.Utc.Id)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Order(StringComparer.OrdinalIgnoreCase)
        .ToArray());

    private BackupSettingsDocument _backups = new();
    private BackupSettingsDocument _loadedBackups = new();
    private SftpSettingsDocument _sftp = new();
    private SftpSettingsDocument _loadedSftp = new();
    private SecretChange _password;
    private SecretChange _privateKey;
    private SecretChange _privateKeyPassphrase;
    private HashSet<AppSettingsGroup> _invalid = [];
    private bool _loaded;
    private bool _busy;
    private HashSet<AppSettingsGroup> _conflicts = [];
    private bool _partiallySaved;
    private bool _changed;
    private int _generation;
    private int _scheduleGeneration;
    private int _sftpGeneration;
    private Dictionary<string, (AppSettingsGroup Group, string Message)> _fieldErrors = [];
    private List<(AppSettingsGroup Group, string Message)> _problems = [];

    [CascadingParameter]
    private IMudDialogInstance MudDialog { get; set; } = default!;

    /// <summary>
    /// The time zone the time of the last save is shown in.
    /// </summary>
    [Parameter]
    public DisplayTimeZone DisplayTimeZone { get; set; } = DisplayTimeZone.ServerLocal;

    [Inject] private IAppSettingsService SettingsService { get; set; } = default!;
    [Inject] private IDialogService DialogService { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthenticationStateProvider { get; set; } = default!;
    [Inject] private ILogger<BackupSettingsDialog> Logger { get; set; } = default!;
    [Inject] private IStringLocalizer<BackupSettingsDialog> L { get; set; } = default!;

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
        var parameters = new DialogParameters<BackupSettingsDialog>
        {
            { x => x.DisplayTimeZone, displayTimeZone },
        };

        var dialog = await dialogService.ShowAsync<BackupSettingsDialog>(
            localizer["BackupSettings.Title"],
            parameters,
            DialogOptions);
        var result = await dialog.Result;
        return result is { Canceled: false } || dialog.Dialog is BackupSettingsDialog { _changed: true };
    }

    protected override void OnInitialized()
    {
        Load(SettingsService.GetSettings(AppSettingsGroup.Backups));
        Load(SettingsService.GetSettings(AppSettingsGroup.Sftp));
    }

    private void Load(AppSettingsDocument settings)
    {
        _loaded = SettingsService.IsLoaded;
        if (SettingsService.IsInvalid(settings.Group))
        {
            _invalid.Add(settings.Group);
        }
        else
        {
            _invalid.Remove(settings.Group);
        }

        if (settings is SftpSettingsDocument sftp)
        {
            _sftp = _loadedSftp = sftp;
            _sftpGeneration = ++_generation;
            _password = _privateKey = _privateKeyPassphrase = SecretChange.Keep;
        }
        else
        {
            _backups = _loadedBackups = (BackupSettingsDocument)settings;
            _scheduleGeneration = ++_generation;
        }
    }

    private bool HasError(string field) => _fieldErrors.ContainsKey(field);

    private string? ErrorText(string field) =>
        _fieldErrors.TryGetValue(field, out var error) ? error.Message : null;

    private void Cancel() => MudDialog.Cancel();

    private async Task Save()
    {
        if (Locked)
        {
            return;
        }

        if (_backups.NightlyBackupEnabled == false && _loadedBackups.NightlyBackupEnabled != false
            && !await ConfirmTurnOff())
        {
            return;
        }

        var secrets = new SftpSecretChanges(_password, _privateKey, _privateKeyPassphrase);
        var saveConnection = _sftp != _loadedSftp || secrets != new SftpSecretChanges();
        var saveSchedule = _backups != _loadedBackups || !saveConnection;
        await Apply(
            async userName =>
            {
                if (saveSchedule)
                {
                    if (!await Run(AppSettingsGroup.Backups, () => SettingsService.SaveAsync(_backups, userName)))
                    {
                        return false;
                    }

                    _partiallySaved = saveConnection;
                }

                if (!saveConnection)
                {
                    return true;
                }

                var saved = await Run(AppSettingsGroup.Sftp, () => SettingsService.SaveAsync(_sftp, userName, secrets));
                _partiallySaved = _partiallySaved && !saved;
                return saved;
            },
            L["Settings.Saved"],
            closeWhenSaved: true,
            section: null);
    }

    private async Task ConfirmReset(AppSettingsGroup group)
    {
        if (Locked)
        {
            return;
        }

        var message = group == AppSettingsGroup.Sftp
            ? L["BackupSettings.Reset.Sftp.Message"]
            : L["BackupSettings.Reset.Schedule.Message"];
        var confirmed = await DialogService.ShowMessageBoxAsync(
            L["Settings.Reset.Title"],
            message,
            yesText: L["Settings.Reset.Confirm"],
            noText: L["Common.Cancel"],
            options: new DialogOptions { CloseButton = true, MaxWidth = MaxWidth.Small });
        if (confirmed != true)
        {
            return;
        }

        var version = group == AppSettingsGroup.Sftp ? _loadedSftp.Version : _loadedBackups.Version;
        await Apply(
            userName => Run(group, () => SettingsService.ResetAsync(group, version, userName)),
            L["Settings.Reset.Done"],
            closeWhenSaved: false,
            section: group);
    }

    private async Task<bool> ConfirmTurnOff() =>
        await DialogService.ShowMessageBoxAsync(
            L["BackupSettings.Off.Title"],
            L["BackupSettings.Off.Message"],
            yesText: L["BackupSettings.Off.Confirm"],
            noText: L["Common.Cancel"],
            options: new DialogOptions { CloseButton = true, MaxWidth = MaxWidth.Small }) == true;

    /// <summary>
    /// Runs a save or reset as the signed-in administrator and, when <paramref name="request"/> reports success, says
    /// so and closes the dialog if <paramref name="closeWhenSaved"/> is set. The messages of an earlier request are
    /// cleared for <paramref name="section"/>, or for both sections when it is <see langword="null"/>.
    /// </summary>
    private async Task Apply(Func<string, Task<bool>> request, string successMessage, bool closeWhenSaved, AppSettingsGroup? section)
    {
        _busy = true;
        _conflicts = section is null ? [] : _conflicts.Where(group => group != section).ToHashSet();
        _partiallySaved = _partiallySaved && section == AppSettingsGroup.Backups;
        _problems = _problems.Where(problem => section is not null && problem.Group != section).ToList();
        _fieldErrors = _fieldErrors
            .Where(error => section is not null && error.Value.Group != section)
            .ToDictionary(error => error.Key, error => error.Value);
        try
        {
            var userName = await AuthenticationStateProvider.GetUserNameAsync();
            if (await request(userName))
            {
                Snackbar.Add(successMessage, Severity.Success);
                if (closeWhenSaved)
                {
                    MudDialog.Close(DialogResult.Ok(true));
                }
            }
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>
    /// Shows the outcome of a save or reset of <paramref name="group"/>: a success reloads the group's fields, a
    /// rejection shows its reasons under the fields, and a conflict reloads the current settings.
    /// </summary>
    /// <returns><see langword="true"/> when the settings were stored.</returns>
    private async Task<bool> Run(AppSettingsGroup group, Func<Task<AppSettingsSaveResult>> request)
    {
        try
        {
            switch (await request())
            {
                case AppSettingsSaveResult.Saved saved:
                    Load(saved.Settings);
                    _changed = true;
                    return true;
                case AppSettingsSaveResult.Invalid invalid:
                    ShowFailures(group, invalid.Failures);
                    return false;
                case AppSettingsSaveResult.Conflict conflict:
                    Load(conflict.Settings);
                    _conflicts.Add(group);
                    return false;
                case AppSettingsSaveResult.NotLoaded:
                    _loaded = false;
                    return false;
                default:
                    ShowFailed(group);
                    return false;
            }
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Changing the backup settings failed.");
            ShowFailed(group);
            return false;
        }
    }

    /// <summary>
    /// Says the change could not be stored, unless the schedule was saved before the connection failed, which the
    /// partial-save line already reports.
    /// </summary>
    private void ShowFailed(AppSettingsGroup group)
    {
        if (!_partiallySaved || group != AppSettingsGroup.Sftp)
        {
            _problems.Add((group, L["Settings.Failed"].Value));
        }
    }

    private void ShowFailures(AppSettingsGroup group, IReadOnlyList<AppSettingsFieldFailure> failures)
    {
        foreach (var failure in failures)
        {
            if (FieldMessage(failure.Field) is { } message)
            {
                _fieldErrors.TryAdd(failure.Field, (group, message));
            }
        }
    }

    private string? FieldMessage(string field) => field switch
    {
        nameof(BackupSettingsDocument.BackupTime) => L["BackupSettings.BackupTime.Invalid"].Value,
        nameof(BackupSettingsDocument.TimeZone) => L["BackupSettings.TimeZone.Invalid"].Value,
        nameof(BackupSettingsDocument.KeepOnServer) or nameof(BackupSettingsDocument.KeepRemote) =>
            L["BackupSettings.Keep.Invalid", BackupRetentionOptions.MinimumKeep, BackupRetentionOptions.MaximumKeep].Value,
        nameof(SftpSettingsDocument.Port) => L["BackupSettings.Sftp.Port.Invalid"].Value,
        nameof(SftpSettingsDocument.UserName) => L["BackupSettings.Sftp.UserName.Required"].Value,
        nameof(SftpSettingsDocument.HostKeyFingerprint) => string.IsNullOrWhiteSpace(_sftp.HostKeyFingerprint)
            ? L["BackupSettings.Sftp.HostKeyFingerprint.Required"].Value
            : L["BackupSettings.Sftp.HostKeyFingerprint.Invalid"].Value,
        nameof(SftpSecretChanges.Password) => L["BackupSettings.Sftp.SignIn.Required"].Value,
        nameof(SftpSecretChanges.PrivateKey) => L["BackupSettings.Sftp.PrivateKey.Invalid"].Value,
        _ => null
    };

    // The system's spelling of the time zone ID that equals the text ignoring case; the text itself when none does.
    private static string? MatchTimeZoneId(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        var trimmed = text.Trim();
        return TimeZoneIds.Value.FirstOrDefault(id => string.Equals(id, trimmed, StringComparison.OrdinalIgnoreCase))
               ?? text;
    }

    private static Task<IEnumerable<string>> SearchTimeZones(string? text, CancellationToken cancellationToken)
    {
        var matches = string.IsNullOrWhiteSpace(text)
            ? TimeZoneIds.Value
            : TimeZoneIds.Value.Where(id => id.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(matches);
    }
}
