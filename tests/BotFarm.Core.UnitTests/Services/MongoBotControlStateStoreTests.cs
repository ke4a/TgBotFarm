using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using NSubstitute;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class MongoBotControlStateStoreTests
{
    [Test]
    public void BotControlState_DeserializesRecordsWithUnknownFields()
    {
        var document = new BotControlState
        {
            BotName = "TestBot",
            DesiredEnabled = true,
            UpdatedAtUtc = DateTime.UtcNow
        }.ToBsonDocument();
        document["LastCommandId"] = "command-1";

        var state = BsonSerializer.Deserialize<BotControlState>(document);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(state.BotName, Is.EqualTo("TestBot"));
            Assert.That(state.DesiredEnabled, Is.True);
        }
    }

    [Test]
    public async Task Constructor_DefersDatabaseCreationUntilFirstOperationAndCanRetryAfterFailure()
    {
        var attempts = 0;
        var sut = new MongoBotControlStateStore(new ControlDatabase(() =>
        {
            attempts++;
            throw new InvalidOperationException("MongoDB is not configured yet.");
        }));

        Assert.That(attempts, Is.Zero);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.GetAsync("TestBot"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.GetAsync("TestBot"));

        Assert.That(attempts, Is.EqualTo(2));
    }

    [Test]
    public async Task InsertAsync_PersistsStateInTheControlCollection()
    {
        var database = Substitute.For<IMongoDatabase>();
        var states = Substitute.For<IMongoCollection<BotControlState>>();
        database.GetCollection<BotControlState>(MongoBotControlStateStore.StateCollectionName, null).Returns(states);
        var sut = new MongoBotControlStateStore(new ControlDatabase(() => database));
        var state = new BotControlState
        {
            BotName = "TestBot",
            DesiredEnabled = true,
            UpdatedAtUtc = DateTime.UtcNow
        };

        await sut.InsertAsync(state);

        await states.Received(1).InsertOneAsync(state, null, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task GetAsync_ReturnsStateFromTheControlCollection()
    {
        var database = Substitute.For<IMongoDatabase>();
        var states = Substitute.For<IMongoCollection<BotControlState>>();
        database.GetCollection<BotControlState>(MongoBotControlStateStore.StateCollectionName, null).Returns(states);
        var stored = new BotControlState { BotName = "TestBot", DesiredEnabled = true, UpdatedAtUtc = DateTime.UtcNow };
        var cursor = MongoCursorFactory.Create([stored]);
        states.FindAsync(
                Arg.Any<FilterDefinition<BotControlState>>(),
                Arg.Any<FindOptions<BotControlState, BotControlState>>(),
                Arg.Any<CancellationToken>())
            .Returns(cursor);
        var sut = new MongoBotControlStateStore(new ControlDatabase(() => database));

        var result = await sut.GetAsync("TestBot");

        Assert.That(result, Is.SameAs(stored));
    }

    [Test]
    public async Task InsertAsync_WhenTheWriteFails_ThrowsPersistenceExceptionWrappingTheDriverError()
    {
        var database = Substitute.For<IMongoDatabase>();
        var states = Substitute.For<IMongoCollection<BotControlState>>();
        database.GetCollection<BotControlState>(MongoBotControlStateStore.StateCollectionName, null).Returns(states);
        var driverError = MongoErrorFactory.CreateWriteException(ServerErrorCategory.Uncategorized);
        states.InsertOneAsync(Arg.Any<BotControlState>(), Arg.Any<InsertOneOptions>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw driverError);
        var sut = new MongoBotControlStateStore(new ControlDatabase(() => database));

        var exception = await Assert.ThrowsAsync<PersistenceException>(
            () => sut.InsertAsync(new BotControlState { BotName = "TestBot" }));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception, Is.Not.TypeOf<DuplicateKeyException>());
            Assert.That(exception!.InnerException, Is.SameAs(driverError));
        }
    }

    [Test]
    public async Task GetAsync_WhenTheReadFails_ThrowsPersistenceExceptionWrappingTheDriverError()
    {
        var database = Substitute.For<IMongoDatabase>();
        var states = Substitute.For<IMongoCollection<BotControlState>>();
        database.GetCollection<BotControlState>(MongoBotControlStateStore.StateCollectionName, null).Returns(states);
        var driverError = new MongoConnectionException(MongoErrorFactory.CreateConnectionId(), "down");
        states.FindAsync(
                Arg.Any<FilterDefinition<BotControlState>>(),
                Arg.Any<FindOptions<BotControlState, BotControlState>>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<IAsyncCursor<BotControlState>>>(_ => throw driverError);
        var sut = new MongoBotControlStateStore(new ControlDatabase(() => database));

        var exception = await Assert.ThrowsAsync<PersistenceException>(() => sut.GetAsync("TestBot"));

        Assert.That(exception!.InnerException, Is.SameAs(driverError));
    }

    [Test]
    public async Task UpsertAsync_WhenTheWriteFails_ThrowsPersistenceExceptionWrappingTheDriverError()
    {
        var database = Substitute.For<IMongoDatabase>();
        var states = Substitute.For<IMongoCollection<BotControlState>>();
        database.GetCollection<BotControlState>(MongoBotControlStateStore.StateCollectionName, null).Returns(states);
        var driverError = new MongoException("Write was not acknowledged.");
        states.ReplaceOneAsync(
                Arg.Any<FilterDefinition<BotControlState>>(),
                Arg.Any<BotControlState>(),
                Arg.Any<ReplaceOptions>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<ReplaceOneResult>>(_ => throw driverError);
        var sut = new MongoBotControlStateStore(new ControlDatabase(() => database));

        var exception = await Assert.ThrowsAsync<PersistenceException>(
            () => sut.UpsertAsync(new BotControlState { BotName = "TestBot" }));

        Assert.That(exception!.InnerException, Is.SameAs(driverError));
    }
}
