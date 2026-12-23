using System.Globalization;
using System.Text.Json;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using BotFarm.Core.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;

namespace BotFarm.Core.UnitTests.Services;

/// <summary>
/// Saves bot settings through <see cref="BotControlCoordinator"/> as <see cref="IBotSettingsService"/>.
/// </summary>
[TestFixture]
public class BotControlCoordinatorSettingsTests
{
    private const string BotName = "TestBot";
    private const string Token = "123456:TEST-TOKEN";
    private const long TelegramBotId = 123456;
    private const string OtherToken = "654321:OTHER-TEST-TOKEN";
    private const long OtherTelegramBotId = 654321;
    private const string Username = "test_bot";

    private FakeSettingsProvider _settings = default!;
    private ITelegramTokenVerifier _verifier = default!;
    private InMemoryBotControlStateStore _stateStore = default!;
    private IBotService _bot = default!;
    private IBotWebhookInitializer _initializer = default!;
    private BotControlCoordinator _sut = default!;
    private ServiceProvider _metricsProvider = default!;
    private MetricCollector<long> _events = default!;
    private IAdminHistory _history = null!;
    private List<AdminHistoryEntry> _entries = null!;

    [SetUp]
    public void SetUp()
    {
        _settings = new FakeSettingsProvider();
        _verifier = Substitute.For<ITelegramTokenVerifier>();
        _verifier.VerifyAsync(Token, Arg.Any<CancellationToken>())
            .Returns(new TelegramTokenVerification.Verified(TelegramBotId, Username));
        _verifier.VerifyAsync(OtherToken, Arg.Any<CancellationToken>())
            .Returns(new TelegramTokenVerification.Verified(OtherTelegramBotId, "other_bot"));
        _stateStore = new InMemoryBotControlStateStore();
        _bot = Substitute.For<IBotService>();
        _bot.Name.Returns(BotName);
        _initializer = Substitute.For<IBotWebhookInitializer>();
        _initializer.EnableAsync(_bot, Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _initializer.DisableAsync(_bot, Arg.Any<CancellationToken>()).Returns(true);
        _metricsProvider = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meterFactory = _metricsProvider.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>();
        _events = new MetricCollector<long>(meterFactory, UpdateMetrics.MeterName, "botfarm.bot.events");
        _history = Substitute.For<IAdminHistory>();
        _entries = [];
        _history.RecordAsync(Arg.Do<AdminHistoryEntry>(_entries.Add));
        _sut = new BotControlCoordinator(
            _settings,
            _verifier,
            _stateStore,
            BotRegistryFactory.CreateSubstitute(_bot),
            _initializer,
            Substitute.For<INotificationService>(),
            _history,
            Substitute.For<ILogger<BotControlCoordinator>>(),
            new BotEventMetrics(meterFactory));
    }

    [TearDown]
    public void TearDown()
    {
        _events.Dispose();
        _metricsProvider.Dispose();
    }

    [Test]
    public async Task AcceptedSave_RecordsOneSettingsChangedEvent()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Emoji = "🚀", ChangedBy = "admin" });

        Assert.That(result, Is.TypeOf<BotSettingsSaveResult.Saved>());
        Assert.That(RecordedEvents(), Is.EqualTo(new[] { "settings_changed" }));
    }

    [Test]
    public async Task AcceptedSaveOfATokenOnAnEnabledBot_RecordsOnlyTheSettingsChangedEvent()
    {
        await InitializeAsync(desiredEnabled: true, configured: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token, ChangedBy = "admin" });

        Assert.That(result, Is.TypeOf<BotSettingsSaveResult.Saved>());
        Assert.That(RecordedEvents(), Is.EqualTo(new[] { "settings_changed" }));
    }

    [Test]
    public async Task SaveWithoutChanges_RecordsNoEvent()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { ChangedBy = "admin" });

        Assert.That(result, Is.TypeOf<BotSettingsSaveResult.Saved>());
        Assert.That(RecordedEvents(), Is.Empty);
    }

    [Test]
    public async Task RejectedSave_RecordsNoEvent()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);

        await _sut.SaveAsync(BotName, new BotSettingsChange { Emoji = "🤖✨", ChangedBy = "admin" });

        Assert.That(RecordedEvents(), Is.Empty);
    }

    [Test]
    public async Task SaveThatCannotBeStored_RecordsNoEvent()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);
        _settings.PersistException = new PersistenceException("Simulated store failure.");

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Emoji = "🚀", ChangedBy = "admin" });

        Assert.That(result, Is.TypeOf<BotSettingsSaveResult.Rejected>());
        Assert.That(RecordedEvents(), Is.Empty);
    }

    private IEnumerable<object?> RecordedEvents() =>
        _events.GetMeasurementSnapshot().Where(m => m.Value > 0).Select(m => m.Tags["event"]);

    [Test]
    public async Task FirstSave_OnANotConfiguredBot_StoresSettingsReturnsConfiguredAndLeavesTheBotDisabled()
    {
        await InitializeAsync(desiredEnabled: null);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange
        {
            Token = Token,
            AdminChatId = 42,
            ChangedBy = "admin"
        });

        var saved = (BotSettingsSaveResult.Saved)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.View.State, Is.EqualTo(BotSettingsState.Configured));
            Assert.That(saved.View.TelegramBotId, Is.EqualTo(TelegramBotId));
            Assert.That(saved.VerifiedTelegramUsername, Is.EqualTo(Username));
            Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.Applied));
            Assert.That(saved.Status.AppliedEnabled, Is.False);
            Assert.That(_sut.CanProcessUpdates(BotName), Is.False);
            Assert.That(_settings.Persisted.Single().ChangedBy, Is.EqualTo("admin"));
            Assert.That(_stateStore.States[BotName].DesiredEnabled, Is.False);
        }

        _bot.Received().ReloadClient();
        await _initializer.DidNotReceive().EnableAsync(Arg.Any<IBotService>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SaveThatCompletesANotConfiguredBot_AppliesItsSavedDesiredState()
    {
        await InitializeAsync(desiredEnabled: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token, AdminChatId = 42 });

        var saved = (BotSettingsSaveResult.Saved)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.Applied));
            Assert.That(saved.Status.AppliedEnabled, Is.True);
            Assert.That(_sut.CanProcessUpdates(BotName), Is.True);
        }

        Received.InOrder(() =>
        {
            _bot.ReloadClient();
            _initializer.EnableAsync(_bot, Arg.Any<CancellationToken>());
        });
    }

    [Test]
    public async Task SaveThatLeavesTheBotIncomplete_KeepsItNotConfigured()
    {
        await InitializeAsync(desiredEnabled: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { AdminChatId = 42, Emoji = "🤖" });

        var saved = (BotSettingsSaveResult.Saved)result;
        Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.NotConfigured));
        await _initializer.DidNotReceive().EnableAsync(Arg.Any<IBotService>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task FormatErrors_ReturnOneRejectionPerSettingAndStoreNothing()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange
        {
            Token = "not-a-token",
            AdminChatId = 0,
            WebhookSecret = "not a valid secret!"
        });

        AssertRejected(
            result,
            BotSettingsRejection.InvalidToken,
            BotSettingsRejection.InvalidAdminChat,
            BotSettingsRejection.InvalidWebhookSecret);
        await _verifier.DidNotReceive().VerifyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task EmojiOfMoreThanOneCharacter_IsRejectedAndStoresNothing()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Emoji = "🤖✨" });

        AssertRejected(result, BotSettingsRejection.InvalidEmoji);
        Assert.That(_settings.Persisted, Is.Empty);
    }

    [Test]
    public async Task MissingAdminChat_WhenNoneIsStored_IsRejected()
    {
        await InitializeAsync(desiredEnabled: false);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token });

        AssertRejected(result, BotSettingsRejection.InvalidAdminChat);
    }

    [Test]
    public async Task MissingAdminChat_WhenOneIsStored_KeepsTheStoredOne()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Emoji = "🤖" });

        var saved = (BotSettingsSaveResult.Saved)result;
        Assert.That(saved.View.AdminChatId, Is.EqualTo(42));
    }

    [Test]
    public async Task DerivedWebhookSecretCombinedWithACustomSecret_IsRejected()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange
        {
            WebhookSecret = "custom-secret",
            UseDerivedWebhookSecret = true
        });

        AssertRejected(result, BotSettingsRejection.InvalidWebhookSecret);
    }

    [Test]
    public async Task TokenRejectedByTelegram_KeepsStoredSettings()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);
        _verifier.VerifyAsync(OtherToken, Arg.Any<CancellationToken>())
            .Returns(new TelegramTokenVerification.RejectedByTelegram());

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = OtherToken });

        AssertRejected(result, BotSettingsRejection.RejectedByTelegram);
        _bot.DidNotReceive().ReloadClient();
    }

    [Test]
    public async Task TokenThatCannotBeVerified_KeepsStoredSettings()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);
        _verifier.VerifyAsync(OtherToken, Arg.Any<CancellationToken>())
            .Returns(new TelegramTokenVerification.TelegramUnreachable());

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = OtherToken });

        AssertRejected(result, BotSettingsRejection.TelegramUnreachable);
    }

    [Test]
    public async Task ConfirmedAccountChange_RejectedAsDuplicateOnWrite_KeepsTheCurrentTokenAndSettings()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);
        var before = _settings.GetView(BotName);
        _settings.PersistException = new DuplicateKeyException("Simulated duplicate Telegram bot.");

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange
        {
            Token = OtherToken,
            ConfirmAccountChange = true
        });

        using (Assert.EnterMultipleScope())
        {
            AssertRejected(result, BotSettingsRejection.DuplicateAccount);
            Assert.That(_settings.Persisted, Is.Empty);
            Assert.That(_settings.GetView(BotName), Is.EqualTo(before));
        }
    }

    [Test]
    public async Task DuplicateKeyOnWrite_IsRejectedAsDuplicate()
    {
        await InitializeAsync(desiredEnabled: false);
        _settings.PersistException = new DuplicateKeyException("Simulated duplicate Telegram bot.");

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token, AdminChatId = 42 });

        AssertRejected(result, BotSettingsRejection.DuplicateAccount);
        Assert.That(_sut.GetStatuses().Single().Status, Is.EqualTo(BotRuntimeState.NotConfigured));
    }

    [Test]
    public async Task TokenOfADifferentTelegramBot_NeedsConfirmationAndSavesOnlyWhenConfirmed()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);

        var unconfirmed = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = OtherToken });

        Assert.That(
            unconfirmed,
            Is.EqualTo(new BotSettingsSaveResult.NeedsAccountChangeConfirmation(TelegramBotId, OtherTelegramBotId)));
        Assert.That(_settings.Persisted, Is.Empty);

        var confirmed = await _sut.SaveAsync(BotName, new BotSettingsChange
        {
            Token = OtherToken,
            ConfirmAccountChange = true
        });

        var saved = (BotSettingsSaveResult.Saved)confirmed;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.View.TelegramBotId, Is.EqualTo(OtherTelegramBotId));
            Assert.That(saved.VerifiedTelegramUsername, Is.EqualTo("other_bot"));
            Assert.That(_settings.Persisted, Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task AdminChatAndEmojiChanges_OnAnEnabledBot_DoNotReapply()
    {
        await InitializeAsync(desiredEnabled: true, configured: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { AdminChatId = 43, Emoji = "🤖" });

        var saved = (BotSettingsSaveResult.Saved)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.View.AdminChatId, Is.EqualTo(43));
            Assert.That(saved.View.Emoji, Is.EqualTo("🤖"));
            Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.Applied));
            Assert.That(saved.VerifiedTelegramUsername, Is.Null);
        }

        await _initializer.DidNotReceiveWithAnyArgs().EnableAsync(default!, default);
        await _initializer.DidNotReceiveWithAnyArgs().DisableAsync(default!, default);
        _bot.DidNotReceive().ReloadClient();
    }

    [Test]
    public async Task TokenChange_OnAnEnabledBot_DeletesTheOldWebhookReloadsTheClientAndReapplies()
    {
        await InitializeAsync(desiredEnabled: true, configured: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange
        {
            Token = OtherToken,
            ConfirmAccountChange = true
        });

        var saved = (BotSettingsSaveResult.Saved)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.Applied));
            Assert.That(saved.Status.AppliedEnabled, Is.True);
            Assert.That(_sut.CanProcessUpdates(BotName), Is.True);
        }

        Received.InOrder(() =>
        {
            _initializer.DisableAsync(_bot, Arg.Any<CancellationToken>());
            _bot.ReloadClient();
            _initializer.EnableAsync(_bot, Arg.Any<CancellationToken>());
        });
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task TokenOrWebhookSecretChange_OnAnEnabledBot_GatesUpdatesBeforeTheChangeIsStored(
        bool changeToken,
        bool changeWebhookSecret)
    {
        await InitializeAsync(desiredEnabled: true, configured: true);
        bool? canProcessWhileStoring = null;
        _settings.OnPersist = () => canProcessWhileStoring = _sut.CanProcessUpdates(BotName);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange
        {
            Token = changeToken ? Token : null,
            WebhookSecret = changeWebhookSecret ? "new_webhook-secret" : null
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.TypeOf<BotSettingsSaveResult.Saved>());
            Assert.That(canProcessWhileStoring, Is.False);
            Assert.That(_sut.CanProcessUpdates(BotName), Is.True);
        }
    }

    [Test]
    public async Task AdminChatChange_OnAnEnabledBot_DoesNotGateUpdatesWhileStoring()
    {
        await InitializeAsync(desiredEnabled: true, configured: true);
        bool? canProcessWhileStoring = null;
        _settings.OnPersist = () => canProcessWhileStoring = _sut.CanProcessUpdates(BotName);

        await _sut.SaveAsync(BotName, new BotSettingsChange { AdminChatId = 4242 });

        Assert.That(canProcessWhileStoring, Is.True);
    }

    [Test]
    public async Task TokenChange_OnAnEnabledBot_ThatCannotBeStored_KeepsTheBotProcessingUpdates()
    {
        await InitializeAsync(desiredEnabled: true, configured: true);
        var before = _sut.GetStatuses().Single();
        _settings.PersistException = new PersistenceException("Simulated store failure.");

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token });

        using (Assert.EnterMultipleScope())
        {
            AssertRejected(result, BotSettingsRejection.StoreUnavailable);
            Assert.That(_sut.GetStatuses().Single(), Is.EqualTo(before));
            Assert.That(_sut.CanProcessUpdates(BotName), Is.True);
        }
    }

    [Test]
    public async Task TokenChange_OnAnEnabledBot_RejectedAsDuplicateOnWrite_KeepsTheBotProcessingUpdates()
    {
        await InitializeAsync(desiredEnabled: true, configured: true);
        _settings.PersistException = new DuplicateKeyException("Simulated duplicate Telegram bot.");

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token });

        AssertRejected(result, BotSettingsRejection.DuplicateAccount);
        Assert.That(_sut.CanProcessUpdates(BotName), Is.True);
    }

    [Test]
    public async Task TokenAndWebhookSecretWithSurroundingWhiteSpace_AreVerifiedAndStoredTrimmed()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange
        {
            Token = $"  {Token}\n",
            WebhookSecret = " new_webhook-secret\t"
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.TypeOf<BotSettingsSaveResult.Saved>());
            Assert.That(_settings.Persisted.Single().Token, Is.EqualTo(Token));
            Assert.That(_settings.Persisted.Single().WebhookSecret, Is.EqualTo("new_webhook-secret"));
        }

        await _verifier.Received(1).VerifyAsync(Token, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task TokenChange_OnAnEnabledBot_IgnoresAFailedOldWebhookDeletion()
    {
        await InitializeAsync(desiredEnabled: true, configured: true);
        _initializer.DisableAsync(_bot, Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("Unauthorized"));

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token });

        var saved = (BotSettingsSaveResult.Saved)result;
        Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.Applied));
        _bot.Received(1).ReloadClient();
        await _initializer.Received(1).EnableAsync(_bot, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task TokenChange_OnADisabledBot_OnlyReloadsTheClient()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token });

        var saved = (BotSettingsSaveResult.Saved)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.Applied));
            Assert.That(saved.Status.AppliedEnabled, Is.False);
        }

        _bot.Received(1).ReloadClient();
        await _initializer.DidNotReceiveWithAnyArgs().EnableAsync(default!, default);
        await _initializer.DidNotReceiveWithAnyArgs().DisableAsync(default!, default);
    }

    [Test]
    public async Task SettingAWebhookSecret_OnAnEnabledBot_Reapplies()
    {
        await InitializeAsync(desiredEnabled: true, configured: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { WebhookSecret = "custom-secret" });

        var saved = (BotSettingsSaveResult.Saved)result;
        Assert.That(saved.View.HasCustomWebhookSecret, Is.True);
        await _initializer.Received(1).EnableAsync(_bot, Arg.Any<CancellationToken>());
        await _initializer.DidNotReceiveWithAnyArgs().DisableAsync(default!, default);
    }

    [Test]
    public async Task ClearingTheWebhookSecret_OnAnEnabledBot_Reapplies()
    {
        await InitializeAsync(desiredEnabled: true, configured: true, customWebhookSecret: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { UseDerivedWebhookSecret = true });

        var saved = (BotSettingsSaveResult.Saved)result;
        Assert.That(saved.View.HasCustomWebhookSecret, Is.False);
        await _initializer.Received(1).EnableAsync(_bot, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UsingTheDerivedSecret_WhenNoCustomSecretIsStored_DoesNotReapply()
    {
        await InitializeAsync(desiredEnabled: true, configured: true);

        await _sut.SaveAsync(BotName, new BotSettingsChange { UseDerivedWebhookSecret = true });

        await _initializer.DidNotReceiveWithAnyArgs().EnableAsync(default!, default);
    }

    [Test]
    public async Task ReapplyChanges_WhileTheBotStateIsUnknown_AreBusy()
    {
        _stateStore.FailReads = true;
        await InitializeAsync(desiredEnabled: true, configured: true);
        Assume.That(_sut.GetStatuses().Single().Status, Is.EqualTo(BotRuntimeState.Unknown));

        var token = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token });
        var secret = await _sut.SaveAsync(BotName, new BotSettingsChange { WebhookSecret = "custom-secret" });
        var adminChat = await _sut.SaveAsync(BotName, new BotSettingsChange { AdminChatId = 43 });

        AssertRejected(token, BotSettingsRejection.BotBusy);
        AssertRejected(secret, BotSettingsRejection.BotBusy);
        Assert.That(adminChat, Is.TypeOf<BotSettingsSaveResult.Saved>());
        Assert.That(_settings.Persisted, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ReapplyChanges_WhileTheBotIsPending_AreBusy()
    {
        // A bot is pending until initialization reaches it, and nothing holds its lock.
        _settings.Stored = new BotSettingsView
        {
            BotName = BotName,
            State = BotSettingsState.Configured,
            HasToken = true,
            TelegramBotId = TelegramBotId,
            AdminChatId = 42
        };
        Assume.That(_sut.GetStatuses().Single().Status, Is.EqualTo(BotRuntimeState.Pending));

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token });

        AssertRejected(result, BotSettingsRejection.BotBusy);
    }

    [Test]
    public async Task TokenChange_OnABotThatFailedToTurnOn_IsStoredAndTurnsItOnWithTheNewClient()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);
        _initializer.EnableAsync(_bot, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiRequestException("Unauthorized", 401));
        await _sut.SetEnabledAsync(BotName, true);
        Assume.That(_sut.GetStatuses().Single().Status, Is.EqualTo(BotRuntimeState.Error));
        _initializer.ClearReceivedCalls();
        _bot.ClearReceivedCalls();
        _initializer.EnableAsync(_bot, Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = OtherToken, ConfirmAccountChange = true });

        var saved = (BotSettingsSaveResult.Saved)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.Applied));
            Assert.That(saved.Status.AppliedEnabled, Is.True);
            Assert.That(_sut.CanProcessUpdates(BotName), Is.True);
            Assert.That(_settings.Persisted.Single().Token, Is.EqualTo(OtherToken));
        }

        Received.InOrder(() =>
        {
            _initializer.DisableAsync(_bot, Arg.Any<CancellationToken>());
            _bot.ReloadClient();
            _initializer.EnableAsync(_bot, Arg.Any<CancellationToken>());
        });
    }

    [Test]
    public async Task WebhookSecretChange_OnABotThatFailedToTurnOff_KeepsItOff()
    {
        await InitializeAsync(desiredEnabled: true, configured: true);
        _initializer.DisableAsync(_bot, Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("network"));
        await _sut.SetEnabledAsync(BotName, false);
        Assume.That(_sut.GetStatuses().Single().Status, Is.EqualTo(BotRuntimeState.Error));
        _initializer.ClearReceivedCalls();
        _initializer.DisableAsync(_bot, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { WebhookSecret = "custom-secret" });

        var saved = (BotSettingsSaveResult.Saved)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.Applied));
            Assert.That(saved.Status.AppliedEnabled, Is.False);
            Assert.That(_sut.CanProcessUpdates(BotName), Is.False);
        }

        await _initializer.DidNotReceive().EnableAsync(Arg.Any<IBotService>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task FailedWrite_IsStoreUnavailable()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);
        _settings.PersistException = new PersistenceException("write failed");

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { AdminChatId = 43 });

        AssertRejected(result, BotSettingsRejection.StoreUnavailable);
    }

    [Test]
    public async Task SaveAfterAFailedWrite_IsStoredWithoutReadingTheSettingsAgain()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);
        _settings.PersistException = new PersistenceException("write failed");
        await _sut.SaveAsync(BotName, new BotSettingsChange { AdminChatId = 43 });
        _settings.PersistException = null;
        var loadsBefore = _settings.LoadCount;

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { AdminChatId = 44 });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.TypeOf<BotSettingsSaveResult.Saved>());
            Assert.That(_settings.LoadCount, Is.EqualTo(loadsBefore));
        }
    }

    [Test]
    public async Task TokenChange_WhenDeletingTheOldWebhookTimesOut_IsSavedAndApplied()
    {
        await InitializeAsync(desiredEnabled: true, configured: true);
        _initializer.DisableAsync(_bot, Arg.Any<CancellationToken>())
            .ThrowsAsync(new RequestException("Request timed out", new TaskCanceledException()));

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token });

        var saved = (BotSettingsSaveResult.Saved)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.Applied));
            Assert.That(saved.Status.AppliedEnabled, Is.True);
            Assert.That(_sut.CanProcessUpdates(BotName), Is.True);
        }
    }

    [Test]
    public async Task TokenChange_WhenReapplyingTimesOut_IsSavedWithTheBotInError()
    {
        await InitializeAsync(desiredEnabled: true, configured: true);
        _initializer.DisableAsync(_bot, Arg.Any<CancellationToken>())
            .ThrowsAsync(new RequestException("Request timed out", new TaskCanceledException()));
        _initializer.EnableAsync(_bot, Arg.Any<CancellationToken>())
            .ThrowsAsync(new RequestException("Request timed out", new TaskCanceledException()));

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token });

        AssertSavedWithBotInError(result);
    }

    [Test]
    public async Task SettingsChange_WhenReapplyingFailsUnexpectedly_IsSavedWithTheBotInError()
    {
        await InitializeAsync(desiredEnabled: true, configured: true);
        _initializer.EnableAsync(_bot, Arg.Any<CancellationToken>())
            .ThrowsAsync(new NotSupportedException());

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { WebhookSecret = "custom-secret" });

        AssertSavedWithBotInError(result);
        Assert.That(_settings.Persisted, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task SaveWhenSettingsCouldNotBeRead_ReloadsThemFirst()
    {
        _settings.LoadFails = true;
        await InitializeAsync(desiredEnabled: false, configured: true);
        _settings.LoadFails = false;

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Emoji = "🤖" });

        Assert.That(result, Is.TypeOf<BotSettingsSaveResult.Saved>());
        Assert.That(_settings.LoadCount, Is.EqualTo(2));
    }

    [Test]
    public async Task SaveWhenSettingsStillCannotBeRead_IsStoreUnavailableAndWritesNothing()
    {
        _settings.LoadFails = true;
        await InitializeAsync(desiredEnabled: false, configured: true);

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { AdminChatId = 43 });

        AssertRejected(result, BotSettingsRejection.StoreUnavailable);
        Assert.That(_settings.Persisted, Is.Empty);
    }

    [Test]
    public async Task SaveWhileAnotherOperationHoldsTheBot_IsBusy()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var maintenance = _sut.RunWithUpdatesPausedAsync(BotName, async _ =>
        {
            started.SetResult();
            await release.Task;
            return true;
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Emoji = "🤖" });

        release.SetResult();
        await maintenance;
        AssertRejected(result, BotSettingsRejection.BotBusy);
        Assert.That(_settings.Persisted, Is.Empty);
    }

    [Test]
    public async Task GetView_DescribesTheStoredSettingsWhateverAccountIsRunning()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);

        _bot.Me.Returns((User?)null);
        var beforeEnable = _sut.GetView(BotName);
        _bot.Me.Returns(new User { Id = OtherTelegramBotId, Username = "other_bot" });
        var otherAccount = _sut.GetView(BotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(beforeEnable.HasToken, Is.True);
            Assert.That(beforeEnable.TelegramBotId, Is.EqualTo(TelegramBotId));
            Assert.That(otherAccount, Is.EqualTo(beforeEnable));
        }
    }

    [Test]
    public void GetView_ForABotThatIsNotRegistered_Throws()
    {
        Assert.That(() => _sut.GetView("NoSuchBot"), Throws.ArgumentException);
    }

    [Test]
    public async Task UnreadableBot_IsNotConfiguredWithItsSavedDesiredStateAndCannotBeEnabled()
    {
        await InitializeUnreadableAsync(desiredEnabled: true, "Token");

        var status = _sut.GetStatuses().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status.Status, Is.EqualTo(BotRuntimeState.NotConfigured));
            Assert.That(status.DesiredEnabled, Is.True);
            Assert.That(status.AppliedEnabled, Is.False);
            Assert.That(_sut.CanProcessUpdates(BotName), Is.False);
        }

        await Assert.ThrowsAsync<BotNotConfiguredException>(() => _sut.SetEnabledAsync(BotName, true));
        await _initializer.DidNotReceive().EnableAsync(Arg.Any<IBotService>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UnreadableToken_SaveWithoutANewToken_IsRejectedAndStoresNothing()
    {
        await InitializeUnreadableAsync(desiredEnabled: true, "Token");

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { AdminChatId = 7, ChangedBy = "admin" });

        AssertRejected(result, BotSettingsRejection.InvalidToken);
        Assert.That(_settings.Persisted, Is.Empty);
    }

    [Test]
    public async Task UnreadableToken_SaveWithANewToken_RestoresTheBotAndAppliesItsSavedDesiredState()
    {
        await InitializeUnreadableAsync(desiredEnabled: true, "Token");

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token, ChangedBy = "admin" });

        var saved = (BotSettingsSaveResult.Saved)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.View.State, Is.EqualTo(BotSettingsState.Configured));
            Assert.That(saved.View.UnreadableSettings, Is.Empty);
            Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.Applied));
            Assert.That(saved.Status.AppliedEnabled, Is.True);
            Assert.That(_sut.CanProcessUpdates(BotName), Is.True);
        }

        Received.InOrder(() =>
        {
            _bot.ReloadClient();
            _initializer.EnableAsync(_bot, Arg.Any<CancellationToken>());
        });
    }

    [Test]
    public async Task UnreadableToken_SaveWithATokenOfADifferentTelegramBot_NeedsConfirmationAndSavesWhenConfirmed()
    {
        await InitializeUnreadableAsync(desiredEnabled: true, "Token");

        var unconfirmed = await _sut.SaveAsync(BotName, new BotSettingsChange
        {
            Token = OtherToken,
            ChangedBy = "admin"
        });

        Assert.That(
            unconfirmed,
            Is.EqualTo(new BotSettingsSaveResult.NeedsAccountChangeConfirmation(TelegramBotId, OtherTelegramBotId)));
        Assert.That(_settings.Persisted, Is.Empty);

        var confirmed = await _sut.SaveAsync(BotName, new BotSettingsChange
        {
            Token = OtherToken,
            ConfirmAccountChange = true,
            ChangedBy = "admin"
        });

        Assert.That(confirmed, Is.TypeOf<BotSettingsSaveResult.Saved>());
        var saved = (BotSettingsSaveResult.Saved)confirmed;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.View.State, Is.EqualTo(BotSettingsState.Configured));
            Assert.That(saved.View.TelegramBotId, Is.EqualTo(OtherTelegramBotId));
            Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.Applied));
            Assert.That(_settings.Persisted, Has.Count.EqualTo(1));
            Assert.That(_settings.Persisted[0].ConfirmAccountChange, Is.True);
        }
    }

    [Test]
    public async Task UnreadableToken_SaveWithANewToken_KeepsABotWhoseSavedStateIsDisabledDisabled()
    {
        await InitializeUnreadableAsync(desiredEnabled: false, "Token");

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token, ChangedBy = "admin" });

        var saved = (BotSettingsSaveResult.Saved)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.Applied));
            Assert.That(saved.Status.AppliedEnabled, Is.False);
        }

        await _initializer.DidNotReceive().EnableAsync(Arg.Any<IBotService>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UnreadableTokenAndWebhookSecret_SaveWithOnlyANewToken_IsRejected()
    {
        await InitializeUnreadableAsync(desiredEnabled: true, "Token", "WebhookSecret");

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token, ChangedBy = "admin" });

        AssertRejected(result, BotSettingsRejection.InvalidWebhookSecret);
        Assert.That(_settings.Persisted, Is.Empty);
        await _verifier.DidNotReceive().VerifyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UnreadableTokenAndWebhookSecret_SaveWithNeither_RejectsBoth()
    {
        await InitializeUnreadableAsync(desiredEnabled: true, "Token", "WebhookSecret");

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange { Emoji = "🤖", ChangedBy = "admin" });

        AssertRejected(result, BotSettingsRejection.InvalidToken, BotSettingsRejection.InvalidWebhookSecret);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task UnreadableTokenAndWebhookSecret_SaveWithANewTokenAndANewOrClearedSecret_RestoresTheBot(
        bool clearSecret)
    {
        await InitializeUnreadableAsync(desiredEnabled: true, "Token", "WebhookSecret");

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange
        {
            Token = Token,
            WebhookSecret = clearSecret ? null : "new_test-secret",
            UseDerivedWebhookSecret = clearSecret,
            ChangedBy = "admin"
        });

        var saved = (BotSettingsSaveResult.Saved)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.View.State, Is.EqualTo(BotSettingsState.Configured));
            Assert.That(saved.View.HasCustomWebhookSecret, Is.EqualTo(!clearSecret));
            Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.Applied));
            Assert.That(saved.Status.AppliedEnabled, Is.True);
        }
    }

    [Test]
    public async Task UnreadableWebhookSecret_SaveWithANewSecretOnly_RestoresTheBot()
    {
        await InitializeUnreadableAsync(desiredEnabled: true, "WebhookSecret");

        var result = await _sut.SaveAsync(BotName, new BotSettingsChange
        {
            WebhookSecret = "new_test-secret",
            ChangedBy = "admin"
        });

        var saved = (BotSettingsSaveResult.Saved)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.View.State, Is.EqualTo(BotSettingsState.Configured));
            Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.Applied));
            Assert.That(saved.Status.AppliedEnabled, Is.True);
        }

        await _verifier.DidNotReceive().VerifyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public void SaveForAnUnregisteredBot_Throws()
    {
        Assert.ThrowsAsync<ArgumentException>(() => _sut.SaveAsync("Unknown", new BotSettingsChange()));
    }

    [Test]
    public async Task SaveOfEverySetting_RecordsEachNameAsReplacedOrChanged()
    {
        await InitializeAsync(desiredEnabled: true, configured: true);

        await _sut.SaveAsync(BotName, new BotSettingsChange
        {
            Token = Token,
            AdminChatId = 43,
            WebhookSecret = "custom-secret",
            Emoji = "🚀",
            ChangedBy = "admin"
        });

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Administrator, Is.EqualTo("admin"));
            Assert.That(entry.BotName, Is.EqualTo(BotName));
            Assert.That(entry.Action, Is.EqualTo(AdminActions.SettingsSave));
            Assert.That(entry.Target, Is.EqualTo("Bot"));
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Done));
            Assert.That(entry.Reason, Is.Null);
            Assert.That(entry.Details, Is.EqualTo(new[]
            {
                new AdminHistoryDetail("replaced", "Token"),
                new AdminHistoryDetail("changed", "AdminChatId"),
                new AdminHistoryDetail("replaced", "WebhookSecret"),
                new AdminHistoryDetail("changed", "Emoji")
            }));
        }
    }

    [Test]
    public async Task SaveThatGivesUpACustomWebhookSecret_RecordsItAsCleared()
    {
        await InitializeAsync(desiredEnabled: true, configured: true, customWebhookSecret: true);

        await _sut.SaveAsync(BotName, new BotSettingsChange { UseDerivedWebhookSecret = true, ChangedBy = "admin" });

        Assert.That(
            _entries.Single().Details,
            Is.EqualTo(new[] { new AdminHistoryDetail("cleared", "WebhookSecret") }));
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task SaveThatCannotBeApplied_IsRecordedAsPartial(bool changeToken, bool changeWebhookSecret)
    {
        await InitializeAsync(desiredEnabled: true, configured: true);
        _initializer.EnableAsync(_bot, Arg.Any<CancellationToken>()).ThrowsAsync(new NotSupportedException());

        await _sut.SaveAsync(BotName, new BotSettingsChange
        {
            Token = changeToken ? Token : null,
            WebhookSecret = changeWebhookSecret ? "custom-secret" : null
        });

        AssertRecorded(AdminHistoryResult.Partial, "NotApplied");
    }

    [Test]
    public async Task SaveThatCompletesANotConfiguredBotThatCannotBeTurnedOn_IsRecordedAsPartial()
    {
        await InitializeAsync(desiredEnabled: true);
        _initializer.EnableAsync(_bot, Arg.Any<CancellationToken>()).ThrowsAsync(new NotSupportedException());

        await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token, AdminChatId = 42 });

        AssertRecorded(AdminHistoryResult.Partial, "NotApplied");
    }

    [Test]
    public async Task SaveThatLeavesTheStateOfANotConfiguredBotUnknown_IsRecordedAsPartial()
    {
        await InitializeAsync(desiredEnabled: true);
        _stateStore.FailReads = true;

        await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token, AdminChatId = 42 });

        Assume.That(_sut.GetStatuses().Single().Status, Is.EqualTo(BotRuntimeState.Unknown));
        AssertRecorded(AdminHistoryResult.Partial, "NotApplied");
    }

    [Test]
    public async Task EmojiSave_OnABotThatFailedToTurnOn_IsRecordedAsDone()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);
        _initializer.EnableAsync(_bot, Arg.Any<CancellationToken>()).ThrowsAsync(new NotSupportedException());
        await _sut.SetEnabledAsync(BotName, true);
        Assume.That(_sut.GetStatuses().Single().Status, Is.EqualTo(BotRuntimeState.Error));

        await _sut.SaveAsync(BotName, new BotSettingsChange { Emoji = "🚀" });

        AssertRecorded(AdminHistoryResult.Done, null);
    }

    [Test]
    public async Task SaveThatCannotBeStored_IsRecordedAsFailed()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);
        _settings.PersistException = new PersistenceException("write failed");

        await _sut.SaveAsync(BotName, new BotSettingsChange { AdminChatId = 43 });

        AssertRecorded(AdminHistoryResult.Failed, "StoreUnavailable");
        Assert.That(_entries.Single().Details, Is.EqualTo(new[] { new AdminHistoryDetail("changed", "AdminChatId") }));
    }

    [Test]
    public async Task SaveWhenSettingsStillCannotBeRead_RecordsNothing()
    {
        _settings.LoadFails = true;
        await InitializeAsync(desiredEnabled: false, configured: true);

        await _sut.SaveAsync(BotName, new BotSettingsChange { AdminChatId = 43 });

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task SaveOfATokenThatCannotBeVerified_IsRecordedAsFailed()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);
        _verifier.VerifyAsync(OtherToken, Arg.Any<CancellationToken>())
            .Returns(new TelegramTokenVerification.TelegramUnreachable());

        await _sut.SaveAsync(BotName, new BotSettingsChange { Token = OtherToken });

        AssertRecorded(AdminHistoryResult.Failed, "Unreachable");
        Assert.That(_entries.Single().Details, Is.EqualTo(new[] { new AdminHistoryDetail("replaced", "Token") }));
    }

    [Test]
    public async Task RefusedUnconfirmedAndUnchangedSaves_RecordNothing()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);
        _verifier.VerifyAsync("111:REJECTED-TOKEN", Arg.Any<CancellationToken>())
            .Returns(new TelegramTokenVerification.RejectedByTelegram());

        await _sut.SaveAsync(BotName, new BotSettingsChange { Emoji = "🤖✨" });
        await _sut.SaveAsync(BotName, new BotSettingsChange { Token = "111:REJECTED-TOKEN" });
        await _sut.SaveAsync(BotName, new BotSettingsChange { Token = OtherToken });
        await _sut.SaveAsync(BotName, new BotSettingsChange { AdminChatId = 42 });
        _settings.PersistException = new DuplicateKeyException("Simulated duplicate Telegram bot.");
        await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token });

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task SaveWhileTheBotIsBusy_RecordsNothing()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var maintenance = _sut.RunWithUpdatesPausedAsync(BotName, async _ =>
        {
            await release.Task;
            return true;
        });

        await _sut.SaveAsync(BotName, new BotSettingsChange { Emoji = "🤖" });

        release.SetResult();
        await maintenance;
        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task TokenSaveWhileTheBotIsPending_RecordsNothing()
    {
        _settings.Stored = new BotSettingsView
        {
            BotName = BotName,
            State = BotSettingsState.Configured,
            HasToken = true,
            TelegramBotId = TelegramBotId,
            AdminChatId = 42
        };

        await _sut.SaveAsync(BotName, new BotSettingsChange { Token = Token });

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task SaveEntries_HoldNoSettingValue()
    {
        await InitializeAsync(desiredEnabled: false, configured: true);

        await _sut.SaveAsync(BotName, new BotSettingsChange
        {
            Token = Token,
            AdminChatId = 4321,
            WebhookSecret = "custom-secret",
            Emoji = "X"
        });

        Assert.That(
            _entries.Single().Details.Select(detail => detail.Value),
            Is.EqualTo(new[] { "Token", "AdminChatId", "WebhookSecret", "Emoji" }));
        Assert.That(
            JsonSerializer.Serialize(_entries),
            Does.Not.Contain(Token).And.Not.Contain("4321").And.Not.Contain("custom-secret"));
    }

    private void AssertRecorded(AdminHistoryResult result, string? reason)
    {
        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Result, Is.EqualTo(result));
            Assert.That(entry.Reason, Is.EqualTo(reason));
        }
    }

    // Forgets the calls made during initialization, so tests see only their own.
    private async Task InitializeAsync(bool? desiredEnabled, bool configured = false, bool customWebhookSecret = false)
    {
        if (configured)
        {
            _settings.Stored = new BotSettingsView
            {
                BotName = BotName,
                State = BotSettingsState.Configured,
                HasToken = true,
                TelegramBotId = TelegramBotId,
                AdminChatId = 42,
                HasCustomWebhookSecret = customWebhookSecret
            };
        }

        if (desiredEnabled is { } enabled)
        {
            _stateStore.States[BotName] = new BotControlState
            {
                BotName = BotName,
                DesiredEnabled = enabled,
                UpdatedAtUtc = DateTime.UtcNow
            };
        }

        await _sut.InitializeAsync();
        _bot.ClearReceivedCalls();
        _initializer.ClearReceivedCalls();
        _verifier.ClearReceivedCalls();
    }

    // Seeds a stored token and admin chat whose named secrets could not be unprotected.
    private async Task InitializeUnreadableAsync(bool? desiredEnabled, params string[] unreadableSettings)
    {
        _settings.Stored = new BotSettingsView
        {
            BotName = BotName,
            State = BotSettingsState.Unreadable,
            HasToken = true,
            TelegramBotId = TelegramBotId,
            AdminChatId = 42,
            HasCustomWebhookSecret = unreadableSettings.Contains("WebhookSecret"),
            UnreadableSettings = unreadableSettings
        };

        await InitializeAsync(desiredEnabled);
    }

    private void AssertSavedWithBotInError(BotSettingsSaveResult result)
    {
        Assert.That(result, Is.TypeOf<BotSettingsSaveResult.Saved>());
        var saved = (BotSettingsSaveResult.Saved)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.Status.Status, Is.EqualTo(BotRuntimeState.Error));
            Assert.That(_sut.GetStatuses().Single().Status, Is.EqualTo(BotRuntimeState.Error));
            Assert.That(_sut.CanProcessUpdates(BotName), Is.False);
        }
    }

    private static void AssertRejected(BotSettingsSaveResult result, params BotSettingsRejection[] rejections)
    {
        Assert.That(result, Is.TypeOf<BotSettingsSaveResult.Rejected>());
        Assert.That(((BotSettingsSaveResult.Rejected)result).Rejections, Is.EqualTo(rejections));
    }


    private sealed class FakeSettingsProvider : IBotSettingsProvider
    {
        private bool _loaded;

        public BotSettingsView Stored { get; set; } = new() { BotName = BotName, State = BotSettingsState.Incomplete };
        public bool LoadFails { get; set; }
        public int LoadCount { get; private set; }
        public Exception? PersistException { get; set; }
        public Action? OnPersist { get; set; }
        public List<BotSettingsChange> Persisted { get; } = [];

        public Task<BotSettingsState> LoadAsync(string botName, CancellationToken cancellationToken = default)
        {
            LoadCount++;
            _loaded = !LoadFails;
            return Task.FromResult(GetState(botName));
        }

        public BotSettingsState GetState(string botName) => _loaded ? Stored.State : BotSettingsState.Unknown;

        public BotSettingsView GetView(string botName) =>
            _loaded ? Stored : new BotSettingsView { BotName = botName, State = BotSettingsState.Unknown };

        public Task<BotSettingsState> PersistAsync(
            string botName,
            BotSettingsChange change,
            CancellationToken cancellationToken = default)
        {
            if (!_loaded)
            {
                throw new InvalidOperationException("The settings are not loaded.");
            }

            OnPersist?.Invoke();
            if (PersistException is not null)
            {
                throw PersistException;
            }

            Persisted.Add(change);
            var unreadable = Stored.UnreadableSettings
                .Where(name => !(name == "Token" && !string.IsNullOrEmpty(change.Token)))
                .Where(name => !(name == "WebhookSecret"
                                 && (!string.IsNullOrEmpty(change.WebhookSecret) || change.UseDerivedWebhookSecret)))
                .ToArray();
            var hasToken = Stored.HasToken || !string.IsNullOrEmpty(change.Token);
            var adminChatId = change.AdminChatId ?? Stored.AdminChatId;
            Stored = Stored with
            {
                HasToken = hasToken,
                TelegramBotId = string.IsNullOrEmpty(change.Token)
                    ? Stored.TelegramBotId
                    : long.Parse(change.Token[..change.Token.IndexOf(':')], CultureInfo.InvariantCulture),
                AdminChatId = adminChatId,
                HasCustomWebhookSecret = !string.IsNullOrEmpty(change.WebhookSecret)
                                         || (!change.UseDerivedWebhookSecret && Stored.HasCustomWebhookSecret),
                Emoji = string.IsNullOrEmpty(change.Emoji) ? null : change.Emoji,
                UpdatedBy = change.ChangedBy,
                UnreadableSettings = unreadable,
                State = unreadable.Length > 0
                    ? BotSettingsState.Unreadable
                    : hasToken && adminChatId is not null and not 0
                        ? BotSettingsState.Configured
                        : BotSettingsState.Incomplete
            };

            return Task.FromResult(Stored.State);
        }

    }
}
