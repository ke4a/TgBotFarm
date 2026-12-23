using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Shared.Utilities;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using MudBlazor;
using Telegram.Bot.Types;

namespace BotFarm.Shared.Components;

/// <summary>
/// Shows the selected bot's Telegram webhook registration and delivery health, and lets the operator discard queued
/// updates.
/// </summary>
public partial class DashboardWebhook : DashboardComponentBase, IDisposable
{
    private readonly CancellationTokenSource _disposal = new();
    private bool _pollingStatus;
    private WebhookInfo? _info;
    private BotRuntimeStatus? _status;
    private bool _loading;
    private bool _dropping;
    private bool _notConfigured;

    [Inject] protected IBotControlService BotControlService { get; set; } = default!;
    [Inject] protected IAdminHistory History { get; set; } = default!;
    [Inject] protected AuthenticationStateProvider AuthenticationStateProvider { get; set; } = default!;
    [Inject] protected ILogger<DashboardWebhook> Logger { get; set; } = default!;
    [Inject] protected IStringLocalizer<DashboardWebhook> L { get; set; } = default!;

    /// <summary>
    /// Fires after settings saved from the card's on/off control, so the page can reload what shows them.
    /// </summary>
    [Parameter]
    public EventCallback OnSettingsSaved { get; set; }

    /// <inheritdoc />
    protected override IStringLocalizer Localizer => L;

    protected bool CanDropPendingUpdates =>
        _info is { PendingUpdateCount: > 0 }
        && !_dropping
        && !_loading
        && _status?.Status != BotRuntimeState.Pending;

    protected override Task OnInitializedAsync() => Refresh();

    protected Task Refresh()
    {
        LoadStatus();
        return LoadWebhookInfo();
    }

    /// <summary>
    /// How often the bot's status is read again while its state is still being applied.
    /// </summary>
    protected virtual TimeSpan PendingStatusPollInterval => TimeSpan.FromSeconds(3);

    // A pending status is read again until it settles, so the card needs no manual refresh.
    private void LoadStatus()
    {
        ReadStatus();
        _ = PollPendingStatusAsync();
    }

    private void ReadStatus()
    {
        _status = BotControlService.GetStatuses().FirstOrDefault(status => status.BotName == BotName);
    }

    private async Task PollPendingStatusAsync()
    {
        if (_pollingStatus || _disposal.IsCancellationRequested)
        {
            return;
        }

        _pollingStatus = true;
        try
        {
            while (_status?.Status == BotRuntimeState.Pending)
            {
                await Task.Delay(PendingStatusPollInterval, _disposal.Token);
                if (_status?.Status != BotRuntimeState.Pending)
                {
                    // A finished command already reloaded the status and the webhook info.
                    return;
                }

                ReadStatus();
                if (_status?.Status != BotRuntimeState.Pending)
                {
                    // Applying the state registers or removes the webhook.
                    await LoadWebhookInfo();
                    StateHasChanged();
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // The card was removed, so there is nothing to keep up to date.
        }
        finally
        {
            _pollingStatus = false;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposal.Cancel();
        _disposal.Dispose();
        GC.SuppressFinalize(this);
    }

    // Turning the bot on or off registers or removes its webhook, so the webhook info is stale afterwards.
    private async Task HandleStatusChanged(bool commandFinished)
    {
        LoadStatus();
        if (commandFinished)
        {
            await LoadWebhookInfo();
        }
    }

    /// <summary>
    /// Reads the webhook info from Telegram.
    /// </summary>
    protected async Task LoadWebhookInfo()
    {
        _loading = true;
        _notConfigured = false;
        try
        {
            _info = await BotControlService.GetWebhookInfoAsync(BotName);
        }
        catch (BotNotConfiguredException)
        {
            _notConfigured = true;
            _info = null;
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "Webhook info could not be loaded for {BotName}.", BotName);
            _info = null;
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task ConfirmDropPendingUpdates()
    {
        var pendingCount = _info?.PendingUpdateCount ?? 0;
        var confirmed = await DialogService.ShowMessageBoxAsync(
            L["Webhook.Drop.Title"],
            L["Webhook.Drop.Confirm", pendingCount, BotName],
            yesText: L["Webhook.Drop.Yes"],
            noText: L["Common.Cancel"],
            options: new DialogOptions { CloseButton = true, MaxWidth = MaxWidth.Small });

        if (confirmed == true)
        {
            await DropPendingUpdates();
        }
    }

    protected async Task DropPendingUpdates()
    {
        if (_dropping)
        {
            return;
        }

        _dropping = true;
        var entry = new AdminHistoryEntry
        {
            Administrator = await AuthenticationStateProvider.GetUserNameAsync(),
            BotName = BotName,
            Action = AdminActions.BotDropUpdates,
            Result = AdminHistoryResult.Done
        };
        try
        {
            await BotControlService.DropPendingUpdatesAsync(BotName);
            Snackbar.Add(L["Webhook.Drop.Done"], Severity.Success);
            await History.RecordAsync(entry);
        }
        catch (BotControlBusyException)
        {
            Snackbar.Add(L["Common.BotBusy"], Severity.Info);
        }
        catch (BotNotConfiguredException)
        {
            Snackbar.Add(L["Common.NotConfigured"], Severity.Warning);
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "Dropping pending updates failed for {BotName}.", BotName);
            Snackbar.Add(L["Webhook.Drop.Error"], Severity.Error);
            await History.RecordFailureAsync(entry, exception);
        }
        finally
        {
            await LoadWebhookInfo();
            _dropping = false;
        }
    }
}
