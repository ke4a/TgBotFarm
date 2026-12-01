namespace BotFarm.Core.Services;

/// <summary>
/// The per-backup lock that keeps copying, restoring, downloading and deleting one backup from running at the same
/// time.
/// </summary>
/// <remarks>
/// A backup is identified by its bot name, compared ignoring case, and its archive name, compared exactly. Each lock
/// is kept only while someone holds or waits for it. Disposing a returned hold releases the lock; disposing it again
/// does nothing. Safe to use from several threads.
/// </remarks>
public sealed class BackupOperationGate
{
    private readonly object _sync = new();
    private readonly Dictionary<BackupKey, Entry> _entries = new(BackupKeyComparer.Instance);

    /// <summary>
    /// Takes the lock of the backup when it is free, without waiting.
    /// </summary>
    /// <returns>The hold, to dispose when the operation ends; <see langword="null"/> while another operation holds it.</returns>
    public IDisposable? TryAcquire(string botName, string backupName)
    {
        var key = new BackupKey(botName, backupName);
        var entry = Join(key);
        if (entry.Semaphore.Wait(0))
        {
            return new Hold(this, key, entry);
        }

        Leave(key, entry);
        return null;
    }

    /// <summary>
    /// Takes the lock of the backup, waiting until any other operation on it has released it.
    /// </summary>
    /// <returns>The hold, to dispose when the operation ends.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled while waiting.</exception>
    public async Task<IDisposable> AcquireAsync(string botName, string backupName, CancellationToken cancellationToken)
    {
        var key = new BackupKey(botName, backupName);
        var entry = Join(key);
        try
        {
            await entry.Semaphore.WaitAsync(cancellationToken);
        }
        catch
        {
            Leave(key, entry);
            throw;
        }

        return new Hold(this, key, entry);
    }

    private Entry Join(BackupKey key)
    {
        lock (_sync)
        {
            if (!_entries.TryGetValue(key, out var entry))
            {
                entry = new Entry();
                _entries[key] = entry;
            }

            entry.Users++;
            return entry;
        }
    }

    private void Leave(BackupKey key, Entry entry)
    {
        lock (_sync)
        {
            entry.Users--;
            if (entry.Users == 0)
            {
                _entries.Remove(key);
                entry.Semaphore.Dispose();
            }
        }
    }

    private void Release(BackupKey key, Entry entry)
    {
        lock (_sync)
        {
            entry.Semaphore.Release();
        }

        Leave(key, entry);
    }

    private readonly record struct BackupKey(string BotName, string BackupName);

    private sealed class BackupKeyComparer : IEqualityComparer<BackupKey>
    {
        public static readonly BackupKeyComparer Instance = new();

        public bool Equals(BackupKey x, BackupKey y) =>
            string.Equals(x.BotName, y.BotName, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.BackupName, y.BackupName, StringComparison.Ordinal);

        public int GetHashCode(BackupKey key) => HashCode.Combine(
            StringComparer.OrdinalIgnoreCase.GetHashCode(key.BotName),
            StringComparer.Ordinal.GetHashCode(key.BackupName));
    }

    private sealed class Entry
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);

        public int Users { get; set; }
    }

    private sealed class Hold(BackupOperationGate gate, BackupKey key, Entry entry) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                gate.Release(key, entry);
            }
        }
    }
}
