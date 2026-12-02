using System.Security.Cryptography;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using FluentResults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class BackupCatalogListTests
{
    private const string BotName = "TestBot";
    private const int KeepInCloud = 3;

    private TempDirectoryScope _directory = null!;
    private ILocalBackupHelperService _local = null!;
    private ICloudBackupStore _cloudStore = null!;
    private ICloudCopyStatusStore _statusStore = null!;
    private IBackupCopyQueue _copyQueue = null!;
    private ManualTimeProvider _time = null!;
    private FakeLogger<BackupCatalog> _logger = null!;
    private List<BackupInfo> _localBackups = null!;
    private List<CloudBackupCopy> _cloudCopies = null!;
    private CloudCopyStatus _status = null!;
    private BackupCatalog _catalog = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = new TempDirectoryScope("BotFarmCatalogTests");
        Directory.CreateDirectory(_directory.GetPath(BotName));

        _localBackups = [];
        _local = Substitute.For<ILocalBackupHelperService>();
        _local.GetBackupsList(BotName).Returns(_ => Result.Ok<IEnumerable<BackupInfo>>(_localBackups.ToList()));
        _local.FindArchivePath(BotName, Arg.Any<string>()).Returns(call =>
        {
            var path = _directory.GetPath(BotName, call.ArgAt<string>(1));
            return File.Exists(path) ? path : null;
        });

        _cloudCopies = [];
        _cloudStore = Substitute.For<ICloudBackupStore>();
        _cloudStore.Setup.Returns(new CloudStorageSetup { IsConfigured = true, Target = "botfarm@sftp.example.com:22/botfarm-backups" });
        _cloudStore.List(BotName, Arg.Any<CancellationToken>())
            .Returns(_ => (IReadOnlyList<CloudBackupCopy>)_cloudCopies.ToList());

        _status = new CloudCopyStatus();
        _statusStore = Substitute.For<ICloudCopyStatusStore>();
        _statusStore.GetAsync(Arg.Any<CancellationToken>()).Returns(_ => _status);

        _copyQueue = Substitute.For<IBackupCopyQueue>();
        _time = new ManualTimeProvider();
        _logger = new FakeLogger<BackupCatalog>();

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Backups:KeepRemote"] = KeepInCloud.ToString()
            })
            .Build();

        _catalog = new BackupCatalog(
            _local,
            _cloudStore,
            _statusStore,
            _copyQueue,
            new ArchiveChecksum(),
            new BackupRetention(configuration, Substitute.For<ILogger<BackupRetention>>()),
            new BackupOperationGate(),
            new CloudArchiveDownloader(
                _local,
                _cloudStore,
                Substitute.For<IDiskSpace>(),
                new ArchiveChecksum(),
                Substitute.For<ILogger<CloudArchiveDownloader>>()),
            _time,
            _logger);
    }

    [TearDown]
    public void TearDown() => _directory.Dispose();

    [Test]
    public async Task List_WhileNotSetUp_ListsTheServerArchivesOnly()
    {
        _cloudStore.Setup.Returns(new CloudStorageSetup { MissingSetting = "Host" });
        AddLocal("20261128050000.zip", "new");
        AddLocal("20261127050000.zip", "older");
        AddFailure("20261127050000.zip", BackupOperationFailure.Network);
        _copyQueue.IsCopying(BotName, "20261128050000.zip").Returns(true);

        var list = (await _catalog.List(BotName)).Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.CloudStatus, Is.EqualTo(CloudListStatus.NotConnected));
            Assert.That(list.Entries.Select(entry => entry.Name),
                Is.EqualTo(new[] { "20261128050000.zip", "20261127050000.zip" }));
            Assert.That(list.Entries.Select(entry => entry.Location), Is.All.EqualTo(BackupLocation.ServerOnly));
            Assert.That(list.Entries.Select(entry => entry.CanCopyToCloud), Is.All.False);
        }

        await _cloudStore.DidNotReceiveWithAnyArgs().List(default!, default);
    }

    [Test]
    public async Task List_WhileConnected_SetsEachBackupsLocation()
    {
        var copied = AddLocal("20261128050000.zip", "copied");
        _cloudCopies.Add(CopyOf(copied));
        AddLocal("20261127050000.zip", "server only");
        AddLocal("20261126050000.zip", "copying");
        _copyQueue.IsCopying(BotName, "20261126050000.zip").Returns(true);
        AddLocal("20261125050000.zip", "failed");
        AddFailure("20261125050000.zip", BackupOperationFailure.StorageFull);
        var mismatched = AddLocal("20261124050000.zip", "mismatched");
        _cloudCopies.Add(CopyOf(mismatched) with { Md5 = "00000000000000000000000000000000" });
        _cloudCopies.Add(new CloudBackupCopy
        {
            Name = "20261123050000.zip",
            Size = 4242,
            Date = new DateTime(2026, 11, 23, 5, 0, 0, DateTimeKind.Local),
            Md5 = "0123456789abcdef0123456789abcdef"
        });

        var list = (await _catalog.List(BotName)).Value;

        var entries = list.Entries.ToDictionary(entry => entry.Name);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.CloudStatus, Is.EqualTo(CloudListStatus.Available));
            Assert.That(entries, Has.Count.EqualTo(6));
            Assert.That(entries["20261128050000.zip"].Location, Is.EqualTo(BackupLocation.ServerAndCloud));
            Assert.That(entries["20261127050000.zip"].Location, Is.EqualTo(BackupLocation.ServerOnly));
            Assert.That(entries["20261126050000.zip"].Location, Is.EqualTo(BackupLocation.Copying));
            Assert.That(entries["20261125050000.zip"].Location, Is.EqualTo(BackupLocation.CopyFailed));
            Assert.That(entries["20261125050000.zip"].FailureReason, Is.EqualTo(BackupOperationFailure.StorageFull));
            Assert.That(entries["20261124050000.zip"].Location, Is.EqualTo(BackupLocation.ServerOnly));
            Assert.That(entries["20261123050000.zip"].Location, Is.EqualTo(BackupLocation.CloudOnly));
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
        _cloudCopies.Add(CopyOf(path));
        AddFailure("20261128050000.zip", BackupOperationFailure.Network);

        var list = (await _catalog.List(BotName)).Value;

        Assert.That(list.Entries.Single().Location, Is.EqualTo(BackupLocation.ServerAndCloud));
    }

    [Test]
    public async Task List_SortsTheServerArchivesAndCloudCopiesNewestFirstByDate()
    {
        AddLocal("20261126050000.zip", "server");
        AddLocal("20261128050000.zip", "server");
        _cloudCopies.Add(Copy("20261127050000.zip"));
        _cloudCopies.Add(Copy("20261125050000.zip"));
        _cloudCopies.Add(Copy("20261129050000.zip"));

        var list = (await _catalog.List(BotName)).Value;

        Assert.That(list.Entries.Select(entry => entry.Name), Is.EqualTo(new[]
        {
            "20261129050000.zip", "20261128050000.zip", "20261127050000.zip", "20261126050000.zip", "20261125050000.zip"
        }));
    }

    [Test]
    public async Task List_WhenCloudStorageFails_ListsTheServerArchivesAsUnavailable()
    {
        AddLocal("20261128050000.zip", "server");
        AddLocal("20261127050000.zip", "failed");
        AddFailure("20261127050000.zip", BackupOperationFailure.Network);
        var exception = new CloudStorageException(BackupOperationFailure.Network);
        _cloudStore.List(BotName, Arg.Any<CancellationToken>()).ThrowsAsync(exception);

        var list = (await _catalog.List(BotName)).Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.CloudStatus, Is.EqualTo(CloudListStatus.Unavailable));
            Assert.That(list.Entries.Select(entry => entry.Name),
                Is.EqualTo(new[] { "20261128050000.zip", "20261127050000.zip" }));
            Assert.That(list.Entries[0].Location, Is.EqualTo(BackupLocation.ServerOnly));
            Assert.That(list.Entries[1].Location, Is.EqualTo(BackupLocation.CopyFailed));
            Assert.That(_logger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Warning).Exception,
                Is.SameAs(exception));
        }
    }

    [Test]
    public async Task List_WhenCloudStorageTakesLongerThanTenSeconds_ListsTheServerArchivesAsUnavailable()
    {
        AddLocal("20261128050000.zip", "server");
        var neverAnswers = new TaskCompletionSource<IReadOnlyList<CloudBackupCopy>>();
        _cloudStore.List(BotName, Arg.Any<CancellationToken>()).Returns(neverAnswers.Task);

        var listing = _catalog.List(BotName);
        _time.Advance(TimeSpan.FromSeconds(9));
        await Task.Delay(50);
        Assert.That(listing.IsCompleted, Is.False);
        _time.Advance(TimeSpan.FromSeconds(1));
        var list = (await listing.WaitAsync(TimeSpan.FromSeconds(5))).Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.CloudStatus, Is.EqualTo(CloudListStatus.Unavailable));
            Assert.That(list.Entries.Select(entry => entry.Name), Is.EqualTo(new[] { "20261128050000.zip" }));
        }
    }

    [Test]
    public async Task List_WhenTheCopyStatusCannotBeRead_ListsTheServerArchivesAsUnavailable()
    {
        AddLocal("20261128050000.zip", "server");
        _statusStore.GetAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new PersistenceException("down"));

        var list = (await _catalog.List(BotName)).Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.CloudStatus, Is.EqualTo(CloudListStatus.Unavailable));
            Assert.That(list.Entries.Select(entry => entry.Name), Is.EqualTo(new[] { "20261128050000.zip" }));
        }
    }

    [Test]
    public async Task List_WhenTheBotHasNoCopiesYet_IsAvailableAndCreatesNothing()
    {
        AddLocal("20261128050000.zip", "server");

        var list = (await _catalog.List(BotName)).Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.CloudStatus, Is.EqualTo(CloudListStatus.Available));
            Assert.That(list.Entries.Select(entry => entry.Location), Is.EqualTo(new[] { BackupLocation.ServerOnly }));
        }

        await _cloudStore.DidNotReceiveWithAnyArgs().Upload(default!, default!, default!, default);
        await _cloudStore.DidNotReceiveWithAnyArgs().Delete(default!, default!, default);
    }

    [Test]
    public async Task List_WhileConnected_OffersACopyForServerOnlyAndFailedBackupsOnly()
    {
        var copied = AddLocal("20261128050000.zip", "copied");
        _cloudCopies.Add(CopyOf(copied));
        AddLocal("20261127050000.zip", "server only");
        AddLocal("20261126050000.zip", "copying");
        _copyQueue.IsCopying(BotName, "20261126050000.zip").Returns(true);
        AddLocal("20261125050000.zip", "failed");
        AddFailure("20261125050000.zip", BackupOperationFailure.Network);
        _cloudCopies.Add(Copy("20261129050000.zip"));

        var list = (await _catalog.List(BotName)).Value;

        Assert.That(list.Entries.ToDictionary(entry => entry.Name, entry => entry.CanCopyToCloud), Is.EquivalentTo(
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
    public async Task List_WhenTheBotHasTheCloudLimitOfCopies_OffersNoCopyForAnArchiveOlderThanTheOldest()
    {
        _cloudCopies.Add(Copy("20261128050000.zip"));
        _cloudCopies.Add(Copy("20261127050000.zip"));
        _cloudCopies.Add(Copy("20261125050000.zip"));
        AddLocal("20261126050000.zip", "newer than the oldest copy");
        AddLocal("20261124050000.zip", "older than the oldest copy");
        AddFailure("20261124050000.zip", BackupOperationFailure.Network);

        var list = (await _catalog.List(BotName)).Value;

        var entries = list.Entries.ToDictionary(entry => entry.Name);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries["20261126050000.zip"].CanCopyToCloud, Is.True);
            Assert.That(entries["20261124050000.zip"].CanCopyToCloud, Is.False);
            Assert.That(entries["20261124050000.zip"].Location, Is.EqualTo(BackupLocation.CopyFailed));
        }
    }

    [Test]
    public async Task List_WhenTheBotHasFewerCopiesThanTheCloudLimit_OffersACopyForAnOlderArchive()
    {
        _cloudCopies.Add(Copy("20261128050000.zip"));
        _cloudCopies.Add(Copy("20261127050000.zip"));
        AddLocal("20261120050000.zip", "older than every copy");

        var list = (await _catalog.List(BotName)).Value;

        Assert.That(list.Entries.Single(entry => entry.Name == "20261120050000.zip").CanCopyToCloud, Is.True);
    }

    [Test]
    public async Task List_WhenTheServerArchivesCannotBeRead_FailsWithTheReasonWithoutAskingTheSftpServer()
    {
        _local.GetBackupsList(BotName).Returns(Result.Fail<IEnumerable<BackupInfo>>(
            new ReasonError<BackupOperationFailure>(BackupOperationFailure.Unexpected, "disk error")));
        _cloudCopies.Add(Copy("20261128050000.zip"));

        var result = await _catalog.List(BotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsFailed, Is.True);
            Assert.That(result.Errors.OfType<ReasonError<BackupOperationFailure>>().Single().Reason,
                Is.EqualTo(BackupOperationFailure.Unexpected));
        }
        await _cloudStore.DidNotReceiveWithAnyArgs().List(default!, default);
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

    private static CloudBackupCopy CopyOf(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var name = Path.GetFileName(path);
        return new CloudBackupCopy
        {
            Name = name,
            Size = bytes.Length,
            Date = BackupArchiveName.GetDate(name, DateTime.Now),
            Md5 = Convert.ToHexStringLower(MD5.HashData(bytes))
        };
    }

    private static CloudBackupCopy Copy(string name) => new()
    {
        Name = name,
        Size = 10,
        Date = BackupArchiveName.GetDate(name, DateTime.Now),
        Md5 = "0123456789abcdef0123456789abcdef"
    };
}
