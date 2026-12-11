using BotFarm.Core.Models;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class SftpSecretsTests
{
    [Test]
    public void ToString_NeverPrintsASecret()
    {
        var secrets = new SftpSecrets("plain-password", "plain-key", "plain-passphrase");

        var text = secrets.ToString();

        Assert.That(text, Does.Not.Contain("plain-"));
    }

    [Test]
    public void SecretChange_ToString_PrintsTheKindAndNeverTheValue()
    {
        var text = SecretChange.Replace("plain-password").ToString();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Not.Contain("plain-"));
            Assert.That(text, Does.Contain("Replace"));
        }
    }
}
