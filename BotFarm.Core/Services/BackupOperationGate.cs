using System.Collections.Concurrent;
using BotFarm.Core.Models;

namespace BotFarm.Core.Services;

/// <summary>
/// The per-backup lock that keeps copying, restoring, downloading, deleting and retention from working on one backup at
/// the same time.
/// </summary>
/// <remarks>
/// Safe to use from several threads. Disposing a returned hold releases the lock; disposing it again does nothing.
/// </remarks>
public sealed class BackupOperationGate
{
    private readonly ConcurrentDictionary<BackupKey, SemaphoreSlim> _locks = new();

    /// <summary>
    /// Takes the lock of the backup when it is free, without waiting.
    /// </summary>
    /// <returns>The hold, to dispose when the operation ends; <see langword="null"/> while another operation holds it.</returns>
    public IDisposable? TryAcquire(string botName, string backupName)
    {
        var semaphore = LockOf(botName, backupName);
        return semaphore.Wait(0) ? new Hold(semaphore) : null;
    }

    /// <summary>
    /// Takes the lock of the backup, waiting until any other operation on it has released it.
    /// </summary>
    /// <returns>The hold, to dispose when the operation ends.</returns>
    public async Task<IDisposable> AcquireAsync(string botName, string backupName, CancellationToken cancellationToken)
    {
        var semaphore = LockOf(botName, backupName);
        await semaphore.WaitAsync(cancellationToken);
        return new Hold(semaphore);
    }

    private SemaphoreSlim LockOf(string botName, string backupName) =>
        _locks.GetOrAdd(new BackupKey(botName, backupName), _ => new SemaphoreSlim(1, 1));

    private sealed class Hold(SemaphoreSlim semaphore) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                semaphore.Release();
            }
        }
    }
}
