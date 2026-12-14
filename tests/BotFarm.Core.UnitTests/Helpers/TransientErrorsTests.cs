using BotFarm.Core.Exceptions;
using BotFarm.Core.Helpers;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;
using MongoDB.Driver.Core.Connections;
using MongoDB.Driver.Core.Servers;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;
using System.Net;
using System.Net.Sockets;
using Telegram.Bot.Exceptions;

namespace BotFarm.Core.UnitTests.Helpers;

[TestFixture]
public class TransientErrorsTests
{
    private static ConnectionId CreateConnectionId() =>
        new(new ServerId(new ClusterId(), new DnsEndPoint("localhost", 27017)));

    private static IEnumerable<TestCaseData> TransientCases()
    {
        yield return new TestCaseData(new TimeoutException("server selection")).SetName("Timeout");
        yield return new TestCaseData(new HttpRequestException("unreachable")).SetName("HttpRequest");
        yield return new TestCaseData(new SocketException((int)SocketError.ConnectionRefused)).SetName("Socket");
        yield return new TestCaseData(new IOException("reset")).SetName("IO");
        yield return new TestCaseData(new TaskCanceledException("timed out", new TimeoutException())).SetName("HttpTimeoutCancellation");
        yield return new TestCaseData(new ApiRequestException("Too Many Requests", 429)).SetName("Telegram429");
        yield return new TestCaseData(new ApiRequestException("Internal Server Error", 500)).SetName("Telegram500");
        yield return new TestCaseData(new ApiRequestException("Bad Gateway", 502)).SetName("Telegram502");
        yield return new TestCaseData(new RequestException("Request timed out", new TaskCanceledException("timeout", new TimeoutException())))
            .SetName("TelegramRequestTimeout");
        yield return new TestCaseData(new RequestException("Exception during making request", new HttpRequestException("down")))
            .SetName("TelegramRequestNetworkFailure");
        yield return new TestCaseData(new InvalidOperationException("wrapper", new Exception("middle", new IOException("reset"))))
            .SetName("NestedInner");
        yield return new TestCaseData(new AggregateException(new ArgumentException("bad"), new HttpRequestException("down")))
            .SetName("AggregateWithTransientMember");
        yield return new TestCaseData(new MongoConnectionException(CreateConnectionId(), "down")).SetName("MongoConnection");
        yield return new TestCaseData(new MongoConnectionClosedException(CreateConnectionId())).SetName("MongoConnectionClosed");
        yield return new TestCaseData(new MongoExecutionTimeoutException(CreateConnectionId(), "slow")).SetName("MongoExecutionTimeout");
        yield return new TestCaseData(new PersistenceException("read failed", new MongoConnectionException(CreateConnectionId(), "down")))
            .SetName("PersistenceWrappingMongoConnection");
        yield return new TestCaseData(new SshConnectionException("connection lost")).SetName("SshConnection");
        yield return new TestCaseData(new SshOperationTimeoutException("timed out")).SetName("SshTimeout");
        yield return new TestCaseData(new ProxyException("proxy failed")).SetName("SshProxy");
        yield return new TestCaseData(new SftpException(StatusCode.ConnectionLost)).SetName("SftpConnectionLost");
        yield return new TestCaseData(new SftpException(StatusCode.NoConnection)).SetName("SftpNoConnection");
    }

    private static IEnumerable<TestCaseData> PermanentCases()
    {
        yield return new TestCaseData(new ApiRequestException("Bad Request", 400)).SetName("Telegram400");
        yield return new TestCaseData(new ApiRequestException("Forbidden", 403)).SetName("Telegram403");
        yield return new TestCaseData(new RequestException("bad response")).SetName("TelegramRequestWithoutInner");
        yield return new TestCaseData(new ArgumentException("bad")).SetName("Argument");
        yield return new TestCaseData(new NullReferenceException()).SetName("NullReference");
        yield return new TestCaseData(new InvalidOperationException("boom")).SetName("InvalidOperation");
        yield return new TestCaseData(new PersistenceException("write failed")).SetName("PersistenceWithoutInner");
        yield return new TestCaseData(new OperationCanceledException()).SetName("RequestedCancellation");
        yield return new TestCaseData(new TaskCanceledException()).SetName("RequestedTaskCancellation");
        yield return new TestCaseData(new AggregateException(new ArgumentException("a"), new FormatException("b")))
            .SetName("AggregateWithoutTransientMember");
        yield return new TestCaseData(new MongoClientException("bad query")).SetName("MongoClient");
        yield return new TestCaseData(new SshAuthenticationException("rejected")).SetName("SshAuthentication");
        yield return new TestCaseData(new SftpPermissionDeniedException("denied")).SetName("SftpPermissionDenied");
        yield return new TestCaseData(new SftpPathNotFoundException("missing")).SetName("SftpPathNotFound");
        yield return new TestCaseData(new SftpException(StatusCode.Failure, "No space left on device")).SetName("SftpFailure");
        yield return new TestCaseData(new SshException("other")).SetName("OtherSsh");
    }

    [TestCaseSource(nameof(TransientCases))]
    public void IsTransient_TemporaryFailure_ReturnsTrue(Exception exception)
    {
        Assert.That(TransientErrors.IsTransient(exception), Is.True);
    }

    [TestCaseSource(nameof(PermanentCases))]
    public void IsTransient_PermanentFailure_ReturnsFalse(Exception exception)
    {
        Assert.That(TransientErrors.IsTransient(exception), Is.False);
    }

    [Test]
    public void IsTransient_WrappedOrAggregatedTemporaryFailure_SearchesTheExceptionsItWraps()
    {
        var recognized = new SshConnectionException("connection lost");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(TransientErrors.IsTransient(new InvalidOperationException("wrapper", recognized)), Is.True);
            Assert.That(TransientErrors.IsTransient(new AggregateException(new ArgumentException("a"), recognized)), Is.True);
            Assert.That(TransientErrors.IsTransient(new InvalidOperationException("wrapper", new FormatException("other"))), Is.False);
        }
    }
}
