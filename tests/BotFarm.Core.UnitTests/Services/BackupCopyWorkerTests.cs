using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Core.Telemetry;
using BotFarm.TestKit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using static BotFarm.TestKit.BackupTestData;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class BackupCopyWorkerTests
{
    private const string BotName = "TestBot";
    private const string NewArchive = "20261128050000.zip";
    private const string OlderArchive = "20261127050000.zip";
    private const string OldestArchive = "20261126050000.zip";

    /// <summary>An archive that is not on the server, queued to mark the end of the requests before it.</summary>
    private const string LastArchive = "20261125050000.zip";
    private const int KeepRemote = 3;
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 5, 1, 0, TimeSpan.Zero);
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    /// <summary>The time a worker that has reached a lock is given to take it, when the test expects it to wait.</summary>
    private static readonly TimeSpan WaitSettleTime = TimeSpan.FromMilliseconds(100);

    private TempDirectoryScope _directory = null!;
    private IRemoteCopyStatusStore _statusStore = null!;
    private IRemoteBackupStore _remoteStore = null!;
    private INotificationService _notifications = null!;
    private BackupOperationGate _gate = null!;
    private FakeLogger<BackupCopyWorker> _logger = null!;
    private ServiceProvider _metricsProvider = null!;
    private MetricCollector<long> _events = null!;
    private BackupCopyWorker _worker = null!;
    private ConcurrentQueue<(string BotName, string BackupName)> _finished = null!;
    private List<RemoteBackupCopy> _remoteCopies = null!;

    [SetUp]
    public async Task SetUp()
    {
        _directory = new TempDirectoryScope("BotFarmCopyWorkerTests");
        Directory.CreateDirectory(_directory.GetPath(BotName));
        var localBackups = Substitute.For<ILocalBackupHelperService>();
        localBackups.FindArchivePath(BotName, Arg.Any<string>()).Returns(call =>
        {
            var path = _directory.GetPath(BotName, call.ArgAt<string>(1));
            return File.Exists(path) ? path : null;
        });

        _statusStore = Substitute.For<IRemoteCopyStatusStore>();
        _remoteCopies = [];
        _remoteStore = Substitute.For<IRemoteBackupStore>();
        _remoteStore.Setup.Returns(new RemoteStorageSetup { IsConfigured = true, Target = "botfarm@sftp.example.com:22/botfarm-backups" });
        _remoteStore.List(BotName, Arg.Any<CancellationToken>())
            .Returns(_ => (IReadOnlyList<RemoteBackupCopy>)_remoteCopies.ToList());
        _notifications = Substitute.For<INotificationService>();
        _gate = new BackupOperationGate();
        _logger = new FakeLogger<BackupCopyWorker>();

        _metricsProvider = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meterFactory = _metricsProvider.GetRequiredService<IMeterFactory>();
        _events = new MetricCollector<long>(meterFactory, UpdateMetrics.MeterName, "botfarm.bot.events");

        _worker = new BackupCopyWorker(
            _statusStore,
            _remoteStore,
            _gate,
            new ArchiveChecksum(),
            new TestOptionsMonitor<BackupRetentionOptions>(new BackupRetentionOptions { KeepRemote = KeepRemote }),
            localBackups,
            _notifications,
            new BotEventMetrics(meterFactory),
            new ManualTimeProvider(Now),
            _logger);
        _finished = new ConcurrentQueue<(string, string)>();
        _worker.CopyFinished += (bot, backup) => _finished.Enqueue((bot, backup));

        await _worker.StartAsync(CancellationToken.None);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _worker.StopAsync(CancellationToken.None);
        _worker.Dispose();
        _events.Dispose();
        _metricsProvider.Dispose();
        _directory.Dispose();
    }

    [Test]
    public async Task QueueArchive_UploadsTheArchiveAndRecordsTheVerifiedCopy()
    {
        var path = WriteArchive(NewArchive, "new backup");

        await QueueAndWaitAsync(NewArchive);

        await _remoteStore.Received(1).Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _statusStore.Received(1).RecordCopySuccessAsync(
            BotName, NewArchive, Now.UtcDateTime, Arg.Any<CancellationToken>());
        await _statusStore.DidNotReceiveWithAnyArgs().RecordCopyFailureAsync(default!, default!, default, default);
        await _notifications.DidNotReceiveWithAnyArgs().SendErrorNotification(default!, default!);
        var success = _logger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Information
            && entry.Message.Contains("copied", StringComparison.OrdinalIgnoreCase));
        Assert.That(success.Message, Does.Contain(BotName).And.Contain(NewArchive));
    }

    [Test]
    public async Task QueueArchive_WhileNotSetUp_UploadsNothingAndAlertsNothing()
    {
        _remoteStore.Setup.Returns(new RemoteStorageSetup());
        WriteArchive(NewArchive, "new backup");

        await QueueAndWaitAsync(NewArchive);

        await _remoteStore.DidNotReceiveWithAnyArgs().Upload(default!, default!, default!, default);
        await _remoteStore.DidNotReceiveWithAnyArgs().List(default!, default);
        await _statusStore.DidNotReceiveWithAnyArgs().RecordCopyFailureAsync(default!, default!, default, default);
        await _notifications.DidNotReceiveWithAnyArgs().SendErrorNotification(default!, default!);
        Assert.That(RecordedEvents(), Is.Empty);
    }

    [Test]
    public async Task QueueArchive_RepeatedWhileWaitingOrUploading_IsCollapsed()
    {
        WriteArchive(NewArchive, "new backup");
        var olderPath = WriteArchive(OlderArchive, "older backup");
        var release = BlockUpload(NewArchive, out var uploadStarted);

        _worker.QueueArchive(BotName, NewArchive);
        await uploadStarted.WaitAsync(WaitLimit);
        _worker.QueueArchive(BotName, NewArchive);
        _worker.QueueArchive(BotName, OlderArchive);
        _worker.QueueArchive(BotName, OlderArchive);
        release.SetResult();
        await WaitForFinishedAsync(2);
        // Requests are processed in the order queued, so a repeated one would finish before this last one.
        _worker.QueueArchive(BotName, LastArchive);
        await WaitForFinishedAsync(3);

        Assert.That(_finished.Select(item => item.BackupName), Is.EqualTo(new[] { NewArchive, OlderArchive, LastArchive }));
        await _remoteStore.Received(1).Upload(BotName, _directory.GetPath(BotName, NewArchive), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _remoteStore.Received(1).Upload(BotName, olderPath, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task QueueArchive_UploadsOnlyTheQueuedArchive()
    {
        var path = WriteArchive(NewArchive, "new backup");
        WriteArchive(OlderArchive, "never copied");
        WriteArchive(OldestArchive, "copy deleted from remote storage");

        await QueueAndWaitAsync(NewArchive);

        await _remoteStore.Received(1).Upload(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _remoteStore.Received(1).Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task QueueArchive_WithAMatchingCopyOfTheSameName_SkipsTheUpload()
    {
        var path = WriteArchive(NewArchive, "new backup");
        _remoteCopies.Add(CopyOf(path));

        await QueueAndWaitAsync(NewArchive);

        await _remoteStore.DidNotReceiveWithAnyArgs().Upload(default!, default!, default!, default);
        await _statusStore.DidNotReceiveWithAnyArgs().RecordCopyFailureAsync(default!, default!, default, default);
        await _notifications.DidNotReceiveWithAnyArgs().SendErrorNotification(default!, default!);
        Assert.That(RecordedEvents(), Is.Empty);
    }

    [Test]
    public async Task QueueArchive_UploadsWithTheArchivesMd5()
    {
        var path = WriteArchive(NewArchive, "new backup");

        await QueueAndWaitAsync(NewArchive);

        await _remoteStore.Received(1).Upload(BotName, path, CopyOf(path).Md5, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task QueueArchive_WithACopyOfTheSameNameWithoutAChecksum_ReplacesIt()
    {
        var path = WriteArchive(NewArchive, "new backup");
        _remoteCopies.Add(CopyOf(path) with { Md5 = string.Empty });

        await QueueAndWaitAsync(NewArchive);

        await _remoteStore.Received(1).Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _statusStore.Received(1).RecordCopySuccessAsync(
            BotName, NewArchive, Now.UtcDateTime, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task QueueArchive_WithAMismatchingCopyOfTheSameName_ReplacesIt()
    {
        var path = WriteArchive(NewArchive, "new backup");
        _remoteCopies.Add(CopyOf(path) with { Md5 = "00000000000000000000000000000000" });

        await QueueAndWaitAsync(NewArchive);

        await _remoteStore.Received(1).Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _statusStore.Received(1).RecordCopySuccessAsync(
            BotName, NewArchive, Now.UtcDateTime, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task QueueArchive_WhileTheArchiveIsHeld_WaitsForItsGate()
    {
        var path = WriteArchive(NewArchive, "new backup");
        var held = _gate.TryAcquire(BotName, NewArchive)!;

        var setupReads = SetupReads();
        _worker.QueueArchive(BotName, NewArchive);
        await WaitUntilAsync(() => SetupReads() > setupReads, "the worker checks the setup, its last step before the gate");
        await Task.Delay(WaitSettleTime);
        await _remoteStore.DidNotReceiveWithAnyArgs().Upload(default!, default!, default!, default);
        Assert.That(_finished, Is.Empty);

        held.Dispose();
        await WaitForFinishedAsync(1);

        await _remoteStore.Received(1).Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task QueueArchive_HoldsTheGateWhileUploading()
    {
        WriteArchive(NewArchive, "new backup");
        var release = BlockUpload(NewArchive, out var uploadStarted);

        _worker.QueueArchive(BotName, NewArchive);
        await uploadStarted.WaitAsync(WaitLimit);

        Assert.That(_gate.TryAcquire(BotName, NewArchive), Is.Null);

        release.SetResult();
        await WaitForFinishedAsync(1);
        using var afterwards = _gate.TryAcquire(BotName, NewArchive);
        Assert.That(afterwards, Is.Not.Null);
    }

    [Test]
    public async Task QueueArchive_WhenTheLocalFileIsGone_SkipsItWithoutFailureOrAlert()
    {
        await QueueAndWaitAsync(NewArchive);

        await _remoteStore.DidNotReceiveWithAnyArgs().Upload(default!, default!, default!, default);
        await _statusStore.DidNotReceiveWithAnyArgs().RecordCopyFailureAsync(default!, default!, default, default);
        await _statusStore.DidNotReceiveWithAnyArgs().RecordCopySuccessAsync(default!, default!, default, default);
        await _notifications.DidNotReceiveWithAnyArgs().SendErrorNotification(default!, default!);
        Assert.That(RecordedEvents(), Is.Empty);
    }

    [Test]
    public async Task QueueArchive_WhenTheStoreRejectsTheUploadedSize_RecordsChecksumMismatch()
    {
        var path = WriteArchive(NewArchive, "new backup");
        _remoteStore.Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.ChecksumMismatch));

        await QueueAndWaitAsync(NewArchive);

        await _remoteStore.DidNotReceiveWithAnyArgs().Delete(default!, default!, default);
        await _statusStore.Received(1).RecordCopyFailureAsync(
            BotName, NewArchive, BackupOperationFailure.ChecksumMismatch, Now.UtcDateTime, Arg.Any<CancellationToken>());
        await _statusStore.DidNotReceiveWithAnyArgs().RecordCopySuccessAsync(default!, default!, default, default);
        await _notifications.Received(1).SendErrorNotification(
            Arg.Is<string>(text => text.Contains(BotName)
                && text.Contains(NewArchive)
                && text.Contains(BackupOperationFailure.ChecksumMismatch.ToEnglishText())),
            BotName);
        Assert.That(RecordedEvents(), Is.Empty);
    }

    [TestCase(BackupOperationFailure.StorageFull)]
    [TestCase(BackupOperationFailure.Network)]
    [TestCase(BackupOperationFailure.Unexpected)]
    public async Task QueueArchive_WhenTheUploadFails_RecordsTheFailureAndAlertsTheBotsAdminChat(
        BackupOperationFailure reason)
    {
        var path = WriteArchive(NewArchive, "new backup");
        var exception = new BackupException(reason);
        _remoteStore.Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(exception);

        await QueueAndWaitAsync(NewArchive);

        await _statusStore.Received(1).RecordCopyFailureAsync(
            BotName, NewArchive, reason, Now.UtcDateTime, Arg.Any<CancellationToken>());
        await _statusStore.DidNotReceiveWithAnyArgs().RecordCopySuccessAsync(default!, default!, default, default);
        await _notifications.Received(1).SendErrorNotification(
            Arg.Is<string>(text => text.Contains(BotName)
                && text.Contains(NewArchive)
                && text.Contains(reason.ToEnglishText())
                && text.Contains("could not be copied to the SFTP server")),
            BotName);
        var warning = _logger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Warning);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(warning.Exception, Is.SameAs(exception));
            Assert.That(warning.Message, Does.Contain(BotName).And.Contain(NewArchive).And.Contain(reason.ToString()));
            Assert.That(RecordedEvents(), Is.Empty);
        }
    }

    [TestCase(BackupOperationFailure.AccessRejected)]
    [TestCase(BackupOperationFailure.HostKeyMismatch)]
    [TestCase(BackupOperationFailure.PrivateKeyUnreadable)]
    public async Task QueueArchive_WhenSignInOrHostKeyIsRejected_RecordsTheFailureAndSendsOnlyTheSettingsAlert(
        BackupOperationFailure reason)
    {
        var path = WriteArchive(NewArchive, "new backup");
        var exception = new BackupException(reason);
        _remoteStore.Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(exception);
        _statusStore.TryAddAlertedBotAsync(BotName, Arg.Any<CancellationToken>()).Returns(true);

        await QueueAndWaitAsync(NewArchive);

        await _statusStore.Received(1).RecordCopyFailureAsync(
            BotName, NewArchive, reason, Now.UtcDateTime, Arg.Any<CancellationToken>());
        await _statusStore.Received(1).TryAddAlertedBotAsync(BotName, Arg.Any<CancellationToken>());
        await _notifications.Received(1).SendErrorNotification(Arg.Any<string>(), Arg.Any<string>());
        await _notifications.Received(1).SendErrorNotification(
            Arg.Is<string>(text => text.Contains(BotName)
                && !text.Contains(NewArchive)
                && text.Contains(reason.ToEnglishText())
                && text.Contains("are not copied to the SFTP server")
                && text.Contains("Fix the backup copy settings on the dashboard.")
                && !text.Contains("restart")),
            BotName);
        var error = _logger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Error);
        Assert.That(error.Message, Does.Contain(BotName).And.Contain(reason.ToEnglishText()));
    }

    [Test]
    public async Task QueueArchive_WhenAccessIsRejectedAgainForTheSameBot_SendsNoAlert()
    {
        WriteArchive(OlderArchive, "older backup");
        WriteArchive(NewArchive, "new backup");
        _remoteStore.Upload(BotName, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.AccessRejected));
        _statusStore.TryAddAlertedBotAsync(BotName, Arg.Any<CancellationToken>()).Returns(true, false);

        _worker.QueueArchive(BotName, OlderArchive);
        _worker.QueueArchive(BotName, NewArchive);
        await WaitForFinishedAsync(2);

        await _statusStore.Received(1).RecordCopyFailureAsync(
            BotName, OlderArchive, BackupOperationFailure.AccessRejected, Now.UtcDateTime, Arg.Any<CancellationToken>());
        await _statusStore.Received(1).RecordCopyFailureAsync(
            BotName, NewArchive, BackupOperationFailure.AccessRejected, Now.UtcDateTime, Arg.Any<CancellationToken>());
        await _statusStore.Received(2).TryAddAlertedBotAsync(BotName, Arg.Any<CancellationToken>());
        await _notifications.Received(1).SendErrorNotification(Arg.Any<string>(), Arg.Any<string>());
        Assert.That(_logger.Collector.GetSnapshot().Count(entry => entry.Level == LogLevel.Error), Is.EqualTo(1));
    }

    [Test]
    public async Task QueueArchive_WhenTheAlertedBotsCannotBeUpdated_StillSendsTheSettingsAlert()
    {
        var path = WriteArchive(NewArchive, "new backup");
        _remoteStore.Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.AccessRejected));
        var storeFailure = new PersistenceException("Store down.");
        _statusStore.TryAddAlertedBotAsync(BotName, Arg.Any<CancellationToken>()).ThrowsAsync(storeFailure);

        await QueueAndWaitAsync(NewArchive);

        await _notifications.Received(1).SendErrorNotification(
            Arg.Is<string>(text => text.Contains(BackupOperationFailure.AccessRejected.ToEnglishText())),
            BotName);
        Assert.That(
            _logger.Collector.GetSnapshot().Where(entry => entry.Level == LogLevel.Error).Select(entry => entry.Exception),
            Has.Member(storeFailure));
    }

    [Test]
    public async Task QueueArchive_AfterTheSettingsAreFixed_CopiesTheNextBackupButNotTheRejectedOneUntilQueuedAgain()
    {
        var rejectedPath = WriteArchive(OlderArchive, "older backup");
        var accessRejected = true;
        _remoteStore.Upload(BotName, rejectedPath, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ => accessRejected
            ? Task.FromException(new BackupException(BackupOperationFailure.AccessRejected))
            : Task.CompletedTask);
        await QueueAndWaitAsync(OlderArchive);

        accessRejected = false;
        var path = WriteArchive(NewArchive, "new backup");
        _worker.QueueArchive(BotName, NewArchive);
        await WaitForFinishedAsync(2);

        await _remoteStore.Received(1).Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _statusStore.Received(1).RecordCopySuccessAsync(
            BotName, NewArchive, Now.UtcDateTime, Arg.Any<CancellationToken>());
        await _remoteStore.Received(1).Upload(BotName, rejectedPath, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _statusStore.DidNotReceive().RecordCopySuccessAsync(
            BotName, OlderArchive, Arg.Any<DateTime>(), Arg.Any<CancellationToken>());

        _worker.QueueArchive(BotName, OlderArchive);
        await WaitForFinishedAsync(3);

        await _remoteStore.Received(2).Upload(BotName, rejectedPath, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _statusStore.Received(1).RecordCopySuccessAsync(
            BotName, OlderArchive, Now.UtcDateTime, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task QueueArchive_WhenReadingTheArchiveFails_RecordsAnUnexpectedFailure()
    {
        var path = WriteArchive(NewArchive, "new backup");
        _remoteStore.Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("disk error"));

        await QueueAndWaitAsync(NewArchive);

        await _statusStore.Received(1).RecordCopyFailureAsync(
            BotName, NewArchive, BackupOperationFailure.Unexpected, Now.UtcDateTime, Arg.Any<CancellationToken>());
        await _notifications.Received(1).SendErrorNotification(Arg.Any<string>(), BotName);
    }

    [Test]
    public async Task QueueArchive_AfterAVerifiedCopy_DeletesTheCopiesBeyondTheRemoteLimit()
    {
        WriteArchive(NewArchive, "new backup");
        _remoteCopies.AddRange(
        [
            Copy("20261127050000.zip"),
            Copy("20261126050000.zip"),
            Copy("20261125050000.zip"),
            Copy("20261124050000.zip")
        ]);

        await QueueAndWaitAsync(NewArchive);

        await _remoteStore.Received(2).Delete(BotName, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _remoteStore.Received(1).Delete(BotName, "20261125050000.zip", Arg.Any<CancellationToken>());
        await _remoteStore.Received(1).Delete(BotName, "20261124050000.zip", Arg.Any<CancellationToken>());
        await _statusStore.Received(1).RemoveFailuresAsync(
            BotName,
            Arg.Is<IEnumerable<string>>(names => names.Order().SequenceEqual(new[] { "20261124050000.zip", "20261125050000.zip" })),
            Arg.Any<CancellationToken>());
        var removals = _logger.Collector.GetSnapshot()
            .Where(entry => entry.Level == LogLevel.Information && entry.Message.Contains("retention", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.That(removals.Select(entry => entry.Message).ToList(), Has.Count.EqualTo(2)
            .And.Some.Contain("20261125050000.zip")
            .And.Some.Contain("20261124050000.zip"));
    }

    [Test]
    public async Task QueueArchive_WhenAnotherActionHoldsAnExpiredCopy_KeepsThatCopy()
    {
        WriteArchive(NewArchive, "new backup");
        _remoteCopies.AddRange(
        [
            Copy("20261127050000.zip"),
            Copy("20261126050000.zip"),
            Copy("20261125050000.zip"),
            Copy("20261124050000.zip")
        ]);
        using var held = _gate.TryAcquire(BotName, "20261125050000.zip");

        await QueueAndWaitAsync(NewArchive);

        await _remoteStore.Received(1).Delete(BotName, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _remoteStore.Received(1).Delete(BotName, "20261124050000.zip", Arg.Any<CancellationToken>());
        await _statusStore.Received(1).RemoveFailuresAsync(
            BotName,
            Arg.Is<IEnumerable<string>>(names => names.SequenceEqual(new[] { "20261124050000.zip" })),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task QueueArchive_WithinTheRemoteLimit_DeletesNothing()
    {
        WriteArchive(NewArchive, "new backup");
        _remoteCopies.AddRange([Copy("20261127050000.zip"), Copy("20261126050000.zip")]);

        await QueueAndWaitAsync(NewArchive);

        await _remoteStore.DidNotReceiveWithAnyArgs().Delete(default!, default!, default);
    }

    [Test]
    public async Task QueueArchive_WhenRetentionFails_StillCountsTheCopyAsVerified()
    {
        WriteArchive(NewArchive, "new backup");
        _remoteCopies.AddRange(
        [
            Copy("20261127050000.zip"), Copy("20261126050000.zip"), Copy("20261125050000.zip")
        ]);
        _remoteStore.Delete(BotName, "20261125050000.zip", Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.Network));

        await QueueAndWaitAsync(NewArchive);

        await _statusStore.Received(1).RecordCopySuccessAsync(
            BotName, NewArchive, Now.UtcDateTime, Arg.Any<CancellationToken>());
        await _statusStore.DidNotReceiveWithAnyArgs().RecordCopyFailureAsync(default!, default!, default, default);
        Assert.That(RecordedEvents(), Is.EqualTo(new[] { "backup_uploaded" }));
    }

    [Test]
    public async Task QueueArchive_AfterAFailedCopy_DeletesNothing()
    {
        var path = WriteArchive(NewArchive, "new backup");
        _remoteCopies.AddRange(
        [
            Copy("20261127050000.zip"), Copy("20261126050000.zip"), Copy("20261125050000.zip"), Copy("20261124050000.zip")
        ]);
        _remoteStore.Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.Network));

        await QueueAndWaitAsync(NewArchive);

        await _remoteStore.DidNotReceiveWithAnyArgs().Delete(default!, default!, default);
    }

    [Test]
    public async Task QueueArchive_AfterOneArchiveFails_CopiesTheNextQueuedArchive()
    {
        var failingPath = WriteArchive(OlderArchive, "older backup");
        var path = WriteArchive(NewArchive, "new backup");
        _remoteStore.Upload(BotName, failingPath, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.Network));

        _worker.QueueArchive(BotName, OlderArchive);
        _worker.QueueArchive(BotName, NewArchive);
        await WaitForFinishedAsync(2);

        await _remoteStore.Received(1).Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _statusStore.Received(1).RecordCopySuccessAsync(
            BotName, NewArchive, Now.UtcDateTime, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task QueueArchive_WhenANetworkFailureHitsAnAlertedBot_RecordsTheFailureAndSendsNoAlert()
    {
        var path = WriteArchive(NewArchive, "new backup");
        _statusStore.GetAsync(Arg.Any<CancellationToken>())
            .Returns(new RemoteCopyStatus { AlertedBots = [BotName] });
        _remoteStore.Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.Network));

        await QueueAndWaitAsync(NewArchive);

        await _statusStore.Received(1).RecordCopyFailureAsync(
            BotName, NewArchive, BackupOperationFailure.Network, Now.UtcDateTime, Arg.Any<CancellationToken>());
        await _notifications.DidNotReceiveWithAnyArgs().SendErrorNotification(default!, default!);
    }

    [Test]
    public async Task QueueArchive_WhenANetworkFailureHitsABotThatIsNotAlerted_AlertsTheArchive()
    {
        var path = WriteArchive(NewArchive, "new backup");
        _statusStore.GetAsync(Arg.Any<CancellationToken>())
            .Returns(new RemoteCopyStatus { AlertedBots = ["OtherBot"] });
        _remoteStore.Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.Network));

        await QueueAndWaitAsync(NewArchive);

        await _statusStore.Received(1).RecordCopyFailureAsync(
            BotName, NewArchive, BackupOperationFailure.Network, Now.UtcDateTime, Arg.Any<CancellationToken>());
        await _notifications.Received(1).SendErrorNotification(
            Arg.Is<string>(text => text.Contains(NewArchive)
                && text.Contains(BackupOperationFailure.Network.ToEnglishText())),
            BotName);
    }

    [Test]
    public async Task QueueArchive_WhenTheAlertedBotsCannotBeRead_AlertsTheArchive()
    {
        var path = WriteArchive(NewArchive, "new backup");
        var storeFailure = new PersistenceException("Store down.");
        _statusStore.GetAsync(Arg.Any<CancellationToken>()).ThrowsAsync(storeFailure);
        _remoteStore.Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.Network));

        await QueueAndWaitAsync(NewArchive);

        await _notifications.Received(1).SendErrorNotification(
            Arg.Is<string>(text => text.Contains(NewArchive)), BotName);
        Assert.That(
            _logger.Collector.GetSnapshot().Where(entry => entry.Level == LogLevel.Error).Select(entry => entry.Exception),
            Has.Member(storeFailure));
    }

    [Test]
    public async Task QueueArchive_AfterASuccessfulCopyEndsTheAlert_AlertsTheNextNetworkFailure()
    {
        var alertedBots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _statusStore.GetAsync(Arg.Any<CancellationToken>())
            .Returns(_ => new RemoteCopyStatus { AlertedBots = alertedBots.ToList() });
        _statusStore.TryAddAlertedBotAsync(BotName, Arg.Any<CancellationToken>())
            .Returns(_ => alertedBots.Add(BotName));
        _statusStore.RecordCopySuccessAsync(BotName, Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                alertedBots.Remove(BotName);
                return Task.CompletedTask;
            });
        var rejectedPath = WriteArchive(OldestArchive, "oldest backup");
        var copiedPath = WriteArchive(OlderArchive, "older backup");
        var failingPath = WriteArchive(NewArchive, "new backup");
        _remoteStore.Upload(BotName, rejectedPath, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.AccessRejected));
        _remoteStore.Upload(BotName, failingPath, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.Network));

        _worker.QueueArchive(BotName, OldestArchive);
        _worker.QueueArchive(BotName, OlderArchive);
        _worker.QueueArchive(BotName, NewArchive);
        await WaitForFinishedAsync(3);

        await _remoteStore.Received(1).Upload(BotName, copiedPath, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _notifications.Received(2).SendErrorNotification(Arg.Any<string>(), BotName);
        await _notifications.Received(1).SendErrorNotification(
            Arg.Is<string>(text => text.Contains(NewArchive)
                && text.Contains(BackupOperationFailure.Network.ToEnglishText())),
            BotName);
    }

    [Test]
    public async Task IsCopying_IsTrueWhileTheArchiveIsQueuedOrUploading()
    {
        WriteArchive(NewArchive, "new backup");
        WriteArchive(OlderArchive, "older backup");
        var release = BlockUpload(NewArchive, out var uploadStarted);
        Assert.That(_worker.IsCopying(BotName, NewArchive), Is.False);

        _worker.QueueArchive(BotName, NewArchive);
        await uploadStarted.WaitAsync(WaitLimit);
        _worker.QueueArchive(BotName, OlderArchive);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_worker.IsCopying(BotName, NewArchive), Is.True);
            Assert.That(_worker.IsCopying(BotName, OlderArchive), Is.True);
            Assert.That(_worker.IsCopying(BotName, OldestArchive), Is.False);
            Assert.That(_worker.IsCopying("OtherBot", NewArchive), Is.False);
        }

        release.SetResult();
        await WaitForFinishedAsync(2);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_worker.IsCopying(BotName, NewArchive), Is.False);
            Assert.That(_worker.IsCopying(BotName, OlderArchive), Is.False);
        }
    }

    [Test]
    public async Task CopyFinished_IsRaisedAfterEachAttemptWithTheBotAndBackup()
    {
        var failingPath = WriteArchive(OlderArchive, "older backup");
        WriteArchive(NewArchive, "new backup");
        _remoteStore.Upload(BotName, failingPath, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new BackupException(BackupOperationFailure.Network));
        var copyingWhenFinished = new ConcurrentQueue<bool>();
        _worker.CopyFinished += (bot, backup) => copyingWhenFinished.Enqueue(_worker.IsCopying(bot, backup));

        _worker.QueueArchive(BotName, OlderArchive);
        _worker.QueueArchive(BotName, NewArchive);
        await WaitForFinishedAsync(2);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_finished, Is.EqualTo(new[] { (BotName, OlderArchive), (BotName, NewArchive) }));
            Assert.That(copyingWhenFinished, Is.All.False);
        }
    }

    [Test]
    public async Task CopyFinished_WhenASubscriberThrows_KeepsCopying()
    {
        WriteArchive(OlderArchive, "older backup");
        var path = WriteArchive(NewArchive, "new backup");
        _worker.CopyFinished += (_, _) => throw new InvalidOperationException("subscriber failed");

        _worker.QueueArchive(BotName, OlderArchive);
        _worker.QueueArchive(BotName, NewArchive);
        await WaitForFinishedAsync(2);

        await _remoteStore.Received(1).Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task StopAsync_DuringAnUpload_CancelsItAndRecordsNoSuccess()
    {
        var path = WriteArchive(NewArchive, "new backup");
        var uploadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var uploadCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _remoteStore.Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var token = call.ArgAt<CancellationToken>(3);
            uploadStarted.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            catch (OperationCanceledException)
            {
                uploadCancelled.SetResult();
                throw;
            }
        });

        _worker.QueueArchive(BotName, NewArchive);
        await uploadStarted.Task.WaitAsync(WaitLimit);
        await _worker.StopAsync(CancellationToken.None);

        Assert.That(uploadCancelled.Task.IsCompleted, Is.True);
        await _statusStore.DidNotReceiveWithAnyArgs().RecordCopySuccessAsync(default!, default!, default, default);
        await _statusStore.DidNotReceiveWithAnyArgs().RecordCopyFailureAsync(default!, default!, default, default);
        await _notifications.DidNotReceiveWithAnyArgs().SendErrorNotification(default!, default!);
        Assert.That(RecordedEvents(), Is.Empty);
    }

    [Test]
    public async Task QueueArchive_ForEachVerifiedCopy_RecordsBackupUploadedForTheBot()
    {
        WriteArchive(NewArchive, "new backup");
        WriteArchive(OlderArchive, "older backup");

        _worker.QueueArchive(BotName, NewArchive);
        _worker.QueueArchive(BotName, OlderArchive);
        await WaitForFinishedAsync(2);

        var measurements = _events.GetMeasurementSnapshot().Where(m => m.Value > 0).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(measurements.Select(m => m.Tags["event"]), Is.EqualTo(new[] { "backup_uploaded", "backup_uploaded" }));
            Assert.That(measurements.Select(m => m.Tags["bot"]), Is.All.EqualTo(BotName));
        }
    }

    private string WriteArchive(string name, string content)
    {
        var path = _directory.GetPath(BotName, name);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>
    /// Makes the upload of <paramref name="backupName"/> wait until the returned source is completed.
    /// </summary>
    private TaskCompletionSource BlockUpload(string backupName, out Task uploadStarted)
    {
        var path = _directory.GetPath(BotName, backupName);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _remoteStore.Upload(BotName, path, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            started.TrySetResult();
            await release.Task;
        });
        uploadStarted = started.Task;
        return release;
    }

    private async Task QueueAndWaitAsync(string backupName)
    {
        _worker.QueueArchive(BotName, backupName);
        await WaitForFinishedAsync(1);
    }

    private Task WaitForFinishedAsync(int count) =>
        WaitUntilAsync(() => _finished.Count >= count, $"{count} copy attempts finish");

    /// <summary>
    /// How many times the worker has read the remote store's setup. It does so once per request, just before it asks
    /// for the archive's gate.
    /// </summary>
    private int SetupReads() =>
        _remoteStore.ReceivedCalls().Count(call => call.GetMethodInfo().Name == $"get_{nameof(IRemoteBackupStore.Setup)}");

    /// <summary>
    /// Polls <paramref name="condition"/> until it is true, failing the test after <see cref="WaitLimit"/>.
    /// </summary>
    private static async Task WaitUntilAsync(Func<bool> condition, string description)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Timed out waiting until {description}.");
            }

            await Task.Delay(10);
        }
    }

    private IEnumerable<object?> RecordedEvents() =>
        _events.GetMeasurementSnapshot().Where(m => m.Value > 0).Select(m => m.Tags["event"]);
}
