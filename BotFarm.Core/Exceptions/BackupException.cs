using BotFarm.Core.Models;

namespace BotFarm.Core.Exceptions;

/// <summary>
/// Thrown when a backup operation fails. <see cref="Reason"/> names the failure category; the underlying error, when
/// there is one, is kept only in <see cref="Exception.InnerException"/>.
/// </summary>
public sealed class BackupException : Exception
{
    public BackupException(BackupOperationFailure reason, Exception? innerException = null)
        : base(reason.ToEnglishText(), innerException)
    {
        Reason = reason;
    }

    /// <summary>Why the operation failed.</summary>
    public BackupOperationFailure Reason { get; }
}
