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
        Assert.That(await ReadAllAsync(), Is.Empty);
    }

    [Test]
    public async Task ReplaceAsync_FirstSave_InsertsVersionOneWhateverTheDocumentCarries()
    {
        var saved = await _store.ReplaceAsync(Backups(keepOnServer: 3) with { Version = 99 }, expectedVersion: 0);

        var stored = await ReadAllAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved, Is.True);
            Assert.That(stored, Is.EqualTo(new[] { Backups(keepOnServer: 3) with { Version = 1 } }));
        }
    }

    [Test]
    public async Task ReplaceAsync_WithTheCurrentVersion_ReplacesTheDocumentAndIncrementsTheVersion()
    {
        await _store.ReplaceAsync(Backups(keepOnServer: 3, keepRemote: 40), expectedVersion: 0);

        var saved = await _store.ReplaceAsync(Backups(keepOnServer: 5), expectedVersion: 1);

        var stored = await ReadAllAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved, Is.True);
            Assert.That(stored, Is.EqualTo(new[] { Backups(keepOnServer: 5) with { Version = 2 } }));
        }
    }

    [Test]
    public async Task ReplaceAsync_WithAStaleVersion_ReportsAConflictAndChangesNothing()
    {
        await _store.ReplaceAsync(Backups(keepOnServer: 3), expectedVersion: 0);
        await _store.ReplaceAsync(Backups(keepOnServer: 4), expectedVersion: 1);

        var saved = await _store.ReplaceAsync(Backups(keepOnServer: 9), expectedVersion: 1);

        Assert.That(saved, Is.False);
        Assert.That(await ReadAllAsync(), Is.EqualTo(new[] { Backups(keepOnServer: 4) with { Version = 2 } }));
    }

    [Test]
    public async Task ReplaceAsync_FirstSaveOfAGroupThatIsAlreadyStored_ReportsAConflictAndChangesNothing()
    {
        await _store.ReplaceAsync(Backups(keepOnServer: 3), expectedVersion: 0);

        var saved = await _store.ReplaceAsync(Backups(keepOnServer: 9), expectedVersion: 0);

        Assert.That(saved, Is.False);
        Assert.That(await ReadAllAsync(), Is.EqualTo(new[] { Backups(keepOnServer: 3) with { Version = 1 } }));
    }

    [Test]
    public async Task ReplaceAsync_WithAVersionForAGroupThatIsNotStored_ReportsAConflictAndInsertsNothing()
    {
        var saved = await _store.ReplaceAsync(Backups(keepOnServer: 3), expectedVersion: 4);

        Assert.That(saved, Is.False);
        Assert.That(await ReadAllAsync(), Is.Empty);
    }

    [Test]
    public async Task ReplaceAsync_ConcurrentFirstSaves_LetExactlyOneSucceed()
    {
        var results = await Task.WhenAll(Enumerable.Range(1, 8)
            .Select(keepOnServer => Task.Run(() => _store.ReplaceAsync(Backups(keepOnServer), expectedVersion: 0))));

        var stored = await ReadAllAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(results.Count(saved => saved), Is.EqualTo(1));
            Assert.That(stored, Has.Count.EqualTo(1));
            Assert.That(stored[0].Version, Is.EqualTo(1));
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

        await _store.ReplaceAsync(backups, 0);
        await _store.ReplaceAsync(sftp, 0);
        await _store.ReplaceAsync(app, 0);
        await _store.ReplaceAsync(logging, 0);

        var stored = await ReadAllAsync();
        Assert.That(
            stored,
            Is.EquivalentTo(new AppSettingsDocument[]
            {
                backups with { Version = 1 },
                sftp with { Version = 1 },
                app with { Version = 1 },
                logging with { Version = 1 }
            }));
    }

    [Test]
    public async Task ReplaceAsync_StoresTheDocumentInTheAppSettingsCollectionKeyedByGroupWithoutDiscriminator()
    {
        await _store.ReplaceAsync(Backups(keepOnServer: 3, keepRemote: null), expectedVersion: 0);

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

        var stored = await ReadAllAsync();

        Assert.That(
            stored,
            Is.EqualTo(new[]
            {
                new AppGroupSettingsDocument { Version = 2, UpdatedBy = "bob" }
            }));
    }

    [Test]
    public async Task DeleteAsync_WithTheCurrentVersion_RemovesTheDocument()
    {
        await _store.ReplaceAsync(Backups(keepOnServer: 3), expectedVersion: 0);
        await _store.ReplaceAsync(new LoggingSettingsDocument { MinimumLevel = "Debug" }, expectedVersion: 0);

        var deleted = await _store.DeleteAsync(AppSettingsGroup.Backups, expectedVersion: 1);

        var stored = await ReadAllAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(deleted, Is.True);
            Assert.That(stored.Select(document => document.Group), Is.EqualTo(new[] { AppSettingsGroup.Logging }));
        }
    }

    [Test]
    public async Task DeleteAsync_WithAStaleVersion_ReportsAConflictAndChangesNothing()
    {
        await _store.ReplaceAsync(Backups(keepOnServer: 3), expectedVersion: 0);
        await _store.ReplaceAsync(Backups(keepOnServer: 4), expectedVersion: 1);

        var deleted = await _store.DeleteAsync(AppSettingsGroup.Backups, expectedVersion: 1);

        Assert.That(deleted, Is.False);
        Assert.That(await ReadAllAsync(), Is.EqualTo(new[] { Backups(keepOnServer: 4) with { Version = 2 } }));
    }

    [Test]
    public async Task DeleteAsync_WithVersionZeroWhileTheGroupIsStoredWithAVersion_DeletesNothing()
    {
        await _store.ReplaceAsync(Backups(keepOnServer: 3), expectedVersion: 0);

        var deleted = await _store.DeleteAsync(AppSettingsGroup.Backups, expectedVersion: 0);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(deleted, Is.True);
            Assert.That(await ReadAllAsync(), Is.EqualTo(new[] { Backups(keepOnServer: 3) with { Version = 1 } }));
        }
    }

    [Test]
    public async Task DeleteAsync_WithVersionZeroWhileNothingIsStored_Succeeds()
    {
        Assert.That(await _store.DeleteAsync(AppSettingsGroup.Backups, expectedVersion: 0), Is.True);
    }

    [Test]
    public async Task DeleteAsync_WithAVersionWhileNothingIsStored_ReportsAConflict()
    {
        Assert.That(await _store.DeleteAsync(AppSettingsGroup.Backups, expectedVersion: 2), Is.False);
    }

    [Test]
    public async Task GetAllAsync_ADocumentWithAValueOfTheWrongType_ComesBackWithoutSettingsAndTheVersionWhileTheOtherGroupsAreRead()
    {
        var collection = _database.GetCollection<BsonDocument>(MongoAppSettingsStore.CollectionName);
        await collection.InsertManyAsync(
        [
            new BsonDocument { { "_id", "backups" }, { "version", 2L }, { "keepOnServer", "abc" }, { "keepRemote", 12 } },
            new BsonDocument { { "_id", "app" }, { "version", 1L }, { "restartEveryHours", 24 } }
        ]);

        var reads = await _store.GetAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(reads, Has.Count.EqualTo(2));
            var backups = reads.Single(read => read.Document.Group == AppSettingsGroup.Backups);
            Assert.That(backups.Document, Is.EqualTo(new BackupSettingsDocument { Version = 2 }));
            Assert.That(backups.ReadFailure, Is.Not.Null);
            var app = reads.Single(read => read.Document.Group == AppSettingsGroup.App);
            Assert.That(app.Document, Is.EqualTo(new AppGroupSettingsDocument { Version = 1, RestartEveryHours = 24 }));
            Assert.That(app.ReadFailure, Is.Null);
        }
    }

    [Test]
    public async Task ReplaceAsync_OverAnUnreadableDocumentAtItsVersion_ReplacesIt()
    {
        var collection = _database.GetCollection<BsonDocument>(MongoAppSettingsStore.CollectionName);
        await collection.InsertOneAsync(new BsonDocument { { "_id", "backups" }, { "version", 3L }, { "keepOnServer", "abc" } });

        var read = (await _store.GetAllAsync()).Single();
        var saved = await _store.ReplaceAsync(Backups(keepOnServer: 3), expectedVersion: read.Document.Version);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(read.ReadFailure, Is.Not.Null);
            Assert.That(saved, Is.True);
            Assert.That(await ReadAllAsync(), Is.EqualTo(new[] { Backups(keepOnServer: 3) with { Version = 4 } }));
        }
    }

    [Test]
    public async Task DeleteAsync_OverAnUnreadableDocumentAtItsVersion_RemovesIt()
    {
        var collection = _database.GetCollection<BsonDocument>(MongoAppSettingsStore.CollectionName);
        await collection.InsertOneAsync(new BsonDocument { { "_id", "backups" }, { "version", 3L }, { "keepOnServer", "abc" } });

        var read = (await _store.GetAllAsync()).Single();
        var deleted = await _store.DeleteAsync(AppSettingsGroup.Backups, read.Document.Version);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(read.Document.Version, Is.EqualTo(3));
            Assert.That(deleted, Is.True);
            Assert.That(await collection.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty), Is.Zero);
        }
    }

    [TestCase("abc")]
    [TestCase(-3L)]
    [TestCase(2.5)]
    [TestCase(3)]
    [TestCase(null)]
    public async Task ReplaceAsync_AtVersionZeroOverAnUnreadableDocumentWithoutAReadableVersion_ReplacesIt(object? version)
    {
        await InsertBackupsWithVersionAsync(version);

        var read = (await _store.GetAllAsync()).Single();
        var saved = await _store.ReplaceAsync(Backups(keepOnServer: 3), expectedVersion: read.Document.Version);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(read.Document.Version, Is.Zero);
            Assert.That(read.ReadFailure, Is.Not.Null);
            Assert.That(saved, Is.True);
            Assert.That(await ReadAllAsync(), Is.EqualTo(new[] { Backups(keepOnServer: 3) with { Version = 1 } }));
        }
    }

    [TestCase("abc")]
    [TestCase(-3L)]
    [TestCase(2.5)]
    [TestCase(3)]
    [TestCase(null)]
    public async Task DeleteAsync_AtVersionZeroOverAnUnreadableDocumentWithoutAReadableVersion_RemovesIt(object? version)
    {
        await InsertBackupsWithVersionAsync(version);

        var read = (await _store.GetAllAsync()).Single();
        var deleted = await _store.DeleteAsync(AppSettingsGroup.Backups, read.Document.Version);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(read.Document.Version, Is.Zero);
            Assert.That(deleted, Is.True);
            Assert.That(await ReadAllAsync(), Is.Empty);
        }
    }

    private Task InsertBackupsWithVersionAsync(object? version)
    {
        var document = new BsonDocument { { "_id", "backups" }, { "keepRemote", 12 }, { "updatedAtUtc", "yesterday" } };
        if (version is not null)
        {
            document.Add("version", BsonValue.Create(version));
        }

        return _database.GetCollection<BsonDocument>(MongoAppSettingsStore.CollectionName).InsertOneAsync(document);
    }

    private async Task<IReadOnlyList<AppSettingsDocument>> ReadAllAsync() =>
        (await _store.GetAllAsync()).Select(read => read.Document).ToList();

    private static BackupSettingsDocument Backups(int? keepOnServer = null, int? keepRemote = 30) =>
        new()
        {
            KeepOnServer = keepOnServer,
            KeepRemote = keepRemote,
            UpdatedAtUtc = UpdatedAt,
            UpdatedBy = "alice"
        };
}
