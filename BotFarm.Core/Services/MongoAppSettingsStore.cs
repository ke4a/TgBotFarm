using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace BotFarm.Core.Services;

/// <summary>
/// Stores the app settings, one document per <see cref="AppSettingsGroup"/>, in the platform control database.
/// </summary>
/// <remarks>
/// The document type follows from the key. Only the keys of known groups are read, so the document of a group that a
/// later release removed is ignored.
/// </remarks>
internal sealed class MongoAppSettingsStore : IAppSettingsStore
{
    /// <summary>
    /// The collection that holds the settings documents.
    /// </summary>
    public const string CollectionName = "AppSettings";

    private const string IdField = "_id";

    private static readonly Dictionary<string, Type> DocumentTypes = Enum.GetValues<AppSettingsGroup>()
        .ToDictionary(AppSettingsGroupSerializer.ToId, group => AppSettingsDocument.Empty(group).GetType());

    private readonly ControlDatabase _controlDatabase;

    static MongoAppSettingsStore() => MongoClassMaps.Register();

    public MongoAppSettingsStore(ControlDatabase controlDatabase)
    {
        ArgumentNullException.ThrowIfNull(controlDatabase);
        _controlDatabase = controlDatabase;
    }

    private IMongoDatabase Database => _controlDatabase.Database;

    private IMongoCollection<BsonDocument> Documents => Database.GetCollection<BsonDocument>(CollectionName);

    public async Task<IReadOnlyList<AppSettingsDocument>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var stored = await Documents
                .Find(Builders<BsonDocument>.Filter.In(IdField, DocumentTypes.Keys))
                .ToListAsync(cancellationToken);
            return stored
                .Select(raw => (AppSettingsDocument)BsonSerializer.Deserialize(raw, DocumentTypes[raw[IdField].AsString]))
                .ToList();
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, "read the app settings");
        }
        catch (Exception exception) when (PersistenceFailures.Is(exception))
        {
            throw new PersistenceException("Could not read the app settings.", exception);
        }
    }

    public async Task ReplaceAsync(AppSettingsDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);

        try
        {
            await Documents.ReplaceOneAsync(
                ById(document.Group),
                document.ToBsonDocument(document.GetType()),
                new ReplaceOptions { IsUpsert = true },
                cancellationToken);
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, $"store the {AppSettingsGroupSerializer.ToId(document.Group)} app settings");
        }
        catch (Exception exception) when (PersistenceFailures.Is(exception))
        {
            throw new PersistenceException(
                $"Could not store the {AppSettingsGroupSerializer.ToId(document.Group)} app settings.",
                exception);
        }
    }

    public async Task DeleteAsync(AppSettingsGroup group, CancellationToken cancellationToken = default)
    {
        try
        {
            await Documents.DeleteOneAsync(ById(group), cancellationToken);
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, $"delete the {AppSettingsGroupSerializer.ToId(group)} app settings");
        }
        catch (Exception exception) when (PersistenceFailures.Is(exception))
        {
            throw new PersistenceException(
                $"Could not delete the {AppSettingsGroupSerializer.ToId(group)} app settings.",
                exception);
        }
    }

    private static FilterDefinition<BsonDocument> ById(AppSettingsGroup group) =>
        Builders<BsonDocument>.Filter.Eq(IdField, AppSettingsGroupSerializer.ToId(group));
}
