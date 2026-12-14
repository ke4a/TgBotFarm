using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using System.Runtime.CompilerServices;

namespace BotFarm.Core.Base;

/// <summary>
/// Base class for bot-specific MongoDB database services. It holds the bot's database handle and the
/// collection operations used by <see cref="MongoDbBackupService"/>, and delegates chat-settings
/// caching/persistence to <see cref="MongoChatSettingsRepository"/>.
/// </summary>
public abstract class MongoDbDatabaseService : IMongoDbDatabaseService
{
    // The server error MongoDB returns for a collection that does not exist.
    private const int NamespaceNotFoundCode = 26;

    private readonly MongoChatSettingsRepository _chatSettings;
    private readonly ILogger<MongoDbDatabaseService> _logger;
    private readonly HybridCache _cache;

    protected readonly BotIdentity Identity;

    /// <summary>
    /// The bot's MongoDB database.
    /// </summary>
    protected IMongoDatabase Instance { get; }

    /// <inheritdoc />
    public string Name => Identity.Name;

    public string DatabaseName { get; }

    /// <summary>
    /// Creates the shared MongoDB infrastructure used by a bot-specific database service.
    /// </summary>
    protected MongoDbDatabaseService(
        BotIdentity identity,
        IMongoClient client,
        ILogger<MongoDbDatabaseService> logger,
        HybridCache cache)
    {
        Identity = identity;
        _logger = logger;
        _cache = cache;
        DatabaseName = identity.Name.ToLowerInvariant();

        ArgumentNullException.ThrowIfNull(client);

        Instance = client.GetDatabase(DatabaseName);

        _chatSettings = new MongoChatSettingsRepository(
            getInstance: () => Instance,
            cache,
            identity.Name);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Statistics are cached for <see cref="StatsCache.Duration"/>, and <paramref name="refresh"/> reads them again
    /// and replaces the cached ones. A <see langword="null"/> result, from a failed read, is not cached, so the next
    /// call tries again.
    /// </remarks>
    public virtual async Task<DatabaseStats?> GetDatabaseStats(bool refresh = false)
    {
        var key = $"{Identity.Name}|{nameof(GetDatabaseStats)}";
        if (refresh)
        {
            await _cache.RemoveAsync(key);
        }

        var stats = await _cache.GetOrCreateAsync(
            key,
            async _ => await ReadDatabaseStats(),
            StatsCache.EntryOptions,
            tags: [Identity.Name]);

        if (stats is null)
        {
            await _cache.RemoveAsync(key);
        }

        return stats;
    }

    /// <inheritdoc />
    public virtual async Task<IEnumerable<string>> GetCollectionNames()
    {
        using var cursor = await Instance.ListCollectionNamesAsync();
        return await cursor.ToListAsync();
    }

    /// <inheritdoc />
    public virtual async IAsyncEnumerable<BsonDocument> GetCollectionData(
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

    /// <inheritdoc />
    public Task DropCollection(string collectionName)
    {
        return Instance.DropCollectionAsync(collectionName);
    }

    /// <inheritdoc />
    public Task CreateCollection(string collectionName)
    {
        return Instance.CreateCollectionAsync(collectionName);
    }

    /// <inheritdoc />
    public Task CreateAndPopulateCollection(string collectionName, IEnumerable<BsonDocument> data)
    {
        var collection = Instance.GetCollection<BsonDocument>(collectionName);
        return collection.InsertManyAsync(data);
    }

    /// <inheritdoc />
    public Task RenameCollection(string sourceCollectionName, string targetCollectionName, bool dropTarget)
    {
        return Instance.RenameCollectionAsync(
            sourceCollectionName,
            targetCollectionName,
            new RenameCollectionOptions { DropTarget = dropTarget });
    }

    /// <inheritdoc />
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

    /// <inheritdoc />
    public Task CreateIndexes(string collectionName, IReadOnlyList<BsonDocument> indexDefinitions)
    {
        return Instance.RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "createIndexes", collectionName },
            { "indexes", new BsonArray(indexDefinitions) }
        });
    }

    /// <inheritdoc />
    public Task<IEnumerable<long>> GetAllChatIds()
    {
        return _chatSettings.GetAllChatIds();
    }

    /// <inheritdoc />
    /// <remarks>
    /// Uses the collection's estimated document count, which reads collection metadata instead of counting documents.
    /// </remarks>
    public Task<long> GetChatCount()
    {
        return _chatSettings.GetChatCount();
    }

    /// <inheritdoc />
    /// <remarks>
    /// The counts are cached for <see cref="StatsCache.Duration"/>, and <paramref name="refresh"/> reads them again
    /// and replaces the cached ones.
    /// </remarks>
    public Task<IReadOnlyList<ChatLanguageCount>> GetChatCountsByLanguage(bool refresh = false)
    {
        return _chatSettings.GetChatCountsByLanguage(refresh);
    }

    /// <inheritdoc />
    public Task<string> GetChatLanguage<TSettings>(long chatId) where TSettings : ChatSettings
    {
        return _chatSettings.GetChatLanguage<TSettings>(chatId);
    }

    /// <inheritdoc />
    public Task SetChatLanguage<TSettings>(long chatId, string language) where TSettings : ChatSettings
    {
        return _chatSettings.SetChatLanguage<TSettings>(chatId, language);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Reads the chat's settings document from the database on every call, without the settings cache.
    /// </remarks>
    public Task<IReadOnlyList<ChatSettingValue>?> GetChatSettingValues(long chatId)
    {
        return _chatSettings.GetChatSettingValues(chatId);
    }

    /// <summary>
    /// Applies a partial update to chat settings and returns the updated document.
    /// </summary>
    protected Task<TSettings> UpdateChatSettings<TSettings>(long chatId, UpdateDefinition<TSettings> update) where TSettings : ChatSettings
    {
        return _chatSettings.UpdateChatSettings(chatId, update);
    }

    /// <summary>
    /// Loads chat settings for a single chat, using the shared cache when possible.
    /// </summary>
    protected Task<TSettings?> GetChatSettings<TSettings>(long chatId) where TSettings : ChatSettings
    {
        return _chatSettings.GetChatSettings<TSettings>(chatId);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Moves the chat settings first, then calls <see cref="MigrateBotChatData"/> for the bot's own per-chat
    /// data. A failure in <see cref="MigrateBotChatData"/> propagates and leaves the moved settings in place.
    /// Does nothing when both chat IDs are equal.
    /// </remarks>
    public async Task MigrateChat(long fromChatId, long toChatId)
    {
        if (fromChatId == toChatId)
        {
            return;
        }

        var settingsResult = await _chatSettings.MoveChatSettings(fromChatId, toChatId);
        _logger.LogInformation(
            "{LogPrefix} Chat settings migration from {FromChatId} to {ToChatId} for bot '{BotName}': {Outcome}.",
            Identity.LogPrefix,
            fromChatId,
            toChatId,
            Identity.Name,
            settingsResult);

        await MigrateBotChatData(fromChatId, toChatId);
        _logger.LogInformation(
            "{LogPrefix} Bot chat data migration from {FromChatId} to {ToChatId} for bot '{BotName}' completed.",
            Identity.LogPrefix,
            fromChatId,
            toChatId,
            Identity.Name);
    }

    /// <summary>
    /// Moves the bot's own per-chat data, stored outside the chat settings, from <paramref name="fromChatId"/>
    /// to <paramref name="toChatId"/>. Called by <see cref="MigrateChat"/> after the chat settings have moved.
    /// The default implementation does nothing.
    /// </summary>
    /// <remarks>
    /// An override must touch only this bot's database, keep data already stored under
    /// <paramref name="toChatId"/> on conflict, and be safe to repeat: completing it after a partial run must
    /// give the same end state.
    /// </remarks>
    protected virtual Task MigrateBotChatData(long fromChatId, long toChatId)
    {
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Calls <see cref="DeleteBotChatData"/> for the bot's own per-chat data first, then deletes the chat
    /// settings. A failure in <see cref="DeleteBotChatData"/> propagates and keeps the settings, so the chat stays
    /// listed and the deletion can be retried.
    /// </remarks>
    public async Task DeleteChat(long chatId)
    {
        await DeleteBotChatData(chatId);
        var settingsDeleted = await _chatSettings.DeleteChatSettings(chatId);

        _logger.LogInformation(
            "{LogPrefix} Deleted data of chat {ChatId} for bot '{BotName}' (settings found: {SettingsDeleted}).",
            Identity.LogPrefix,
            chatId,
            Identity.Name,
            settingsDeleted);
    }

    /// <summary>
    /// Deletes the bot's own per-chat data, stored outside the chat settings, for <paramref name="chatId"/>.
    /// Called by <see cref="DeleteChat"/> before the chat settings are deleted. The default implementation does
    /// nothing.
    /// </summary>
    /// <remarks>
    /// A bot that stores per-chat data outside the chat settings should override this. An override must touch
    /// only this bot's database and be safe to repeat, including when the chat has no data.
    /// </remarks>
    protected virtual Task DeleteBotChatData(long chatId)
    {
        return Task.CompletedTask;
    }

    /// <summary>
    /// Reads the database's size statistics, or returns <see langword="null"/> after logging the error when they
    /// cannot be read.
    /// </summary>
    private async Task<DatabaseStats?> ReadDatabaseStats()
    {
        try
        {
            var statsDocument = await Instance.RunCommandAsync<BsonDocument>(new BsonDocument("dbStats", 1));
            var storageSize = GetLong(statsDocument, "storageSize");
            var indexSize = GetLong(statsDocument, "indexSize");

            return new DatabaseStats(storageSize, indexSize, storageSize + indexSize);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "{LogPrefix} Error getting database stats for '{DatabaseName}'.",
                Identity.LogPrefix,
                DatabaseName);

            return null;
        }
    }

    private static long GetLong(BsonDocument document, string name)
    {
        return document.TryGetValue(name, out var value) && value.IsNumeric ? value.ToInt64() : 0;
    }
}
