using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.TestKit;
using BotFarm.Core.Services;
using BotFarm.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace BotFarm.IntegrationTests.Host;

/// <summary>
/// Starts the app with SFTP and retention values only in configuration and checks that they have no effect: backups stay
/// on the server, backup copies are reported as not set up and the default retention applies.
/// </summary>
[TestFixture]
public class SftpStartupTests
{
    private const string BotName = "TestBot";

    private BotFarmAppFactory _app = null!;

    [OneTimeSetUp]
    public async Task StartApp()
    {
        _app = await BotFarmAppFactory.CreateAsync(new Dictionary<string, string?>
        {
            ["Sftp:Host"] = "sftp.example.test",
            ["Sftp:UserName"] = "backup",
            ["Sftp:Password"] = "from-configuration",
            ["Sftp:HostKeyFingerprint"] = TestHostKeyFingerprints.Prefixed,
            ["Backups:KeepOnServer"] = "2",
            ["Backups:KeepRemote"] = "3"
        });
    }

    [OneTimeTearDown]
    public async Task StopApp()
    {
        await _app.DisposeAsync();
    }

    [Test]
    public async Task SftpOnlyInConfiguration_TheStatusSaysNotSetUpAndNamesTheHost()
    {
        var view = await _app.Services.GetRequiredService<IRemoteStorageStatusService>().GetView();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_app.Services.GetRequiredService<IOptions<SftpOptions>>().Value.IsConfigured, Is.False);
            Assert.That(view.Setup.IsConfigured, Is.False);
            Assert.That(view.Setup.MissingSetting, Is.EqualTo("Host"));
            Assert.That(view.Setup.Target, Is.Null);
        }
    }

    [Test]
    public void RetentionOnlyInConfiguration_TheDefaultsApply()
    {
        var retention = _app.Services.GetRequiredService<BackupRetention>();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(retention.KeepOnServer, Is.EqualTo(7));
            Assert.That(retention.KeepRemote, Is.EqualTo(30));
        }
    }

    [Test]
    public async Task SftpOnlyInConfiguration_ABackupStaysOnTheServerAndNoCopyIsAttempted()
    {
        var backups = _app.Services.GetRequiredService<IBackupService>();
        var catalog = _app.Services.GetRequiredService<IBackupCatalog>();
        var copyQueue = _app.Services.GetRequiredService<IBackupCopyQueue>();
        var finished = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        copyQueue.CopyFinished += (bot, backup) => finished.TrySetResult(backup);

        await backups.BackupDatabase(BotName);
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var list = await catalog.List(BotName);
        var status = await _app.Services.GetRequiredService<IRemoteCopyStatusStore>().GetAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.RemoteStatus, Is.EqualTo(RemoteListStatus.NotConnected));
            Assert.That(list.Entries, Is.Not.Empty);
            Assert.That(list.Entries.Select(entry => entry.Location), Is.All.EqualTo(BackupLocation.ServerOnly));
            Assert.That(status, Is.Null);
        }
    }

    [Test]
    public async Task SftpOnlyInConfiguration_CheckConnectionFailsWithoutContactingAServer()
    {
        var statusService = _app.Services.GetRequiredService<IRemoteStorageStatusService>();

        var failure = await BackupAssert.FailsWith(() => statusService.CheckConnection("admin"));

        Assert.That(failure, Is.EqualTo(BackupOperationFailure.NotConfigured));
    }
}
