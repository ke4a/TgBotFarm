using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using MongoDB.Driver;

namespace BotFarm.Core.Services;

/// <summary>
/// Stores each bot's settings in the platform control database.
/// </summary>
/// <remarks>
/// The sparse unique index on <see cref="BotSettings.TelegramBotId"/> is created on first use, so no two bots store
/// the same Telegram bot while any number of bots store no token. Driver errors are rethrown as
/// <see cref="PersistenceException"/>, or <see cref="DuplicateKeyException"/> when that index rejects a write.
/// </remarks>
public sealed class MongoBotSettingsStore : IBotSettingsStore
{
    public const string SettingsCollectionName = "BotSettings";

    private readonly ControlDatabase _controlDatabase;
    private volatile bool _indexCreated;

    static MongoBotSettingsStore() => MongoClassMaps.Register();

    public MongoBotSettingsStore(IMongoDatabase database)
        : this(new ControlDatabase(() => database))
    {
    }

    internal MongoBotSettingsStore(ControlDatabase controlDatabase)
    {
        ArgumentNullException.ThrowIfNull(controlDatabase);
        _controlDatabase = controlDatabase;
    }

    private IMongoDatabase Database => _controlDatabase.Database;

    public async Task<BotSettings?> GetAsync(string botName, CancellationToken cancellationToken = default)
    {
        try
        {
            var settings = await GetSettingsAsync(cancellationToken);
            return await settings.Find(ById(botName)).FirstOrDefaultAsync(cancellationToken);
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, $"read the settings of bot {botName}");
        }
    }

    public async Task UpsertAsync(BotSettings settings, CancellationToken cancellationToken = default)
    {
        try
        {
            var collection = await GetSettingsAsync(cancellationToken);
            await collection.ReplaceOneAsync(
                ById(settings.BotName),
                settings,
                new ReplaceOptions { IsUpsert = true },
                cancellationToken);
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, $"store the settings of bot {settings.BotName}");
        }
    }

    public async Task<string?> FindBotNameByTelegramBotIdAsync(
        long telegramBotId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var collection = await GetSettingsAsync(cancellationToken);
            return await collection
                .Find(Builders<BotSettings>.Filter.Eq(settings => settings.TelegramBotId, telegramBotId))
                .Project(settings => settings.BotName)
                .FirstOrDefaultAsync(cancellationToken);
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, "find the bot that stores a Telegram bot ID");
        }
    }

    private static FilterDefinition<BotSettings> ById(string botName) =>
        Builders<BotSettings>.Filter.Eq(settings => settings.BotName, botName);

    private async Task<IMongoCollection<BotSettings>> GetSettingsAsync(CancellationToken cancellationToken)
    {
        var collection = Database.GetCollection<BotSettings>(SettingsCollectionName);
        if (_indexCreated)
        {
            return collection;
        }

        // Creating an index that already exists with the same options does nothing.
        await collection.Indexes.CreateOneAsync(
            new CreateIndexModel<BotSettings>(
                Builders<BotSettings>.IndexKeys.Ascending(settings => settings.TelegramBotId),
                new CreateIndexOptions { Unique = true, Sparse = true }),
            cancellationToken: cancellationToken);
        _indexCreated = true;

        return collection;
    }
}
