using BotFarm.Core.Models;

namespace BotFarm.Core.Exceptions;

/// <summary>
/// Thrown when a remote storage request fails. <see cref="Reason"/> names the failure category; the provider's own
/// error is kept only in <see cref="Exception.InnerException"/>.
/// </summary>
public sealed class RemoteStorageException : Exception
{
    public RemoteStorageException(BackupOperationFailure reason, Exception? innerException = null)
        : base($"Remote storage request failed: {reason}.", innerException)
    {
        Reason = reason;
    }

    public BackupOperationFailure Reason { get; }
}
