using BotFarm.Core.Models;
using BotFarm.Core.Services;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BotFarm.IntegrationTests.Persistence;

/// <summary>
/// Runs the store of the farm's copy status against a real MongoDB server.
/// </summary>
[TestFixture]
public class MongoRemoteCopyStatusStoreTests
{
    private static readonly DateTime FailedAt = new(2026, 11, 28, 6, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime LaterAt = new(2026, 11, 28, 7, 0, 0, DateTimeKind.Utc);

    private string _databaseName = null!;
    private MongoRemoteCopyStatusStore _store = null!;

    private IMongoCollection<BsonDocument> Documents =>
        MongoServer.Client.GetDatabase(_databaseName)
            .GetCollection<BsonDocument>(MongoRemoteCopyStatusStore.CollectionName);

    [SetUp]
    public void SetUp()
    {
        _databaseName = $"copystatus_{Guid.NewGuid():N}";
        _store = new MongoRemoteCopyStatusStore(new ControlDatabase(() => MongoServer.Client.GetDatabase(_databaseName)));
    }

    [TearDown]
    public Task TearDown() => MongoServer.Client.DropDatabaseAsync(_databaseName);

    [Test]
    public async Task GetAsync_WithNoOutcomeYet_ReturnsNull()
    {
        Assert.That(await _store.GetAsync(), Is.Null);
    }

    [Test]
    public async Task RecordCopyFailureAsync_StoresTheStatusInTheCloudCopyStatusCollection()
    {
        await _store.RecordCopyFailureAsync("TestBot", "20261128050000.zip", BackupOperationFailure.Network, FailedAt);

        var names = await (await MongoServer.Client.GetDatabase(_databaseName).ListCollectionNamesAsync()).ToListAsync();
        Assert.That(names, Is.EqualTo(new[] { "CloudCopyStatus" }));
    }

    [Test]
    public async Task RecordCopyFailureAsync_WithNoStoredStatus_CreatesItUnderTheFixedKey()
    {
        await _store.RecordCopyFailureAsync("TestBot", "20261128050000.zip", BackupOperationFailure.Network, FailedAt);

        var documents = await Documents.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
        var stored = await _store.GetAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(documents.Select(document => document["_id"]), Is.EqualTo(new[] { new BsonString("copy-status") }));
            Assert.That(documents[0]["FailedCopies"]["TestBot"][0]["Reason"], Is.EqualTo(new BsonString("Network")));
            Assert.That(stored!.LastSuccessAt, Is.Null);
            Assert.That(stored.FailedCopies["TestBot"], Is.EqualTo(new[]
            {
                Failure("20261128050000.zip", BackupOperationFailure.Network, FailedAt)
            }));
            Assert.That(stored.AlertedBots, Is.Empty);
        }
    }

    [Test]
    public async Task RecordCopySuccessAsync_WithNoStoredStatus_CreatesItWithTheLastSuccess()
    {
        await _store.RecordCopySuccessAsync("TestBot", "20261128050000.zip", LaterAt);

        var stored = await _store.GetAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Documents.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty), Is.EqualTo(1));
            Assert.That(stored!.LastSuccessAt, Is.EqualTo(LaterAt));
            Assert.That(stored.FailedCopies, Is.Empty);
            Assert.That(stored.AlertedBots, Is.Empty);
        }
    }

    [Test]
    public async Task RecordCopyFailureAsync_ReplacesTheEarlierFailureOfTheSameArchive()
    {
        await _store.RecordCopyFailureAsync("TestBot", "20261128050000.zip", BackupOperationFailure.Network, FailedAt);
        await _store.RecordCopyFailureAsync("TestBot", "20261127050000.zip", BackupOperationFailure.Network, FailedAt);
        await _store.RecordCopyFailureAsync("OtherBot", "20261128050000.zip", BackupOperationFailure.Network, FailedAt);

        await _store.RecordCopyFailureAsync("TestBot", "20261128050000.zip", BackupOperationFailure.HostKeyMismatch, LaterAt);

        var stored = await _store.GetAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored!.FailedCopies["TestBot"], Is.EquivalentTo(new[]
            {
                Failure("20261127050000.zip", BackupOperationFailure.Network, FailedAt),
                Failure("20261128050000.zip", BackupOperationFailure.HostKeyMismatch, LaterAt)
            }));
            Assert.That(stored.FailedCopies["OtherBot"], Is.EqualTo(new[]
            {
                Failure("20261128050000.zip", BackupOperationFailure.Network, FailedAt)
            }));
        }
    }

    [Test]
    public async Task RecordCopySuccessAsync_RemovesTheArchivesFailureAndTheAlertedBotAndSetsLastSuccessAt()
    {
        await _store.RecordCopyFailureAsync("TestBot", "20261128050000.zip", BackupOperationFailure.AccessRejected, FailedAt);
        await _store.RecordCopyFailureAsync("TestBot", "20261127050000.zip", BackupOperationFailure.AccessRejected, FailedAt);
        await _store.TryAddAlertedBotAsync("TestBot");
        await _store.TryAddAlertedBotAsync("OtherBot");

        await _store.RecordCopySuccessAsync("TestBot", "20261128050000.zip", LaterAt);

        var stored = await _store.GetAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored!.LastSuccessAt, Is.EqualTo(LaterAt));
            Assert.That(stored.FailedCopies["TestBot"], Is.EqualTo(new[]
            {
                Failure("20261127050000.zip", BackupOperationFailure.AccessRejected, FailedAt)
            }));
            Assert.That(stored.AlertedBots, Is.EqualTo(new[] { "OtherBot" }));
        }
    }

    [Test]
    public async Task RemoveFailuresAsync_RemovesTheNamedEntriesOnly()
    {
        await _store.RecordCopyFailureAsync("TestBot", "20261126050000.zip", BackupOperationFailure.Network, FailedAt);
        await _store.RecordCopyFailureAsync("TestBot", "20261127050000.zip", BackupOperationFailure.Network, FailedAt);
        await _store.RecordCopyFailureAsync("TestBot", "20261128050000.zip", BackupOperationFailure.Network, FailedAt);
        await _store.RecordCopyFailureAsync("OtherBot", "20261126050000.zip", BackupOperationFailure.Network, FailedAt);

        await _store.RemoveFailuresAsync("TestBot", ["20261126050000.zip", "20261128050000.zip"]);

        var stored = await _store.GetAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored!.FailedCopies["TestBot"].Select(failure => failure.BackupName),
                Is.EqualTo(new[] { "20261127050000.zip" }));
            Assert.That(stored.FailedCopies["OtherBot"].Select(failure => failure.BackupName),
                Is.EqualTo(new[] { "20261126050000.zip" }));
        }
    }

    [Test]
    public async Task RemoveFailuresAsync_WithNoStoredStatus_CreatesAnEmptyStatus()
    {
        await _store.RemoveFailuresAsync("TestBot", ["20261128050000.zip"]);

        var stored = await _store.GetAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored, Is.Not.Null);
            Assert.That(stored!.LastSuccessAt, Is.Null);
            Assert.That(stored.AlertedBots, Is.Empty);
        }
    }

    [Test]
    public async Task TryAddAlertedBotAsync_WithNoStoredStatus_ReturnsTrueOnceThenFalse()
    {
        var first = await _store.TryAddAlertedBotAsync("TestBot");
        var second = await _store.TryAddAlertedBotAsync("TestBot");
        var other = await _store.TryAddAlertedBotAsync("OtherBot");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.True);
            Assert.That(second, Is.False);
            Assert.That(other, Is.True);
            Assert.That((await _store.GetAsync())!.AlertedBots, Is.EqualTo(new[] { "TestBot", "OtherBot" }));
        }
    }

    [Test]
    public async Task TryAddAlertedBotAsync_AfterACopySucceeded_ReturnsTrueAgain()
    {
        await _store.TryAddAlertedBotAsync("TestBot");
        await _store.RecordCopySuccessAsync("TestBot", "20261128050000.zip", LaterAt);

        Assert.That(await _store.TryAddAlertedBotAsync("TestBot"), Is.True);
    }

    [Test]
    public async Task ConcurrentUpdates_AreAllKept()
    {
        await Task.WhenAll(Enumerable.Range(0, 20).Select(index => _store.RecordCopyFailureAsync(
            "TestBot", $"202611{index + 10:D2}050000.zip", BackupOperationFailure.Network, FailedAt)));

        var stored = await _store.GetAsync();
        Assert.That(stored!.FailedCopies["TestBot"], Has.Count.EqualTo(20));
    }

    private static BackupCopyFailure Failure(string backupName, BackupOperationFailure reason, DateTime at) =>
        new() { BackupName = backupName, Reason = reason, At = at };
}
