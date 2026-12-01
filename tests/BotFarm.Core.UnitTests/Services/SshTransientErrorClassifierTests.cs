using BotFarm.Core.Services;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class SshTransientErrorClassifierTests
{
    private readonly SshTransientErrorClassifier _classifier = new();

    private static IEnumerable<TestCaseData> Transient()
    {
        yield return new TestCaseData(new SshConnectionException("connection lost")).SetName("Connection");
        yield return new TestCaseData(new SshOperationTimeoutException("timed out")).SetName("Timeout");
        yield return new TestCaseData(new ProxyException("proxy failed")).SetName("Proxy");
        yield return new TestCaseData(new SftpException(StatusCode.ConnectionLost)).SetName("SftpConnectionLost");
        yield return new TestCaseData(new SftpException(StatusCode.NoConnection)).SetName("SftpNoConnection");
    }

    private static IEnumerable<TestCaseData> NotTransient()
    {
        yield return new TestCaseData(new SshAuthenticationException("rejected")).SetName("Authentication");
        yield return new TestCaseData(new SftpPermissionDeniedException("denied")).SetName("PermissionDenied");
        yield return new TestCaseData(new SftpPathNotFoundException("missing")).SetName("PathNotFound");
        yield return new TestCaseData(new SftpException(StatusCode.Failure, "No space left on device")).SetName("Failure");
        yield return new TestCaseData(new SshException("other")).SetName("OtherSsh");
        yield return new TestCaseData(new InvalidOperationException("other")).SetName("Other");
    }

    [TestCaseSource(nameof(Transient))]
    public void IsTransient_ForConnectionAndTimeoutErrors_IsTrue(Exception exception) =>
        Assert.That(_classifier.IsTransient(exception), Is.True);

    [TestCaseSource(nameof(NotTransient))]
    public void IsTransient_ForOtherErrors_IsFalse(Exception exception) =>
        Assert.That(_classifier.IsTransient(exception), Is.False);
}
