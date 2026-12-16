using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Shared.Utilities;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;

namespace BotFarm.Shared.Components;

/// <summary>
/// Shows whether the selected bot accepts donations and with which amounts, its payment support and its terms, and
/// opens <see cref="PaymentSettingsDialog"/> to change them.
/// </summary>
/// <remarks>
/// When the settings cannot be read the card offers no Edit button, so a save never overwrites settings it could not
/// read. The payments service has already logged the read failure.
/// </remarks>
public partial class DashboardPayments : DashboardComponentBase
{
    private bool _loading = true;

    [Inject] protected IPaymentsService PaymentsService { get; set; } = default!;
    [Inject] protected IStringLocalizer<DashboardPayments> L { get; set; } = default!;

    /// <inheritdoc />
    protected override IStringLocalizer Localizer => L;

    /// <summary>
    /// The bot's payment settings, or <see langword="null"/> while they are loading or could not be read.
    /// </summary>
    protected PaymentSettings? Settings { get; private set; }

    protected override Task OnInitializedAsync() => LoadAsync();

    // The default entry first, then the languages by code.
    private string TermsSummary(PaymentSettings settings) => settings.Terms.Count == 0
        ? L["Payments.Terms.None"]
        : string.Join(", ", settings.Terms.Keys
            .Order(StringComparer.Ordinal)
            .Select(code => code.Length == 0 ? L["Payments.Terms.Default"] : LanguageNames.Of(code)));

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
