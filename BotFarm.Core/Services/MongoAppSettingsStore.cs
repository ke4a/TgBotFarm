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
/// The first write of a group (expected version 0) is an upsert, so two concurrent first writes cannot both succeed.
/// Version 0 also matches a document whose version is not a positive 64-bit integer, so such a document can be
/// replaced or deleted.
/// </remarks>
public sealed class MongoAppSettingsStore : IAppSettingsStore
{
    /// <summary>
    /// The collection that holds the settings documents.
    /// </summary>
    public const string CollectionName = "AppSettings";

    private const string IdField = "_id";
    private const string VersionField = "version";

    private readonly ControlDatabase _controlDatabase;

    static MongoAppSettingsStore() => MongoClassMaps.Register();

    public MongoAppSettingsStore(IMongoDatabase database)
        : this(new ControlDatabase(() => database))
    {
    }

    internal MongoAppSettingsStore(ControlDatabase controlDatabase)
    {
        ArgumentNullException.ThrowIfNull(controlDatabase);
        _controlDatabase = controlDatabase;
    }

    private IMongoDatabase Database => _controlDatabase.Database;

    private IMongoCollection<BsonDocument> Documents => Database.GetCollection<BsonDocument>(CollectionName);

    public async Task<IReadOnlyList<StoredAppSettings>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var stored = await Documents.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(cancellationToken);
            var reads = new List<StoredAppSettings>(stored.Count);
            foreach (var raw in stored)
            {
                if (raw.TryGetValue(IdField, out var id)
                    && id.IsString
                    && AppSettingsGroupSerializer.TryParseId(id.AsString, out var group))
                {
                    reads.Add(Read(group.Value, raw));
                }
            }

            return reads;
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

    public async Task<bool> ReplaceAsync(
        AppSettingsDocument document,
        long expectedVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentOutOfRangeException.ThrowIfNegative(expectedVersion);

        var replacement = (document with { Version = expectedVersion + 1 }).ToBsonDocument(document.GetType());
        try
        {
            var result = await Documents.ReplaceOneAsync(
                ByIdAndVersion(document.Group, expectedVersion),
                replacement,
                new ReplaceOptions { IsUpsert = expectedVersion == 0 },
                cancellationToken);
            return result.MatchedCount > 0 || result.UpsertedId != null;
        }
        catch (MongoException exception) when (MongoErrors.IsDuplicateKey(exception))
        {
            return false;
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

    public async Task<bool> DeleteAsync(
        AppSettingsGroup group,
        long expectedVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(expectedVersion);

        try
        {
            var result = await Documents.DeleteOneAsync(ByIdAndVersion(group, expectedVersion), cancellationToken);
            return result.DeletedCount > 0 || expectedVersion == 0;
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

    private static StoredAppSettings Read(AppSettingsGroup group, BsonDocument raw)
    {
        var empty = AppSettingsDocument.Empty(group);
        try
        {
            return new StoredAppSettings((AppSettingsDocument)BsonSerializer.Deserialize(raw, empty.GetType()));
        }
        catch (Exception exception)
        {
            var version = raw.TryGetValue(VersionField, out var stored) && stored.IsInt64 ? stored.AsInt64 : 0;
            return new StoredAppSettings(empty with { Version = Math.Max(0, version) }, exception);
        }
    }

    private static FilterDefinition<BsonDocument> ById(AppSettingsGroup group) =>
        Builders<BsonDocument>.Filter.Eq(IdField, AppSettingsGroupSerializer.ToId(group));

    private static FilterDefinition<BsonDocument> ByIdAndVersion(AppSettingsGroup group, long version)
    {
        var filter = Builders<BsonDocument>.Filter;
        return filter.And(
            ById(group),
            version == 0
                ? filter.Not(filter.And(filter.Type(VersionField, BsonType.Int64), filter.Gt(VersionField, 0L)))
                : filter.Eq(VersionField, version));
    }
}
