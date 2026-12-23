using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Shared.Utilities;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using MudBlazor;

namespace BotFarm.Shared.Components;

/// <summary>
/// On/off switch for one bot, with its applying state and a retryable problem message.
/// </summary>
/// <remarks>
/// The parent owns the bot's status and must reload it whenever <see cref="OnStatusChanged"/> fires.
/// </remarks>
public partial class BotEnabledControl : ComponentBase
{
    private bool _working;
    private string? _actionError;

    [Inject] protected IBotControlService BotControlService { get; set; } = default!;
    [Inject] protected IBotSettingsService SettingsService { get; set; } = default!;
    [Inject] protected IDialogService DialogService { get; set; } = default!;
    [Inject] protected ISnackbar Snackbar { get; set; } = default!;
    [Inject] protected IAdminHistory History { get; set; } = default!;
    [Inject] protected AuthenticationStateProvider AuthenticationStateProvider { get; set; } = default!;
    [Inject] protected ILogger<BotEnabledControl> Logger { get; set; } = default!;
    [Inject] protected IStringLocalizer<BotEnabledControl> L { get; set; } = default!;

    /// <summary>The bot's current runtime status.</summary>
    [Parameter, EditorRequired]
    public BotRuntimeStatus Status { get; set; } = default!;

    /// <summary>Shown on the left of the switch, such as the bot's name.</summary>
    [Parameter]
    public RenderFragment? Label { get; set; }

    [Parameter]
    public string? Class { get; set; }

    /// <summary>
    /// Fires once a command has started (<c>false</c>) and again when it has finished (<c>true</c>),
    /// so the parent can reload the status.
    /// </summary>
    [Parameter]
    public EventCallback<bool> OnStatusChanged { get; set; }

    /// <summary>
    /// Fires after settings saved from this control's settings dialog, so the page can reload what shows them.
    /// </summary>
    [Parameter]
    public EventCallback OnSettingsSaved { get; set; }

    protected override void OnParametersSet()
    {
        // A command error stays until the reloaded status shows the bot's state is known again.
        if (_actionError is not null && !_working && Status.Status != BotRuntimeState.Unknown)
        {
            _actionError = null;
        }
    }

    protected bool IsSwitchDisabled =>
        _working
        || Status.Status is BotRuntimeState.Unknown
            or BotRuntimeState.Pending
            or BotRuntimeState.Error
            or BotRuntimeState.NotConfigured
        || Status.DesiredEnabled is null;

    /// <summary>
    /// Opens the bot's settings dialog; after a save the status is reloaded, since the bot may now be configured.
    /// </summary>
    protected async Task OpenSettings()
    {
        if (!await BotSettingsDialog.ShowAsync(DialogService, SettingsService, L, Status.BotName))
        {
            return;
        }

        await OnStatusChanged.InvokeAsync(true);
        await OnSettingsSaved.InvokeAsync();
    }

    protected bool IsApplying =>
        Status.Status == BotRuntimeState.Pending
        || (_working && _actionError is null && Status.Status == BotRuntimeState.Applied);

    protected string? ProblemMessage
    {
        get
        {
            if (_actionError is not null)
            {
                return _actionError;
            }

            return Status.Status switch
            {
                BotRuntimeState.Unknown when Status.DesiredEnabled is not null =>
                    L["BotControl.Problem.Unconfirmed"].Value,
                BotRuntimeState.Unknown =>
                    L["BotControl.Problem.Unknown"].Value,
                BotRuntimeState.Error =>
                    L["BotControl.Problem.ApplyFailed"].Value,
                _ => null
            };
        }
    }

    protected Task SetEnabled(bool enabled) =>
        RunAsync(
            enabled ? AdminActions.BotEnable : AdminActions.BotDisable,
            () => BotControlService.SetEnabledAsync(Status.BotName, enabled),
            "BotControl.Problem.SaveFailed");

    protected Task Retry() =>
        RunAsync(
            AdminActions.BotRetry,
            () => BotControlService.RetryAsync(Status.BotName),
            "BotControl.Problem.LoadFailed");

    private async Task RunAsync(
        string historyAction,
        Func<Task<BotRuntimeStatus>> action,
        string failureMessageKey)
    {
        if (_working)
        {
            return;
        }

        var botName = Status.BotName;
        _working = true;
        _actionError = null;
        var entry = new AdminHistoryEntry
        {
            Administrator = await AuthenticationStateProvider.GetUserNameAsync(),
            BotName = botName,
            Action = historyAction,
            Result = AdminHistoryResult.Done
        };
        BotRuntimeStatus? reached = null;
        Exception? failure = null;
        try
        {
            StateHasChanged();
            var pendingAction = action();
            await OnStatusChanged.InvokeAsync(false);
            reached = await pendingAction;
        }
        catch (BotControlBusyException)
        {
            Snackbar.Add(L["Common.BotBusy"], Severity.Info);
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "Bot state operation failed for {BotName}.", botName);
            _actionError = L[failureMessageKey];
            failure = exception;
        }
        finally
        {
            _working = false;
            // Started before the parent reloads, which can wait on Telegram, and awaited after it, so a slow history
            // does not keep the switch busy.
            var recording = failure is not null ? History.RecordFailureAsync(entry, failure)
                : reached is not null ? RecordReachedStateAsync(entry, reached.Status)
                : Task.CompletedTask;
            try
            {
                await OnStatusChanged.InvokeAsync(true);
                StateHasChanged();
            }
            finally
            {
                await recording;
            }
        }
    }

    private Task RecordReachedStateAsync(AdminHistoryEntry entry, BotRuntimeState state) => state switch
    {
        // Only a retry ends here: the bot turned out to have no usable settings.
        BotRuntimeState.NotConfigured => Task.CompletedTask,
        BotRuntimeState.Error or BotRuntimeState.Unknown => History.RecordAsync(entry with
        {
            Result = entry.Action == AdminActions.BotRetry ? AdminHistoryResult.Failed : AdminHistoryResult.Partial,
            Reason = AdminActions.Reasons.NotApplied
        }),
        _ => History.RecordAsync(entry)
    };
}
