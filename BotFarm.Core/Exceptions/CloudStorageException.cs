using BotFarm.Core.Models;

namespace BotFarm.Core.Exceptions;

/// <summary>
/// Thrown when a cloud storage request fails. <see cref="Reason"/> names the failure category; the provider's own
/// error is kept only in <see cref="Exception.InnerException"/>.
/// </summary>
public sealed class CloudStorageException : Exception
{
    public CloudStorageException(BackupOperationFailure reason, Exception? innerException = null)
        : base($"Cloud storage request failed: {reason}.", innerException)
    {
        Reason = reason;
    }

    public BackupOperationFailure Reason { get; }
}
