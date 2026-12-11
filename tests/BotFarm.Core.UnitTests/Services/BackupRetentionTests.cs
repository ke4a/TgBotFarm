using BotFarm.Core.Services;
using BotFarm.TestKit;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class BackupRetentionTests
{
    [Test]
    public void Properties_ReturnTheCurrentOptions()
    {
        var retention = new BackupRetention(new TestOptionsMonitor<BackupRetentionOptions>(
            new BackupRetentionOptions { KeepOnServer = 12, KeepRemote = 40 }));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(retention.KeepOnServer, Is.EqualTo(12));
            Assert.That(retention.KeepRemote, Is.EqualTo(40));
        }
    }

    [Test]
    public void Properties_FollowTheMonitorsCurrentValueOnEveryAccess()
    {
        var monitor = new TestOptionsMonitor<BackupRetentionOptions>(
            new BackupRetentionOptions { KeepOnServer = 5, KeepRemote = 10 });
        var retention = new BackupRetention(monitor);
        var before = (retention.KeepOnServer, retention.KeepRemote);

        monitor.Set(new BackupRetentionOptions { KeepOnServer = 6, KeepRemote = 11 });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.EqualTo((5, 10)));
            Assert.That(retention.KeepOnServer, Is.EqualTo(6));
            Assert.That(retention.KeepRemote, Is.EqualTo(11));
        }
    }

    [Test]
    public void TestBackupRetention_WithoutCounts_UsesTheBuiltInDefaults()
    {
        var retention = TestBackupRetention.Create();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(retention.KeepOnServer, Is.EqualTo(AppSettingsDefaults.KeepOnServer));
            Assert.That(retention.KeepRemote, Is.EqualTo(AppSettingsDefaults.KeepRemote));
        }
    }
}
