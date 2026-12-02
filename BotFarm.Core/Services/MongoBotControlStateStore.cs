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
public sealed class MongoBotControlStateStore : IBotControlStateStore
{
    public const string StateCollectionName = "BotControlStates";

    private readonly ControlDatabase _controlDatabase;

    static MongoBotControlStateStore() => MongoClassMaps.Register();

    public MongoBotControlStateStore(IMongoDatabase database)
        : this(new ControlDatabase(() => database))
    {
    }

    internal MongoBotControlStateStore(ControlDatabase controlDatabase)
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

    public async Task<bool> TryInsertAsync(BotControlState state, CancellationToken cancellationToken = default)
    {
        try
        {
            await States.InsertOneAsync(state, cancellationToken: cancellationToken);
            return true;
        }
        catch (MongoException exception) when (MongoErrors.IsDuplicateKey(exception))
        {
            return false;
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, $"store the control state of bot {state.BotName}");
        }
    }

    public async Task<BotControlState?> TrySetDesiredStateAsync(
        string botName,
        bool desiredEnabled,
        string commandId,
        DateTime updatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        var filter = Builders<BotControlState>.Filter.Eq(state => state.BotName, botName);
        var update = Builders<BotControlState>.Update
            .Set(state => state.DesiredEnabled, desiredEnabled)
            .Set(state => state.LastCommandId, commandId)
            .Set(state => state.UpdatedAtUtc, updatedAtUtc);

        try
        {
            return await States.FindOneAndUpdateAsync(
                filter,
                update,
                new FindOneAndUpdateOptions<BotControlState> { ReturnDocument = ReturnDocument.After },
                cancellationToken);
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, $"update the control state of bot {botName}");
        }
    }
}