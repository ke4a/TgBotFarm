using BotFarm.Core.Base;
using BotFarm.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using TestBot.Abstractions;
using TestBot.Models;

namespace TestBot.Services;

/// <summary>
/// Bot-specific database service for the reference TestBot implementation.
/// </summary>
public class TestBotDatabaseService : MongoDbDatabaseService, ITestBotDatabaseService
{
    private const string GifCollectionName = "GifData";

    private readonly ILogger<TestBotDatabaseService> _logger;

    /// <summary>
    /// Creates the TestBot database service bound to the bot's database.
    /// </summary>
    public TestBotDatabaseService(
        [FromKeyedServices(Constants.Name)] BotIdentity identity,
        IMongoClient client,
        ILogger<TestBotDatabaseService> logger,
        HybridCache cache) : base(identity, client, logger, cache)
    {
        _logger = logger;
    }

    private IMongoCollection<GifData> Collection => Instance.GetCollection<GifData>(GifCollectionName);

    /// <summary>
    /// Loads the last GIF stored for a user in the specified chat.
    /// </summary>
    public async Task<GifData?> GetGifData(long chatId, long userId)
    {
        return await Collection.Find(KeyFilter(chatId, userId)).FirstOrDefaultAsync();
    }

    /// <summary>
    /// Saves the last GIF sent by a user in the chat.
    /// </summary>
    /// <remarks>
    /// A concurrent save for the same chat and user can make the upsert fail with a duplicate key; it is then retried
    /// once, since the record exists by that point.
    /// </remarks>
    public async Task SaveGifData(long chatId, long userId, string fileId)
    {
        var filter = KeyFilter(chatId, userId);
        var gifData = new GifData
        {
            Id = new GifDataKey { ChatId = chatId, UserId = userId },
            FileId = fileId
        };
        var options = new ReplaceOptions { IsUpsert = true };

        try
        {
            await Collection.ReplaceOneAsync(filter, gifData, options);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            await Collection.ReplaceOneAsync(filter, gifData, options);
        }
    }

    /// <summary>
    /// Deletes every GIF record of the specified chat.
    /// </summary>
    public Task ClearChatData(long chatId)
    {
        return Collection.DeleteManyAsync(ChatRangeFilter(chatId));
    }

    /// <inheritdoc />
    /// <remarks>
    /// A record already stored under <paramref name="toChatId"/> wins. The old records are deleted last, so a rerun
    /// after a partial move is safe.
    /// </remarks>
    protected override async Task MigrateBotChatData(long fromChatId, long toChatId)
    {
        var records = await Collection.Find(ChatRangeFilter(fromChatId)).ToListAsync();

        if (records.Count > 0)
        {
            var upserts = records.Select(record => new UpdateOneModel<GifData>(
                KeyFilter(toChatId, record.Id.UserId),
                Builders<GifData>.Update.SetOnInsert(x => x.FileId, record.FileId))
            {
                IsUpsert = true
            });

            await Collection.BulkWriteAsync(upserts, new BulkWriteOptions { IsOrdered = false });
        }

        await Collection.DeleteManyAsync(ChatRangeFilter(fromChatId));

        _logger.LogInformation(
            "{LogPrefix} Moved {RecordCount} GIF records from chat {FromChatId} to chat {ToChatId}.",
            Identity.LogPrefix,
            records.Count,
            fromChatId,
            toChatId);
    }

    /// <summary>
    /// Deletes every GIF record of the chat when the chat is deleted from the bot.
    /// </summary>
    protected override Task DeleteBotChatData(long chatId)
    {
        return ClearChatData(chatId);
    }

    private static FilterDefinition<GifData> KeyFilter(long chatId, long userId)
    {
        var key = new GifDataKey { ChatId = chatId, UserId = userId };
        return Builders<GifData>.Filter.Eq(x => x.Id, key);
    }

    // MongoDB compares embedded documents field by field, and MinKey/MaxKey sort below and above every value, so this
    // _id
    // range covers exactly the chat's records. It relies on GifDataKey serializing ChatId first.
    private static FilterDefinition<GifData> ChatRangeFilter(long chatId)
    {
        return new BsonDocument("_id", new BsonDocument
        {
            { "$gte", new BsonDocument { { nameof(GifDataKey.ChatId), chatId }, { nameof(GifDataKey.UserId), BsonMinKey.Value } } },
            { "$lte", new BsonDocument { { nameof(GifDataKey.ChatId), chatId }, { nameof(GifDataKey.UserId), BsonMaxKey.Value } } }
        });
    }
}
