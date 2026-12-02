using FluentResults;

namespace BotFarm.Core.Models;

/// <summary>
/// Builds <see cref="ReasonError{TReason}"/> failures and reads their reasons back.
/// </summary>
public static class ReasonErrorExtensions
{
    /// <summary>
    /// The error for <paramref name="reason"/>, with the reason's <see cref="BackupOperationFailureTexts.ToEnglishText"/>
    /// as its message.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="reason"/> is not a defined value.</exception>
    public static ReasonError<BackupOperationFailure> ToFailure(this BackupOperationFailure reason) =>
        new(reason, reason.ToEnglishText());

    /// <summary>
    /// The reason of the first <see cref="ReasonError{TReason}"/> in <paramref name="result"/>, or
    /// <see langword="null"/> when the result carries none.
    /// </summary>
    public static TReason? GetReason<TReason>(this ResultBase result)
        where TReason : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(result);

        return result.Errors.OfType<ReasonError<TReason>>().FirstOrDefault()?.Reason;
    }
}
