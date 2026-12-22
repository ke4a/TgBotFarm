using System.Text.RegularExpressions;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BotFarm.Core.Services;

/// <summary>
/// Stores the history of administrator actions in the platform control database.
/// </summary>
/// <remarks>
/// A TTL index removes entries after <see cref="Retention"/>. A write is given up after <see cref="RecordTimeout"/>,
/// because the driver waits much longer for an unreachable server and callers await the write.
/// </remarks>
internal sealed class MongoAdminHistory : IAdminHistory
{
    public const string CollectionName = "AdminHistory";

    private static readonly TimeSpan Retention = TimeSpan.FromDays(90);
    private static readonly TimeSpan RecordTimeout = TimeSpan.FromSeconds(5);

    private readonly ControlDatabase _controlDatabase;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<MongoAdminHistory> _logger;
    private volatile bool _indexCreated;

    static MongoAdminHistory() => MongoClassMaps.Register();

    public MongoAdminHistory(
        ControlDatabase controlDatabase,
        TimeProvider timeProvider,
        ILogger<MongoAdminHistory> logger)
    {
        ArgumentNullException.ThrowIfNull(controlDatabase);
        _controlDatabase = controlDatabase;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task RecordAsync(AdminHistoryEntry entry)
    {
        try
        {
            // MongoDB keeps milliseconds, so the entry is cut to what will be read back.
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var stamped = entry with { AtUtc = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond)) };

            using var timeout = new CancellationTokenSource(RecordTimeout, _timeProvider);
            await InsertAsync(stamped, timeout.Token).WaitAsync(RecordTimeout, _timeProvider);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Could not record {Action} of bot {BotName} on {Target} with result {Result} in the history.",
                entry.Action,
                entry.BotName,
                entry.Target,
                entry.Result);
        }
    }

    public async Task<AdminHistoryPage> FindAsync(
        AdminHistoryFilter filter,
        int skip = 0,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var collection = await GetCollectionAsync(cancellationToken);
            var matching = Matching(filter);
            var count = await collection.CountDocumentsAsync(matching, cancellationToken: cancellationToken);
            // The id keeps the order of entries with equal times stable, so pages neither repeat nor skip one.
            var entries = await collection.Find(matching)
                .Sort(Builders<AdminHistoryEntry>.Sort.Descending(entry => entry.AtUtc).Descending("_id"))
                .Skip(skip)
                .Limit(limit)
                .ToListAsync(cancellationToken);

            return new AdminHistoryPage(entries, (int)count);
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, "read the history");
        }
        catch (TimeoutException exception)
        {
            throw new PersistenceException("Could not read the history.", exception);
        }
    }

    private static FilterDefinition<AdminHistoryEntry> Matching(AdminHistoryFilter filter)
    {
        var builder = Builders<AdminHistoryEntry>.Filter;
        var matching = builder.Empty;

        if (filter.BotName is { } botName)
        {
            // An entry without a bot has no field, which only a comparison with null matches.
            matching &= builder.Eq(entry => entry.BotName, botName.Length == 0 ? null : botName);
        }

        if (filter.ActionType is { } actionType)
        {
            matching &= builder.Regex(
                entry => entry.Action, new BsonRegularExpression($"^{Regex.Escape(actionType)}\\."));
        }

        if (filter.ProblemsOnly)
        {
            matching &= builder.In(entry => entry.Result, [AdminHistoryResult.Partial, AdminHistoryResult.Failed]);
        }

        return matching;
    }

    private async Task InsertAsync(AdminHistoryEntry entry, CancellationToken cancellationToken)
    {
        var collection = await GetCollectionAsync(cancellationToken);
        await collection.InsertOneAsync(entry, cancellationToken: cancellationToken);
    }

    private async Task<IMongoCollection<AdminHistoryEntry>> GetCollectionAsync(CancellationToken cancellationToken)
    {
        var collection = _controlDatabase.Database.GetCollection<AdminHistoryEntry>(CollectionName);
        if (_indexCreated)
        {
            return collection;
        }

        // Creating an index that already exists with the same options does nothing.
        await collection.Indexes.CreateOneAsync(
            new CreateIndexModel<AdminHistoryEntry>(
                Builders<AdminHistoryEntry>.IndexKeys.Ascending(entry => entry.AtUtc),
                new CreateIndexOptions { ExpireAfter = Retention }),
            cancellationToken: cancellationToken);
        _indexCreated = true;

        return collection;
    }
}
