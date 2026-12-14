using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using MongoDB.Driver;

namespace BotFarm.Core.Services;

/// <summary>
/// Stores platform bot-control records in the dedicated control database.
/// </summary>
/// <remarks>
/// Driver errors are rethrown as <see cref="PersistenceException"/>.
/// </remarks>
internal sealed class MongoBotControlStateStore : IBotControlStateStore
{
    public const string StateCollectionName = "BotControlStates";

    private readonly ControlDatabase _controlDatabase;

    static MongoBotControlStateStore() => MongoClassMaps.Register();

    public MongoBotControlStateStore(ControlDatabase controlDatabase)
    {
        ArgumentNullException.ThrowIfNull(controlDatabase);
        _controlDatabase = controlDatabase;
    }

    private IMongoDatabase Database => _controlDatabase.Database;

    private IMongoCollection<BotControlState> States => Database.GetCollection<BotControlState>(StateCollectionName);

    public async Task<BotControlState?> GetAsync(string botName, CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = Builders<BotControlState>.Filter.Eq(state => state.BotName, botName);
            return await States.Find(filter).FirstOrDefaultAsync(cancellationToken);
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, $"read the control state of bot {botName}");
        }
    }

    public async Task InsertAsync(BotControlState state, CancellationToken cancellationToken = default)
    {
        try
        {
            await States.InsertOneAsync(state, cancellationToken: cancellationToken);
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, $"store the first control state of bot {state.BotName}");
        }
    }

    public async Task UpsertAsync(BotControlState state, CancellationToken cancellationToken = default)
    {
        try
        {
            await States.ReplaceOneAsync(
                Builders<BotControlState>.Filter.Eq(stored => stored.BotName, state.BotName),
                state,
                new ReplaceOptions { IsUpsert = true },
                cancellationToken);
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, $"store the control state of bot {state.BotName}");
        }
    }
}
