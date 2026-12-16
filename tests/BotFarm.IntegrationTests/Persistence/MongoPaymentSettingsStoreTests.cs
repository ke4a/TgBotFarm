using BotFarm.Core.Models;
using BotFarm.Core.Services;
using MongoDB.Driver;

namespace BotFarm.IntegrationTests.Persistence;

/// <summary>
/// Runs the store of each bot's payment settings against a real MongoDB server.
/// </summary>
[TestFixture]
public class MongoPaymentSettingsStoreTests
{
    private string _databaseName = null!;
    private MongoPaymentSettingsStore _store = null!;

    [SetUp]
    public void SetUp()
    {
        _databaseName = $"botpayments_{Guid.NewGuid():N}";
        _store = new MongoPaymentSettingsStore(new ControlDatabase(() => MongoServer.Client.GetDatabase(_databaseName)));
    }

    [TearDown]
    public Task TearDown()
    {
        return MongoServer.Client.DropDatabaseAsync(_databaseName);
    }

    [Test]
    public async Task UpsertAsync_ThenGetAsync_ReturnsTheStoredSettings()
    {
        var settings = Settings("TestBot", donationsEnabled: true);

        await _store.UpsertAsync(settings);

        var stored = await _store.GetAsync("TestBot");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored?.BotName, Is.EqualTo("TestBot"));
            Assert.That(stored?.DonationsEnabled, Is.True);
            Assert.That(stored?.DonationAmounts, Is.EqualTo(new[] { 5, 25 }));
            Assert.That(stored?.PaymentSupportEnabled, Is.True);
            Assert.That(stored?.SupportContact, Is.EqualTo("support@example.com"));
            Assert.That(stored?.Terms, Is.EquivalentTo(settings.Terms));
            Assert.That(stored?.UpdatedAtUtc, Is.EqualTo(settings.UpdatedAtUtc));
            Assert.That(stored?.UpdatedBy, Is.EqualTo("admin"));
        }
    }

    [Test]
    public async Task GetAsync_ForABotWithoutSettings_ReturnsNull()
    {
        await _store.UpsertAsync(Settings("OtherBot", donationsEnabled: true));

        Assert.That(await _store.GetAsync("TestBot"), Is.Null);
    }

    [Test]
    public async Task UpsertAsync_ReplacesOnlyTheSettingsOfThatBot()
    {
        await _store.UpsertAsync(Settings("TestBot", donationsEnabled: true));
        await _store.UpsertAsync(Settings("OtherBot", donationsEnabled: true));
        var replacement = Settings("TestBot", donationsEnabled: false) with
        {
            DonationAmounts = [100],
            Terms = new Dictionary<string, string>()
        };

        await _store.UpsertAsync(replacement);

        var replaced = await _store.GetAsync("TestBot");
        var other = await _store.GetAsync("OtherBot");
        var documents = await MongoServer.Client.GetDatabase(_databaseName)
            .GetCollection<PaymentSettings>(MongoPaymentSettingsStore.SettingsCollectionName)
            .CountDocumentsAsync(FilterDefinition<PaymentSettings>.Empty);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(replaced?.DonationsEnabled, Is.False);
            Assert.That(replaced?.DonationAmounts, Is.EqualTo(new[] { 100 }));
            Assert.That(replaced?.Terms, Is.Empty);
            Assert.That(other?.DonationsEnabled, Is.True);
            Assert.That(other?.DonationAmounts, Is.EqualTo(new[] { 5, 25 }));
            Assert.That(documents, Is.EqualTo(2));
        }
    }

    private static PaymentSettings Settings(string botName, bool donationsEnabled)
    {
        return new PaymentSettings
        {
            BotName = botName,
            DonationsEnabled = donationsEnabled,
            DonationAmounts = [5, 25],
            PaymentSupportEnabled = true,
            SupportContact = "support@example.com",
            Terms = new Dictionary<string, string> { [string.Empty] = "Default terms", ["ru-RU"] = "Условия" },
            UpdatedAtUtc = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            UpdatedBy = "admin"
        };
    }
}
