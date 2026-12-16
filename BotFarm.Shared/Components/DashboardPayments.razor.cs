using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;

namespace BotFarm.Shared.Components;

/// <summary>
/// Shows the selected bot's Star balance, whether it accepts donations and whether it offers payment support, and opens
/// <see cref="PaymentSettingsDialog"/> to change its payment settings.
/// </summary>
/// <remarks>
/// When the settings cannot be read the card offers no Edit button, so a save never overwrites settings it could not
/// read. The payments service has already logged the read failure. The balance loads on its own, so the rest of the
/// card does not wait for Telegram.
/// </remarks>
public partial class DashboardPayments : DashboardComponentBase
{
    private bool _loading = true;
    private bool _balanceLoading;
    private StarBalanceResult? _balance;

    [Inject] protected IPaymentsService PaymentsService { get; set; } = default!;
    [Inject] protected IStringLocalizer<DashboardPayments> L { get; set; } = default!;

    /// <inheritdoc />
    protected override IStringLocalizer Localizer => L;

    /// <summary>
    /// The bot's payment settings, or <see langword="null"/> while they are loading or could not be read.
    /// </summary>
    protected PaymentSettings? Settings { get; private set; }

    protected override Task OnInitializedAsync()
    {
        _ = LoadBalanceAsync();
        return LoadAsync();
    }

    /// <summary>
    /// Reads the bot's payment settings.
    /// </summary>
    protected async Task LoadAsync()
    {
        _loading = true;
        Settings = null;
        try
        {
            Settings = await PaymentsService.GetSettingsAsync(BotName);
        }
        catch (PersistenceException)
        {
            // The service logged the failure; the card shows that the settings could not be loaded.
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>
    /// Reads the bot's Star balance from Telegram. The previous balance stays shown while it loads.
    /// </summary>
    protected async Task LoadBalanceAsync()
    {
        _balanceLoading = true;
        try
        {
            _balance = await PaymentsService.GetStarBalanceAsync(BotName);
        }
        finally
        {
            _balanceLoading = false;
        }

        StateHasChanged();
    }

    /// <summary>
    /// Reads the settings again and opens the edit dialog for them, so a save never overwrites a change made since the
    /// card loaded. When they cannot be read the card shows that instead.
    /// </summary>
    protected async Task OpenDialog()
    {
        await LoadAsync();
        if (Settings is not { } settings)
        {
            return;
        }

        if (await PaymentSettingsDialog.ShowAsync(DialogService, L, BotName, settings))
        {
            await LoadAsync();
        }
    }
}
