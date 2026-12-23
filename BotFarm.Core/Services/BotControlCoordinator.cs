using System.Collections.Concurrent;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Telemetry;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;

namespace BotFarm.Core.Services;

/// <summary>
/// Loads each bot's settings and persisted state, applies operator commands to registered bots and saves their
/// settings.
/// </summary>
/// <remarks>
/// Commands, saves and maintenance pauses of one bot run under a single lock, so they never interleave.
/// </remarks>
public sealed class BotControlCoordinator : IBotControlService, IBotSettingsService
{
    private const int MaximumTransitionAttempts = 3;

    private readonly IBotSettingsProvider _settingsProvider;
    private readonly ITelegramTokenVerifier _tokenVerifier;
    private readonly IBotControlStateStore _stateStore;
    private readonly IBotWebhookInitializer _webhookInitializer;
    private readonly INotificationService _notificationService;
    private readonly IAdminHistory _history;
    private readonly ILogger<BotControlCoordinator> _logger;
    private readonly BotEventMetrics _eventMetrics;
    private readonly IReadOnlyDictionary<string, IBotService> _botServices;
    private readonly ConcurrentDictionary<string, BotRuntimeStatus> _statuses = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _botOperationLocks = new(StringComparer.Ordinal);

    public BotControlCoordinator(
        IBotSettingsProvider settingsProvider,
        ITelegramTokenVerifier tokenVerifier,
        IBotControlStateStore stateStore,
        IBotRegistry botRegistry,
        IBotWebhookInitializer webhookInitializer,
        INotificationService notificationService,
        IAdminHistory history,
        ILogger<BotControlCoordinator> logger,
        BotEventMetrics eventMetrics)
    {
        _settingsProvider = settingsProvider;
        _tokenVerifier = tokenVerifier;
        _stateStore = stateStore;
        _webhookInitializer = webhookInitializer;
        _notificationService = notificationService;
        _history = history;
        _logger = logger;
        _eventMetrics = eventMetrics;
        _botServices = botRegistry.GetServicesForAllBots<IBotService>().ToDictionary(bot => bot.Name, StringComparer.Ordinal);

        foreach (var botName in _botServices.Keys)
        {
            _statuses[botName] = InitialStatus(botName);
            _botOperationLocks[botName] = new SemaphoreSlim(1, 1);
        }
    }

    public IReadOnlyList<BotRuntimeStatus> GetStatuses()
    {
        return _botServices.Keys
            .OrderBy(name => name, StringComparer.Ordinal)
            .Select(name => _statuses[name])
            .ToArray();
    }

    public bool CanProcessUpdates(string botName)
    {
        return _statuses.TryGetValue(botName, out var status)
               && status is { Status: BotRuntimeState.Applied, AppliedEnabled: true };
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        foreach (var bot in _botServices.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var operationLock = _botOperationLocks[bot.Name];
            await operationLock.WaitAsync(cancellationToken);
            try
            {
                if (_statuses[bot.Name].Status == BotRuntimeState.Applied)
                {
                    continue;
                }

                var current = _statuses[bot.Name];
                SetPending(bot.Name, current.DesiredEnabled, current.AppliedEnabled);
                await LoadAndApplyAsync(bot, cancellationToken);
            }
            finally
            {
                operationLock.Release();
            }
        }
    }

    public async Task<BotRuntimeStatus> SetEnabledAsync(
        string botName,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        var bot = GetBot(botName);
        using var operationLock = await EnterOrThrowBusyAsync(botName, cancellationToken);
        var previous = _statuses[botName];
        if (previous.Status == BotRuntimeState.NotConfigured)
        {
            throw new BotNotConfiguredException(botName);
        }

        if (previous.Status != BotRuntimeState.Applied)
        {
            throw new BotControlBusyException(botName);
        }

        BotControlState desired;
        try
        {
            desired = await PersistRequestedStateAsync(botName, enabled, cancellationToken);
        }
        catch (Exception exception) when (IsPersistenceFailure(exception))
        {
            LogFailure(botName, exception);
            throw new InvalidOperationException(
                "The state change could not be confirmed; the bot remains gated.",
                exception);
        }

        var status = await ApplyDesiredStateWithRetriesAsync(bot, desired, cancellationToken);
        RecordOnOffChange(previous.AppliedEnabled, status);

        return status;
    }

    public async Task<BotRuntimeStatus> RetryAsync(
        string botName,
        CancellationToken cancellationToken = default)
    {
        var bot = GetBot(botName);
        using var operationLock = await EnterOrThrowBusyAsync(botName, cancellationToken);
        var current = _statuses[botName];
        if (current.Status is not (BotRuntimeState.Unknown or BotRuntimeState.Error or BotRuntimeState.NotConfigured))
        {
            throw new BotControlBusyException(botName);
        }

        BotRuntimeStatus status;
        if (current is { Status: BotRuntimeState.Unknown, DesiredEnabled: { } requested })
        {
            BotControlState desired;
            try
            {
                desired = await PersistRequestedStateAsync(botName, requested, cancellationToken);
            }
            catch (Exception exception) when (IsPersistenceFailure(exception))
            {
                LogFailure(botName, exception);
                return _statuses[botName];
            }

            status = await ApplyDesiredStateWithRetriesAsync(bot, desired, cancellationToken);
        }
        else
        {
            SetPending(botName, current.DesiredEnabled, current.AppliedEnabled);
            status = await LoadAndApplyAsync(bot, cancellationToken);
        }

        RecordOnOffChange(current.AppliedEnabled, status);

        return status;
    }

    // Null when another operation holds the lock.
    private async Task<OperationLock?> TryEnterAsync(string botName, CancellationToken cancellationToken)
    {
        var operationLock = _botOperationLocks[botName];
        return await operationLock.WaitAsync(TimeSpan.Zero, cancellationToken) ? new OperationLock(operationLock) : null;
    }

    private async Task<OperationLock> EnterOrThrowBusyAsync(string botName, CancellationToken cancellationToken) =>
        await TryEnterAsync(botName, cancellationToken) ?? throw new BotControlBusyException(botName);

    private sealed class OperationLock(SemaphoreSlim semaphore) : IDisposable
    {
        public void Dispose() => semaphore.Release();
    }

    private void RecordOnOffChange(bool? wasEnabled, BotRuntimeStatus status)
    {
        if (status.Status != BotRuntimeState.Applied || status.AppliedEnabled is not { } enabled || enabled == wasEnabled)
        {
            return;
        }

        _eventMetrics.Record(status.BotName, enabled ? BotEvent.BotEnabled : BotEvent.BotDisabled);
    }

    public Task<WebhookInfo> GetWebhookInfoAsync(
        string botName,
        CancellationToken cancellationToken = default)
    {
        var bot = GetBot(botName);
        ThrowIfNotConfigured(botName);
        return bot.Client.GetWebhookInfo(cancellationToken);
    }

    /// <inheritdoc />
    public async Task DropPendingUpdatesAsync(
        string botName,
        CancellationToken cancellationToken = default)
    {
        var bot = GetBot(botName);
        using var operationLock = await EnterOrThrowBusyAsync(botName, cancellationToken);
        ThrowIfNotConfigured(botName);
        await bot.DropPendingUpdates(cancellationToken);
        _eventMetrics.Record(botName, BotEvent.PendingUpdatesDropped);
    }

    /// <inheritdoc />
    public BotSettingsView GetView(string botName)
    {
        _ = GetBot(botName);
        return _settingsProvider.GetView(botName);
    }

    /// <inheritdoc />
    /// <remarks>
    /// A running bot is gated before a new token or webhook secret is written. If the bot cannot be brought in line
    /// afterwards, the save is still reported as stored, with the bot in <see cref="BotRuntimeState.Error"/>. Setting
    /// values are never logged.
    /// </remarks>
    public async Task<BotSettingsSaveResult> SaveAsync(
        string botName,
        BotSettingsChange change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        // Values copied from BotFather or a password manager often carry a trailing space or line break.
        change = change with { Token = change.Token?.Trim(), WebhookSecret = change.WebhookSecret?.Trim() };
        var bot = GetBot(botName);
        using var operationLock = await TryEnterAsync(botName, cancellationToken);
        if (operationLock is null)
        {
            var busy = Rejected(BotSettingsRejection.BotBusy);
            LogSaveOutcome(botName, change, busy);
            return busy;
        }

        var result = await SaveUnderLockAsync(bot, change, cancellationToken);
        LogSaveOutcome(botName, change, result);
        return result;
    }

    private async Task<BotSettingsSaveResult> SaveUnderLockAsync(
        IBotService bot,
        BotSettingsChange change,
        CancellationToken cancellationToken)
    {
        var botName = bot.Name;
        if (_settingsProvider.GetState(botName) == BotSettingsState.Unknown)
        {
            var reloaded = await _settingsProvider.LoadAsync(botName, cancellationToken);
            bot.ReloadClient();
            if (reloaded == BotSettingsState.Unknown)
            {
                return Rejected(BotSettingsRejection.StoreUnavailable);
            }
        }

        var current = _settingsProvider.GetView(botName);
        var rejections = Validate(change, current);
        if (rejections.Count > 0)
        {
            return new BotSettingsSaveResult.Rejected(rejections);
        }

        var tokenChanged = !string.IsNullOrEmpty(change.Token);
        var webhookSecretChanged = !string.IsNullOrEmpty(change.WebhookSecret)
                                   || (change.UseDerivedWebhookSecret && current.HasCustomWebhookSecret);
        var previous = _statuses[botName];
        if ((tokenChanged || webhookSecretChanged)
            && previous.Status is BotRuntimeState.Unknown or BotRuntimeState.Pending)
        {
            return Rejected(BotSettingsRejection.BotBusy);
        }

        string? verifiedUsername = null;
        if (tokenChanged)
        {
            BotConfigValidator.TryGetTelegramBotId(change.Token, out var newTelegramBotId);
            switch (await _tokenVerifier.VerifyAsync(change.Token!, cancellationToken))
            {
                case TelegramTokenVerification.Verified verified:
                    verifiedUsername = verified.Username;
                    break;
                case TelegramTokenVerification.RejectedByTelegram:
                    return Rejected(BotSettingsRejection.RejectedByTelegram);
                default:
                    await RecordSaveAsync(
                        botName,
                        change,
                        GetChangedSettingNames(change, current),
                        AdminHistoryResult.Failed,
                        AdminActions.Reasons.Unreachable);
                    return Rejected(BotSettingsRejection.TelegramUnreachable);
            }

            if (current.TelegramBotId is { } storedTelegramBotId
                && storedTelegramBotId != newTelegramBotId
                && !change.ConfirmAccountChange)
            {
                return new BotSettingsSaveResult.NeedsAccountChangeConfirmation(storedTelegramBotId, newTelegramBotId);
            }
        }

        var changedSettings = GetChangedSettingNames(change, current);

        // The new secret is checked on incoming updates as soon as it is stored, while Telegram keeps sending the old
        // one until the bot is re-applied, so a running bot is gated first and those updates are deferred.
        var gated = (tokenChanged || webhookSecretChanged)
                    && previous is { Status: BotRuntimeState.Applied, AppliedEnabled: true };
        if (gated)
        {
            SetPending(botName, previous.DesiredEnabled, previous.AppliedEnabled);
        }

        BotSettingsState settingsState;
        try
        {
            settingsState = await _settingsProvider.PersistAsync(botName, change, cancellationToken);
        }
        catch (DuplicateKeyException)
        {
            RestoreUngated(gated, previous);
            return Rejected(BotSettingsRejection.DuplicateAccount);
        }
        catch (Exception exception) when (IsPersistenceFailure(exception))
        {
            RestoreUngated(gated, previous);
            LogFailure(botName, exception);
            await RecordSaveAsync(
                botName,
                change,
                changedSettings,
                AdminHistoryResult.Failed,
                AdminActions.Reasons.StoreUnavailable);
            return Rejected(BotSettingsRejection.StoreUnavailable);
        }
        catch
        {
            RestoreUngated(gated, previous);
            throw;
        }

        _logger.LogInformation(
            "Settings of bot {BotName} changed by {Administrator}: {ChangedSettings}.",
            botName,
            change.ChangedBy,
            FormatSettingNames(changedSettings));
        if (changedSettings.Count > 0)
        {
            _eventMetrics.Record(botName, BotEvent.SettingsChanged);
        }

        BotRuntimeStatus status;
        try
        {
            status = await ApplySettingsChangeAsync(
                bot,
                previous,
                settingsState,
                tokenChanged,
                webhookSecretChanged,
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            SetUnknown(botName);
            throw;
        }
        catch (Exception exception)
        {
            // The settings are stored, so the save is reported as done and the bot as failed; Retry re-applies it.
            var failed = _statuses[botName];
            status = new BotRuntimeStatus(
                botName,
                failed.DesiredEnabled,
                failed.AppliedEnabled,
                BotRuntimeState.Error,
                DateTime.UtcNow,
                $"Applying the saved settings failed ({exception.GetType().Name}).");
            _statuses[botName] = status;
            LogFailure(botName, exception);
        }

        var notApplied = (tokenChanged || webhookSecretChanged || previous.Status == BotRuntimeState.NotConfigured)
                         && status.Status is BotRuntimeState.Error or BotRuntimeState.Unknown;
        await RecordSaveAsync(
            botName,
            change,
            changedSettings,
            notApplied ? AdminHistoryResult.Partial : AdminHistoryResult.Done,
            notApplied ? AdminActions.Reasons.NotApplied : null);

        return new BotSettingsSaveResult.Saved(GetView(botName), status, verifiedUsername);
    }

    private void RestoreUngated(bool gated, BotRuntimeStatus previous)
    {
        if (gated)
        {
            _statuses[previous.BotName] = previous;
        }
    }

    private async Task<BotRuntimeStatus> ApplySettingsChangeAsync(
        IBotService bot,
        BotRuntimeStatus previous,
        BotSettingsState settingsState,
        bool tokenChanged,
        bool webhookSecretChanged,
        CancellationToken cancellationToken)
    {
        var botName = bot.Name;
        if (previous.Status == BotRuntimeState.NotConfigured)
        {
            bot.ReloadClient();
            if (settingsState != BotSettingsState.Configured)
            {
                return _statuses[botName];
            }

            BotControlState desired;
            try
            {
                desired = await GetOrSeedStateAsync(botName, cancellationToken);
            }
            catch (Exception exception) when (IsPersistenceFailure(exception))
            {
                SetUnknown(botName);
                LogFailure(botName, exception);
                return _statuses[botName];
            }

            return await ApplyDesiredStateWithRetriesAsync(bot, desired, cancellationToken);
        }

        if (!tokenChanged && !webhookSecretChanged)
        {
            return _statuses[botName];
        }

        var failed = previous.Status == BotRuntimeState.Error;
        if (!failed && previous.AppliedEnabled != true)
        {
            if (tokenChanged)
            {
                bot.ReloadClient();
            }

            return _statuses[botName];
        }

        if (tokenChanged)
        {
            // Gated while the old account's webhook is removed, so no update arrives between the two clients.
            SetPending(botName, previous.DesiredEnabled, previous.AppliedEnabled);
            _ = await TryPauseAsync(bot, cancellationToken);
            bot.ReloadClient();
        }

        var reapplied = new BotControlState
        {
            BotName = botName,
            DesiredEnabled = !failed || previous.DesiredEnabled == true,
            UpdatedAtUtc = DateTime.UtcNow
        };

        return await ApplyDesiredStateWithRetriesAsync(bot, reapplied, cancellationToken);
    }

    // A stored secret that could not be unprotected must be replaced by the change.
    private static List<BotSettingsRejection> Validate(BotSettingsChange change, BotSettingsView current)
    {
        var rejections = new List<BotSettingsRejection>();
        if (string.IsNullOrEmpty(change.Token)
                ? current.UnreadableSettings.Contains(nameof(BotConfig.Token))
                : !BotConfigValidator.IsValidToken(change.Token))
        {
            rejections.Add(BotSettingsRejection.InvalidToken);
        }

        if (!BotConfigValidator.IsValidAdminChatId(change.AdminChatId ?? current.AdminChatId))
        {
            rejections.Add(BotSettingsRejection.InvalidAdminChat);
        }

        if (string.IsNullOrEmpty(change.WebhookSecret)
                ? !change.UseDerivedWebhookSecret && current.UnreadableSettings.Contains(nameof(BotConfig.WebhookSecret))
                : change.UseDerivedWebhookSecret || !BotConfigValidator.IsValidWebhookSecret(change.WebhookSecret))
        {
            rejections.Add(BotSettingsRejection.InvalidWebhookSecret);
        }

        if (!BotConfigValidator.IsValidEmoji(change.Emoji))
        {
            rejections.Add(BotSettingsRejection.InvalidEmoji);
        }

        return rejections;
    }

    private static BotSettingsSaveResult.Rejected Rejected(BotSettingsRejection rejection) => new([rejection]);

    // Logs only setting names, categories and bot IDs, never a value.
    private void LogSaveOutcome(string botName, BotSettingsChange change, BotSettingsSaveResult result)
    {
        switch (result)
        {
            case BotSettingsSaveResult.Rejected rejected:
                _logger.LogWarning(
                    "Settings change of bot {BotName} by {Administrator} was rejected ({Rejections}): {Settings}.",
                    botName,
                    change.ChangedBy,
                    string.Join(", ", rejected.Rejections),
                    FormatSettingNames(GetChangedSettingNames(change, _settingsProvider.GetView(botName))));
                break;
            case BotSettingsSaveResult.NeedsAccountChangeConfirmation confirmation:
                _logger.LogInformation(
                    "Settings change of bot {BotName} by {Administrator} waits for confirmation of the account change from Telegram bot {StoredTelegramBotId} to {NewTelegramBotId}.",
                    botName,
                    change.ChangedBy,
                    confirmation.StoredTelegramBotId,
                    confirmation.NewTelegramBotId);
                break;
        }
    }

    private Task RecordSaveAsync(
        string botName,
        BotSettingsChange change,
        IReadOnlyCollection<string> changedSettings,
        AdminHistoryResult result,
        string? reason)
    {
        if (changedSettings.Count == 0)
        {
            return Task.CompletedTask;
        }

        return _history.RecordAsync(new AdminHistoryEntry
        {
            Administrator = change.ChangedBy,
            BotName = botName,
            Action = AdminActions.SettingsSave,
            Target = "Bot",
            Result = result,
            Reason = reason,
            Details = [.. changedSettings.Select(name => new AdminHistoryDetail(DetailCode(name, change), name))]
        });
    }

    private static string DetailCode(string settingName, BotSettingsChange change) => settingName switch
    {
        nameof(BotConfig.Token) => AdminActions.Details.Replaced,
        nameof(BotConfig.WebhookSecret) => string.IsNullOrEmpty(change.WebhookSecret)
            ? AdminActions.Details.Cleared
            : AdminActions.Details.Replaced,
        _ => AdminActions.Details.Changed
    };

    // A submitted token always counts as changed, since secrets are not compared.
    private static List<string> GetChangedSettingNames(BotSettingsChange change, BotSettingsView current)
    {
        var names = new List<string>();
        if (!string.IsNullOrEmpty(change.Token))
        {
            names.Add(nameof(BotConfig.Token));
        }

        if (change.AdminChatId is { } adminChatId && adminChatId != current.AdminChatId)
        {
            names.Add(nameof(BotConfig.AdminChatId));
        }

        if (!string.IsNullOrEmpty(change.WebhookSecret) || (change.UseDerivedWebhookSecret && current.HasCustomWebhookSecret))
        {
            names.Add(nameof(BotConfig.WebhookSecret));
        }

        var emoji = string.IsNullOrEmpty(change.Emoji) ? null : change.Emoji;
        if (!string.Equals(emoji, current.Emoji, StringComparison.Ordinal))
        {
            names.Add(nameof(BotConfig.Emoji));
        }

        return names;
    }

    private static string FormatSettingNames(IReadOnlyCollection<string> names) =>
        names.Count == 0 ? "none" : string.Join(", ", names);

    private bool HasUsableSettings(string botName) =>
        _settingsProvider.GetState(botName) == BotSettingsState.Configured;

    /// <inheritdoc />
    /// <remarks>
    /// A bot whose on/off state is not confirmed has its updates paused if possible, and they stay off afterwards; use
    /// <see cref="RetryAsync"/> to bring it back. A bot that cannot be resumed goes to
    /// <see cref="BotRuntimeState.Error"/> and its admin is alerted.
    /// </remarks>
    public async Task<T> RunWithUpdatesPausedAsync<T>(
        string botName,
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        var bot = GetBot(botName);
        var operationLock = _botOperationLocks[botName];
        await operationLock.WaitAsync(cancellationToken);
        try
        {
            var previous = _statuses[botName];
            if (previous.Status == BotRuntimeState.Applied)
            {
                if (previous.AppliedEnabled != true)
                {
                    return await action(cancellationToken);
                }

                SetPending(botName, previous.DesiredEnabled, previous.AppliedEnabled);
                try
                {
                    if (!await TryPauseAsync(bot, cancellationToken))
                    {
                        throw new BotUpdatesPauseException(botName);
                    }

                    SetPending(botName, previous.DesiredEnabled, false);
                    return await action(cancellationToken);
                }
                finally
                {
                    await ResumeAfterMaintenanceAsync(bot);
                }
            }

            if (HasUsableSettings(botName) && await TryPauseAsync(bot, cancellationToken))
            {
                _statuses[botName] = previous with { AppliedEnabled = false };
            }

            return await action(cancellationToken);
        }
        finally
        {
            operationLock.Release();
        }
    }

    private async Task<bool> TryPauseAsync(IBotService bot, CancellationToken cancellationToken)
    {
        try
        {
            if (await _webhookInitializer.DisableAsync(bot, cancellationToken))
            {
                return true;
            }

            _logger.LogWarning("Webhook pause for {BotName} was not confirmed.", bot.Name);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            LogFailure(bot.Name, exception);
        }

        return false;
    }

    private async Task ResumeAfterMaintenanceAsync(IBotService bot)
    {
        var desired = new BotControlState
        {
            BotName = bot.Name,
            DesiredEnabled = true,
            UpdatedAtUtc = DateTime.UtcNow
        };

        // Not cancellable, so a cancelled or failed action never leaves the bot paused.
        var status = await ApplyDesiredStateWithRetriesAsync(bot, desired, CancellationToken.None);
        if (status.Status != BotRuntimeState.Error)
        {
            return;
        }

        await _notificationService.SendErrorNotification(
            $"Updates for bot {bot.Name} could not be resumed after maintenance. Use Retry on the dashboard.",
            bot.Name);
    }

    // A bot that could not be loaded becomes Unknown, so it stays gated and can be retried.
    private async Task<BotRuntimeStatus> LoadAndApplyAsync(
        IBotService bot,
        CancellationToken cancellationToken)
    {
        try
        {
            var settingsState = await _settingsProvider.LoadAsync(bot.Name, cancellationToken);
            bot.ReloadClient();
            if (settingsState == BotSettingsState.Unknown)
            {
                SetUnknown(bot.Name);
                return _statuses[bot.Name];
            }

            var desired = await GetOrSeedStateAsync(bot.Name, cancellationToken);
            if (settingsState != BotSettingsState.Configured)
            {
                SetNotConfigured(bot.Name, desired.DesiredEnabled);
                return _statuses[bot.Name];
            }

            return await ApplyDesiredStateWithRetriesAsync(bot, desired, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            SetUnknown(bot.Name);
            throw;
        }
        catch (Exception exception)
        {
            SetUnknown(bot.Name);
            LogFailure(bot.Name, exception);
            return _statuses[bot.Name];
        }
    }

    // A failed write leaves the bot Unknown with the requested state, which is how RetryAsync knows to store it again.
    // Writing the same state twice is harmless, so it does not matter whether the failed write arrived.
    private async Task<BotControlState> PersistRequestedStateAsync(
        string botName,
        bool enabled,
        CancellationToken cancellationToken)
    {
        var appliedEnabled = _statuses[botName].AppliedEnabled;
        SetPending(botName, enabled, appliedEnabled);
        var requested = new BotControlState
        {
            BotName = botName,
            DesiredEnabled = enabled,
            UpdatedAtUtc = DateTime.UtcNow
        };

        try
        {
            await _stateStore.UpsertAsync(requested, cancellationToken);
            return requested;
        }
        catch
        {
            SetUnconfirmed(botName, enabled, appliedEnabled);
            throw;
        }
    }

    private async Task<BotControlState> GetOrSeedStateAsync(
        string botName,
        CancellationToken cancellationToken)
    {
        var savedState = await _stateStore.GetAsync(botName, cancellationToken);
        if (savedState is not null)
        {
            return savedState;
        }

        var initialState = new BotControlState
        {
            BotName = botName,
            DesiredEnabled = false,
            UpdatedAtUtc = DateTime.UtcNow
        };

        await _stateStore.InsertAsync(initialState, cancellationToken);
        return initialState;
    }

    private async Task<BotRuntimeStatus> ApplyDesiredStateWithRetriesAsync(
        IBotService bot,
        BotControlState desired,
        CancellationToken cancellationToken)
    {
        SetPending(desired.BotName, desired.DesiredEnabled, _statuses[desired.BotName].AppliedEnabled);

        for (var attempt = 1; attempt <= MaximumTransitionAttempts; attempt++)
        {
            try
            {
                if (attempt > 1)
                {
                    await Task.Delay(TimeSpan.FromSeconds(attempt - 1), cancellationToken);
                }

                if (desired.DesiredEnabled)
                {
                    await _webhookInitializer.EnableAsync(bot, cancellationToken);
                }
                else if (!await _webhookInitializer.DisableAsync(bot, cancellationToken))
                {
                    throw new InvalidOperationException("Webhook pause was not confirmed.");
                }

                var applied = new BotRuntimeStatus(
                    desired.BotName,
                    desired.DesiredEnabled,
                    desired.DesiredEnabled,
                    BotRuntimeState.Applied,
                    DateTime.UtcNow,
                    null);
                _statuses[desired.BotName] = applied;
                return applied;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                SetUnknown(desired.BotName);
                throw;
            }
            catch (Exception exception)
            {
                if (attempt == MaximumTransitionAttempts)
                {
                    SetError(desired, exception, attempt);
                    return _statuses[desired.BotName];
                }

                _logger.LogWarning(
                    exception,
                    "Bot state transition for {BotName} failed on attempt {Attempt}; retrying.",
                    desired.BotName,
                    attempt);
            }
        }

        throw new InvalidOperationException("Bot state transition ended without a result.");
    }

    private IBotService GetBot(string botName)
    {
        if (!_botServices.TryGetValue(botName, out var bot))
        {
            throw new ArgumentException("The requested bot is not registered.", nameof(botName));
        }

        return bot;
    }

    private void SetPending(string botName, bool? desiredEnabled, bool? appliedEnabled)
    {
        _statuses[botName] = new BotRuntimeStatus(
            botName,
            desiredEnabled,
            appliedEnabled,
            BotRuntimeState.Pending,
            DateTime.UtcNow,
            null);
    }

    private void SetNotConfigured(string botName, bool desiredEnabled)
    {
        _statuses[botName] = new BotRuntimeStatus(
            botName,
            desiredEnabled,
            false,
            BotRuntimeState.NotConfigured,
            DateTime.UtcNow,
            null);
    }

    private void ThrowIfNotConfigured(string botName)
    {
        if (_statuses[botName].Status == BotRuntimeState.NotConfigured)
        {
            throw new BotNotConfiguredException(botName);
        }
    }

    private void SetError(BotControlState state, Exception exception, int attempts)
    {
        _statuses[state.BotName] = new BotRuntimeStatus(
            state.BotName,
            state.DesiredEnabled,
            _statuses[state.BotName].AppliedEnabled,
            BotRuntimeState.Error,
            DateTime.UtcNow,
            $"Transition failed ({exception.GetType().Name}) after {attempts} attempts.");
        LogFailure(state.BotName, exception);
    }

    private void SetUnknown(string botName)
    {
        _statuses[botName] = UnknownStatus(botName);
    }

    private void SetUnconfirmed(string botName, bool desiredEnabled, bool? appliedEnabled)
    {
        _statuses[botName] = new BotRuntimeStatus(
            botName,
            desiredEnabled,
            appliedEnabled,
            BotRuntimeState.Unknown,
            DateTime.UtcNow,
            "The requested state has not been confirmed.");
    }

    private void LogFailure(string botName, Exception exception)
    {
        if (exception is Telegram.Bot.Exceptions.ApiRequestException apiException)
        {
            _logger.LogWarning(
                exception,
                "Bot control operation failed for {BotName} (error code {ErrorCode}).",
                botName,
                apiException.ErrorCode);
            return;
        }

        _logger.LogWarning(exception, "Bot control operation failed for {BotName}.", botName);
    }

    private static BotRuntimeStatus UnknownStatus(string botName) =>
        new(botName, null, null, BotRuntimeState.Unknown, null, null);

    private static BotRuntimeStatus InitialStatus(string botName) =>
        new(botName, null, null, BotRuntimeState.Pending, null, null);

    private static bool IsPersistenceFailure(Exception exception) =>
        exception is PersistenceException
            or InvalidOperationException
            or TimeoutException
            or IOException;
}
