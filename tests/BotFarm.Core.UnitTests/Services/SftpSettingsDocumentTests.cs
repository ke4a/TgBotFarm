using BotFarm.Core.Models;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class SftpSettingsDocumentTests
{
    [Test]
    public void ToString_PrintsTheSettingsAndWhetherEachSecretIsStoredButNoProtectedValue()
    {
        var document = new SftpSettingsDocument
        {
            Version = 4,
            UpdatedBy = "alice",
            Host = "sftp.example.com",
            Port = 2222,
            UserName = "botfarm",
            RemoteFolder = "copies",
            HostKeyFingerprint = "SHA256:fingerprint",
            ProtectedPassword = "protected-password-marker",
            ProtectedPrivateKey = "protected-key-marker",
            ProtectedPrivateKeyPassphrase = null
        };

        var text = document.ToString();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Not.Contain("protected-password-marker"));
            Assert.That(text, Does.Not.Contain("protected-key-marker"));
            Assert.That(text, Does.Contain("HasPassword = True"));
            Assert.That(text, Does.Contain("HasPrivateKey = True"));
            Assert.That(text, Does.Contain("HasPrivateKeyPassphrase = False"));
            Assert.That(text, Does.Contain("Host = sftp.example.com").And.Contain("Port = 2222").And.Contain("UserName = botfarm"));
            Assert.That(text, Does.Contain("RemoteFolder = copies").And.Contain("HostKeyFingerprint = SHA256:fingerprint"));
            Assert.That(text, Does.Contain("Version = 4").And.Contain("UpdatedBy = alice"));
        }
    }

    [Test]
    public void ToString_WithThreeProtectedSecrets_PrintsNoneOfThem()
    {
        var document = new SftpSettingsDocument
        {
            ProtectedPassword = "marker-one-password",
            ProtectedPrivateKey = "marker-two-key",
            ProtectedPrivateKeyPassphrase = "marker-three-passphrase"
        };

        var text = document.ToString();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Not.Contain("marker-"));
            Assert.That(text, Does.Contain("HasPassword = True"));
        }
    }

    [Test]
    public void WithoutSecrets_RemovesEveryProtectedValueButKeepsWhichSecretsAreStored()
    {
        var document = new SftpSettingsDocument
        {
            Version = 4,
            Host = "sftp.example.com",
            ProtectedPassword = "marker-password",
            ProtectedPrivateKeyPassphrase = "marker-passphrase"
        };

        var visible = document.WithoutSecrets();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(visible.ProtectedPassword, Is.Empty);
            Assert.That(visible.ProtectedPrivateKey, Is.Null);
            Assert.That(visible.ProtectedPrivateKeyPassphrase, Is.Empty);
            Assert.That(visible.HasPassword, Is.True);
            Assert.That(visible.HasPrivateKey, Is.False);
            Assert.That(visible.HasPrivateKeyPassphrase, Is.True);
            Assert.That(visible.Host, Is.EqualTo("sftp.example.com"));
            Assert.That(visible.Version, Is.EqualTo(4));
        }
    }

    [Test]
    public void HasSameSettingsAs_IgnoresTheVersionAndTheLastSave()
    {
        var saved = new BackupSettingsDocument { Version = 3, UpdatedBy = "bob", UpdatedAtUtc = DateTime.UtcNow, KeepOnServer = 5 };

        using (Assert.EnterMultipleScope())
        {
            Assert.That(new BackupSettingsDocument { KeepOnServer = 5 }.HasSameSettingsAs(saved), Is.True);
            Assert.That(new BackupSettingsDocument { KeepOnServer = 6 }.HasSameSettingsAs(saved), Is.False);
            Assert.That(new BackupSettingsDocument().HasSameSettingsAs(saved), Is.False);
        }
    }
}
