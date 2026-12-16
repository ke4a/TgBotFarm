using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using MongoDB.Driver;
using NSubstitute;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class MongoPaymentSettingsStoreTests
{
    private IMongoCollection<PaymentSettings> _documents = null!;
    private MongoPaymentSettingsStore _sut = null!;

    [SetUp]
    public void SetUp()
    {
        var database = Substitute.For<IMongoDatabase>();
        _documents = Substitute.For<IMongoCollection<PaymentSettings>>();
        database.GetCollection<PaymentSettings>(MongoPaymentSettingsStore.SettingsCollectionName, null)
            .Returns(_documents);
        _sut = new MongoPaymentSettingsStore(new ControlDatabase(() => database));
    }

    [Test]
    public async Task GetAsync_WhenTheReadFails_ThrowsPersistenceExceptionWrappingTheDriverError()
    {
        var driverError = new MongoConnectionException(MongoErrorFactory.CreateConnectionId(), "down");
        ReadFails(driverError);

        var exception = await Assert.ThrowsAsync<PersistenceException>(() => _sut.GetAsync("TestBot"));

        Assert.That(exception!.InnerException, Is.SameAs(driverError));
    }

    [TestCase(typeof(TimeoutException))]
    [TestCase(typeof(InvalidOperationException))]
    [TestCase(typeof(IOException))]
    public async Task GetAsync_WhenTheServerCannotBeReached_ThrowsPersistenceExceptionWrappingTheError(Type errorType)
    {
        var error = (Exception)Activator.CreateInstance(errorType, "The server did not answer.")!;
        ReadFails(error);

        var exception = await Assert.ThrowsAsync<PersistenceException>(() => _sut.GetAsync("TestBot"));

        Assert.That(exception!.InnerException, Is.SameAs(error));
    }

    [Test]
    public async Task UpsertAsync_WhenTheWriteFails_ThrowsPersistenceExceptionWrappingTheDriverError()
    {
        var driverError = MongoErrorFactory.CreateWriteException(ServerErrorCategory.Uncategorized);
        WriteFails(driverError);

        var exception = await Assert.ThrowsAsync<PersistenceException>(
            () => _sut.UpsertAsync(new PaymentSettings { BotName = "TestBot" }));

        Assert.That(exception!.InnerException, Is.SameAs(driverError));
    }

    [Test]
    public async Task UpsertAsync_WhenTheServerCannotBeReached_ThrowsPersistenceExceptionWrappingTheError()
    {
        var error = new TimeoutException("A timeout occurred after 30000ms selecting a server.");
        WriteFails(error);

        var exception = await Assert.ThrowsAsync<PersistenceException>(
            () => _sut.UpsertAsync(new PaymentSettings { BotName = "TestBot" }));

        Assert.That(exception!.InnerException, Is.SameAs(error));
    }

    private void ReadFails(Exception error) =>
        _documents.FindAsync(
                Arg.Any<FilterDefinition<PaymentSettings>>(),
                Arg.Any<FindOptions<PaymentSettings, PaymentSettings>>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<IAsyncCursor<PaymentSettings>>>(_ => throw error);

    private void WriteFails(Exception error) =>
        _documents.ReplaceOneAsync(
                Arg.Any<FilterDefinition<PaymentSettings>>(),
                Arg.Any<PaymentSettings>(),
                Arg.Any<ReplaceOptions>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<ReplaceOneResult>>(_ => throw error);
}
