using BotFarm.Core.Exceptions;
using BotFarm.Core.Helpers;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class SftpOptionsTests
{
    [Test]
    public void NewOptions_UseTheDefaultsAndNameTheHostAsMissing()
    {
        var options = new SftpOptions();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.EffectivePort, Is.EqualTo(22));
            Assert.That(options.RemoteFolder, Is.EqualTo("botfarm-backups"));
            Assert.That(options.MissingSetting, Is.EqualTo("Sftp:Host"));
            Assert.That(options.IsConfigured, Is.False);
        }
    }

    [Test]
    public void MissingSetting_WithEveryRequiredSetting_IsNull()
    {
        var options = Complete();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.MissingSetting, Is.Null);
            Assert.That(options.IsConfigured, Is.True);
        }
    }

    [Test]
    public void MissingSetting_WithoutAFingerprint_NamesIt()
    {
        var options = Complete();
        options.HostKeyFingerprint = "";

        Assert.That(options.MissingSetting, Is.EqualTo("Sftp:HostKeyFingerprint"));
    }

    [Test]
    public void MissingSetting_WithAPrivateKeyAndNoPassword_IsNull()
    {
        var options = Complete();
        options.Password = null;
        options.PrivateKeyPath = "/keys/id_ed25519";

        Assert.That(options.MissingSetting, Is.Null);
    }

    [Test]
    public void MissingSetting_WithPrivateKeyTextAndNoPassword_IsNull()
    {
        var options = Complete();
        options.Password = null;
        options.PrivateKey = "-----BEGIN OPENSSH PRIVATE KEY-----";

        Assert.That(options.MissingSetting, Is.Null);
    }

    [Test]
    public void MissingSetting_WithNeitherPasswordNorPrivateKey_NamesEverySignInSetting()
    {
        var options = Complete();
        options.Password = null;

        Assert.That(options.MissingSetting, Is.EqualTo("Sftp:Password / Sftp:PrivateKey / Sftp:PrivateKeyPath"));
    }

    [TestCase("upload/botfarm/", "upload/botfarm", "botfarm@sftp.example.com:22/upload/botfarm")]
    [TestCase("", "botfarm-backups", "botfarm@sftp.example.com:22/botfarm-backups")]
    [TestCase("/srv/backups", "/srv/backups", "botfarm@sftp.example.com:22/srv/backups")]
    public void EffectiveRemoteFolderAndTarget_NormalizeTheFolder(string folder, string effective, string target)
    {
        var options = Complete();
        options.RemoteFolder = folder;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.EffectiveRemoteFolder, Is.EqualTo(effective));
            Assert.That(options.Target, Is.EqualTo(target));
        }
    }

    [TestCase("SHA256:abcDEF123", "abcDEF123", true)]
    [TestCase("sha256:abcDEF123", "abcDEF123", true)]
    [TestCase(" SHA256:abcDEF123= ", "abcDEF123", true)]
    [TestCase("abcDEF123", "abcDEF123", true)]
    [TestCase("SHA256:abcdef123", "abcDEF123", false)]
    [TestCase("SHA256:", "", false)]
    [TestCase("MD5:97:70:33", "abcDEF123", false)]
    public void FingerprintMatches_ComparesTheSha256Value(string configured, string presented, bool expected) =>
        Assert.That(SftpBackupStore.FingerprintMatches(configured, presented), Is.EqualTo(expected));

    [Test]
    public void StoreSetup_WhenSetUp_HasTheTargetAndNoSecret()
    {
        var options = Complete();
        options.PrivateKeyPassphrase = "key-passphrase";

        var setup = CreateStore(options).Setup;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(setup, Is.EqualTo(new RemoteStorageSetup
            {
                IsConfigured = true,
                Target = "botfarm@sftp.example.com:22/botfarm-backups"
            }));
            Assert.That(setup.ToString(), Does.Not.Contain("secret").And.Not.Contain("key-passphrase"));
        }
    }

    [Test]
    public void StoreSetup_WhenASettingIsMissing_NamesItWithoutATarget()
    {
        var options = Complete();
        options.UserName = null;

        Assert.That(CreateStore(options).Setup, Is.EqualTo(new RemoteStorageSetup
        {
            IsConfigured = false,
            MissingSetting = "Sftp:UserName"
        }));
    }

    [Test]
    public async Task StoreCheckAccess_WithUnreadableKeyText_FailsAsPrivateKeyUnreadableBeforeConnectingAndHidesTheText()
    {
        var options = Complete();
        options.Host = "127.0.0.1";
        options.Port = 1;
        options.PrivateKey = "-----BEGIN OPENSSH PRIVATE KEY-----\nkey-text-marker\n-----END OPENSSH PRIVATE KEY-----";
        options.PrivateKeyPath = "/keys/missing";

        var exception = await Assert.ThrowsAsync<RemoteStorageException>(
            () => CreateStore(options).CheckAccess(CancellationToken.None));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception!.Reason, Is.EqualTo(BackupOperationFailure.PrivateKeyUnreadable));
            Assert.That(exception.InnerException?.Message, Is.EqualTo("The SFTP private key could not be read."));
            Assert.That(exception.ToString(), Does.Not.Contain("key-text-marker").And.Not.Contain("/keys/missing"));
        }
    }

    private static SftpBackupStore CreateStore(SftpOptions options) => new(
        Options.Create(options),
        new TransientErrors([new SshTransientErrorClassifier()]),
        NullLogger<SftpBackupStore>.Instance);

    private static SftpOptions Complete() => new()
    {
        Host = "sftp.example.com",
        UserName = "botfarm",
        Password = "secret",
        HostKeyFingerprint = "SHA256:fingerprint"
    };
}
