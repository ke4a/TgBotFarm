using BotFarm.Core.Extensions;
using BotFarm.Core.Models;
using Microsoft.Extensions.Caching.Hybrid;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;
using System.Globalization;
using System.Runtime.CompilerServices;

using BotFarm.Core.Abstractions;

namespace BotFarm.Core.Services;

/// <summary>
/// Owns caching and CRUD for <see cref="ChatSettings"/> (and derived types)
/// against the <c>ChatSettings</c> collection.
/// </summary>
internal sealed class MongoChatSettingsRepository
{
    private readonly Func<IMongoDatabase> _getInstance;
    private readonly HybridCache _cache;
    private readonly string _name;

    static MongoChatSettingsRepository() => MongoClassMaps.Register();

    public MongoChatSettingsRepository(Func<IMongoDatabase> getInstance, HybridCache cache, string name)
    {
        _getInstance = getInstance;
        _cache = cache;
        _name = name;
    }

    public async Task<IEnumerable<long>> GetAllChatIds()
    {
        var ids = await _cache.GetOrCreateAsync(
            $"{_name}|{nameof(ChatSettings)}|{nameof(GetAllChatIds)}",
            async (cancel) =>
            {
                var collection = _getInstance().GetCollection<ChatSettings>(nameof(ChatSettings));

                return await collection.Find(Builders<ChatSettings>.Filter.Empty)
                                        .Project(settings => settings.ChatId)
                                        .ToListAsync(cancellationToken: cancel);
            },
            tags: [_name, nameof(ChatSettings)]
        );

        return ids;
    }

    public Task<long> GetChatCount()
    {
        var collection = _getInstance().GetCollection<ChatSettings>(nameof(ChatSettings));
        return collection.EstimatedDocumentCountAsync();
    }

    /// <summary>
    /// Groups the chat settings by language on the server. A missing, non-string or blank language is counted as
    /// not set. The result is cached for <see cref="StatsCache.Duration"/>; <paramref name="refresh"/> reads it
    /// again and replaces the cached one.
    /// </summary>
    public async Task<IReadOnlyList<ChatLanguageCount>> GetChatCountsByLanguage(bool refresh = false)
    {
        var key = $"{_name}|{nameof(ChatSettings)}|{nameof(GetChatCountsByLanguage)}";
        if (refresh)
        {
            await _cache.RemoveAsync(key);
        }

        return await _cache.GetOrCreateAsync(
            key,
            async cancel => await CountChatsByLanguage(cancel),
            StatsCache.EntryOptions,
            tags: [_name, nameof(ChatSettings)]);
    }

    private async Task<IReadOnlyList<ChatLanguageCount>> CountChatsByLanguage(CancellationToken cancellationToken)
    {
        var collection = _getInstance().GetCollection<BsonDocument>(nameof(ChatSettings));
        var groups = await collection.Aggregate()
            .Group(new BsonDocument
            {
                { "_id", "$" + nameof(ChatSettings.Language) },
                { "Count", new BsonDocument("$sum", 1) }
            })
            .ToListAsync(cancellationToken);

        return groups
            .Select(group => (
                Language: group["_id"] is BsonString { Value: var value } && !string.IsNullOrWhiteSpace(value) ? value : null,
                Count: group["Count"].ToInt64()))
            .GroupBy(group => group.Language)
            .Select(group => new ChatLanguageCount(group.Key, group.Sum(item => item.Count)))
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Language, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<string> GetChatLanguage<TSettings>(long chatId) where TSettings : ChatSettings
    {
        var settings = await GetChatSettings<TSettings>(chatId);

        var language = settings?.Language;
        if (string.IsNullOrWhiteSpace(language))
        {
            await SetChatLanguage<TSettings>(chatId, Constants.DefaultLanguage);
            return Constants.DefaultLanguage;
        }

        return language;
    }

    public async Task SetChatLanguage<TSettings>(long chatId, string language) where TSettings : ChatSettings
    {
        var update = Builders<TSettings>.Update.Set(x => x.Language, language);
        _ = await UpdateChatSettings(chatId, update);
    }

    public async Task<TSettings> SaveChatSettings<TSettings>(TSettings settings) where TSettings : ChatSettings
    {
        var collection = _getInstance().GetCollection<TSettings>(nameof(ChatSettings));
        var filter = Builders<TSettings>.Filter.Eq(x => x.ChatId, settings.ChatId);
        var options = new FindOneAndReplaceOptions<TSettings>()
        {
            IsUpsert = true,
            ReturnDocument = ReturnDocument.After
        };
        var updatedSettings = await collection.FindOneAndReplaceAsync(filter, settings, options);

        await _cache.SetAsync(
            $"{_name}|{nameof(ChatSettings)}|{settings.ChatId}",
            updatedSettings,
            tags: [_name, typeof(TSettings).Name, nameof(ChatSettings)]
        );

        await _cache.RemoveAsync($"{_name}|{nameof(ChatSettings)}|{nameof(GetAllChatIds)}");

        return updatedSettings;
    }

    public async Task<TSettings> UpdateChatSettings<TSettings>(long chatId, UpdateDefinition<TSettings> update) where TSettings : ChatSettings
    {
        var collection = _getInstance().GetCollection<TSettings>(nameof(ChatSettings));
        var filter = Builders<TSettings>.Filter.Eq(x => x.ChatId, chatId);
        var options = new FindOneAndUpdateOptions<TSettings>()
        {
            IsUpsert = true,
            ReturnDocument = ReturnDocument.After
        };
        var updatedSettings = await collection.FindOneAndUpdateAsync(filter, update, options);

        await _cache.SetAsync(
            $"{_name}|{nameof(ChatSettings)}|{chatId}",
            updatedSettings,
            tags: [_name, typeof(TSettings).Name, nameof(ChatSettings)]
        );

        // The update may have created the chat, so the cached chat list is dropped and reloaded when next needed.
        await _cache.RemoveAsync($"{_name}|{nameof(ChatSettings)}|{nameof(GetAllChatIds)}");

        return updatedSettings;
    }

    public async Task<TSettings?> GetChatSettings<TSettings>(long chatId) where TSettings : ChatSettings
    {
        var settings = await _cache.GetOrCreateAsync(
            $"{_name}|{nameof(ChatSettings)}|{chatId}",
            async cancel =>
            {
                var collection = _getInstance().GetCollection<TSettings>(nameof(ChatSettings));
                var filter = Builders<TSettings>.Filter.Eq(x => x.ChatId, chatId);

                return await collection.Find(filter).FirstOrDefaultAsync(cancel);
            },
            tags: [_name, typeof(TSettings).Name, nameof(ChatSettings)]
        );

        return settings;
    }

    /// <summary>
    /// Reads the settings document of <paramref name="chatId"/> as raw BSON, so fields of derived settings types
    /// are included, and returns its fields as text in stored order. Fields whose name starts with an underscore,
    /// such as the document ID, are left out. Returns <see langword="null"/> when the chat has no settings
    /// document. The cache is neither read nor written.
    /// </summary>
    public async Task<IReadOnlyList<ChatSettingValue>?> GetChatSettingValues(long chatId)
    {
        var collection = _getInstance().GetCollection<BsonDocument>(nameof(ChatSettings));
        var document = await collection.Find(Builders<BsonDocument>.Filter.Eq("_id", chatId)).FirstOrDefaultAsync();
        if (document == null)
        {
            return null;
        }

        return document.Elements
            .Where(element => !element.Name.StartsWith('_'))
            .Select(element => new ChatSettingValue(element.Name, FormatSettingValue(element.Value)))
            .ToList();
    }

    private static string? FormatSettingValue(BsonValue value)
    {
        return value switch
        {
            BsonNull or BsonUndefined => null,
            BsonString text => text.Value,
            BsonBoolean flag => flag.Value ? "true" : "false",
            BsonInt32 number => number.Value.ToString(CultureInfo.InvariantCulture),
            BsonInt64 number => number.Value.ToString(CultureInfo.InvariantCulture),
            BsonDouble number => number.Value.ToString(CultureInfo.InvariantCulture),
            BsonDecimal128 number => number.Value.ToString(),
            BsonDateTime date => date.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            _ => value.ToJson(new JsonWriterSettings { OutputMode = JsonOutputMode.RelaxedExtendedJson }),
        };
    }

    /// <summary>
    /// Moves the settings document stored under <paramref name="fromChatId"/> to <paramref name="toChatId"/>.
    /// The document is handled as raw BSON so fields of derived settings types are preserved. Settings already
    /// stored under <paramref name="toChatId"/> are kept, and the source document is removed in either case.
    /// Safe to repeat: the copy is written before the source is deleted, so an interrupted move finishes on the
    /// next call.
    /// </summary>
    public async Task<ChatSettingsMoveResult> MoveChatSettings(long fromChatId, long toChatId)
    {
        var collection = _getInstance().GetCollection<BsonDocument>(nameof(ChatSettings));
        var sourceFilter = Builders<BsonDocument>.Filter.Eq("_id", fromChatId);

        var source = await collection.Find(sourceFilter).FirstOrDefaultAsync();
        if (source == null)
        {
            await InvalidateMovedChatCache(fromChatId, toChatId);
            return ChatSettingsMoveResult.NotFound;
        }

        var target = source.DeepClone().AsBsonDocument;
        target["_id"] = toChatId;

        var result = ChatSettingsMoveResult.Moved;
        try
        {
            await collection.InsertOneAsync(target);
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            result = ChatSettingsMoveResult.KeptExisting;
        }

        await collection.DeleteOneAsync(sourceFilter);
        await InvalidateMovedChatCache(fromChatId, toChatId);

        return result;
    }

    /// <summary>
    /// Deletes the settings document of <paramref name="chatId"/> and removes it from the cache.
    /// Returns <see langword="false"/> when the chat had no settings document.
    /// </summary>
    public async Task<bool> DeleteChatSettings(long chatId)
    {
        var collection = _getInstance().GetCollection<BsonDocument>(nameof(ChatSettings));
        var result = await collection.DeleteOneAsync(Builders<BsonDocument>.Filter.Eq("_id", chatId));

        await _cache.RemoveAsync($"{_name}|{nameof(ChatSettings)}|{chatId}");
        await _cache.RemoveAsync($"{_name}|{nameof(ChatSettings)}|{nameof(GetAllChatIds)}");

        return result.DeletedCount > 0;
    }

    private async Task InvalidateMovedChatCache(long fromChatId, long toChatId)
    {
        await _cache.RemoveAsync($"{_name}|{nameof(ChatSettings)}|{fromChatId}");
        await _cache.RemoveAsync($"{_name}|{nameof(ChatSettings)}|{toChatId}");
        await _cache.RemoveAsync($"{_name}|{nameof(ChatSettings)}|{nameof(GetAllChatIds)}");
    }

    public async IAsyncEnumerable<TSettings> GetAllChatSettings<TSettings>(
        [EnumeratorCancellation] CancellationToken cancellationToken = default) where TSettings : ChatSettings
    {
        var collection = _getInstance().GetCollection<TSettings>(nameof(ChatSettings));
        using var cursor = await collection.Find(Builders<TSettings>.Filter.Empty)
            .ToCursorAsync(cancellationToken);
        while (await cursor.MoveNextAsync(cancellationToken))
        {
            foreach (var chat in cursor.Current)
            {
                await _cache.SetAsync(
                    $"{_name}|{nameof(ChatSettings)}|{chat.ChatId}",
                    chat,
                    tags: [_name, typeof(TSettings).Name, nameof(ChatSettings)]
                );

                yield return chat;
            }
        }
    }
}
