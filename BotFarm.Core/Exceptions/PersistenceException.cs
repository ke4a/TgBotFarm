namespace BotFarm.Core.Exceptions;

/// <summary>
/// Thrown when stored data could not be read or written, or when the outcome of a write is not known.
/// </summary>
/// <remarks>
/// <see cref="Exception.InnerException"/> holds the storage engine's own error.
/// </remarks>
public class PersistenceException : Exception
{
    public PersistenceException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
