using Microsoft.AspNetCore.Http;
using MongoDB.Driver;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;
using System.Net.Sockets;
using Telegram.Bot.Exceptions;

namespace BotFarm.Core.Helpers;

/// <summary>
/// Tells temporary failures, such as an unreachable database or network, apart from errors
/// that would happen again on every attempt.
/// </summary>
public static class TransientErrors
{
    /// <summary>
    /// Whether <paramref name="exception"/> or any exception it wraps is a temporary failure that may succeed when
    /// tried later.
    /// </summary>
    /// <remarks>
    /// A cancellation counts only when it was caused by a timeout.
    /// </remarks>
    public static bool IsTransient(Exception exception)
    {
        var pending = new Stack<Exception>();
        pending.Push(exception);

        while (pending.TryPop(out var current))
        {
            if (IsTransientType(current))
            {
                return true;
            }

            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions)
                {
                    pending.Push(inner);
                }
            }
            else if (current.InnerException != null)
            {
                pending.Push(current.InnerException);
            }
        }

        return false;
    }

    // A timed-out HTTP call surfaces as a cancellation wrapping a TimeoutException, which the
    // chain walk finds, so cancellations themselves are not listed here.
    private static bool IsTransientType(Exception exception) =>
        exception is TimeoutException
            or HttpRequestException
            or SocketException
            or IOException
            or MongoConnectionException
            or MongoExecutionTimeoutException
            or SshConnectionException
            or SshOperationTimeoutException
            or ProxyException
        || exception is ApiRequestException { ErrorCode: StatusCodes.Status429TooManyRequests or >= 500 }
        || exception is SftpException { StatusCode: StatusCode.NoConnection or StatusCode.ConnectionLost };
}
