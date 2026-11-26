using BotFarm.Core.Abstractions;
using MongoDB.Driver;

namespace BotFarm.Core.Services;

/// <summary>
/// Recognizes MongoDB connection and execution timeout errors as temporary failures.
/// </summary>
public sealed class MongoTransientErrorClassifier : ITransientErrorClassifier
{
    /// <inheritdoc />
    public bool IsTransient(Exception exception) =>
        exception is MongoConnectionException or MongoExecutionTimeoutException;
}
