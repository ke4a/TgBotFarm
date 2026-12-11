using Microsoft.Extensions.Options;

namespace BotFarm.TestKit;

/// <summary>
/// An <see cref="IOptionsMonitor{TOptions}"/> whose value a test sets; setting it calls the registered listeners.
/// </summary>
/// <typeparam name="TOptions">The options type.</typeparam>
public sealed class TestOptionsMonitor<TOptions> : IOptionsMonitor<TOptions>
{
    private readonly object _sync = new();
    private readonly List<Action<TOptions, string?>> _listeners = [];
    private TOptions _current;

    public TestOptionsMonitor(TOptions current)
    {
        _current = current;
    }

    /// <inheritdoc />
    public TOptions CurrentValue
    {
        get
        {
            lock (_sync)
            {
                return _current;
            }
        }
    }

    /// <inheritdoc />
    public TOptions Get(string? name) => CurrentValue;

    /// <summary>
    /// Replaces the current value and calls every registered listener with it.
    /// </summary>
    public void Set(TOptions value)
    {
        Action<TOptions, string?>[] listeners;
        lock (_sync)
        {
            _current = value;
            listeners = [.. _listeners];
        }

        foreach (var listener in listeners)
        {
            listener(value, Options.DefaultName);
        }
    }

    /// <inheritdoc />
    public IDisposable OnChange(Action<TOptions, string?> listener)
    {
        lock (_sync)
        {
            _listeners.Add(listener);
        }

        return new Subscription(this, listener);
    }

    private sealed class Subscription(TestOptionsMonitor<TOptions> owner, Action<TOptions, string?> listener) : IDisposable
    {
        public void Dispose()
        {
            lock (owner._sync)
            {
                owner._listeners.Remove(listener);
            }
        }
    }
}
