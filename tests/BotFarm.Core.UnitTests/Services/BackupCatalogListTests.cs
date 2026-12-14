using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using static BotFarm.TestKit.BackupTestData;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class BackupCatalogListTests
{
    private const string BotName = "TestBot";
    private const int KeepRemote = 3;

    private TempDirectoryScope _directory = null!;
    private HybridCacheScope _cache = null!;
    private ILocalBackupHelperService _local = null!;
    private IRemoteBackupStore _remoteStore = null!;
    private IRemoteCopyStatusStore _statusStore = null!;
    private IBackupCopyQueue _copyQueue = null!;
    private ManualTimeProvider _time = null!;
    private FakeLogger<BackupCatalog> _logger = null!;
    private List<BackupInfo> _localBackups = null!;
    private List<RemoteBackupCopy> _remoteCopies = null!;
    private RemoteCopyStatus _status = null!;
    private BackupCatalog _catalog = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = new TempDirectoryScope("BotFarmCatalogTests");
        Directory.CreateDirectory(_directory.GetPath(BotName));

        _localBackups = [];
        _local = Substitute.For<ILocalBackupHelperService>();
        _local.GetBackupsList(BotName).Returns(_ => _localBackups.ToList());
        _local.FindArchivePath(BotName, Arg.Any<string>()).Returns(call =>
        {
            var path = _directory.GetPath(BotName, call.ArgAt<string>(1));
            return File.Exists(path) ? path : null;
        });

        _remoteCopies = [];
        _remoteStore = Substitute.For<IRemoteBackupStore>();
        _remoteStore.Setup.Returns(new RemoteStorageSetup { IsConfigured = true, Target = "botfarm@sftp.example.com:22/botfarm-backups" });
        _remoteStore.List(BotName, Arg.Any<CancellationToken>())
            .Returns(_ => (IReadOnlyList<RemoteBackupCopy>)_remoteCopies.ToList());

        _status = new RemoteCopyStatus();
        _statusStore = Substitute.For<IRemoteCopyStatusStore>();
        _statusStore.GetAsync(Arg.Any<CancellationToken>()).Returns(_ => _status);

        _copyQueue = Substitute.For<IBackupCopyQueue>();
        _time = new ManualTimeProvider();
        _logger = new FakeLogger<BackupCatalog>();

        _cache = HybridCacheScope.Create();
        _catalog = new BackupCatalogBuilder
        {
            Cache = _cache.Cache,
            LocalBackups = _local,
            RemoteStore = _remoteStore,
            StatusStore = _statusStore,
            CopyQueue = _copyQueue,
            Retention = new BackupRetentionOptions { KeepRemote = KeepRemote },
            TimeProvider = _time,
            Logger = _logger
        }.Build();
    }

    [TearDown]
    public void TearDown()
    {
        _cache.Dispose();
        _directory.Dispose();
    }

    [Test]
    public async Task List_WhileNotSetUp_ListsTheServerArchivesOnly()
    {
        _remoteStore.Setup.Returns(new RemoteStorageSetup());
        AddLocal("20261128050000.zip", "new");
        AddLocal("20261127050000.zip", "older");
        AddFailure("20261127050000.zip", BackupOperationFailure.Network);
        _copyQueue.IsCopying(BotName, "20261128050000.zip").Returns(true);

        var list = (await _catalog.List(BotName));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.RemoteStatus, Is.EqualTo(RemoteListStatus.NotConnected));
            Assert.That(list.Entries.Select(entry => entry.Name),
                Is.EqualTo(new[] { "20261128050000.zip", "20261127050000.zip" }));
            Assert.That(list.Entries.Select(entry => entry.Location), Is.All.EqualTo(BackupLocation.ServerOnly));
            Assert.That(list.Entries.Select(entry => entry.CanCopyToRemote), Is.All.False);
        }

        await _remoteStore.DidNotReceiveWithAnyArgs().List(default!, default);
    }

    [Test]
    public async Task List_WhileConnected_SetsEachBackupsLocation()
    {
        var copied = AddLocal("20261128050000.zip", "copied");
        _remoteCopies.Add(CopyOf(copied));
        AddLocal("20261127050000.zip", "server only");
        AddLocal("20261126050000.zip", "copying");
        _copyQueue.IsCopying(BotName, "20261126050000.zip").Returns(true);
        AddLocal("20261125050000.zip", "failed");
        AddFailure("20261125050000.zip", BackupOperationFailure.StorageFull);
        var mismatched = AddLocal("20261124050000.zip", "mismatched");
        _remoteCopies.Add(CopyOf(mismatched) with { Md5 = "00000000000000000000000000000000" });
        _remoteCopies.Add(new RemoteBackupCopy
        {
            Name = "20261123050000.zip",
            Size = 4242,
            Date = new DateTime(2026, 11, 23, 5, 0, 0, DateTimeKind.Local),
            Md5 = "0123456789abcdef0123456789abcdef"
        });

        var list = (await _catalog.List(BotName));

        var entries = list.Entries.ToDictionary(entry => entry.Name);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.RemoteStatus, Is.EqualTo(RemoteListStatus.Available));
            Assert.That(entries, Has.Count.EqualTo(6));
            Assert.That(entries["20261128050000.zip"].Location, Is.EqualTo(BackupLocation.ServerAndRemote));
            Assert.That(entries["20261127050000.zip"].Location, Is.EqualTo(BackupLocation.ServerOnly));
            Assert.That(entries["20261126050000.zip"].Location, Is.EqualTo(BackupLocation.Copying));
            Assert.That(entries["20261125050000.zip"].Location, Is.EqualTo(BackupLocation.CopyFailed));
            Assert.That(entries["20261125050000.zip"].FailureReason, Is.EqualTo(BackupOperationFailure.StorageFull));
            Assert.That(entries["20261124050000.zip"].Location, Is.EqualTo(BackupLocation.ServerOnly));
            Assert.That(entries["20261123050000.zip"].Location, Is.EqualTo(BackupLocation.RemoteOnly));
            Assert.That(entries["20261123050000.zip"].Size, Is.EqualTo(4242));
            Assert.That(entries["20261123050000.zip"].Date, Is.EqualTo(new DateTime(2026, 11, 23, 5, 0, 0, DateTimeKind.Local)));
            Assert.That(entries.Values.Where(entry => entry.Location != BackupLocation.CopyFailed)
                .Select(entry => entry.FailureReason), Is.All.Null);
        }
    }

    [Test]
    public async Task List_WhenACopyFailedButAMatchingCopyExists_ShowsTheBackupInBothPlaces()
    {
        var path = AddLocal("20261128050000.zip", "copied later");
        _remoteCopies.Add(CopyOf(path));
        AddFailure("20261128050000.zip", BackupOperationFailure.Network);

        var list = (await _catalog.List(BotName));

        Assert.That(list.Entries.Single().Location, Is.EqualTo(BackupLocation.ServerAndRemote));
    }

    [Test]
    public async Task List_SortsTheServerArchivesAndRemoteCopiesNewestFirstByDate()
    {
        AddLocal("20261126050000.zip", "server");
        AddLocal("20261128050000.zip", "server");
        _remoteCopies.Add(Copy("20261127050000.zip"));
        _remoteCopies.Add(Copy("20261125050000.zip"));
        _remoteCopies.Add(Copy("20261129050000.zip"));

        var list = (await _catalog.List(BotName));

        Assert.That(list.Entries.Select(entry => entry.Name), Is.EqualTo(new[]
        {
            "20261129050000.zip", "20261128050000.zip", "20261127050000.zip", "20261126050000.zip", "20261125050000.zip"
        }));
    }

    [Test]
    public async Task List_WhenRemoteStorageFails_ListsTheServerArchivesAsUnavailable()
    {
        AddLocal("20261128050000.zip", "server");
        AddLocal("20261127050000.zip", "failed");
        AddFailure("20261127050000.zip", BackupOperationFailure.Network);
        var exception = new BackupException(BackupOperationFailure.Network);
        _remoteStore.List(BotName, Arg.Any<CancellationToken>()).ThrowsAsync(exception);

        var list = (await _catalog.List(BotName));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.RemoteStatus, Is.EqualTo(RemoteListStatus.Unavailable));
            Assert.That(list.Entries.Select(entry => entry.Name),
                Is.EqualTo(new[] { "20261128050000.zip", "20261127050000.zip" }));
            Assert.That(list.Entries[0].Location, Is.EqualTo(BackupLocation.ServerOnly));
            Assert.That(list.Entries[1].Location, Is.EqualTo(BackupLocation.CopyFailed));
            Assert.That(_logger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Warning).Exception,
                Is.SameAs(exception));
        }
    }

    [Test]
    public async Task List_WhenRemoteStorageTakesLongerThanTenSeconds_ListsTheServerArchivesAsUnavailable()
    {
        AddLocal("20261128050000.zip", "server");
        var neverAnswers = new TaskCompletionSource<IReadOnlyList<RemoteBackupCopy>>();
        _remoteStore.List(BotName, Arg.Any<CancellationToken>()).Returns(neverAnswers.Task);

        var listing = _catalog.List(BotName);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_time.NextTimerDueAt, Is.EqualTo(_time.GetUtcNow() + TimeSpan.FromSeconds(10)));
            Assert.That(listing.IsCompleted, Is.False);
        }

        _time.Advance(TimeSpan.FromSeconds(10));
        var list = (await listing.WaitAsync(TimeSpan.FromSeconds(5)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.RemoteStatus, Is.EqualTo(RemoteListStatus.Unavailable));
            Assert.That(list.Entries.Select(entry => entry.Name), Is.EqualTo(new[] { "20261128050000.zip" }));
        }
    }

    [Test]
    public async Task List_WhenTheCopyStatusCannotBeRead_ListsTheServerArchivesAsUnavailable()
    {
        AddLocal("20261128050000.zip", "server");
        _statusStore.GetAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new PersistenceException("down"));

        var list = (await _catalog.List(BotName));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.RemoteStatus, Is.EqualTo(RemoteListStatus.Unavailable));
            Assert.That(list.Entries.Select(entry => entry.Name), Is.EqualTo(new[] { "20261128050000.zip" }));
        }
    }

    [Test]
    public async Task List_WhenTheBotHasNoCopiesYet_IsAvailableAndCreatesNothing()
    {
        AddLocal("20261128050000.zip", "server");

        var list = (await _catalog.List(BotName));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.RemoteStatus, Is.EqualTo(RemoteListStatus.Available));
            Assert.That(list.Entries.Select(entry => entry.Location), Is.EqualTo(new[] { BackupLocation.ServerOnly }));
        }

        await _remoteStore.DidNotReceiveWithAnyArgs().Upload(default!, default!, default!, default);
        await _remoteStore.DidNotReceiveWithAnyArgs().Delete(default!, default!, default);
    }

    [Test]
    public async Task List_WhileConnected_OffersACopyForServerOnlyAndFailedBackupsOnly()
    {
        var copied = AddLocal("20261128050000.zip", "copied");
        _remoteCopies.Add(CopyOf(copied));
        AddLocal("20261127050000.zip", "server only");
        AddLocal("20261126050000.zip", "copying");
        _copyQueue.IsCopying(BotName, "20261126050000.zip").Returns(true);
        AddLocal("20261125050000.zip", "failed");
        AddFailure("20261125050000.zip", BackupOperationFailure.Network);
        _remoteCopies.Add(Copy("20261129050000.zip"));

        var list = (await _catalog.List(BotName));

        Assert.That(list.Entries.ToDictionary(entry => entry.Name, entry => entry.CanCopyToRemote), Is.EquivalentTo(
            new Dictionary<string, bool>
            {
                ["20261129050000.zip"] = false,
                ["20261128050000.zip"] = false,
                ["20261127050000.zip"] = true,
                ["20261126050000.zip"] = false,
                ["20261125050000.zip"] = true
            }));
    }

    [Test]
    public async Task List_WhenTheBotHasTheRemoteLimitOfCopies_OffersNoCopyForAnArchiveOlderThanTheOldest()
    {
        _remoteCopies.Add(Copy("20261128050000.zip"));
        _remoteCopies.Add(Copy("20261127050000.zip"));
        _remoteCopies.Add(Copy("20261125050000.zip"));
        AddLocal("20261126050000.zip", "newer than the oldest copy");
        AddLocal("20261124050000.zip", "older than the oldest copy");
        AddFailure("20261124050000.zip", BackupOperationFailure.Network);

        var list = (await _catalog.List(BotName));

        var entries = list.Entries.ToDictionary(entry => entry.Name);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries["20261126050000.zip"].CanCopyToRemote, Is.True);
            Assert.That(entries["20261124050000.zip"].CanCopyToRemote, Is.False);
            Assert.That(entries["20261124050000.zip"].Location, Is.EqualTo(BackupLocation.CopyFailed));
        }
    }

    [Test]
    public async Task List_WhenTheBotHasFewerCopiesThanTheRemoteLimit_OffersACopyForAnOlderArchive()
    {
        _remoteCopies.Add(Copy("20261128050000.zip"));
        _remoteCopies.Add(Copy("20261127050000.zip"));
        AddLocal("20261120050000.zip", "older than every copy");

        var list = (await _catalog.List(BotName));

        Assert.That(list.Entries.Single(entry => entry.Name == "20261120050000.zip").CanCopyToRemote, Is.True);
    }

    [Test]
    public async Task List_WhenTheServerArchivesCannotBeRead_FailsWithTheReasonWithoutAskingTheSftpServer()
    {
        _local.GetBackupsList(BotName).Throws(new BackupException(BackupOperationFailure.Unexpected));
        _remoteCopies.Add(Copy("20261128050000.zip"));

        var failure = await BackupAssert.FailsWith(() => _catalog.List(BotName));

        Assert.That(failure, Is.EqualTo(BackupOperationFailure.Unexpected));
        await _remoteStore.DidNotReceiveWithAnyArgs().List(default!, default);
    }

    [Test]
    public async Task List_WhenOpenedAgain_ReusesTheRemoteCopiesButReadsTheServerArchivesAgain()
    {
        _remoteCopies.Add(Copy("20261128050000.zip"));
        await _catalog.List(BotName);
        _remoteCopies.Clear();
        AddLocal("20261129050000.zip", "new");

        var list = await _catalog.List(BotName);

        Assert.That(list.Entries.Select(entry => entry.Name),
            Is.EqualTo(new[] { "20261129050000.zip", "20261128050000.zip" }));
        await _remoteStore.Received(1).List(BotName, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task List_WithRefresh_ReadsTheRemoteCopiesAgain()
    {
        _remoteCopies.Add(Copy("20261128050000.zip"));
        await _catalog.List(BotName);
        _remoteCopies.Clear();

        var list = await _catalog.List(BotName, refresh: true);

        Assert.That(list.Entries, Is.Empty);
    }

    [Test]
    public async Task List_AfterRemoteStorageFailed_ReadsTheRemoteCopiesAgain()
    {
        _remoteStore.List(BotName, Arg.Any<CancellationToken>()).Returns(
            _ => throw new BackupException(BackupOperationFailure.Network),
            _ => [Copy("20261128050000.zip")]);
        await _catalog.List(BotName);

        var list = await _catalog.List(BotName);

        Assert.That(list.RemoteStatus, Is.EqualTo(RemoteListStatus.Available));
        Assert.That(list.Entries.Select(entry => entry.Name), Is.EqualTo(new[] { "20261128050000.zip" }));
    }

    [Test]
    public async Task List_AfterTheSftpTargetChanged_ReadsTheRemoteCopiesAgain()
    {
        _remoteCopies.Add(Copy("20261128050000.zip"));
        await _catalog.List(BotName);
        _remoteCopies.Clear();
        _remoteStore.Setup.Returns(new RemoteStorageSetup { IsConfigured = true, Target = "botfarm@other.example.com:22/backups" });

        var list = await _catalog.List(BotName);

        Assert.That(list.Entries, Is.Empty);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task List_AfterAnUploadOrDeleteEvenAFailedOne_ReadsTheRemoteCopiesAgain(bool upload)
    {
        var options = new SftpOptions
        {
            Host = "127.0.0.1",
            Port = 1,
            UserName = "botfarm",
            Password = "secret",
            HostKeyFingerprint = "SHA256:fingerprint"
        };
        var store = new SftpBackupStore(
            new TestOptionsMonitor<SftpOptions>(options),
            _cache.Cache,
            NullLogger<SftpBackupStore>.Instance);
        _remoteStore.Setup.Returns(store.Setup);
        _remoteCopies.Add(Copy("20261128050000.zip"));
        await _catalog.List(BotName);
        _remoteCopies.Clear();

        await Assert.ThrowsAsync<BackupException>(() => upload
            ? store.Upload(BotName, "20261128050000.zip", string.Empty, CancellationToken.None)
            : store.Delete(BotName, "20261128050000.zip", CancellationToken.None));
        var list = await _catalog.List(BotName);

        Assert.That(list.Entries, Is.Empty);
    }

    private string AddLocal(string name, string content)
    {
        var path = _directory.GetPath(BotName, name);
        File.WriteAllText(path, content);
        _localBackups.Add(new BackupInfo
        {
            Name = name,
            Size = new FileInfo(path).Length,
            Date = BackupArchiveName.GetDate(name, DateTime.Now)
        });
        return path;
    }

    private void AddFailure(string name, BackupOperationFailure reason)
    {
        var failures = _status.FailedCopies.TryGetValue(BotName, out var existing) ? existing.ToList() : [];
        failures.Add(new BackupCopyFailure { BackupName = name, Reason = reason, At = DateTime.UtcNow });
        _status = _status with
        {
            FailedCopies = new Dictionary<string, IReadOnlyList<BackupCopyFailure>> { [BotName] = failures }
        };
    }
}
