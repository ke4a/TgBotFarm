using FluentResults;

namespace BotFarm.Core.Models;

/// <summary>
/// A failure that names why an operation failed, so callers can act on the reason.
/// </summary>
/// <typeparam name="TReason">The enum of possible reasons.</typeparam>
public sealed class ReasonError<TReason> : Error
    where TReason : struct, Enum
{
    public ReasonError(TReason reason, string message)
        : base(message)
    {
        Reason = reason;
    }

    /// <summary>Why the operation failed.</summary>
    public TReason Reason { get; }
}
