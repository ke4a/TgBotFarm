using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Payments;
using BotFarm.Shared.Utilities;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using MudBlazor;

namespace BotFarm.Shared.Components;

/// <summary>
/// Edits a bot's donation settings and closes with <see langword="true"/> as its result once they are saved.
/// </summary>
/// <remarks>
/// The dialog draws its own title, because its close button and Cancel must ask before changes are lost. Settings it
/// does not show are saved as they were.
/// </remarks>
public partial class PaymentSettingsDialog : DashboardComponentBase
{
    private static readonly DialogOptions DialogOptions = new()
    {
        MaxWidth = MaxWidth.Small,
        FullWidth = true,
        CloseButton = false,
        CloseOnEscapeKey = false,
        BackdropClick = false,
    };

    private static readonly DialogOptions ConfirmationOptions = new()
    {
        MaxWidth = MaxWidth.ExtraSmall,
        BackdropClick = false,
    };

    private bool _donationsEnabled;
    private List<AmountEntry> _amounts = [];
    private List<PaymentSettingsProblem> _problems = [];
    private string? _error;
    private bool _saving;

    [CascadingParameter]
    protected IMudDialogInstance MudDialog { get; set; } = default!;

    /// <summary>
    /// The bot's payment settings when the dialog opens.
    /// </summary>
    [Parameter, EditorRequired]
    public PaymentSettings Settings { get; set; } = new();

    [Inject] protected IPaymentsService PaymentsService { get; set; } = default!;
    [Inject] protected IBotControlService BotControlService { get; set; } = default!;
    [Inject] protected IBotRegistry BotRegistry { get; set; } = default!;
    [Inject] protected IBotWebhookInitializer WebhookInitializer { get; set; } = default!;
    [Inject] protected AuthenticationStateProvider AuthenticationStateProvider { get; set; } = default!;
    [Inject] protected ILogger<PaymentSettingsDialog> Logger { get; set; } = default!;
    [Inject] protected IStringLocalizer<PaymentSettingsDialog> L { get; set; } = default!;

    /// <inheritdoc />
    protected override IStringLocalizer Localizer => L;

    private bool CanAddAmount => _amounts.Count < PaymentLimits.MaxDonationAmounts;

    private bool CanRemoveAmount => _amounts.Count > 1;

    private IEnumerable<PaymentSettingsProblem> AmountProblems => _problems.Where(IsAmountProblem);

    private IEnumerable<PaymentSettingsProblem> DonationProblems =>
        _problems.Where(problem => problem.Kind == PaymentSettingsProblemKind.ContactRequired);

    private List<PaymentSettingsProblem> OtherProblems => _problems
        .Where(problem => !IsAmountProblem(problem) && problem.Kind != PaymentSettingsProblemKind.ContactRequired)
        .ToList();

    private bool HasChanges =>
        _donationsEnabled != Settings.DonationsEnabled
        || !_amounts.Select(entry => entry.Value).SequenceEqual(Settings.DonationAmounts.Select(amount => (int?)amount));

    /// <summary>
    /// Opens the dialog for a bot's payment settings.
    /// </summary>
    /// <returns><see langword="true"/> when the settings were saved.</returns>
    public static async Task<bool> ShowAsync(
        IDialogService dialogService,
        IStringLocalizer localizer,
        string botName,
        PaymentSettings settings)
    {
        var parameters = new DialogParameters<PaymentSettingsDialog>
        {
            { x => x.BotName, botName },
            { x => x.Settings, settings },
        };

        var dialog = await dialogService.ShowAsync<PaymentSettingsDialog>(
            localizer["PaymentSettingsDialog.Title", botName],
            parameters,
            DialogOptions);
        var result = await dialog.Result;
        return result is { Canceled: false };
    }

    protected override void OnInitialized()
    {
        _donationsEnabled = Settings.DonationsEnabled;
        _amounts = Settings.DonationAmounts.Select(amount => new AmountEntry { Value = amount }).ToList();
    }

    private void AddAmount()
    {
        if (CanAddAmount)
        {
            _amounts.Add(new AmountEntry());
        }
    }

    private void RemoveAmount(AmountEntry entry)
    {
        if (CanRemoveAmount)
        {
            _amounts.Remove(entry);
        }
    }

    private async Task RequestClose()
    {
        if (_saving)
        {
            return;
        }

        if (HasChanges)
        {
            var discard = await DialogService.ShowMessageBoxAsync(
                L["PaymentSettingsDialog.Discard.Title"],
                L["PaymentSettingsDialog.Discard.Message"],
                yesText: L["PaymentSettingsDialog.Discard.Yes"],
                noText: L["PaymentSettingsDialog.Discard.No"],
                options: ConfirmationOptions);
            if (discard != true)
            {
                return;
            }
        }

        MudDialog.Cancel();
    }

    private async Task Save()
    {
        if (_saving)
        {
            return;
        }

        _saving = true;
        _error = null;
        try
        {
            var change = new PaymentSettingsChange
            {
                DonationsEnabled = _donationsEnabled,
                DonationAmounts = _amounts.Select(entry => entry.Value ?? 0).ToList(),
                PaymentSupportEnabled = Settings.PaymentSupportEnabled,
                SupportContact = Settings.SupportContact,
                Terms = Settings.Terms,
            };
            var administrator = await AuthenticationStateProvider.GetUserNameAsync();

            switch (await PaymentsService.SaveAsync(BotName, change, administrator))
            {
                case PaymentSettingsSaveResult.Saved:
                    if (BotControlService.CanProcessUpdates(BotName))
                    {
                        await WebhookInitializer.RegisterCommandMenusAsync(BotRegistry.GetService<IBotService>(BotName));
                    }

                    Snackbar.Add(L["PaymentSettingsDialog.Saved", BotName], Severity.Success);
                    MudDialog.Close(DialogResult.Ok(true));
                    break;
                case PaymentSettingsSaveResult.Rejected rejected:
                    _problems = rejected.Problems.ToList();
                    break;
            }
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Saving the payment settings of {BotName} failed.", BotName);
            _problems = [];
            _error = L["PaymentSettingsDialog.Error"];
        }
        finally
        {
            _saving = false;
        }
    }

    private static bool IsAmountProblem(PaymentSettingsProblem problem) => problem.Kind
        is PaymentSettingsProblemKind.AmountOutOfRange
        or PaymentSettingsProblemKind.DuplicateAmount
        or PaymentSettingsProblemKind.NoAmounts
        or PaymentSettingsProblemKind.TooManyAmounts;

    private string ProblemText(PaymentSettingsProblem problem) => problem.Kind switch
    {
        PaymentSettingsProblemKind.AmountOutOfRange => L[
            "PaymentSettingsDialog.Problem.AmountOutOfRange", PaymentLimits.MinDonationStars, PaymentLimits.MaxDonationStars],
        PaymentSettingsProblemKind.TooManyAmounts => L[
            "PaymentSettingsDialog.Problem.TooManyAmounts", PaymentLimits.MaxDonationAmounts],
        PaymentSettingsProblemKind.ContactTooLong => L[
            "PaymentSettingsDialog.Problem.ContactTooLong", PaymentLimits.MaxSupportContactLength],
        PaymentSettingsProblemKind.TermsTooLong => L[
            "PaymentSettingsDialog.Problem.TermsTooLong", PaymentLimits.MaxTermsLength],
        _ => L[$"PaymentSettingsDialog.Problem.{problem.Kind}"],
    };

    private sealed class AmountEntry
    {
        public int? Value { get; set; }
    }
}
