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
/// Edits a bot's donation and payment support settings and closes with <see langword="true"/> as its result once they
/// are saved.
/// </summary>
/// <remarks>
/// The dialog draws its own title, because its close button and Cancel must ask before changes are lost.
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
    private bool _paymentSupportEnabled;
    private string? _supportContact;
    private Dictionary<string, string> _terms = [];
    private string _termsLanguage = string.Empty;
    private IReadOnlyList<BotProfileLanguage> _termsLanguages = [];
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
    [Inject] protected ILocalizationService LocalizationService { get; set; } = default!;
    [Inject] protected IBotWebhookInitializer WebhookInitializer { get; set; } = default!;
    [Inject] protected AuthenticationStateProvider AuthenticationStateProvider { get; set; } = default!;
    [Inject] protected ILogger<PaymentSettingsDialog> Logger { get; set; } = default!;
    [Inject] protected IStringLocalizer<PaymentSettingsDialog> L { get; set; } = default!;

    /// <inheritdoc />
    protected override IStringLocalizer Localizer => L;

    private bool CanAddAmount => _amounts.Count < PaymentLimits.MaxDonationAmounts;

    private bool CanRemoveAmount => _amounts.Count > 1;

    private IEnumerable<PaymentSettingsProblem> AmountProblems => _problems.Where(IsAmountProblem);

    private IEnumerable<PaymentSettingsProblem> ContactProblems => _problems.Where(IsContactProblem);

    private IEnumerable<PaymentSettingsProblem> TermsProblems =>
        _problems.Where(problem => problem.Kind == PaymentSettingsProblemKind.TermsTooLong);

    private List<PaymentSettingsProblem> OtherProblems => _problems
        .Where(problem => !IsAmountProblem(problem) && !IsContactProblem(problem)
                          && problem.Kind != PaymentSettingsProblemKind.TermsTooLong)
        .ToList();

    // Payment support stays on while donations are on, whatever the switch last said.
    private bool PaymentSupportOn
    {
        get => _donationsEnabled || _paymentSupportEnabled;
        set => _paymentSupportEnabled = value;
    }

    private string TermsText
    {
        get => _terms.GetValueOrDefault(_termsLanguage, string.Empty);
        set => _terms[_termsLanguage] = value ?? string.Empty;
    }

    private IReadOnlySet<string> TermsLanguagesWithText =>
        NonEmptyTerms(_terms).Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);

    private bool HasChanges =>
        _donationsEnabled != Settings.DonationsEnabled
        || PaymentSupportOn != Settings.PaymentSupportEnabled
        || (_supportContact?.Trim() ?? string.Empty) != (Settings.SupportContact?.Trim() ?? string.Empty)
        || !_amounts.Select(entry => entry.Value).SequenceEqual(Settings.DonationAmounts.Select(amount => (int?)amount))
        || !NonEmptyTerms(_terms).SequenceEqual(NonEmptyTerms(Settings.Terms));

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
        _paymentSupportEnabled = Settings.PaymentSupportEnabled;
        _supportContact = Settings.SupportContact;
        _terms = new Dictionary<string, string>(Settings.Terms, StringComparer.Ordinal);
        _termsLanguages = LocalizationService.GetAvailableLanguages(BotName)
            .Prepend(string.Empty)
            .Select(code => new BotProfileLanguage(code))
            .ToList();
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

    private void SelectTermsLanguage(string code) => _termsLanguage = code;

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
                PaymentSupportEnabled = PaymentSupportOn,
                SupportContact = _supportContact,
                Terms = _terms,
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

    private static bool IsContactProblem(PaymentSettingsProblem problem) => problem.Kind
        is PaymentSettingsProblemKind.ContactRequired
        or PaymentSettingsProblemKind.ContactTooLong;

    // The texts the service would keep, in key order, so two sets compare equal when saving them would change nothing.
    private static IEnumerable<KeyValuePair<string, string>> NonEmptyTerms(IEnumerable<KeyValuePair<string, string>> terms) =>
        terms.Select(entry => KeyValuePair.Create(entry.Key, entry.Value.Trim()))
            .Where(entry => entry.Value.Length > 0)
            .OrderBy(entry => entry.Key, StringComparer.Ordinal);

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
        PaymentSettingsProblemKind.TermsTooLong when string.IsNullOrEmpty(problem.Language) => L[
            "PaymentSettingsDialog.Problem.DefaultTermsTooLong", PaymentLimits.MaxTermsLength],
        PaymentSettingsProblemKind.TermsTooLong => L[
            "PaymentSettingsDialog.Problem.TermsTooLong", PaymentLimits.MaxTermsLength, LanguageNames.Of(problem.Language!)],
        _ => L[$"PaymentSettingsDialog.Problem.{problem.Kind}"],
    };

    private sealed class AmountEntry
    {
        public int? Value { get; set; }
    }
}
