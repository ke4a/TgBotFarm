using BotFarm.Core.Models;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using System.Runtime.CompilerServices;

namespace BotFarm.Core.Services;

/// <summary>
/// Holds the bot's MongoDB database handle and the low-level collection operations used by <see cref="MongoDbBackupService"/>
/// (stats, collection enumeration, drop/populate).
/// </summary>
internal sealed class MongoConnectionManager
{
    // The server error MongoDB returns for a collection that does not exist.
    private const int NamespaceNotFoundCode = 26;

    private readonly ILogger _logger;
    private readonly string _logPrefix;
    private readonly string _databaseName;

    public MongoConnectionManager(
        IMongoClient client,
        ILogger logger,
        string logPrefix,
        string databaseName)
    {
        _logger = logger;
        _logPrefix = logPrefix;
        _databaseName = databaseName;
        Instance = client.GetDatabase(databaseName);
    }

    public IMongoDatabase Instance { get; }

    /// <summary>
    /// Reads the database's size statistics, or returns <see langword="null"/> after logging the error when they
    /// cannot be read.
    /// </summary>
    public async Task<DatabaseStats?> GetDatabaseStats()
    {
        try
        {
            var statsDocument = await Instance.RunCommandAsync<BsonDocument>(new BsonDocument("dbStats", 1));
            return MapStats(statsDocument);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "{LogPrefix} Error getting database stats for '{DatabaseName}'. Error: '{ErrorMessage}'",
                _logPrefix,
                _databaseName,
                ex.Message);

            return null;
        }
    }

    public async Task<IEnumerable<string>> GetCollectionNames(CancellationToken cancellationToken = default)
    {
        using var cursor = await Instance.ListCollectionNamesAsync(cancellationToken: cancellationToken);
        return await cursor.ToListAsync(cancellationToken);
    }

    public async IAsyncEnumerable<BsonDocument> GetCollectionData(
        string collectionName,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var collection = Instance.GetCollection<BsonDocument>(collectionName);
        using var cursor = await collection.Find(Builders<BsonDocument>.Filter.Empty)
            .ToCursorAsync(cancellationToken);

        while (await cursor.MoveNextAsync(cancellationToken))
        {
            foreach (var document in cursor.Current)
            {
                yield return document;
            }
        }
    }

    public Task DropCollection(string collectionName)
    {
        return Instance.DropCollectionAsync(collectionName);
    }

    public Task CreateCollection(string collectionName)
    {
        return Instance.CreateCollectionAsync(collectionName);
    }

    public Task CreateAndPopulateCollection(string collectionName, IEnumerable<BsonDocument> data)
    {
        var collection = Instance.GetCollection<BsonDocument>(collectionName);
        return collection.InsertManyAsync(data);
    }

    public Task RenameCollection(string sourceCollectionName, string targetCollectionName, bool dropTarget)
    {
        return Instance.RenameCollectionAsync(
            sourceCollectionName,
            targetCollectionName,
            new RenameCollectionOptions { DropTarget = dropTarget });
    }

    public async Task<IReadOnlyList<BsonDocument>> GetIndexDefinitions(string collectionName)
    {
        List<BsonDocument> indexes;
        try
        {
            var collection = Instance.GetCollection<BsonDocument>(collectionName);
            using var cursor = await collection.Indexes.ListAsync();
            indexes = await cursor.ToListAsync();
        }
        catch (MongoCommandException exception) when (exception.Code == NamespaceNotFoundCode)
        {
            return [];
        }

        // "v" (index format version) and "ns" (namespace) describe where the index lived, not what it is,
        // so they are left out and the server fills them in when the index is created again.
        return indexes
            .Where(index => index.GetValue("name", string.Empty).AsString != "_id_")
            .Select(index =>
            {
                index.Remove("v");
                index.Remove("ns");
                return index;
            })
            .ToList();
    }

    public Task CreateIndexes(string collectionName, IReadOnlyList<BsonDocument> indexDefinitions)
    {
        return Instance.RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "createIndexes", collectionName },
            { "indexes", new BsonArray(indexDefinitions) }
        });
    }

    private static DatabaseStats MapStats(BsonDocument statsDocument)
    {
        var storageSize = GetLong(statsDocument, "storageSize");
        var indexSize = GetLong(statsDocument, "indexSize");

        return new DatabaseStats(storageSize, indexSize, storageSize + indexSize);
    }

    private static long GetLong(BsonDocument document, string name)
    {
        return document.TryGetValue(name, out var value) && value.IsNumeric ? value.ToInt64() : 0;
    }
}
