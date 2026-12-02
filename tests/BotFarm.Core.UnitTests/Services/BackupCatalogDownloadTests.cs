using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using FluentResults;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using static BotFarm.TestKit.BackupTestData;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class BackupCatalogDownloadTests
{
    private const string BotName = "TestBot";
    private const string BackupName = "20261128050000.zip";
    private const string UserName = "admin";
    private const string Content = "the archive stored in the remote";

    private TempDirectoryScope _directory = null!;
    private LocalBackupHelperService _local = null!;
    private IRemoteBackupStore _remoteStore = null!;
    private IDiskSpace _diskSpace = null!;
    private BackupOperationGate _gate = null!;
    private FakeLogger<RemoteArchiveDownloader> _downloadLogger = null!;
    private List<RemoteBackupCopy> _remoteCopies = null!;
    private string _downloadedContent = null!;
    private BackupCatalog _catalog = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = new TempDirectoryScope("BotFarmCatalogDownloadTests");
        var dataPaths = Substitute.For<IAppDataPaths>();
        dataPaths.Backups.Returns(_directory.RootPath);
        _gate = new BackupOperationGate();
        _local = new LocalBackupHelperService(
            Substitute.For<ILogger<LocalBackupHelperService>>(),
            dataPaths,
            _gate,
            TimeProvider.System);

        _remoteCopies = [CopyOf(BackupName, Content)];
        _downloadedContent = Content;
        _remoteStore = Substitute.For<IRemoteBackupStore>();
        _remoteStore.List(BotName, Arg.Any<CancellationToken>())
            .Returns(_ => (IReadOnlyList<RemoteBackupCopy>)_remoteCopies.ToList());
        _remoteStore.Download(BotName, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                File.WriteAllText(call.ArgAt<string>(2), _downloadedContent);
                return Task.CompletedTask;
            });

        _diskSpace = Substitute.For<IDiskSpace>();
        _diskSpace.GetAvailableBytes(Arg.Any<string>()).Returns(long.MaxValue);
        _downloadLogger = new FakeLogger<RemoteArchiveDownloader>();

        _catalog = new BackupCatalogBuilder
        {
            LocalBackups = _local,
            RemoteStore = _remoteStore,
            DiskSpace = _diskSpace,
            Gate = _gate,
            DownloaderLogger = _downloadLogger
        }.Build();
    }

    [TearDown]
    public void TearDown() => _directory.Dispose();

    [Test]
    public async Task DownloadFromRemote_WhileAnotherActionHoldsTheBackup_FailsAsBusyWithoutDownloading()
    {
        using var hold = _gate.TryAcquire(BotName, BackupName);

        var result = await _catalog.DownloadFromRemote(BotName, BackupName, UserName);

        Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.Busy));
        await _remoteStore.DidNotReceiveWithAnyArgs().Download(default!, default!, default!, default);
    }

    [Test]
    public async Task DownloadFromRemote_WithLessFreeSpaceThanTheSizePlusTenPercent_FailsWithoutDownloading()
    {
        var size = _remoteCopies[0].Size;
        _diskSpace.GetAvailableBytes(Arg.Any<string>()).Returns(size + (long)Math.Ceiling(size * 0.1) - 1);

        var result = await _catalog.DownloadFromRemote(BotName, BackupName, UserName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.NotEnoughSpace));
            Assert.That(BotFiles(), Is.Empty);
        }

        await _remoteStore.DidNotReceiveWithAnyArgs().Download(default!, default!, default!, default);
    }

    [Test]
    public async Task DownloadFromRemote_WithExactlyTheSizePlusTenPercentFree_Downloads()
    {
        var size = _remoteCopies[0].Size;
        _diskSpace.GetAvailableBytes(Arg.Any<string>()).Returns(size + (long)Math.Ceiling(size * 0.1));

        var result = await _catalog.DownloadFromRemote(BotName, BackupName, UserName);

        Assert.That(result.IsSuccess, Is.True);
    }

    [Test]
    public async Task DownloadFromRemote_WhenTheCopyIsGone_FailsAsNotFoundWithoutDownloading()
    {
        _remoteCopies.Clear();

        var result = await _catalog.DownloadFromRemote(BotName, BackupName, UserName);

        Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.NotFound));
        await _remoteStore.DidNotReceiveWithAnyArgs().Download(default!, default!, default!, default);
    }

    [Test]
    public async Task DownloadFromRemote_WhenTheCopyHasNoChecksum_FailsAsChecksumMismatchWithoutDownloading()
    {
        _remoteCopies[0] = _remoteCopies[0] with { Md5 = string.Empty };

        var result = await _catalog.DownloadFromRemote(BotName, BackupName, UserName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.ChecksumMismatch));
            Assert.That(BotFiles(), Is.Empty);
        }

        await _remoteStore.DidNotReceiveWithAnyArgs().Download(default!, default!, default!, default);
    }

    [TestCase(BackupOperationFailure.NotFound)]
    [TestCase(BackupOperationFailure.Network)]
    [TestCase(BackupOperationFailure.AccessRejected)]
    public async Task DownloadFromRemote_WhenTheDownloadFails_ReturnsTheStoresReasonAndRemovesThePartialFile(
        BackupOperationFailure reason)
    {
        _remoteStore.Download(BotName, BackupName, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                File.WriteAllText(call.ArgAt<string>(2), "half");
                throw new RemoteStorageException(reason, new IOException("connection reset"));
            });

        var result = await _catalog.DownloadFromRemote(BotName, BackupName, UserName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(result), Is.EqualTo(reason));
            Assert.That(BotFiles(), Is.Empty);
            Assert.That(_downloadLogger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Warning).Exception,
                Is.InstanceOf<RemoteStorageException>());
        }
    }

    [Test]
    public async Task DownloadFromRemote_WhenListingTheCopiesFails_ReturnsTheStoresReason()
    {
        _remoteStore.List(BotName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new RemoteStorageException(BackupOperationFailure.Network));

        var result = await _catalog.DownloadFromRemote(BotName, BackupName, UserName);

        Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.Network));
        await _remoteStore.DidNotReceiveWithAnyArgs().Download(default!, default!, default!, default);
    }

    [Test]
    public async Task DownloadFromRemote_WhenTheMd5DoesNotMatch_RemovesTheFileAndReportsAChecksumMismatch()
    {
        _downloadedContent = Content.ToUpperInvariant();

        var result = await _catalog.DownloadFromRemote(BotName, BackupName, UserName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.ChecksumMismatch));
            Assert.That(BotFiles(), Is.Empty);
        }
    }

    [Test]
    public async Task DownloadFromRemote_WhenTheSizeDoesNotMatch_RemovesTheFileAndReportsAChecksumMismatch()
    {
        _downloadedContent = Content + " and more";

        var result = await _catalog.DownloadFromRemote(BotName, BackupName, UserName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.ChecksumMismatch));
            Assert.That(BotFiles(), Is.Empty);
        }
    }

    [Test]
    public async Task DownloadFromRemote_WithAMatchingCopy_StoresItUnderItsBackupNameAndReturnsItsPath()
    {
        var result = await _catalog.DownloadFromRemote(BotName, BackupName, UserName);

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
    public async Task DownloadFromRemote_WhenItEnds_ReleasesTheBackup()
    {
        await _catalog.DownloadFromRemote(BotName, BackupName, UserName);

        using var hold = _gate.TryAcquire(BotName, BackupName);
        Assert.That(hold, Is.Not.Null);
    }

    [Test]
    public async Task DownloadFromRemote_WhenTheServerAlreadyHasTheMatchingArchive_ReturnsItWithoutDownloading()
    {
        Directory.CreateDirectory(_directory.GetPath(BotName));
        File.WriteAllText(_directory.GetPath(BotName, BackupName), Content);

        var result = await _catalog.DownloadFromRemote(BotName, BackupName, UserName);

        Assert.That(result.ValueOrDefault, Is.EqualTo(_directory.GetPath(BotName, BackupName)));
        await _remoteStore.DidNotReceiveWithAnyArgs().Download(default!, default!, default!, default);
    }

    [Test]
    public async Task DownloadFromRemote_LogsTheBotTheArchiveAndTheAdministrator()
    {
        await _catalog.DownloadFromRemote(BotName, BackupName, UserName);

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
        result.GetReason<BackupOperationFailure>();
}
