using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BotFarm.Core.Services;

/// <summary>
/// Stores the farm's single copy status in the platform control database.
/// </summary>
/// <remarks>
/// The status is one document with the fixed key <see cref="DocumentId"/>, which every read and write filters on; the
/// model itself has no key. Every change is a targeted update of that document, applied atomically and with upsert,
/// so concurrent writers never overwrite each other and the first outcome creates the document. Driver errors are
/// rethrown as <see cref="PersistenceException"/> through <see cref="MongoErrors.Translate"/>.
/// </remarks>
public sealed class MongoCloudCopyStatusStore : ICloudCopyStatusStore
{
    public const string DatabaseName = MongoBotControlStateStore.DatabaseName;
    public const string CollectionName = "CloudCopyStatus";

    /// <summary>The key of the single stored document.</summary>
    internal const string DocumentId = "copy-status";

    private const string FailedCopiesField = nameof(CloudCopyStatus.FailedCopies);
    private const string AlertedBotsField = nameof(CloudCopyStatus.AlertedBots);
    private const string BackupNameField = nameof(BackupCopyFailure.BackupName);

    private static readonly FilterDefinition<CloudCopyStatus> ByKey = new BsonDocument("_id", DocumentId);
    private static readonly UpdateOptions Upsert = new() { IsUpsert = true };

    private readonly Func<IMongoDatabase> _databaseFactory;
    private readonly Lock _databaseLock = new();
    private IMongoDatabase? _database;

    static MongoCloudCopyStatusStore() => MongoClassMaps.Register();

    public MongoCloudCopyStatusStore(IMongoDatabase database)
        : this(() => database)
    {
    }

    public MongoCloudCopyStatusStore(Func<IMongoDatabase> databaseFactory)
    {
        ArgumentNullException.ThrowIfNull(databaseFactory);
        _databaseFactory = databaseFactory;
    }

    private IMongoDatabase Database
    {
        get
        {
            lock (_databaseLock)
            {
                return _database ??= _databaseFactory();
            }
        }
    }

    private IMongoCollection<CloudCopyStatus> Statuses => Database.GetCollection<CloudCopyStatus>(CollectionName);

    public async Task<CloudCopyStatus?> GetAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await Statuses.Find(ByKey).FirstOrDefaultAsync(cancellationToken);
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, "read the copy status");
        }
    }

    public Task RecordCopySuccessAsync(
        string botName,
        string backupName,
        DateTime at,
        CancellationToken cancellationToken = default)
    {
        var update = new BsonDocument
        {
            {
                "$pull", new BsonDocument
                {
                    { FailuresPath(botName), new BsonDocument(BackupNameField, backupName) },
                    { AlertedBotsField, botName }
                }
            },
            { "$set", new BsonDocument(nameof(CloudCopyStatus.LastSuccessAt), new BsonDateTime(at)) }
        };

        return UpdateAsync(update, $"record a copy of backup {backupName} of bot {botName}", cancellationToken);
    }

    public Task RecordCopyFailureAsync(
        string botName,
        string backupName,
        BackupOperationFailure reason,
        DateTime at,
        CancellationToken cancellationToken = default)
    {
        var failure = new BsonDocument
        {
            { BackupNameField, new BsonDocument("$literal", backupName) },
            { nameof(BackupCopyFailure.Reason), new BsonDocument("$literal", reason.ToString()) },
            { nameof(BackupCopyFailure.At), new BsonDateTime(at) }
        };

        // One pipeline stage drops the archive's earlier entry and appends the new one in the same write.
        var path = FailuresPath(botName);
        var others = new BsonDocument("$filter", new BsonDocument
        {
            { "input", new BsonDocument("$ifNull", new BsonArray { "$" + path, new BsonArray() }) },
            { "cond", new BsonDocument("$ne", new BsonArray { "$$this." + BackupNameField, new BsonDocument("$literal", backupName) }) }
        });
        var stage = new BsonDocument(
            "$set",
            new BsonDocument(path, new BsonDocument("$concatArrays", new BsonArray { others, new BsonArray { failure } })));

        var update = Builders<CloudCopyStatus>.Update.Pipeline(
            PipelineDefinition<CloudCopyStatus, CloudCopyStatus>.Create(new[] { stage }));

        return UpdateAsync(update, $"record a failed copy of backup {backupName} of bot {botName}", cancellationToken);
    }

    public Task RemoveFailuresAsync(
        string botName,
        IEnumerable<string> backupNames,
        CancellationToken cancellationToken = default)
    {
        var names = new BsonArray(backupNames);
        var update = new BsonDocument(
            "$pull",
            new BsonDocument(FailuresPath(botName), new BsonDocument(BackupNameField, new BsonDocument("$in", names))));

        return UpdateAsync(update, $"remove failed copies of bot {botName}", cancellationToken);
    }

    public async Task<bool> TryAddAlertedBotAsync(string botName, CancellationToken cancellationToken = default)
    {
        var update = new BsonDocument("$addToSet", new BsonDocument(AlertedBotsField, botName));
        try
        {
            var result = await Statuses.UpdateOneAsync(ByKey, update, Upsert, cancellationToken);
            return result.ModifiedCount > 0 || result.UpsertedId != null;
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, $"record the alert of bot {botName}");
        }
    }

    /// <summary>
    /// The path of the bot's entry in <see cref="CloudCopyStatus.FailedCopies"/>.
    /// </summary>
    private static string FailuresPath(string botName) => $"{FailedCopiesField}.{botName}";

    private async Task UpdateAsync(
        UpdateDefinition<CloudCopyStatus> update,
        string operation,
        CancellationToken cancellationToken)
    {
        try
        {
            await Statuses.UpdateOneAsync(ByKey, update, Upsert, cancellationToken);
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, operation);
        }
    }
}
