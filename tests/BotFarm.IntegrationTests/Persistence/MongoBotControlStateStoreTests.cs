using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using MongoDB.Driver;

namespace BotFarm.IntegrationTests.Persistence;

/// <summary>
/// Runs the store of each bot's desired enabled state against a real MongoDB server.
/// </summary>
[TestFixture]
public class MongoBotControlStateStoreTests
{
    private string _databaseName = null!;
    private MongoBotControlStateStore _store = null!;

    [SetUp]
    public void SetUp()
    {
        _databaseName = $"botcontrol_{Guid.NewGuid():N}";
        _store = new MongoBotControlStateStore(new ControlDatabase(() => MongoServer.Client.GetDatabase(_databaseName)));
    }

    [TearDown]
    public Task TearDown()
    {
        return MongoServer.Client.DropDatabaseAsync(_databaseName);
    }

    [Test]
    public async Task InsertAsync_ForABotThatAlreadyHasAState_ThrowsAndKeepsTheFirstState()
    {
        var first = State("TestBot", desiredEnabled: true);
        await _store.InsertAsync(first);

        await Assert.ThrowsAsync<DuplicateKeyException>(
            () => _store.InsertAsync(State("TestBot", desiredEnabled: false)));

        Assert.That(await _store.GetAsync("TestBot"), Is.EqualTo(first));
    }

    [Test]
    public async Task UpsertAsync_ReplacesOnlyTheStateOfThatBot()
    {
        await _store.InsertAsync(State("TestBot", desiredEnabled: true));
        await _store.InsertAsync(State("OtherBot", desiredEnabled: true));
        var replacement = new BotControlState
        {
            BotName = "TestBot",
            DesiredEnabled = false,
            UpdatedAtUtc = new DateTime(2026, 2, 3, 4, 5, 6, DateTimeKind.Utc)
        };

        await _store.UpsertAsync(replacement);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _store.GetAsync("TestBot"), Is.EqualTo(replacement));
            Assert.That((await _store.GetAsync("OtherBot"))?.DesiredEnabled, Is.True);
        }
    }

    [Test]
    public async Task UpsertAsync_ForABotWithoutAState_StoresIt()
    {
        var state = State("TestBot", desiredEnabled: true);

        await _store.UpsertAsync(state);

        Assert.That(await _store.GetAsync("TestBot"), Is.EqualTo(state));
    }

    private static BotControlState State(string botName, bool desiredEnabled)
    {
        return new BotControlState
        {
            BotName = botName,
            DesiredEnabled = desiredEnabled,
            UpdatedAtUtc = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc)
        };
    }
}
