using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;
using MongoDB.Driver.Core.Connections;
using MongoDB.Driver.Core.Servers;
using System.Net;
using System.Reflection;

namespace BotFarm.TestKit;

/// <summary>
/// Builds the MongoDB driver errors a server would return, for tests that substitute the driver.
/// </summary>
public static class MongoErrorFactory
{
    /// <summary>
    /// A connection ID for a local server, as driver exceptions require.
    /// </summary>
    public static ConnectionId CreateConnectionId() =>
        new(new ServerId(new ClusterId(), new DnsEndPoint("localhost", 27017)));

    /// <summary>
    /// A rejected write of the given <paramref name="category"/>.
    /// </summary>
    public static MongoWriteException CreateWriteException(ServerErrorCategory category)
    {
        // WriteError has no public constructor, so build one the way the driver does.
        var writeError = (WriteError)Activator.CreateInstance(
            typeof(WriteError),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: [category, 11000, "write failed", new BsonDocument()],
            culture: null)!;

        return new MongoWriteException(CreateConnectionId(), writeError, null, null);
    }
}
