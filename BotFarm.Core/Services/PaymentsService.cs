using System.Collections.Concurrent;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Payments;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types.ReplyMarkups;

namespace BotFarm.Core.Services;

/// <inheritdoc cref="IPaymentsService"/>
/// <remarks>
/// Each bot's settings are read from the store once and kept in memory until a save replaces them; a failed read is not
/// kept, so the next call reads again. The application runs as a single instance, so the cache cannot go stale.
/// </remarks>
internal sealed class PaymentsService : IPaymentsService
{
    private readonly IPaymentSettingsStore _store;
    private readonly IBotRegistry _botRegistry;
    private readonly ILocalizationService _localization;
    private readonly TimeProvider _timeProvider;
    private readonly IAdminHistory _history;
    private readonly ILogger<PaymentsService> _logger;

    private readonly ConcurrentDictionary<string, PaymentSettings> _settings = new(StringComparer.Ordinal);

    public PaymentsService(
        IPaymentSettingsStore store,
        IBotRegistry botRegistry,
        ILocalizationService localization,
        TimeProvider timeProvider,
        IAdminHistory history,
        ILogger<PaymentsService> logger)
    {
        _store = store;
        _botRegistry = botRegistry;
        _localization = localization;
        _timeProvider = timeProvider;
        _history = history;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<PaymentSettings> GetSettingsAsync(string botName, CancellationToken cancellationToken = default)
    {
        if (_settings.TryGetValue(botName, out var cached))
        {
            return cached;
        }

        try
        {
            var settings = await _store.GetAsync(botName, cancellationToken) ?? Defaults(botName);
            // A save that finished while this read was waiting holds newer settings.
            return _settings.GetOrAdd(botName, settings);
        }
        catch (PersistenceException exception)
        {
            _logger.LogError(exception, "Could not read the payment settings of bot {BotName}.", botName);
            throw;
        }
    }

    /// <inheritdoc />
    public PaymentSettings GetCachedSettings(string botName)
    {
        return _settings.TryGetValue(botName, out var cached) ? cached : Defaults(botName);
    }

    /// <inheritdoc />
    public async Task<PaymentSettingsSaveResult> SaveAsync(
        string botName,
        PaymentSettingsChange change,
        string administrator,
        CancellationToken cancellationToken = default)
    {
        var current = GetCachedSettings(botName);
        var contact = change.SupportContact?.Trim();
        var settings = new PaymentSettings
        {
            BotName = botName,
            DonationsEnabled = change.DonationsEnabled,
            DonationAmounts = change.DonationAmounts.Order().ToArray(),
            PaymentSupportEnabled = change.PaymentSupportEnabled || change.DonationsEnabled,
            SupportContact = string.IsNullOrEmpty(contact) ? null : contact,
            Terms = change.Terms
                .Select(entry => KeyValuePair.Create(entry.Key, entry.Value.Trim()))
                .Where(entry => entry.Value.Length > 0)
                .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal),
            UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            UpdatedBy = administrator
        };

        var problems = Validate(settings);
        if (problems.Count > 0)
        {
            _logger.LogInformation(
                "Payment settings of bot {BotName} were not saved for {Administrator}: {Problems}.",
                botName,
                administrator,
                string.Join(", ", problems.Select(Describe)));
            return new PaymentSettingsSaveResult.Rejected(problems);
        }

        var changedFields = ChangedFields(current, settings).ToList();
        // Null when no field changes, which is not part of the history.
        var historyEntry = changedFields.Count > 0
            ? new AdminHistoryEntry
            {
                Administrator = administrator,
                BotName = botName,
                Action = AdminActions.SettingsSave,
                Target = "Payments",
                Result = AdminHistoryResult.Done,
                Details = [.. changedFields.Select(field => new AdminHistoryDetail(AdminActions.Details.Changed, field))]
            }
            : null;

        try
        {
            await _store.UpsertAsync(settings, cancellationToken);
        }
        catch (PersistenceException exception)
        {
            _logger.LogError(
                exception,
                "Could not store the payment settings of bot {BotName} for {Administrator}.",
                botName,
                administrator);
            if (historyEntry is not null)
            {
                await _history.RecordAsync(historyEntry with
                {
                    Result = AdminHistoryResult.Failed,
                    Reason = AdminActions.Reasons.StoreUnavailable
                });
            }

            return new PaymentSettingsSaveResult.Rejected(
                [new PaymentSettingsProblem(PaymentSettingsProblemKind.StoreUnavailable)]);
        }

        _settings[botName] = settings;
        _logger.LogInformation(
            "Payment settings of bot {BotName} were saved by {Administrator}. Changed: {ChangedFields}.",
            botName,
            administrator,
            DescribeChanges(changedFields));
        if (historyEntry is not null)
        {
            await _history.RecordAsync(historyEntry);
        }

        return new PaymentSettingsSaveResult.Saved(settings);
    }

    /// <inheritdoc />
    public async Task<StarBalanceResult> GetStarBalanceAsync(
        string botName,
        CancellationToken cancellationToken = default)
    {
        TelegramBotClient client;
        try
        {
            client = _botRegistry.GetService<IBotService>(botName).Client;
        }
        catch (BotNotConfiguredException)
        {
            return new StarBalanceResult.NotConfigured();
        }

        try
        {
            var balance = await client.GetMyStarBalance(cancellationToken).ConfigureAwait(false);
            return new StarBalanceResult.Loaded(balance.Amount);
        }
        catch (Exception ex) when (ex is RequestException or HttpRequestException or OperationCanceledException)
        {
            // A request the caller cancelled is not a failed load.
            cancellationToken.ThrowIfCancellationRequested();

            _logger.LogError(ex, "Could not read the Star balance of bot {BotName}.", botName);
            return new StarBalanceResult.Failed();
        }
    }

    /// <inheritdoc />
    public async Task<InlineKeyboardButton?> CreateDonateButtonAsync(string botName, string language)
    {
        return await this.TryGetSettingsAsync(botName) is { DonationsEnabled: true }
            ? InlineKeyboardButton.WithCallbackData(
                _localization.GetLocalizedString(botName, "DonateButton", language),
                PaymentCallbacks.Donate)
            : null;
    }

    private static PaymentSettings Defaults(string botName) => new() { BotName = botName };

    private static List<PaymentSettingsProblem> Validate(PaymentSettings settings)
    {
        var problems = new List<PaymentSettingsProblem>();
        var amounts = settings.DonationAmounts;

        if (amounts.Count == 0)
        {
            problems.Add(new PaymentSettingsProblem(PaymentSettingsProblemKind.NoAmounts));
        }

        if (amounts.Count > PaymentLimits.MaxDonationAmounts)
        {
            problems.Add(new PaymentSettingsProblem(PaymentSettingsProblemKind.TooManyAmounts));
        }

        if (amounts.Any(amount => amount < PaymentLimits.MinDonationStars || amount > PaymentLimits.MaxDonationStars))
        {
            problems.Add(new PaymentSettingsProblem(PaymentSettingsProblemKind.AmountOutOfRange));
        }

        if (amounts.Distinct().Count() < amounts.Count)
        {
            problems.Add(new PaymentSettingsProblem(PaymentSettingsProblemKind.DuplicateAmount));
        }

        if (settings.PaymentSupportEnabled && settings.SupportContact is null)
        {
            problems.Add(new PaymentSettingsProblem(PaymentSettingsProblemKind.ContactRequired));
        }

        if (settings.SupportContact?.Length > PaymentLimits.MaxSupportContactLength)
        {
            problems.Add(new PaymentSettingsProblem(PaymentSettingsProblemKind.ContactTooLong));
        }

        problems.AddRange(settings.Terms
            .Where(entry => entry.Value.Length > PaymentLimits.MaxTermsLength)
            .Select(entry => new PaymentSettingsProblem(PaymentSettingsProblemKind.TermsTooLong, entry.Key)));

        return problems;
    }

    private static string Describe(PaymentSettingsProblem problem)
    {
        return problem.Language is null ? problem.Kind.ToString() : $"{problem.Kind} ('{problem.Language}')";
    }

    private static string DescribeChanges(IReadOnlyCollection<string> fields)
    {
        return fields.Count == 0 ? "no fields" : string.Join(", ", fields);
    }

    private static IEnumerable<string> ChangedFields(PaymentSettings before, PaymentSettings after)
    {
        if (before.DonationsEnabled != after.DonationsEnabled)
        {
            yield return nameof(PaymentSettings.DonationsEnabled);
        }

        if (!before.DonationAmounts.SequenceEqual(after.DonationAmounts))
        {
            yield return nameof(PaymentSettings.DonationAmounts);
        }

        if (before.PaymentSupportEnabled != after.PaymentSupportEnabled)
        {
            yield return nameof(PaymentSettings.PaymentSupportEnabled);
        }

        if (before.SupportContact != after.SupportContact)
        {
            yield return nameof(PaymentSettings.SupportContact);
        }

        if (before.Terms.Count != after.Terms.Count
            || before.Terms.Any(entry => !after.Terms.TryGetValue(entry.Key, out var text) || text != entry.Value))
        {
            yield return nameof(PaymentSettings.Terms);
        }
    }
}
