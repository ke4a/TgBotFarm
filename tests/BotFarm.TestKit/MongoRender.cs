using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using NSubstitute;

namespace BotFarm.TestKit;

/// <summary>
/// Renders the filters and updates a substitute collection received into the documents the driver would send, so a
/// test can assert what a write changes and which document it targets.
/// </summary>
public static class MongoRender
{
    /// <summary>
    /// Renders <paramref name="filter"/> with the registered serializer of <typeparamref name="TDocument"/>.
    /// </summary>
    public static BsonDocument Filter<TDocument>(FilterDefinition<TDocument> filter) =>
        filter.Render(Args<TDocument>());

    /// <summary>
    /// Renders <paramref name="update"/> with the registered serializer of <typeparamref name="TDocument"/>.
    /// </summary>
    public static BsonDocument Update<TDocument>(UpdateDefinition<TDocument> update) =>
        update.Render(Args<TDocument>()).AsBsonDocument;

    /// <summary>
    /// Returns the rendered filter and update of the only <c>FindOneAndUpdateAsync</c> call that
    /// <paramref name="collection"/>, a substitute, received.
    /// </summary>
    public static (BsonDocument Filter, BsonDocument Update) SingleFindOneAndUpdate<TDocument>(
        IMongoCollection<TDocument> collection)
    {
        var arguments = collection.ReceivedCalls()
            .Single(call => call.GetMethodInfo().Name == nameof(IMongoCollection<TDocument>.FindOneAndUpdateAsync))
            .GetArguments();

        return (
            Filter((FilterDefinition<TDocument>)arguments[0]!),
            Update((UpdateDefinition<TDocument>)arguments[1]!));
    }

    private static RenderArgs<TDocument> Args<TDocument>()
    {
        var registry = BsonSerializer.SerializerRegistry;
        return new RenderArgs<TDocument>(registry.GetSerializer<TDocument>(), registry);
    }
}
