using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using MongoDB.Driver;

namespace BotFarm.Core.Services;

/// <summary>
/// Stores each bot's payment settings in the dedicated control database, one document per bot.
/// </summary>
internal sealed class MongoPaymentSettingsStore : IPaymentSettingsStore
{
    public const string SettingsCollectionName = "BotPaymentSettings";

    private readonly ControlDatabase _controlDatabase;

    static MongoPaymentSettingsStore() => MongoClassMaps.Register();

    public MongoPaymentSettingsStore(ControlDatabase controlDatabase)
    {
        ArgumentNullException.ThrowIfNull(controlDatabase);
        _controlDatabase = controlDatabase;
    }

    private IMongoCollection<PaymentSettings> Settings =>
        _controlDatabase.Database.GetCollection<PaymentSettings>(SettingsCollectionName);

    public async Task<PaymentSettings?> GetAsync(string botName, CancellationToken cancellationToken = default)
    {
        try
        {
            var filter = Builders<PaymentSettings>.Filter.Eq(settings => settings.BotName, botName);
            return await Settings.Find(filter).FirstOrDefaultAsync(cancellationToken);
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, $"read the payment settings of bot {botName}");
        }
        catch (Exception exception) when (PersistenceFailures.Is(exception))
        {
            throw new PersistenceException($"Could not read the payment settings of bot {botName}.", exception);
        }
    }

    public async Task UpsertAsync(PaymentSettings settings, CancellationToken cancellationToken = default)
    {
        try
        {
            await Settings.ReplaceOneAsync(
                Builders<PaymentSettings>.Filter.Eq(stored => stored.BotName, settings.BotName),
                settings,
                new ReplaceOptions { IsUpsert = true },
                cancellationToken);
        }
        catch (MongoException exception)
        {
            throw MongoErrors.Translate(exception, $"store the payment settings of bot {settings.BotName}");
        }
        catch (Exception exception) when (PersistenceFailures.Is(exception))
        {
            throw new PersistenceException(
                $"Could not store the payment settings of bot {settings.BotName}.", exception);
        }
    }
}
