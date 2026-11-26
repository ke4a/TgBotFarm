using BotFarm.Core.Exceptions;
using MongoDB.Driver;

namespace BotFarm.Core.Services;

/// <summary>
/// Turns MongoDB driver errors into the storage-neutral exceptions used outside the MongoDB stores.
/// </summary>
public static class MongoErrors
{
    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="exception"/> is a write rejected by a unique index.
    /// </summary>
    public static bool IsDuplicateKey(MongoException exception) =>
        exception is MongoWriteException { WriteError.Category: ServerErrorCategory.DuplicateKey };

    /// <summary>
    /// Wraps <paramref name="exception"/> in a <see cref="DuplicateKeyException"/> when a unique index rejected the
    /// write, or in a <see cref="PersistenceException"/> otherwise.
    /// </summary>
    /// <param name="exception">The driver error, kept as the inner exception.</param>
    /// <param name="operation">What was being done, for the message; for example, "store the settings of bot X".</param>
    public static PersistenceException Translate(MongoException exception, string operation) =>
        IsDuplicateKey(exception)
            ? new DuplicateKeyException($"Could not {operation}: a unique value is already stored.", exception)
            : new PersistenceException($"Could not {operation}.", exception);
}
