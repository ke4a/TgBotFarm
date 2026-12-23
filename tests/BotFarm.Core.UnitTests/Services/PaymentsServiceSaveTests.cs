using System.Text.Json;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Payments;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class PaymentsServiceSaveTests
{
    private const string BotName = "TestBot";
    private const string Administrator = "admin";

    private IPaymentSettingsStore _store = null!;
    private FakeLogger<PaymentsService> _logger = null!;
    private ManualTimeProvider _time = null!;
    private PaymentsService _service = null!;
    private IAdminHistory _history = null!;
    private List<AdminHistoryEntry> _entries = null!;

    [SetUp]
    public void SetUp()
    {
        _store = Substitute.For<IPaymentSettingsStore>();
        _logger = new FakeLogger<PaymentsService>();
        _time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
        _history = Substitute.For<IAdminHistory>();
        _entries = [];
        _history.RecordAsync(Arg.Do<AdminHistoryEntry>(_entries.Add));
        _service = new PaymentsService(_store, Substitute.For<IBotRegistry>(), new JsonLocalizationService(), _time, _history, _logger);
    }

    private static PaymentSettingsChange ValidChange() => new()
    {
        DonationsEnabled = true,
        DonationAmounts = [10, 50],
        PaymentSupportEnabled = true,
        SupportContact = "support@example.com"
    };

    private Task<PaymentSettingsSaveResult> Save(PaymentSettingsChange change) =>
        _service.SaveAsync(BotName, change, Administrator);

    private static IReadOnlyList<PaymentSettingsProblem> ProblemsOf(PaymentSettingsSaveResult result) =>
        ((PaymentSettingsSaveResult.Rejected)result).Problems;

    private static PaymentSettings SavedSettings(PaymentSettingsSaveResult result) =>
        ((PaymentSettingsSaveResult.Saved)result).Settings;

    [Test]
    public async Task SaveAsync_WithAValidChange_StoresItAndReturnsTheNewSettings()
    {
        var result = await Save(ValidChange());

        var settings = SavedSettings(result);
        await _store.Received(1).UpsertAsync(settings, Arg.Any<CancellationToken>());
        using (Assert.EnterMultipleScope())
        {
            Assert.That(settings.BotName, Is.EqualTo(BotName));
            Assert.That(settings.DonationsEnabled, Is.True);
            Assert.That(settings.DonationAmounts, Is.EqualTo(new[] { 10, 50 }));
            Assert.That(settings.SupportContact, Is.EqualTo("support@example.com"));
            Assert.That(settings.UpdatedBy, Is.EqualTo(Administrator));
            Assert.That(settings.UpdatedAtUtc, Is.EqualTo(new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc)));
        }
    }

    [Test]
    public async Task SaveAsync_ReplacesTheCachedSettingsOnSuccess()
    {
        await Save(ValidChange());

        var cached = _service.GetCachedSettings(BotName);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cached.DonationsEnabled, Is.True);
            Assert.That(cached.DonationAmounts, Is.EqualTo(new[] { 10, 50 }));
        }

        await _store.DidNotReceiveWithAnyArgs().GetAsync(default!, default);
    }

    [Test]
    public async Task SaveAsync_SortsTheAmountsAscending()
    {
        var result = await Save(ValidChange() with { DonationAmounts = [100, 5, 50] });

        Assert.That(SavedSettings(result).DonationAmounts, Is.EqualTo(new[] { 5, 50, 100 }));
    }

    [Test]
    public async Task SaveAsync_TrimsTheContactAndTheTerms()
    {
        var result = await Save(ValidChange() with
        {
            SupportContact = "  support@example.com \n",
            Terms = new Dictionary<string, string> { [string.Empty] = "  Default terms  ", ["ru-RU"] = "\tУсловия\n" }
        });

        var settings = SavedSettings(result);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(settings.SupportContact, Is.EqualTo("support@example.com"));
            Assert.That(settings.Terms[string.Empty], Is.EqualTo("Default terms"));
            Assert.That(settings.Terms["ru-RU"], Is.EqualTo("Условия"));
        }
    }

    [Test]
    public async Task SaveAsync_WithAnEmptyTermsValue_RemovesItsKey()
    {
        var result = await Save(ValidChange() with
        {
            Terms = new Dictionary<string, string> { [string.Empty] = "Default terms", ["ru-RU"] = "   " }
        });

        Assert.That(SavedSettings(result).Terms.Keys, Is.EqualTo(new[] { string.Empty }));
    }

    [Test]
    public async Task SaveAsync_WithDonationsOnAndPaymentSupportOff_SavesPaymentSupportAsOn()
    {
        var result = await Save(ValidChange() with { PaymentSupportEnabled = false });

        Assert.That(SavedSettings(result).PaymentSupportEnabled, Is.True);
    }

    [Test]
    public async Task SaveAsync_WithDonationsOffAndPaymentSupportOn_LeavesPaymentSupportOn()
    {
        var result = await Save(ValidChange() with { DonationsEnabled = false });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SavedSettings(result).DonationsEnabled, Is.False);
            Assert.That(SavedSettings(result).PaymentSupportEnabled, Is.True);
        }
    }

    [Test]
    public async Task SaveAsync_WithPaymentSupportOff_KeepsTheContactWithoutRequiringIt()
    {
        var withContact = await Save(ValidChange() with { DonationsEnabled = false, PaymentSupportEnabled = false });
        var withoutContact = await Save(ValidChange() with
        {
            DonationsEnabled = false,
            PaymentSupportEnabled = false,
            SupportContact = "   "
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SavedSettings(withContact).SupportContact, Is.EqualTo("support@example.com"));
            Assert.That(SavedSettings(withoutContact).SupportContact, Is.Null);
        }
    }

    [TestCase(0)]
    [TestCase(-5)]
    [TestCase(PaymentLimits.MaxDonationStars + 1)]
    public async Task SaveAsync_WithAnAmountOutOfRange_RejectsItOnce(int amount)
    {
        var result = await Save(ValidChange() with { DonationAmounts = [amount, PaymentLimits.MaxDonationStars + 5] });

        Assert.That(ProblemsOf(result).Select(problem => problem.Kind),
            Is.EqualTo(new[] { PaymentSettingsProblemKind.AmountOutOfRange }));
    }

    [TestCase(1)]
    [TestCase(PaymentLimits.MaxDonationStars)]
    public async Task SaveAsync_WithAmountsOnTheLimits_Saves(int amount)
    {
        var result = await Save(ValidChange() with { DonationAmounts = [amount] });

        Assert.That(result, Is.InstanceOf<PaymentSettingsSaveResult.Saved>());
    }

    [Test]
    public async Task SaveAsync_WithARepeatedAmount_RejectsItAsDuplicate()
    {
        var result = await Save(ValidChange() with { DonationAmounts = [10, 50, 10] });

        Assert.That(ProblemsOf(result).Select(problem => problem.Kind),
            Is.EqualTo(new[] { PaymentSettingsProblemKind.DuplicateAmount }));
    }

    [Test]
    public async Task SaveAsync_WithoutAmounts_RejectsIt()
    {
        var result = await Save(ValidChange() with { DonationAmounts = [] });

        Assert.That(ProblemsOf(result).Select(problem => problem.Kind),
            Is.EqualTo(new[] { PaymentSettingsProblemKind.NoAmounts }));
    }

    [Test]
    public async Task SaveAsync_WithMoreAmountsThanAllowed_RejectsIt()
    {
        var result = await Save(ValidChange() with { DonationAmounts = [1, 2, 3, 4, 5, 6, 7] });

        Assert.That(ProblemsOf(result).Select(problem => problem.Kind),
            Is.EqualTo(new[] { PaymentSettingsProblemKind.TooManyAmounts }));
    }

    [Test]
    public async Task SaveAsync_WithTheMostAmountsAllowed_Saves()
    {
        var result = await Save(ValidChange() with { DonationAmounts = [1, 2, 3, 4, 5, 6] });

        Assert.That(result, Is.InstanceOf<PaymentSettingsSaveResult.Saved>());
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task SaveAsync_WithPaymentSupportOnAndNoContact_RejectsIt(string? contact)
    {
        var result = await Save(ValidChange() with { DonationsEnabled = false, SupportContact = contact });

        Assert.That(ProblemsOf(result).Select(problem => problem.Kind),
            Is.EqualTo(new[] { PaymentSettingsProblemKind.ContactRequired }));
    }

    [Test]
    public async Task SaveAsync_WithATooLongContact_RejectsIt()
    {
        var result = await Save(ValidChange() with
        {
            SupportContact = new string('c', PaymentLimits.MaxSupportContactLength + 1)
        });

        Assert.That(ProblemsOf(result).Select(problem => problem.Kind),
            Is.EqualTo(new[] { PaymentSettingsProblemKind.ContactTooLong }));
    }

    [Test]
    public async Task SaveAsync_WithAContactOfTheLongestLength_Saves()
    {
        var result = await Save(ValidChange() with
        {
            SupportContact = new string('c', PaymentLimits.MaxSupportContactLength)
        });

        Assert.That(result, Is.InstanceOf<PaymentSettingsSaveResult.Saved>());
    }

    [Test]
    public async Task SaveAsync_WithTooLongTerms_RejectsEachTooLongLanguage()
    {
        var tooLong = new string('t', PaymentLimits.MaxTermsLength + 1);
        var result = await Save(ValidChange() with
        {
            Terms = new Dictionary<string, string>
            {
                [string.Empty] = tooLong,
                ["ru-RU"] = "fine",
                ["uk-UA"] = tooLong
            }
        });

        Assert.That(ProblemsOf(result), Is.EquivalentTo(new[]
        {
            new PaymentSettingsProblem(PaymentSettingsProblemKind.TermsTooLong, string.Empty),
            new PaymentSettingsProblem(PaymentSettingsProblemKind.TermsTooLong, "uk-UA")
        }));
    }

    [Test]
    public async Task SaveAsync_WithTermsOfTheLongestLength_Saves()
    {
        var result = await Save(ValidChange() with
        {
            Terms = new Dictionary<string, string> { [string.Empty] = new string('t', PaymentLimits.MaxTermsLength) }
        });

        Assert.That(result, Is.InstanceOf<PaymentSettingsSaveResult.Saved>());
    }

    [Test]
    public async Task SaveAsync_WithSeveralProblems_ListsOneForEachReason()
    {
        var result = await Save(new PaymentSettingsChange
        {
            DonationsEnabled = true,
            DonationAmounts = [],
            SupportContact = null
        });

        Assert.That(ProblemsOf(result).Select(problem => problem.Kind), Is.EquivalentTo(new[]
        {
            PaymentSettingsProblemKind.NoAmounts,
            PaymentSettingsProblemKind.ContactRequired
        }));
    }

    [Test]
    public async Task SaveAsync_WhenRejected_LeavesTheStoredAndCachedSettingsUnchanged()
    {
        await Save(ValidChange());
        _store.ClearReceivedCalls();

        var result = await Save(ValidChange() with { DonationsEnabled = false, DonationAmounts = [] });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.InstanceOf<PaymentSettingsSaveResult.Rejected>());
            Assert.That(_service.GetCachedSettings(BotName).DonationsEnabled, Is.True);
            Assert.That(_service.GetCachedSettings(BotName).DonationAmounts, Is.EqualTo(new[] { 10, 50 }));
        }

        await _store.DidNotReceiveWithAnyArgs().UpsertAsync(default!, default);
    }

    [Test]
    public async Task SaveAsync_WhenTheStoreFails_RejectsAsStoreUnavailableAndKeepsTheCache()
    {
        await Save(ValidChange());
        var failure = new PersistenceException("Could not store.");
        _store.UpsertAsync(Arg.Any<PaymentSettings>(), Arg.Any<CancellationToken>()).ThrowsAsync(failure);

        var result = await Save(ValidChange() with { DonationsEnabled = false, DonationAmounts = [7] });

        var error = _logger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Error);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ProblemsOf(result).Select(problem => problem.Kind),
                Is.EqualTo(new[] { PaymentSettingsProblemKind.StoreUnavailable }));
            Assert.That(_service.GetCachedSettings(BotName).DonationsEnabled, Is.True);
            Assert.That(error.Exception, Is.SameAs(failure));
        }
    }

    [Test]
    public async Task SaveAsync_LogsTheChangeWithTheBotTheAdministratorAndTheChangedFields()
    {
        await Save(ValidChange());

        var entry = _logger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Information);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Message, Does.Contain(BotName));
            Assert.That(entry.Message, Does.Contain(Administrator));
            Assert.That(entry.Message, Does.Contain(nameof(PaymentSettings.DonationsEnabled)));
            Assert.That(entry.Message, Does.Contain(nameof(PaymentSettings.SupportContact)));
            Assert.That(entry.Message, Does.Not.Contain(nameof(PaymentSettings.Terms)));
        }
    }

    [Test]
    public async Task SaveAsync_WithoutAnyChange_LogsThatNoFieldsChanged()
    {
        await Save(ValidChange());
        var logged = _logger.Collector.Count;

        await Save(ValidChange());

        var entry = _logger.Collector.GetSnapshot().Skip(logged).Single();
        Assert.That(entry.Message, Does.Contain("no fields"));
    }

    [Test]
    public async Task SaveAsync_WhenRejected_LogsTheBotTheAdministratorAndTheProblemsAtInformation()
    {
        await Save(ValidChange() with { DonationAmounts = [] });

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(entry.Message, Does.Contain(BotName));
            Assert.That(entry.Message, Does.Contain(Administrator));
            Assert.That(entry.Message, Does.Contain(nameof(PaymentSettingsProblemKind.NoAmounts)));
        }
    }

    [Test]
    public async Task SaveAsync_RecordsTheNamesOfTheChangedSettings()
    {
        await Save(ValidChange());
        _entries.Clear();

        await Save(ValidChange() with { DonationAmounts = [7] });

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Administrator, Is.EqualTo(Administrator));
            Assert.That(entry.BotName, Is.EqualTo(BotName));
            Assert.That(entry.Action, Is.EqualTo(AdminActions.SettingsSave));
            Assert.That(entry.Target, Is.EqualTo("Payments"));
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Done));
            Assert.That(entry.Reason, Is.Null);
            Assert.That(entry.Details, Is.EqualTo(new[] { new AdminHistoryDetail("changed", "DonationAmounts") }));
        }
    }

    [Test]
    public async Task SaveAsync_WhenTheStoreFails_RecordsItAsFailed()
    {
        _store.UpsertAsync(Arg.Any<PaymentSettings>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new PersistenceException("Could not store."));

        await Save(ValidChange());

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Target, Is.EqualTo("Payments"));
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Failed));
            Assert.That(entry.Reason, Is.EqualTo("StoreUnavailable"));
            Assert.That(entry.Details, Is.Not.Empty);
        }
    }

    [Test]
    public async Task SaveAsync_WithRejectedValuesOrNoChange_RecordsNothing()
    {
        await Save(ValidChange() with { DonationAmounts = [] });
        Assert.That(_entries, Is.Empty);

        await Save(ValidChange());
        _entries.Clear();
        await Save(ValidChange());

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task SaveAsync_RecordsNoAmountContactOrTerms()
    {
        await Save(ValidChange() with
        {
            DonationAmounts = [4321],
            SupportContact = "contact-value",
            Terms = new Dictionary<string, string> { [string.Empty] = "terms-value" }
        });

        Assert.That(
            JsonSerializer.Serialize(_entries.Single()),
            Does.Not.Contain("4321").And.Not.Contain("contact-value").And.Not.Contain("terms-value"));
    }
}
