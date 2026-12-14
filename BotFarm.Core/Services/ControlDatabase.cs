using MongoDB.Driver;

namespace BotFarm.Core.Services;

/// <summary>
/// The platform control database, which holds control data about each bot and platform-wide data.
/// </summary>
/// <remarks>
/// Resolved on first use, so the host starts without a MongoDB connection string. A failed resolution is not cached.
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
