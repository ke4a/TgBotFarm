using BotFarm.Core.Abstractions;

namespace BotFarm.Core.Services;

/// <summary>
/// Keeps per-bot, in-memory records of accepted update ids, temporary processing failures and the last error alert
/// time.
/// </summary>
/// <remarks>
/// The records are bounded in age and number; the oldest entries are dropped first.
/// </remarks>
internal sealed class UpdateDeliveryGuard : IUpdateDeliveryGuard
{
    internal static readonly TimeSpan DuplicateWindow = TimeSpan.FromMinutes(10);
    internal static readonly TimeSpan FailureWindow = TimeSpan.FromHours(24);
    internal static readonly TimeSpan AlertInterval = TimeSpan.FromMinutes(1);
    internal const int MaxTrackedUpdatesPerBot = 10_000;
    internal const int MaxTrackedFailuresPerBot = 1_000;

    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<string, TrackedIds> _acceptedUpdates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TrackedIds> _failedUpdates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _lastAlerts = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    /// <summary>
    /// Creates the guard using <paramref name="timeProvider"/> as its clock.
    /// </summary>
    public UpdateDeliveryGuard(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    public bool TryAcceptUpdate(string botName, int updateId)
    {
        var now = _timeProvider.GetUtcNow();

        lock (_lock)
        {
            var accepted = GetTracked(_acceptedUpdates, botName, DuplicateWindow, MaxTrackedUpdatesPerBot);
            if (accepted.Contains(updateId, now))
            {
                return false;
            }

            accepted.Increment(updateId, now);

            return true;
        }
    }

    public bool TryAcquireAlertSlot(string botName)
    {
        var now = _timeProvider.GetUtcNow();

        lock (_lock)
        {
            if (_lastAlerts.TryGetValue(botName, out var lastAlert) && now - lastAlert < AlertInterval)
            {
                return false;
            }

            _lastAlerts[botName] = now;

            return true;
        }
    }

    public bool TryReleaseForRetry(string botName, int updateId, int maxAttempts, out int attempts)
    {
        var now = _timeProvider.GetUtcNow();

        lock (_lock)
        {
            var failed = GetTracked(_failedUpdates, botName, FailureWindow, MaxTrackedFailuresPerBot);
            attempts = failed.Increment(updateId, now);

            if (attempts >= maxAttempts)
            {
                failed.Remove(updateId);
                return false;
            }

            GetTracked(_acceptedUpdates, botName, DuplicateWindow, MaxTrackedUpdatesPerBot).Remove(updateId);

            return true;
        }
    }

    public void ClearFailures(string botName, int updateId)
    {
        lock (_lock)
        {
            if (_failedUpdates.TryGetValue(botName, out var failed))
            {
                failed.Remove(updateId);
            }
        }
    }

    private static TrackedIds GetTracked(
        Dictionary<string, TrackedIds> perBot,
        string botName,
        TimeSpan lifetime,
        int capacity)
    {
        if (!perBot.TryGetValue(botName, out var tracked))
        {
            tracked = new TrackedIds(lifetime, capacity);
            perBot[botName] = tracked;
        }

        return tracked;
    }

    private sealed class TrackedIds(TimeSpan lifetime, int capacity)
    {
        private readonly Dictionary<int, (DateTimeOffset AddedAt, int Count)> _entries = new();

        public bool Contains(int updateId, DateTimeOffset now) =>
            _entries.TryGetValue(updateId, out var entry) && IsPresent(entry.AddedAt, now);

        public int Increment(int updateId, DateTimeOffset now)
        {
            if (_entries.TryGetValue(updateId, out var entry) && IsPresent(entry.AddedAt, now))
            {
                _entries[updateId] = entry with { Count = entry.Count + 1 };
                return entry.Count + 1;
            }

            if (!_entries.ContainsKey(updateId))
            {
                MakeRoom(now);
            }

            _entries[updateId] = (now, 1);
            return 1;
        }

        public void Remove(int updateId) => _entries.Remove(updateId);

        private bool IsPresent(DateTimeOffset addedAt, DateTimeOffset now) => now - addedAt < lifetime;

        private void MakeRoom(DateTimeOffset now)
        {
            if (_entries.Count < capacity)
            {
                return;
            }

            foreach (var expired in _entries.Where(entry => !IsPresent(entry.Value.AddedAt, now)).ToList())
            {
                _entries.Remove(expired.Key);
            }

            if (_entries.Count >= capacity)
            {
                // Update ids grow with time, so of two entries added at the same moment the lower id is older.
                _entries.Remove(_entries.MinBy(entry => (entry.Value.AddedAt, entry.Key)).Key);
            }
        }
    }
}
