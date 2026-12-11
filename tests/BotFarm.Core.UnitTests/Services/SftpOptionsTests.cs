using System.Text;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Helpers;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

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
            Assert.That(options.MissingSetting, Is.EqualTo("Host"));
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

        Assert.That(options.MissingSetting, Is.EqualTo("HostKeyFingerprint"));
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
    public void MissingSetting_WithNeitherPasswordNorPrivateKey_NamesBothSignInSettings()
    {
        var options = Complete();
        options.Password = null;

        Assert.That(options.MissingSetting, Is.EqualTo("Password / PrivateKey"));
    }

    [Test]
    public void MissingSetting_WithoutAUserName_NamesIt()
    {
        var options = Complete();
        options.UserName = " ";

        Assert.That(options.MissingSetting, Is.EqualTo("UserName"));
    }

    [Test]
    public void Options_HaveNoPrivateKeyPath() =>
        Assert.That(typeof(SftpOptions).GetProperty("PrivateKeyPath"), Is.Null);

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

    [Test]
    public void FingerprintMatches_AcceptsTheSameFormsAsTheSettingsValidator()
    {
        var presented = TestHostKeyFingerprints.Unprefixed;
        var accepted = new[]
        {
            TestHostKeyFingerprints.Prefixed,
            "sha256:" + TestHostKeyFingerprints.Unprefixed,
            " " + TestHostKeyFingerprints.Prefixed + " ",
            TestHostKeyFingerprints.Unprefixed,
            TestHostKeyFingerprints.Padded,
            "SHA256:" + TestHostKeyFingerprints.Padded
        };

        using (Assert.EnterMultipleScope())
        {
            foreach (var configured in accepted)
            {
                Assert.That(SftpBackupStore.FingerprintMatches(configured, presented), Is.True, configured);
                Assert.That(SftpHostKeyFingerprint.TryParse(configured, out _), Is.True, configured);
            }
        }
    }

    [Test]
    public void FingerprintMatches_WithAnotherHashOrAnInvalidFingerprint_DoesNotMatch()
    {
        var other = "SHA256:" + Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData([9])).TrimEnd('=');
        var rejected = new[]
        {
            other,
            "SHA256:",
            "",
            "SHA256:abcDEF123",
            "MD5:16:27:ac:a5:76:28:2d:36:63:1b:56:4d:eb:df:a6:48",
            "256 " + TestHostKeyFingerprints.Prefixed + " root@example.com (ED25519)"
        };

        using (Assert.EnterMultipleScope())
        {
            foreach (var configured in rejected)
            {
                Assert.That(
                    SftpBackupStore.FingerprintMatches(configured, TestHostKeyFingerprints.Unprefixed),
                    Is.False,
                    configured);
            }

            Assert.That(SftpBackupStore.FingerprintMatches(TestHostKeyFingerprints.Prefixed, "not a fingerprint"), Is.False);
        }
    }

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
            MissingSetting = "UserName"
        }));
    }

    [Test]
    public async Task StoreCheckAccess_WithUnreadableKeyText_FailsAsPrivateKeyUnreadableBeforeConnectingAndHidesTheText()
    {
        var options = Complete();
        options.Host = "127.0.0.1";
        options.Port = 1;
        options.PrivateKey = "-----BEGIN OPENSSH PRIVATE KEY-----\nkey-text-marker\n-----END OPENSSH PRIVATE KEY-----";

        var exception = await Assert.ThrowsAsync<BackupException>(
            () => CreateStore(options).CheckAccess(CancellationToken.None));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception!.Reason, Is.EqualTo(BackupOperationFailure.PrivateKeyUnreadable));
            Assert.That(
                exception.InnerException?.Message,
                Does.Match(@"^The SFTP private key could not be read \(\w+Exception\)\.$"));
            Assert.That(exception.InnerException!.InnerException, Is.Null);
            Assert.That(exception.ToString(), Does.Not.Contain("key-text-marker"));
        }
    }

    [Test]
    public async Task StoreCheckAccess_WithAnOpenSshKeyWhoseTypeRunsIntoThePrivateBytes_KeepsNoPrivateByteInTheExceptions()
    {
        var privateBytes = Encoding.ASCII.GetBytes("PRIVATE-ED25519-SECRET-BYTES-0123456789-abcdefghijklmnopqrstuvwxyz-ABCD");
        var options = Complete();
        options.Host = "127.0.0.1";
        options.Port = 1;
        options.PrivateKey = DamagedOpenSshKey(privateBytes);

        var exception = await Assert.ThrowsAsync<BackupException>(
            () => CreateStore(options).CheckAccess(CancellationToken.None));

        var text = exception!.ToString();
        var privateText = Encoding.ASCII.GetString(privateBytes);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception.Reason, Is.EqualTo(BackupOperationFailure.PrivateKeyUnreadable));
            Assert.That(
                Enumerable.Range(0, privateText.Length - 3).Select(start => privateText.Substring(start, 4)).Where(text.Contains),
                Is.Empty,
                "The exception text quotes private key bytes.");
        }
    }

    [Test]
    public void StoreSetup_AfterTheOptionsChange_FollowsTheCurrentOptions()
    {
        var monitor = new TestOptionsMonitor<SftpOptions>(new SftpOptions());
        var store = CreateStore(monitor);
        var before = store.Setup;

        monitor.Set(Complete());
        var after = store.Setup;
        monitor.Set(new SftpOptions());
        var reset = store.Setup;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.EqualTo(new RemoteStorageSetup { IsConfigured = false, MissingSetting = "Host" }));
            Assert.That(
                after,
                Is.EqualTo(new RemoteStorageSetup
                {
                    IsConfigured = true,
                    Target = "botfarm@sftp.example.com:22/botfarm-backups"
                }));
            Assert.That(reset, Is.EqualTo(before));
        }
    }

    [Test]
    public async Task StoreOperation_ReadsTheCurrentOptionsOnceSoAChangeDoesNotReachAnOperationInProgress()
    {
        var options = Complete();
        options.Host = "127.0.0.1";
        options.Port = 1;
        var monitor = Substitute.For<IOptionsMonitor<SftpOptions>>();
        monitor.CurrentValue.Returns(options);
        var store = CreateStore(monitor);

        var exception = await Assert.ThrowsAsync<BackupException>(() => store.List("TestBot", CancellationToken.None));

        _ = monitor.Received(1).CurrentValue;
        Assert.That(exception!.Reason, Is.EqualTo(BackupOperationFailure.Network));
    }

    [Test]
    public async Task StoreOperation_AfterTheOptionsChange_UsesTheNewConnection()
    {
        var unreachable = Complete();
        unreachable.Host = "127.0.0.1";
        unreachable.Port = 1;
        var monitor = new TestOptionsMonitor<SftpOptions>(unreachable);
        var store = CreateStore(monitor);
        monitor.Set(new SftpOptions());

        var exception = await Assert.ThrowsAsync<BackupException>(() => store.CheckAccess(CancellationToken.None));

        Assert.That(exception!.InnerException?.Message, Is.EqualTo("Backup copies are not set up."));
    }

    /// <summary>
    /// An unencrypted OpenSSH ed25519 key whose private section declares a key type as long as the type, the public
    /// key and the private bytes together, so a reader that quotes the type quotes the private bytes.
    /// </summary>
    private static string DamagedOpenSshKey(byte[] privateBytes)
    {
        var publicKey = new byte[32];
        var type = Encoding.ASCII.GetBytes("ssh-ed25519");

        var publicBlob = new MemoryStream();
        WriteString(publicBlob, type);
        WriteString(publicBlob, publicKey);

        var privateSection = new MemoryStream();
        WriteUInt32(privateSection, 0x01020304);
        WriteUInt32(privateSection, 0x01020304);
        var tail = new MemoryStream();
        WriteString(tail, publicKey);
        WriteString(tail, privateBytes);
        WriteString(tail, []);
        WriteUInt32(privateSection, (uint)(type.Length + tail.Length));
        privateSection.Write(type);
        privateSection.Write(tail.ToArray());
        for (byte pad = 1; privateSection.Length % 8 != 0; pad++)
        {
            privateSection.WriteByte(pad);
        }

        var key = new MemoryStream();
        key.Write(Encoding.ASCII.GetBytes("openssh-key-v1\0"));
        WriteString(key, Encoding.ASCII.GetBytes("none"));
        WriteString(key, Encoding.ASCII.GetBytes("none"));
        WriteString(key, []);
        WriteUInt32(key, 1);
        WriteString(key, publicBlob.ToArray());
        WriteString(key, privateSection.ToArray());

        return "-----BEGIN OPENSSH PRIVATE KEY-----\n"
               + Convert.ToBase64String(key.ToArray(), Base64FormattingOptions.InsertLineBreaks).Replace("\r\n", "\n")
               + "\n-----END OPENSSH PRIVATE KEY-----\n";
    }

    private static void WriteString(MemoryStream stream, byte[] value)
    {
        WriteUInt32(stream, (uint)value.Length);
        stream.Write(value);
    }

    private static void WriteUInt32(MemoryStream stream, uint value) =>
        stream.Write([(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);

    private static SftpBackupStore CreateStore(SftpOptions options) => CreateStore(new TestOptionsMonitor<SftpOptions>(options));

    private static SftpBackupStore CreateStore(IOptionsMonitor<SftpOptions> options) => new(
        options,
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
