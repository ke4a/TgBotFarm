using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using MongoDB.Driver;
using NSubstitute;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class MongoAdminHistoryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 14, 32, 5, 123, TimeSpan.Zero);

    private IMongoCollection<AdminHistoryEntry> _documents = null!;
    private IMongoIndexManager<AdminHistoryEntry> _indexes = null!;
    private ManualTimeProvider _time = null!;
    private FakeLogger<MongoAdminHistory> _logger = null!;
    private MongoAdminHistory _sut = null!;

    [SetUp]
    public void SetUp()
    {
        var database = Substitute.For<IMongoDatabase>();
        _documents = Substitute.For<IMongoCollection<AdminHistoryEntry>>();
        _indexes = Substitute.For<IMongoIndexManager<AdminHistoryEntry>>();
        _documents.Indexes.Returns(_indexes);
        database.GetCollection<AdminHistoryEntry>(MongoAdminHistory.CollectionName, null).Returns(_documents);
        _time = new ManualTimeProvider(Now.AddTicks(4567));
        _logger = new FakeLogger<MongoAdminHistory>();
        _sut = new MongoAdminHistory(new ControlDatabase(() => database), _time, _logger);
    }

    [Test]
    public async Task RecordAsync_InsertsTheEntryWithTheCurrentTimeCutToTheMillisecond()
    {
        var entry = Entry();

        await _sut.RecordAsync(entry);

        await _documents.Received(1).InsertOneAsync(
            entry with { AtUtc = Now.UtcDateTime },
            Arg.Any<InsertOneOptions>(),
            Arg.Any<CancellationToken>());
        Assert.That(_logger.Collector.GetSnapshot(), Is.Empty);
    }

    [Test]
    public async Task RecordAsync_WhenTheInsertFails_DoesNotThrowAndLogsTheEntry()
    {
        var error = new TimeoutException("No server.");
        InsertReturns(Task.FromException(error));

        await _sut.RecordAsync(Entry());

        AssertLoggedAsNotStored(error);
    }

    [Test]
    public async Task RecordAsync_WhenTheIndexCannotBeCreated_DoesNotThrowAndLogsTheEntry()
    {
        var error = new MongoConnectionException(MongoErrorFactory.CreateConnectionId(), "down");
        _indexes.CreateOneAsync(
                Arg.Any<CreateIndexModel<AdminHistoryEntry>>(),
                Arg.Any<CreateOneIndexOptions>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(error));

        await _sut.RecordAsync(Entry());

        AssertLoggedAsNotStored(error);
    }

    [Test]
    public async Task RecordAsync_WhenTheWriteDoesNotFinish_GivesUpAfterFiveSeconds()
    {
        InsertReturns(new TaskCompletionSource().Task);

        var recording = _sut.RecordAsync(Entry());
        _time.Advance(TimeSpan.FromSeconds(5) - TimeSpan.FromMilliseconds(1));
        var finishedEarly = recording.IsCompleted;
        _time.Advance(TimeSpan.FromMilliseconds(1));
        await recording.WaitAsync(TimeSpan.FromSeconds(10));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(finishedEarly, Is.False);
            Assert.That(
                _logger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Error).Exception,
                Is.InstanceOf<TimeoutException>().Or.InstanceOf<OperationCanceledException>());
        }
    }

    [Test]
    public async Task FindAsync_WhenTheReadFails_ThrowsPersistenceExceptionWrappingTheDriverError()
    {
        var error = new MongoConnectionException(MongoErrorFactory.CreateConnectionId(), "down");
        ReadFails(error);

        var exception = await Assert.ThrowsAsync<PersistenceException>(() => _sut.FindAsync(new AdminHistoryFilter()));

        Assert.That(exception!.InnerException, Is.SameAs(error));
    }

    [Test]
    public async Task FindAsync_WhenNoServerAnswers_ThrowsPersistenceExceptionWrappingTheError()
    {
        var error = new TimeoutException("A timeout occurred after 30000ms selecting a server.");
        ReadFails(error);

        var exception = await Assert.ThrowsAsync<PersistenceException>(() => _sut.FindAsync(new AdminHistoryFilter()));

        Assert.That(exception!.InnerException, Is.SameAs(error));
    }

    private static AdminHistoryEntry Entry() => new()
    {
        Administrator = "admin",
        BotName = "TestBot",
        Action = AdminActions.ChatDelete,
        Target = "-100200",
        Result = AdminHistoryResult.Failed
    };

    private void InsertReturns(Task result) =>
        _documents.InsertOneAsync(
                Arg.Any<AdminHistoryEntry>(),
                Arg.Any<InsertOneOptions>(),
                Arg.Any<CancellationToken>())
            .Returns(result);

    private void ReadFails(Exception error)
    {
        _documents.CountDocumentsAsync(
                Arg.Any<FilterDefinition<AdminHistoryEntry>>(),
                Arg.Any<CountOptions>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromException<long>(error));
        _documents.FindAsync(
                Arg.Any<FilterDefinition<AdminHistoryEntry>>(),
                Arg.Any<FindOptions<AdminHistoryEntry, AdminHistoryEntry>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IAsyncCursor<AdminHistoryEntry>>(error));
    }

    private void AssertLoggedAsNotStored(Exception error)
    {
        var logged = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(logged.Level, Is.EqualTo(LogLevel.Error));
            Assert.That(logged.Exception, Is.SameAs(error));
            Assert.That(logged.Message, Does.Contain(AdminActions.ChatDelete)
                .And.Contain("TestBot")
                .And.Contain("-100200")
                .And.Contain(nameof(AdminHistoryResult.Failed)));
        }
    }
}
