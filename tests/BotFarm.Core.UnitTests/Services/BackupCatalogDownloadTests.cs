using System.Security.Cryptography;
using System.Text;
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
public class BackupCatalogDownloadTests
{
    private const string BotName = "TestBot";
    private const string BackupName = "20261128050000.zip";
    private const string UserName = "admin";
    private const string Content = "the archive stored in the cloud";

    private TempDirectoryScope _directory = null!;
    private LocalBackupHelperService _local = null!;
    private ICloudBackupStore _cloudStore = null!;
    private IDiskSpace _diskSpace = null!;
    private BackupOperationGate _gate = null!;
    private FakeLogger<CloudArchiveDownloader> _downloadLogger = null!;
    private List<CloudBackupCopy> _cloudCopies = null!;
    private string _downloadedContent = null!;
    private BackupCatalog _catalog = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = new TempDirectoryScope("BotFarmCatalogDownloadTests");
        var dataPaths = Substitute.For<IAppDataPaths>();
        dataPaths.Backups.Returns(_directory.RootPath);
        _local = new LocalBackupHelperService(
            Substitute.For<ILogger<LocalBackupHelperService>>(),
            Substitute.For<INotificationService>(),
            dataPaths);

        _cloudCopies = [CopyOf(BackupName, Content)];
        _downloadedContent = Content;
        _cloudStore = Substitute.For<ICloudBackupStore>();
        _cloudStore.List(BotName, Arg.Any<CancellationToken>())
            .Returns(_ => (IReadOnlyList<CloudBackupCopy>)_cloudCopies.ToList());
        _cloudStore.Download(BotName, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                File.WriteAllText(call.ArgAt<string>(2), _downloadedContent);
                return Task.CompletedTask;
            });

        _diskSpace = Substitute.For<IDiskSpace>();
        _diskSpace.GetAvailableBytes(Arg.Any<string>()).Returns(long.MaxValue);
        _gate = new BackupOperationGate();
        _downloadLogger = new FakeLogger<CloudArchiveDownloader>();
        var checksum = new ArchiveChecksum();

        _catalog = new BackupCatalog(
            _local,
            _cloudStore,
            Substitute.For<ICloudCopyStatusStore>(),
            Substitute.For<IBackupCopyQueue>(),
            checksum,
            new BackupRetention(new ConfigurationBuilder().Build(), Substitute.For<ILogger<BackupRetention>>()),
            _gate,
            new CloudArchiveDownloader(_local, _cloudStore, _diskSpace, checksum, _downloadLogger),
            new ManualTimeProvider(),
            new FakeLogger<BackupCatalog>());
    }

    [TearDown]
    public void TearDown() => _directory.Dispose();

    [Test]
    public async Task DownloadFromCloud_WhileAnotherActionHoldsTheBackup_FailsAsBusyWithoutDownloading()
    {
        using var hold = _gate.TryAcquire(BotName, BackupName);

        var result = await _catalog.DownloadFromCloud(BotName, BackupName, UserName);

        Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.Busy));
        await _cloudStore.DidNotReceiveWithAnyArgs().Download(default!, default!, default!, default);
    }

    [Test]
    public async Task DownloadFromCloud_WithLessFreeSpaceThanTheSizePlusTenPercent_FailsWithoutDownloading()
    {
        var size = _cloudCopies[0].Size;
        _diskSpace.GetAvailableBytes(Arg.Any<string>()).Returns(size + (long)Math.Ceiling(size * 0.1) - 1);

        var result = await _catalog.DownloadFromCloud(BotName, BackupName, UserName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.NotEnoughSpace));
            Assert.That(BotFiles(), Is.Empty);
        }

        await _cloudStore.DidNotReceiveWithAnyArgs().Download(default!, default!, default!, default);
    }

    [Test]
    public async Task DownloadFromCloud_WithExactlyTheSizePlusTenPercentFree_Downloads()
    {
        var size = _cloudCopies[0].Size;
        _diskSpace.GetAvailableBytes(Arg.Any<string>()).Returns(size + (long)Math.Ceiling(size * 0.1));

        var result = await _catalog.DownloadFromCloud(BotName, BackupName, UserName);

        Assert.That(result.IsSuccess, Is.True);
    }

    [Test]
    public async Task DownloadFromCloud_WhenTheCopyIsGone_FailsAsNotFoundWithoutDownloading()
    {
        _cloudCopies.Clear();

        var result = await _catalog.DownloadFromCloud(BotName, BackupName, UserName);

        Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.NotFound));
        await _cloudStore.DidNotReceiveWithAnyArgs().Download(default!, default!, default!, default);
    }

    [Test]
    public async Task DownloadFromCloud_WhenTheCopyHasNoChecksum_FailsAsChecksumMismatchWithoutDownloading()
    {
        _cloudCopies[0] = _cloudCopies[0] with { Md5 = string.Empty };

        var result = await _catalog.DownloadFromCloud(BotName, BackupName, UserName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.ChecksumMismatch));
            Assert.That(BotFiles(), Is.Empty);
        }

        await _cloudStore.DidNotReceiveWithAnyArgs().Download(default!, default!, default!, default);
    }

    [TestCase(BackupOperationFailure.NotFound)]
    [TestCase(BackupOperationFailure.Network)]
    [TestCase(BackupOperationFailure.AccessRejected)]
    public async Task DownloadFromCloud_WhenTheDownloadFails_ReturnsTheStoresReasonAndRemovesThePartialFile(
        BackupOperationFailure reason)
    {
        _cloudStore.Download(BotName, BackupName, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                File.WriteAllText(call.ArgAt<string>(2), "half");
                throw new CloudStorageException(reason, new IOException("connection reset"));
            });

        var result = await _catalog.DownloadFromCloud(BotName, BackupName, UserName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(result), Is.EqualTo(reason));
            Assert.That(BotFiles(), Is.Empty);
            Assert.That(_downloadLogger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Warning).Exception,
                Is.InstanceOf<CloudStorageException>());
        }
    }

    [Test]
    public async Task DownloadFromCloud_WhenListingTheCopiesFails_ReturnsTheStoresReason()
    {
        _cloudStore.List(BotName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new CloudStorageException(BackupOperationFailure.Network));

        var result = await _catalog.DownloadFromCloud(BotName, BackupName, UserName);

        Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.Network));
        await _cloudStore.DidNotReceiveWithAnyArgs().Download(default!, default!, default!, default);
    }

    [Test]
    public async Task DownloadFromCloud_WhenTheMd5DoesNotMatch_RemovesTheFileAndReportsAChecksumMismatch()
    {
        _downloadedContent = Content.ToUpperInvariant();

        var result = await _catalog.DownloadFromCloud(BotName, BackupName, UserName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.ChecksumMismatch));
            Assert.That(BotFiles(), Is.Empty);
        }
    }

    [Test]
    public async Task DownloadFromCloud_WhenTheSizeDoesNotMatch_RemovesTheFileAndReportsAChecksumMismatch()
    {
        _downloadedContent = Content + " and more";

        var result = await _catalog.DownloadFromCloud(BotName, BackupName, UserName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.ChecksumMismatch));
            Assert.That(BotFiles(), Is.Empty);
        }
    }

    [Test]
    public async Task DownloadFromCloud_WithAMatchingCopy_StoresItUnderItsBackupNameAndReturnsItsPath()
    {
        var result = await _catalog.DownloadFromCloud(BotName, BackupName, UserName);

        var archivePath = _directory.GetPath(BotName, BackupName);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.ValueOrDefault, Is.EqualTo(archivePath));
            Assert.That(File.ReadAllText(archivePath), Is.EqualTo(Content));
            Assert.That(BotFiles(), Is.EqualTo(new[] { BackupName }));
        }
    }

    [Test]
    public async Task DownloadFromCloud_WhenItEnds_ReleasesTheBackup()
    {
        await _catalog.DownloadFromCloud(BotName, BackupName, UserName);

        using var hold = _gate.TryAcquire(BotName, BackupName);
        Assert.That(hold, Is.Not.Null);
    }

    [Test]
    public async Task DownloadFromCloud_WhenTheServerAlreadyHasTheMatchingArchive_ReturnsItWithoutDownloading()
    {
        Directory.CreateDirectory(_directory.GetPath(BotName));
        File.WriteAllText(_directory.GetPath(BotName, BackupName), Content);

        var result = await _catalog.DownloadFromCloud(BotName, BackupName, UserName);

        Assert.That(result.ValueOrDefault, Is.EqualTo(_directory.GetPath(BotName, BackupName)));
        await _cloudStore.DidNotReceiveWithAnyArgs().Download(default!, default!, default!, default);
    }

    [Test]
    public async Task DownloadFromCloud_LogsTheBotTheArchiveAndTheAdministrator()
    {
        await _catalog.DownloadFromCloud(BotName, BackupName, UserName);

        var entry = _downloadLogger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Information);
        Assert.That(entry.Message, Does.Contain(BotName).And.Contain(BackupName).And.Contain(UserName));
    }

    private string[] BotFiles()
    {
        var folder = _directory.GetPath(BotName);
        return Directory.Exists(folder)
            ? Directory.GetFiles(folder).Select(path => Path.GetFileName(path)).ToArray()
            : [];
    }

    private static BackupOperationFailure? ReasonOf(ResultBase result) =>
        result.Errors.OfType<ReasonError<BackupOperationFailure>>().SingleOrDefault()?.Reason;

    private static CloudBackupCopy CopyOf(string name, string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        return new CloudBackupCopy
        {
            Name = name,
            Size = bytes.Length,
            Date = new DateTime(2026, 11, 28, 5, 0, 0, DateTimeKind.Local),
            Md5 = Convert.ToHexStringLower(MD5.HashData(bytes))
        };
    }
}
