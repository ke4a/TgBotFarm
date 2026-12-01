using BotFarm.Core.Abstractions;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace BotFarm.Core.Services;

/// <summary>
/// Recognizes SSH.NET connection, timeout and proxy errors, and SFTP failures reporting a lost connection, as temporary
/// failures.
/// </summary>
public sealed class SshTransientErrorClassifier : ITransientErrorClassifier
{
    /// <inheritdoc />
    public bool IsTransient(Exception exception) =>
        exception is SshConnectionException
            or SshOperationTimeoutException
            or ProxyException
            or SftpException { StatusCode: StatusCode.NoConnection or StatusCode.ConnectionLost };
}
