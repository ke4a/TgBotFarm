using BotFarm.Core.Models;
using BotFarm.Core.Services;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BotFarm.IntegrationTests.Persistence;

/// <summary>
/// Runs the store of the app settings against a real MongoDB server.
/// </summary>
[TestFixture]
public class MongoAppSettingsStoreTests
{
    private static readonly DateTime UpdatedAt = new(2026, 12, 1, 8, 30, 15, 250, DateTimeKind.Utc);

    private string _databaseName = null!;
    private IMongoDatabase _database = null!;
    private MongoAppSettingsStore _store = null!;

    [SetUp]
    public void SetUp()
    {
        _databaseName = $"appsettings_{Guid.NewGuid():N}";
        _database = MongoServer.Client.GetDatabase(_databaseName);
        _store = new MongoAppSettingsStore(new ControlDatabase(() => _database));
    }

    [TearDown]
    public Task TearDown()
    {
        return MongoServer.Client.DropDatabaseAsync(_databaseName);
    }

    [Test]
    public async Task GetAllAsync_WithoutSavedSettings_ReturnsNothing()
    {
        Assert.That(await _store.GetAllAsync(), Is.Empty);
    }

    [Test]
    public async Task ReplaceAsync_StoresTheDocumentAndThenReplacesItAsAWhole()
    {
        var first = Backups(keepOnServer: 3, keepRemote: 40) with { Version = 1 };
        var second = Backups(keepOnServer: 5, keepRemote: null) with { Version = 2 };

        await _store.ReplaceAsync(first);
        var afterFirst = await _store.GetAllAsync();
        await _store.ReplaceAsync(second);
        var afterSecond = await _store.GetAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(afterFirst, Is.EqualTo(new[] { first }));
            Assert.That(afterSecond, Is.EqualTo(new[] { second }));
        }
    }

    [Test]
    public async Task ReplaceAsync_KeepsEveryGroupInItsOwnDocument()
    {
        var backups = Backups(keepOnServer: 3);
        var sftp = new SftpSettingsDocument
        {
            Host = "sftp.example.test",
            Port = 2222,
            UserName = "backup",
            RemoteFolder = "copies",
            HostKeyFingerprint = "SHA256:test",
            ProtectedPassword = "protected-password",
            ProtectedPrivateKey = "protected-key",
            ProtectedPrivateKeyPassphrase = "protected-passphrase",
            UpdatedAtUtc = UpdatedAt,
            UpdatedBy = "alice"
        };
        var app = new AppGroupSettingsDocument
        {
            MemoryThresholdMb = 1024,
            RestartEveryHours = 24,
            UpdatedAtUtc = UpdatedAt,
            UpdatedBy = "alice"
        };
        var logging = new LoggingSettingsDocument { MinimumLevel = "Debug", UpdatedAtUtc = UpdatedAt, UpdatedBy = "alice" };

        await _store.ReplaceAsync(backups);
        await _store.ReplaceAsync(sftp);
        await _store.ReplaceAsync(app);
        await _store.ReplaceAsync(logging);

        var stored = await _store.GetAllAsync();
        Assert.That(stored, Is.EquivalentTo(new AppSettingsDocument[] { backups, sftp, app, logging }));
    }

    [Test]
    public async Task ReplaceAsync_StoresTheDocumentInTheAppSettingsCollectionKeyedByGroupWithoutDiscriminator()
    {
        await _store.ReplaceAsync(Backups(keepOnServer: 3, keepRemote: null) with { Version = 1 });

        var documents = await _database.GetCollection<BsonDocument>("AppSettings")
            .Find(FilterDefinition<BsonDocument>.Empty)
            .ToListAsync();

        var expected = new BsonDocument
        {
            { "_id", "backups" },
            { "version", 1L },
            { "updatedAtUtc", new BsonDateTime(UpdatedAt) },
            { "updatedBy", "alice" },
            { "keepOnServer", 3 }
        };
        Assert.That(documents, Is.EqualTo(new[] { expected }));
    }

    [Test]
    public async Task GetAllAsync_IgnoresDocumentsThatAreNotAGroupAndFieldsItDoesNotKnow()
    {
        var collection = _database.GetCollection<BsonDocument>("AppSettings");
        await collection.InsertManyAsync(
        [
            new BsonDocument { { "_id", "other" }, { "version", 1L } },
            new BsonDocument { { "_id", "app" }, { "version", 2L }, { "updatedBy", "bob" }, { "removedField", true } }
        ]);

        var stored = await _store.GetAllAsync();

        Assert.That(
            stored,
            Is.EqualTo(new[]
            {
                new AppGroupSettingsDocument { Version = 2, UpdatedBy = "bob" }
            }));
    }

    [Test]
    public async Task DeleteAsync_RemovesOnlyTheGroupsDocument()
    {
        await _store.ReplaceAsync(Backups(keepOnServer: 3));
        await _store.ReplaceAsync(new LoggingSettingsDocument { MinimumLevel = "Debug" });

        await _store.DeleteAsync(AppSettingsGroup.Backups);

        var stored = await _store.GetAllAsync();
        Assert.That(stored.Select(document => document.Group), Is.EqualTo(new[] { AppSettingsGroup.Logging }));
    }

    [Test]
    public async Task DeleteAsync_WhileNothingIsStored_Succeeds()
    {
        await _store.DeleteAsync(AppSettingsGroup.Backups);

        Assert.That(await _store.GetAllAsync(), Is.Empty);
    }

    private static BackupSettingsDocument Backups(int? keepOnServer = null, int? keepRemote = 30) =>
        new()
        {
            KeepOnServer = keepOnServer,
            KeepRemote = keepRemote,
            UpdatedAtUtc = UpdatedAt,
            UpdatedBy = "alice"
        };
}
