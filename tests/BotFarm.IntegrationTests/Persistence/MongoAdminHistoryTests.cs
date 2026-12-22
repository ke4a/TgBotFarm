using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BotFarm.IntegrationTests.Persistence;

/// <summary>
/// Runs the history of administrator actions against a real MongoDB server.
/// </summary>
[TestFixture]
public class MongoAdminHistoryTests
{
    private string _databaseName = null!;
    private ManualTimeProvider _time = null!;
    private MongoAdminHistory _history = null!;

    [SetUp]
    public void SetUp()
    {
        _databaseName = $"adminhistory_{Guid.NewGuid():N}";
        // The server removes entries older than the retention, so they are made around the real time.
        _time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        _history = new MongoAdminHistory(
            new ControlDatabase(() => MongoServer.Client.GetDatabase(_databaseName)),
            _time,
            NullLogger<MongoAdminHistory>.Instance);
    }

    [TearDown]
    public Task TearDown()
    {
        return MongoServer.Client.DropDatabaseAsync(_databaseName);
    }

    [Test]
    public async Task FindAsync_ReturnsTheStoredEntriesNewestFirst()
    {
        var older = new AdminHistoryEntry
        {
            Administrator = "admin",
            BotName = "TestBot",
            Action = AdminActions.MessageSend,
            Target = "-100200",
            TargetName = "Группа",
            Result = AdminHistoryResult.Failed,
            Reason = AdminActions.Reasons.RefusedByTelegram,
            Details = [new AdminHistoryDetail(AdminActions.Details.TelegramError, "403")]
        };
        await _history.RecordAsync(older);
        await RecordAsync(AdminActions.AppShutdown, botName: null, AdminHistoryResult.Requested);

        var page = await _history.FindAsync(new AdminHistoryFilter());

        var stored = page.Entries[1];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(page.TotalCount, Is.EqualTo(2));
            Assert.That(Actions(page), Is.EqualTo(new[] { AdminActions.AppShutdown, AdminActions.MessageSend }));
            Assert.That(stored.Details, Is.EqualTo(older.Details));
            Assert.That(
                stored with { AtUtc = default, Details = older.Details },
                Is.EqualTo(older));
            Assert.That(stored.AtUtc, Is.EqualTo(page.Entries[0].AtUtc.AddSeconds(-1)));
            Assert.That(stored.AtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
        }
    }

    [Test]
    public async Task FindAsync_InPages_NeitherRepeatsNorSkipsEntriesOfTheSameTime()
    {
        const int count = 7;
        foreach (var number in Enumerable.Range(1, count))
        {
            await _history.RecordAsync(new AdminHistoryEntry
            {
                Action = AdminActions.ChatDelete,
                Target = number.ToString(),
                Result = AdminHistoryResult.Done
            });
        }

        var paged = new List<string?>();
        for (var skip = 0; skip < count; skip += 3)
        {
            var page = await _history.FindAsync(new AdminHistoryFilter(), skip, 3);
            Assert.That(page.TotalCount, Is.EqualTo(count));
            paged.AddRange(page.Entries.Select(entry => entry.Target));
        }

        var all = (await _history.FindAsync(new AdminHistoryFilter())).Entries.Select(entry => entry.Target);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(paged, Is.EqualTo(new[] { "7", "6", "5", "4", "3", "2", "1" }));
            Assert.That(all, Is.EqualTo(paged));
        }
    }

    [Test]
    public async Task FindAsync_WithoutALimit_ReturnsEveryEntry()
    {
        foreach (var _ in Enumerable.Range(1, 120))
        {
            await RecordAsync(AdminActions.BotEnable, "TestBot");
        }

        var page = await _history.FindAsync(new AdminHistoryFilter());

        Assert.That(page.Entries, Has.Count.EqualTo(120));
    }

    [TestCase(null, null, false, "shutdown,partial,failed,other,done")]
    [TestCase("TestBot", null, false, "partial,failed,done")]
    [TestCase("", null, false, "shutdown")]
    [TestCase(null, AdminActions.Types.Bot, false, "other")]
    [TestCase(null, AdminActions.Types.Backup, false, "partial,failed,done")]
    [TestCase(null, null, true, "partial,failed")]
    [TestCase("TestBot", AdminActions.Types.Backup, true, "partial,failed")]
    [TestCase("", AdminActions.Types.Backup, false, "")]
    public async Task FindAsync_ReturnsTheEntriesThatMatchEveryCondition(
        string? botName,
        string? actionType,
        bool problemsOnly,
        string expected)
    {
        await RecordAsync(AdminActions.BackupCreate, "TestBot", target: "done");
        await RecordAsync(AdminActions.BotDropUpdates, "OtherBot", target: "other");
        await RecordAsync(AdminActions.BackupRestore, "TestBot", AdminHistoryResult.Failed, "failed");
        await RecordAsync(AdminActions.BackupDelete, "TestBot", AdminHistoryResult.Partial, "partial");
        await RecordAsync(AdminActions.AppShutdown, botName: null, AdminHistoryResult.Requested, "shutdown");

        var page = await _history.FindAsync(new AdminHistoryFilter
        {
            BotName = botName,
            ActionType = actionType,
            ProblemsOnly = problemsOnly
        });

        var targets = expected.Split(',', StringSplitOptions.RemoveEmptyEntries);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(page.Entries.Select(entry => entry.Target), Is.EqualTo(targets));
            Assert.That(page.TotalCount, Is.EqualTo(targets.Length));
        }
    }

    [Test]
    public async Task RecordAsync_CreatesTheIndexThatRemovesEntriesAfterNinetyDays()
    {
        await RecordAsync(AdminActions.BotEnable, "TestBot");

        var collection = MongoServer.Client.GetDatabase(_databaseName)
            .GetCollection<BsonDocument>(MongoAdminHistory.CollectionName);
        var indexes = await (await collection.Indexes.ListAsync()).ToListAsync();

        var expiring = indexes.Single(index => index.Contains("expireAfterSeconds"));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(expiring["key"].AsBsonDocument, Is.EqualTo(new BsonDocument("AtUtc", 1)));
            Assert.That(expiring["expireAfterSeconds"].ToInt64(), Is.EqualTo(TimeSpan.FromDays(90).TotalSeconds));
        }
    }

    private Task RecordAsync(
        string action,
        string? botName,
        AdminHistoryResult result = AdminHistoryResult.Done,
        string? target = null)
    {
        _time.Advance(TimeSpan.FromSeconds(1));
        return _history.RecordAsync(new AdminHistoryEntry
        {
            BotName = botName,
            Action = action,
            Result = result,
            Target = target
        });
    }

    private static IEnumerable<string> Actions(AdminHistoryPage page) => page.Entries.Select(entry => entry.Action);
}
