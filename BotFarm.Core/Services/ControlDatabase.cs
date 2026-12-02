using MongoDB.Driver;

namespace BotFarm.Core.Services;

/// <summary>
/// The platform control database, which holds control data about each bot and platform-wide data such as the status
/// of backup copies.
/// </summary>
/// <remarks>
/// The database is resolved on first use, so the host starts without a MongoDB connection string until a store reads
/// or writes. A failed resolution is not cached: the next use tries again.
/// </remarks>
internal sealed class ControlDatabase
{
    /// <summary>
    /// The name of the control database.
    /// </summary>
    public const string Name = "BotFarmControl";

    private readonly Lazy<IMongoDatabase> _database;

    /// <param name="databaseFactory">Returns the control database; called on first use.</param>
    public ControlDatabase(Func<IMongoDatabase> databaseFactory)
    {
        ArgumentNullException.ThrowIfNull(databaseFactory);
        _database = new Lazy<IMongoDatabase>(databaseFactory, LazyThreadSafetyMode.PublicationOnly);
    }

    /// <summary>
    /// The control database.
    /// </summary>
    public IMongoDatabase Database => _database.Value;
}
