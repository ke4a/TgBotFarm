using BotFarm.Core.Abstractions;
using BotFarm.Core.Base;
using BotFarm.Core.Models;
using BotFarm.TestKit;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using NSubstitute;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class MongoDbDatabaseServiceTests
{
    private TestableMongoDbDatabaseService _service = null!;
    private ILogger<MongoDbDatabaseService> _logger = null!;
    private IMongoClient _client = null!;
    private IMongoDatabase _mockDatabase = null!;
    private IMongoCollection<ChatSettings> _mockBaseSettingsCollection = null!;
    private HybridCache _hybridCache = null!;
    private HybridCacheScope _hybridCacheScope = null!;

    private static void SetupFind<TDocument, TProjection>(
        IMongoCollection<TDocument> collection,
        IAsyncCursor<TProjection> cursor)
    {
        collection.FindAsync<TProjection>(
                Arg.Any<FilterDefinition<TDocument>>(),
                Arg.Any<FindOptions<TDocument, TProjection>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(cursor));
    }

    private class TestableMongoDbDatabaseService : MongoDbDatabaseService
    {
        public TestableMongoDbDatabaseService(
            IMongoClient client,
            ILogger<MongoDbDatabaseService> logger,
            HybridCache cache) : base(new BotIdentity("TestDatabase"), client, logger, cache)
        {
        }

        public IMongoDatabase GetInstance()
        {
            return Instance;
        }

        public List<(long FromChatId, long ToChatId)> MigrateBotChatDataCalls { get; } = [];

        public Func<Task> OnMigrateBotChatData { get; set; } = () => Task.CompletedTask;

        protected override Task MigrateBotChatData(long fromChatId, long toChatId)
        {
            MigrateBotChatDataCalls.Add((fromChatId, toChatId));
            return OnMigrateBotChatData();
        }

        public List<long> DeleteBotChatDataCalls { get; } = [];

        public Func<Task> OnDeleteBotChatData { get; set; } = () => Task.CompletedTask;

        protected override Task DeleteBotChatData(long chatId)
        {
            DeleteBotChatDataCalls.Add(chatId);
            return OnDeleteBotChatData();
        }
    }

    private class DefaultHookMongoDbDatabaseService : MongoDbDatabaseService
    {
        public DefaultHookMongoDbDatabaseService(
            IMongoClient client,
            ILogger<MongoDbDatabaseService> logger,
            HybridCache cache) : base(new BotIdentity("TestDatabase"), client, logger, cache)
        {
        }

        public Task TestMigrateBotChatData(long fromChatId, long toChatId)
        {
            return MigrateBotChatData(fromChatId, toChatId);
        }

        public Task TestDeleteBotChatData(long chatId)
        {
            return DeleteBotChatData(chatId);
        }
    }

    [SetUp]
    public void SetUp()
    {
        _logger = Substitute.For<ILogger<MongoDbDatabaseService>>();
        _client = Substitute.For<IMongoClient>();
        _mockDatabase = Substitute.For<IMongoDatabase>();
        _mockBaseSettingsCollection = Substitute.For<IMongoCollection<ChatSettings>>();

        _hybridCacheScope = HybridCacheScope.Create();
        _hybridCache = _hybridCacheScope.Cache;

        _client.GetDatabase("testdatabase", null).Returns(_mockDatabase);

        _service = new TestableMongoDbDatabaseService(
            _client,
            _logger,
            _hybridCache);
    }

    [TearDown]
    public void TearDown()
    {
        _hybridCacheScope.Dispose();
    }

    [Test]
    public void Constructor_ObtainsDatabaseHandleOnce()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_service.GetInstance(), Is.SameAs(_mockDatabase));
            Assert.That(_service.DatabaseName, Is.EqualTo("testdatabase"));
        }

        _client.Received(1).GetDatabase("testdatabase", null);
    }

    [Test]
    public void DatabaseService_DoesNotExposeConnectionLifecycleMethods()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(typeof(IDatabaseService).GetMethod("Disconnect"), Is.Null);
            Assert.That(typeof(IDatabaseService).GetMethod("Reconnect"), Is.Null);
            Assert.That(typeof(MongoDbDatabaseService).GetMethod("Disconnect"), Is.Null);
            Assert.That(typeof(MongoDbDatabaseService).GetMethod("Reconnect"), Is.Null);
        }
    }

    [Test]
    public async Task GetDatabaseStats_WithValidInstance_ReturnsMappedStats()
    {
        // Arrange
        var statsDocument = new BsonDocument
        {
            { "db", "TestDatabase" },
            { "collections", 4 },
            { "storageSize", 1024.0 },
            { "indexes", 2 },
            { "indexSize", 256 },
            { "ok", 1.0 }
        };

        _mockDatabase.RunCommandAsync(
            Arg.Any<Command<BsonDocument>>(),
            Arg.Any<ReadPreference>(),
            Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(statsDocument));

        // Act
        var result = await _service.GetDatabaseStats();

        // Assert
        Assert.That(result, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result!.StorageSize, Is.EqualTo(1024L));
            Assert.That(result.IndexSize, Is.EqualTo(256L));
            Assert.That(result.TotalSize, Is.EqualTo(1280L));
        }
    }

    [Test]
    public async Task GetDatabaseStats_IsCachedUntilRefreshed()
    {
        // Arrange
        var storageSize = 1;
        _mockDatabase.RunCommandAsync(
            Arg.Any<Command<BsonDocument>>(),
            Arg.Any<ReadPreference>(),
            Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new BsonDocument { { "db", "TestDatabase" }, { "storageSize", storageSize++ } }));

        // Act
        var first = await _service.GetDatabaseStats();
        var cached = await _service.GetDatabaseStats();
        var refreshed = await _service.GetDatabaseStats(refresh: true);
        var afterRefresh = await _service.GetDatabaseStats();

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(first!.StorageSize, Is.EqualTo(1L));
            Assert.That(cached!.StorageSize, Is.EqualTo(1L));
            Assert.That(refreshed!.StorageSize, Is.EqualTo(2L));
            Assert.That(afterRefresh!.StorageSize, Is.EqualTo(2L));
        }
        await _mockDatabase.Received(2).RunCommandAsync(
            Arg.Any<Command<BsonDocument>>(),
            Arg.Any<ReadPreference>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task GetDatabaseStats_WhenReadFails_DoesNotCacheTheFailure()
    {
        // Arrange
        var calls = 0;
        _mockDatabase.RunCommandAsync(
            Arg.Any<Command<BsonDocument>>(),
            Arg.Any<ReadPreference>(),
            Arg.Any<CancellationToken>())
            .Returns(_ => ++calls == 1
                ? throw new MongoException("Boom")
                : Task.FromResult(new BsonDocument { { "db", "TestDatabase" }, { "storageSize", 3 } }));

        // Act
        var failed = await _service.GetDatabaseStats();
        var retried = await _service.GetDatabaseStats();

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(failed, Is.Null);
            Assert.That(retried!.StorageSize, Is.EqualTo(3L));
        }
    }

    [Test]
    public async Task GetDatabaseStats_WhenCommandFails_ReturnsNullAndLogsTheException()
    {
        var exception = new MongoException("Boom");
        _mockDatabase.RunCommandAsync(
                Arg.Any<Command<BsonDocument>>(),
                Arg.Any<ReadPreference>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<BsonDocument>>(_ => throw exception);

        var result = await _service.GetDatabaseStats();

        var entry = _logger.LoggedEntries().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.Null);
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Error));
            Assert.That(entry.Message, Does.Contain("[TestDatabase] Error getting database stats for 'testdatabase'."));
            Assert.That(entry.Message, Does.Not.Contain("Boom"));
            Assert.That(entry.Exception, Is.SameAs(exception));
        }
    }

    [Test]
    public async Task GetDatabaseStats_WithMissingOrNonNumericFields_UsesDefaults()
    {
        _mockDatabase.RunCommandAsync(
                Arg.Any<Command<BsonDocument>>(),
                Arg.Any<ReadPreference>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new BsonDocument { { "storageSize", "many" }, { "indexSize", 3 } }));

        var result = await _service.GetDatabaseStats();

        Assert.That(result, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result!.StorageSize, Is.Zero);
            Assert.That(result.IndexSize, Is.EqualTo(3L));
            Assert.That(result.TotalSize, Is.EqualTo(3L));
        }
    }

    [Test]
    public async Task GetCollectionNames_WithExistingCollections_ReturnsCollectionNames()
    {
        // Arrange
        var collectionNames = new List<string> { "collection1", "collection2", "collection3" };
        var mockCursor = MongoCursorFactory.Create(collectionNames);
        _mockDatabase.ListCollectionNamesAsync(Arg.Any<ListCollectionNamesOptions>(), Arg.Any<CancellationToken>())
                     .Returns(Task.FromResult(mockCursor));

        // Act
        var result = (await _service.GetCollectionNames()).ToList();

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Has.Count.EqualTo(3));
            Assert.That(result, Contains.Item("collection1"));
            Assert.That(result, Contains.Item("collection2"));
            Assert.That(result, Contains.Item("collection3"));
        }
    }

    [Test]
    public async Task GetCollectionNames_WithEmptyDatabase_ReturnsEmptyCollection()
    {
        // Arrange
        var mockCursor = MongoCursorFactory.Create(Array.Empty<string>());
        _mockDatabase.ListCollectionNamesAsync(Arg.Any<ListCollectionNamesOptions>(), Arg.Any<CancellationToken>())
                     .Returns(Task.FromResult(mockCursor));

        // Act
        var result = (await _service.GetCollectionNames()).ToList();

        // Assert
        Assert.That(result, Is.Empty);
    }

    [Test]
    public async Task GetCollectionData_WithExistingData_ReturnsDocuments()
    {
        // Arrange
        var collectionName = "testCollection";
        var documents = new List<BsonDocument>
        {
            new() { ["_id"] = 1, ["name"] = "test1", ["value"] = 100 },
            new() { ["_id"] = 2, ["name"] = "test2", ["value"] = 200 }
        };

        var mockCollection = Substitute.For<IMongoCollection<BsonDocument>>();
        var mockCursor = MongoCursorFactory.Create(documents);

        _mockDatabase.GetCollection<BsonDocument>(collectionName, Arg.Any<MongoCollectionSettings>()).Returns(mockCollection);
        mockCollection.FindAsync(Arg.Any<FilterDefinition<BsonDocument>>(),
                Arg.Any<FindOptions<BsonDocument, BsonDocument>>(), Arg.Any<CancellationToken>())
                      .Returns(Task.FromResult(mockCursor));

        // Act
        var collectionData = _service.GetCollectionData(collectionName);
        await mockCursor.DidNotReceive().MoveNextAsync(Arg.Any<CancellationToken>());
        var result = new List<BsonDocument>();
        await foreach (var document in collectionData)
        {
            result.Add(document);
        }

        // Assert
        Assert.That(result, Has.Count.EqualTo(2));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Any(d => d["name"] == "test1"), Is.True);
            Assert.That(result.Any(d => d["name"] == "test2"), Is.True);
            Assert.That(result.Any(d => d["value"] == 100), Is.True);
            Assert.That(result.Any(d => d["value"] == 200), Is.True);
        }
    }

    [Test]
    public async Task GetCollectionData_WithNonExistentCollection_ReturnsEmptyCollection()
    {
        // Arrange
        var mockCollection = Substitute.For<IMongoCollection<BsonDocument>>();
        var mockCursor = MongoCursorFactory.Create(Array.Empty<BsonDocument>());
        _mockDatabase.GetCollection<BsonDocument>(Arg.Any<string>(), Arg.Any<MongoCollectionSettings>()).Returns(mockCollection);
        mockCollection.FindAsync(Arg.Any<FilterDefinition<BsonDocument>>(),
                Arg.Any<FindOptions<BsonDocument, BsonDocument>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(mockCursor));

        // Act
        var result = new List<BsonDocument>();
        await foreach (var document in _service.GetCollectionData("nonExistentCollection"))
        {
            result.Add(document);
        }

        // Assert
        Assert.That(result, Is.Empty);
    }

    [Test]
    public async Task DropCollection_WithValidCollection_DropsIt()
    {
        // Arrange
        var collectionName = "testCollection";
        _mockDatabase.DropCollectionAsync(collectionName, Arg.Any<CancellationToken>())
                     .Returns(Task.CompletedTask);

        // Act
        await _service.DropCollection(collectionName);

        // Assert
        await _mockDatabase.Received(1).DropCollectionAsync(collectionName, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task CreateCollection_WithValidName_CreatesIt()
    {
        _mockDatabase.CreateCollectionAsync("items", null, Arg.Any<CancellationToken>())
                     .Returns(Task.CompletedTask);

        await _service.CreateCollection("items");

        await _mockDatabase.Received(1).CreateCollectionAsync("items", null, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task CreateAndPopulateCollection_WithValidData_InsertsDocuments()
    {
        // Arrange
        var collectionName = "newCollection";
        var documents = new List<BsonDocument>
        {
            new() { ["_id"] = 1, ["name"] = "doc1" },
            new() { ["_id"] = 2, ["name"] = "doc2" }
        };
        var mockCollection = Substitute.For<IMongoCollection<BsonDocument>>();
        _mockDatabase.GetCollection<BsonDocument>(collectionName, Arg.Any<MongoCollectionSettings>())
                     .Returns(mockCollection);
        mockCollection.InsertManyAsync(documents, Arg.Any<InsertManyOptions>(), Arg.Any<CancellationToken>())
                      .Returns(Task.CompletedTask);

        // Act
        await _service.CreateAndPopulateCollection(collectionName, documents);

        // Assert
        await mockCollection.Received(1).InsertManyAsync(documents, Arg.Any<InsertManyOptions>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RenameCollection_WithDropTarget_RenamesCollection()
    {
        const string sourceCollectionName = "staging";
        const string targetCollectionName = "target";
        _mockDatabase.RenameCollectionAsync(
                sourceCollectionName,
                targetCollectionName,
                Arg.Is<RenameCollectionOptions>(options => options.DropTarget == true),
                Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        await _service.RenameCollection(sourceCollectionName, targetCollectionName, dropTarget: true);

        await _mockDatabase.Received(1).RenameCollectionAsync(
            sourceCollectionName,
            targetCollectionName,
            Arg.Is<RenameCollectionOptions>(options => options.DropTarget == true),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task GetAllChatIds_WithMultipleChats_ReturnsAllChatIds()
    {
        // Arrange
        var chatIds = new long[] { 111, 222, 333 };
        var mockCursor = MongoCursorFactory.Create(chatIds);
        _mockDatabase.GetCollection<ChatSettings>(nameof(ChatSettings), null).Returns(_mockBaseSettingsCollection);
        SetupFind(_mockBaseSettingsCollection, mockCursor);

        // Act
        var retrievedChatIds = (await _service.GetAllChatIds()).ToList();

        // Assert
        Assert.That(retrievedChatIds, Has.Count.EqualTo(3));
        foreach (var chatId in chatIds)
        {
            Assert.That(retrievedChatIds, Contains.Item(chatId));
        }
    }

    [Test]
    public async Task MigrateChat_MovesSettingsBeforeCallingBotHook()
    {
        const long fromChatId = -100;
        const long toChatId = -1001;
        var documents = SetupSettingsDocuments([new BsonDocument { { "_id", fromChatId }, { "Language", "de-DE" } }]);
        var deleteDoneBeforeHook = false;
        _service.OnMigrateBotChatData = () =>
        {
            deleteDoneBeforeHook = documents.ReceivedCalls()
                .Any(call => call.GetMethodInfo().Name == nameof(IMongoCollection<BsonDocument>.DeleteOneAsync));
            return Task.CompletedTask;
        };

        await _service.MigrateChat(fromChatId, toChatId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_service.MigrateBotChatDataCalls, Is.EqualTo(new[] { (fromChatId, toChatId) }));
            Assert.That(deleteDoneBeforeHook, Is.True);
        }
        await documents.Received(1).InsertOneAsync(
            Arg.Is<BsonDocument>(doc => doc["_id"] == toChatId),
            Arg.Any<InsertOneOptions>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MigrateChat_WhenChatIdsAreEqual_DoesNothing()
    {
        await _service.MigrateChat(-100, -100);

        Assert.That(_service.MigrateBotChatDataCalls, Is.Empty);
        Assert.That(_mockDatabase.ReceivedCalls(), Is.Empty);
    }

    [Test]
    public async Task MigrateChat_WhenBotHookFails_PropagatesAndKeepsMovedSettings()
    {
        const long fromChatId = -100;
        const long toChatId = -1001;
        var documents = SetupSettingsDocuments([new BsonDocument { { "_id", fromChatId } }]);
        var failure = new InvalidOperationException("hook failed");
        _service.OnMigrateBotChatData = () => Task.FromException(failure);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.MigrateChat(fromChatId, toChatId));

        Assert.That(thrown, Is.SameAs(failure));
        await documents.Received(1).InsertOneAsync(Arg.Any<BsonDocument>(), Arg.Any<InsertOneOptions>(), Arg.Any<CancellationToken>());
        await documents.Received(1).DeleteOneAsync(Arg.Any<FilterDefinition<BsonDocument>>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MigrateBotChatData_ByDefault_DoesNothing()
    {
        var service = new DefaultHookMongoDbDatabaseService(_client, _logger, _hybridCache);
        _client.ClearReceivedCalls();

        await service.TestMigrateBotChatData(-100, -1001);

        Assert.That(_mockDatabase.ReceivedCalls(), Is.Empty);
    }

    [Test]
    public async Task MigrateChat_LogsBotNameChatIdsAndSettingsOutcome()
    {
        const long fromChatId = -100;
        const long toChatId = -1001;
        SetupSettingsDocuments([new BsonDocument { { "_id", fromChatId } }]);

        await _service.MigrateChat(fromChatId, toChatId);

        var messages = _logger.LoggedEntries()
            .Where(entry => entry.Level == LogLevel.Information)
            .Select(entry => entry.Message)
            .ToList();
        Assert.That(messages, Has.Some.Matches<string>(message =>
            message is not null
            && message.Contains("[TestDatabase]")
            && message.Contains(fromChatId.ToString())
            && message.Contains(toChatId.ToString())
            && message.Contains(nameof(ChatSettingsMoveResult.Moved))));
    }

    [Test]
    public async Task DeleteChat_CallsBotHookBeforeDeletingSettings()
    {
        const long chatId = -100;
        var documents = SetupSettingsDocuments([]);
        documents.DeleteOneAsync(Arg.Any<FilterDefinition<BsonDocument>>(), Arg.Any<CancellationToken>())
            .Returns(new DeleteResult.Acknowledged(1));
        var settingsDeletedBeforeHook = false;
        _service.OnDeleteBotChatData = () =>
        {
            settingsDeletedBeforeHook = documents.ReceivedCalls()
                .Any(call => call.GetMethodInfo().Name == nameof(IMongoCollection<BsonDocument>.DeleteOneAsync));
            return Task.CompletedTask;
        };

        await _service.DeleteChat(chatId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_service.DeleteBotChatDataCalls, Is.EqualTo(new[] { chatId }));
            Assert.That(settingsDeletedBeforeHook, Is.False);
        }
        await documents.Received(1).DeleteOneAsync(Arg.Any<FilterDefinition<BsonDocument>>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task DeleteChat_WhenBotHookFails_PropagatesAndKeepsSettings()
    {
        var documents = SetupSettingsDocuments([]);
        var failure = new InvalidOperationException("hook failed");
        _service.OnDeleteBotChatData = () => Task.FromException(failure);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.DeleteChat(-100));

        Assert.That(thrown, Is.SameAs(failure));
        await documents.DidNotReceiveWithAnyArgs().DeleteOneAsync(default(FilterDefinition<BsonDocument>)!, default);
    }

    [Test]
    public async Task DeleteBotChatData_ByDefault_DoesNothing()
    {
        var service = new DefaultHookMongoDbDatabaseService(_client, _logger, _hybridCache);
        _client.ClearReceivedCalls();

        await service.TestDeleteBotChatData(-100);

        Assert.That(_mockDatabase.ReceivedCalls(), Is.Empty);
    }

    private IMongoCollection<BsonDocument> SetupSettingsDocuments(IEnumerable<BsonDocument> documents)
    {
        var collection = Substitute.For<IMongoCollection<BsonDocument>>();
        _mockDatabase.GetCollection<BsonDocument>(nameof(ChatSettings), null).Returns(collection);
        SetupFind(collection, MongoCursorFactory.Create(documents));
        return collection;
    }
}
