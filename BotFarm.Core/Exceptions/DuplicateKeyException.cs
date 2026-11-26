namespace BotFarm.Core.Exceptions;

/// <summary>
/// Thrown when a write is rejected because another stored record already has a value that must be unique.
/// Nothing is written.
/// </summary>
public sealed class DuplicateKeyException : PersistenceException
{
    public DuplicateKeyException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
