using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using MongoDB.Bson;
using MongoDB.Driver;
using NSubstitute;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class MongoAppSettingsStoreTests
{
    private IMongoCollection<BsonDocument> _documents = null!;
    private MongoAppSettingsStore _sut = null!;

    [SetUp]
    public void SetUp()
    {
        var database = Substitute.For<IMongoDatabase>();
        _documents = Substitute.For<IMongoCollection<BsonDocument>>();
        database.GetCollection<BsonDocument>(MongoAppSettingsStore.CollectionName, null).Returns(_documents);
        _sut = new MongoAppSettingsStore(new ControlDatabase(() => database));
    }

    [Test]
    public async Task GetAllAsync_WhenTheReadFails_ThrowsPersistenceExceptionWrappingTheDriverError()
    {
        var driverError = new MongoConnectionException(MongoErrorFactory.CreateConnectionId(), "down");
        ReadFails(driverError);

        var exception = await Assert.ThrowsAsync<PersistenceException>(() => _sut.GetAllAsync());

        Assert.That(exception!.InnerException, Is.SameAs(driverError));
    }

    [TestCase(typeof(TimeoutException))]
    [TestCase(typeof(InvalidOperationException))]
    [TestCase(typeof(IOException))]
    public async Task GetAllAsync_WhenTheServerCannotBeReached_ThrowsPersistenceExceptionWrappingTheError(Type errorType)
    {
        var error = (Exception)Activator.CreateInstance(errorType, "The server did not answer.")!;
        ReadFails(error);

        var exception = await Assert.ThrowsAsync<PersistenceException>(() => _sut.GetAllAsync());

        Assert.That(exception!.InnerException, Is.SameAs(error));
    }

    [Test]
    public async Task ReplaceAsync_WhenTheWriteFails_ThrowsPersistenceExceptionWrappingTheDriverError()
    {
        var driverError = MongoErrorFactory.CreateWriteException(ServerErrorCategory.Uncategorized);
        _documents.ReplaceOneAsync(
                Arg.Any<FilterDefinition<BsonDocument>>(),
                Arg.Any<BsonDocument>(),
                Arg.Any<ReplaceOptions>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<ReplaceOneResult>>(_ => throw driverError);

        var exception = await Assert.ThrowsAsync<PersistenceException>(
            () => _sut.ReplaceAsync(new LoggingSettingsDocument()));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception, Is.Not.TypeOf<DuplicateKeyException>());
            Assert.That(exception!.InnerException, Is.SameAs(driverError));
        }
    }

    [Test]
    public async Task ReplaceAsync_WhenTheServerCannotBeReached_ThrowsPersistenceExceptionWrappingTheError()
    {
        var error = new TimeoutException("A timeout occurred after 30000ms selecting a server.");
        _documents.ReplaceOneAsync(
                Arg.Any<FilterDefinition<BsonDocument>>(),
                Arg.Any<BsonDocument>(),
                Arg.Any<ReplaceOptions>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<ReplaceOneResult>>(_ => throw error);

        var exception = await Assert.ThrowsAsync<PersistenceException>(
            () => _sut.ReplaceAsync(new LoggingSettingsDocument()));

        Assert.That(exception!.InnerException, Is.SameAs(error));
    }

    [Test]
    public async Task DeleteAsync_WhenTheServerCannotBeReached_ThrowsPersistenceExceptionWrappingTheError()
    {
        var error = new TimeoutException("A timeout occurred after 30000ms selecting a server.");
        _documents.DeleteOneAsync(Arg.Any<FilterDefinition<BsonDocument>>(), Arg.Any<CancellationToken>())
            .Returns<Task<DeleteResult>>(_ => throw error);

        var exception = await Assert.ThrowsAsync<PersistenceException>(
            () => _sut.DeleteAsync(AppSettingsGroup.App));

        Assert.That(exception!.InnerException, Is.SameAs(error));
    }

    [Test]
    public async Task DeleteAsync_WhenTheDeleteFails_ThrowsPersistenceExceptionWrappingTheDriverError()
    {
        var driverError = new MongoException("Write was not acknowledged.");
        _documents.DeleteOneAsync(Arg.Any<FilterDefinition<BsonDocument>>(), Arg.Any<CancellationToken>())
            .Returns<Task<DeleteResult>>(_ => throw driverError);

        var exception = await Assert.ThrowsAsync<PersistenceException>(
            () => _sut.DeleteAsync(AppSettingsGroup.App));

        Assert.That(exception!.InnerException, Is.SameAs(driverError));
    }

    private void ReadFails(Exception driverError) =>
        _documents.FindAsync(
                Arg.Any<FilterDefinition<BsonDocument>>(),
                Arg.Any<FindOptions<BsonDocument, BsonDocument>>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<IAsyncCursor<BsonDocument>>>(_ => throw driverError);
}
