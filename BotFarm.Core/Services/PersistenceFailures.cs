namespace BotFarm.Core.Services;

/// <summary>
/// Recognizes the exceptions that mean a store could not be reached or written, as opposed to a fault in the caller.
/// </summary>
internal static class PersistenceFailures
{
    /// <summary>
    /// Whether <paramref name="exception"/> is a <see cref="Exceptions.PersistenceException"/>, or a timeout,
    /// invalid-operation or I/O error that storage engines raise when they cannot be reached.
    /// </summary>
    public static bool Is(Exception exception) =>
        exception is Exceptions.PersistenceException
            or TimeoutException
            or InvalidOperationException
            or IOException;
}
