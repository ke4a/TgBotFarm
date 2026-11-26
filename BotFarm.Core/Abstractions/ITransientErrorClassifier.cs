namespace BotFarm.Core.Abstractions;

/// <summary>
/// Recognizes temporary failures raised by one dependency, such as a database driver, that may succeed when tried
/// later.
/// </summary>
public interface ITransientErrorClassifier
{
    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="exception"/> itself, ignoring the exceptions it wraps, is a
    /// temporary failure.
    /// </summary>
    bool IsTransient(Exception exception);
}
