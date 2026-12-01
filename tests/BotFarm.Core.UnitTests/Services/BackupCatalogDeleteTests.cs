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
public class BackupCatalogDeleteTests
{
    private const string BotName = "TestBot";
    private const string BackupName = "20261128050000.zip";
    private const string UserName = "admin";

    private ILocalBackupHelperService _local = null!;
    private ICloudBackupStore _cloudStore = null!;
    private ICloudCopyStatusStore _statusStore = null!;
    private IBackupCopyQueue _copyQueue = null!;
    private BackupOperationGate _gate = null!;
    private FakeLogger<BackupCatalog> _logger = null!;
    private BackupCatalog _catalog = null!;

    [SetUp]
    public void SetUp()
    {
        _local = Substitute.For<ILocalBackupHelperService>();
        _local.RemoveBackup(BackupName, BotName).Returns(Result.Ok());
        _cloudStore = Substitute.For<ICloudBackupStore>();
        _statusStore = Substitute.For<ICloudCopyStatusStore>();
        _copyQueue = Substitute.For<IBackupCopyQueue>();
        _gate = new BackupOperationGate();
        _logger = new FakeLogger<BackupCatalog>();
        var checksum = new ArchiveChecksum();

        _catalog = new BackupCatalog(
            _local,
            _cloudStore,
            _statusStore,
            _copyQueue,
            checksum,
            new BackupRetention(new ConfigurationBuilder().Build(), Substitute.For<ILogger<BackupRetention>>()),
            _gate,
            new CloudArchiveDownloader(
                _local,
                _cloudStore,
                Substitute.For<IDiskSpace>(),
                checksum,
                new FakeLogger<CloudArchiveDownloader>()),
            new ManualTimeProvider(),
            _logger);
    }

    [Test]
    public async Task Delete_FromBothPlaces_DeletesEachAndReportsBothDeleted()
    {
        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Server | BackupLocations.Cloud, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.Deleted,
            Cloud = BackupDeleteOutcome.Deleted
        }));
        await _local.Received(1).RemoveBackup(BackupName, BotName);
        await _cloudStore.Received(1).Delete(BotName, BackupName, Arg.Any<CancellationToken>());
        await ReceivedFailureRemovalOnce();
    }

    [TestCase(BackupOperationFailure.Network)]
    [TestCase(BackupOperationFailure.AccessRejected)]
    [TestCase(BackupOperationFailure.Unexpected)]
    public async Task Delete_WhenTheCloudDeleteFails_StillDeletesTheServerArchiveAndReportsTheCloudReason(
        BackupOperationFailure reason)
    {
        _cloudStore.Delete(BotName, BackupName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new CloudStorageException(reason));

        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Server | BackupLocations.Cloud, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.Deleted,
            Cloud = BackupDeleteOutcome.Failed,
            CloudFailure = reason
        }));
        await _local.Received(1).RemoveBackup(BackupName, BotName);
        await ReceivedFailureRemovalOnce();
    }

    [Test]
    public async Task Delete_WhenTheServerDeleteFails_StillDeletesTheCloudCopyAndReportsTheServerFailure()
    {
        _local.RemoveBackup(BackupName, BotName).Returns(Result.Fail(
            new ReasonError<BackupOperationFailure>(BackupOperationFailure.Unexpected, "Access denied")));

        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Server | BackupLocations.Cloud, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.Failed,
            ServerFailure = BackupOperationFailure.Unexpected,
            Cloud = BackupDeleteOutcome.Deleted
        }));
        await _cloudStore.Received(1).Delete(BotName, BackupName, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Delete_WhenTheServerDeleteFailsWithoutAReason_ReportsItAsUnexpected()
    {
        _local.RemoveBackup(BackupName, BotName).Returns(Result.Fail("Something broke"));

        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Server, UserName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Server, Is.EqualTo(BackupDeleteOutcome.Failed));
            Assert.That(result.ServerFailure, Is.EqualTo(BackupOperationFailure.Unexpected));
        }
    }

    [Test]
    public async Task Delete_FromTheServerOnly_ReportsTheCloudAsNotRequestedAndLeavesTheCopy()
    {
        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Server, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.Deleted,
            Cloud = BackupDeleteOutcome.NotRequested
        }));
        await _cloudStore.DidNotReceiveWithAnyArgs().Delete(default!, default!, default);
        await ReceivedFailureRemovalOnce();
    }

    [Test]
    public async Task Delete_FromTheCloudOnly_ReportsTheServerAsNotRequestedAndQueuesNoCopy()
    {
        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Cloud, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.NotRequested,
            Cloud = BackupDeleteOutcome.Deleted
        }));
        await _local.DidNotReceiveWithAnyArgs().RemoveBackup(default!, default!);
        _copyQueue.DidNotReceiveWithAnyArgs().QueueArchive(default!, default!);
    }

    [Test]
    public async Task Delete_WithNoPlace_DeletesNothing()
    {
        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.None, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult()));
        await _local.DidNotReceiveWithAnyArgs().RemoveBackup(default!, default!);
        await _cloudStore.DidNotReceiveWithAnyArgs().Delete(default!, default!, default);
        await _statusStore.DidNotReceiveWithAnyArgs().RemoveFailuresAsync(default!, default!, default);
    }

    [Test]
    public async Task Delete_WhenNeitherPlaceHasTheBackup_ReportsBothNotFound()
    {
        _local.RemoveBackup(BackupName, BotName).Returns(Result.Fail(
            new ReasonError<BackupOperationFailure>(BackupOperationFailure.NotFound, "Not found")));
        _cloudStore.Delete(BotName, BackupName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new CloudStorageException(BackupOperationFailure.NotFound));

        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Server | BackupLocations.Cloud, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.NotFound,
            Cloud = BackupDeleteOutcome.NotFound
        }));
        await ReceivedFailureRemovalOnce();
    }

    [Test]
    public async Task Delete_WhileAnotherActionHoldsTheBackup_ReportsEachRequestedPlaceAsBusyWithoutDeleting()
    {
        using var hold = _gate.TryAcquire(BotName, BackupName);

        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Server | BackupLocations.Cloud, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.Failed,
            ServerFailure = BackupOperationFailure.Busy,
            Cloud = BackupDeleteOutcome.Failed,
            CloudFailure = BackupOperationFailure.Busy
        }));
        await _local.DidNotReceiveWithAnyArgs().RemoveBackup(default!, default!);
        await _cloudStore.DidNotReceiveWithAnyArgs().Delete(default!, default!, default);
        await _statusStore.DidNotReceiveWithAnyArgs().RemoveFailuresAsync(default!, default!, default);
    }

    [Test]
    public async Task Delete_WhileAnotherActionHoldsTheBackup_ReportsAPlaceNotRequestedAsNotRequested()
    {
        using var hold = _gate.TryAcquire(BotName, BackupName);

        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Cloud, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.NotRequested,
            Cloud = BackupDeleteOutcome.Failed,
            CloudFailure = BackupOperationFailure.Busy
        }));
    }

    [Test]
    public async Task Delete_ReleasesTheBackupWhenItEnds()
    {
        await _catalog.Delete(BotName, BackupName, BackupLocations.Server, UserName);

        using var hold = _gate.TryAcquire(BotName, BackupName);
        Assert.That(hold, Is.Not.Null);
    }

    [Test]
    public async Task Delete_HoldsTheBackupWhileDeleting()
    {
        IDisposable? concurrentHold = null;
        _cloudStore.Delete(BotName, BackupName, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            concurrentHold = _gate.TryAcquire(BotName, BackupName);
            return Task.CompletedTask;
        });

        await _catalog.Delete(BotName, BackupName, BackupLocations.Cloud, UserName);

        Assert.That(concurrentHold, Is.Null);
    }

    [Test]
    public async Task Delete_FromTheCloud_RemovesTheArchivesStoredFailure()
    {
        await _catalog.Delete(BotName, BackupName, BackupLocations.Cloud, UserName);

        await ReceivedFailureRemovalOnce();
    }

    [Test]
    public async Task Delete_WhenTheCloudCopyIsAlreadyGone_RemovesTheArchivesStoredFailure()
    {
        _cloudStore.Delete(BotName, BackupName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new CloudStorageException(BackupOperationFailure.NotFound));

        await _catalog.Delete(BotName, BackupName, BackupLocations.Cloud, UserName);

        await ReceivedFailureRemovalOnce();
    }

    [Test]
    public async Task Delete_WhenTheStoredFailureCannotBeRemoved_StillReportsTheCopyDeletedAndLogsTheError()
    {
        var error = new PersistenceException("The store is down.");
        _statusStore.RemoveFailuresAsync(BotName, Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(error);

        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Cloud, UserName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Cloud, Is.EqualTo(BackupDeleteOutcome.Deleted));
            Assert.That(_logger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Error).Exception,
                Is.SameAs(error));
        }
    }

    [Test]
    public async Task Delete_LogsEachDeleteWithThePlaceAndTheAdministrator()
    {
        await _catalog.Delete(BotName, BackupName, BackupLocations.Server | BackupLocations.Cloud, UserName);

        var deletes = _logger.Collector.GetSnapshot()
            .Where(entry => entry.Level == LogLevel.Information)
            .ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(deletes, Has.Count.EqualTo(2));
            Assert.That(deletes.Select(entry => entry.StructuredState!.Single(pair => pair.Key == "Place").Value),
                Is.EquivalentTo(new[] { nameof(BackupLocations.Server), nameof(BackupLocations.Cloud) }));
            Assert.That(deletes.Select(entry => entry.Message),
                Has.All.Contains(BotName).And.All.Contains(BackupName).And.All.Contains(UserName));
        }
    }

    [Test]
    public async Task Delete_WhenTheCloudDeleteFails_LogsTheExceptionWithThePlaceAndTheAdministrator()
    {
        var error = new CloudStorageException(BackupOperationFailure.Network);
        _cloudStore.Delete(BotName, BackupName, Arg.Any<CancellationToken>()).ThrowsAsync(error);

        await _catalog.Delete(BotName, BackupName, BackupLocations.Cloud, UserName);

        var warning = _logger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Warning);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(warning.Exception, Is.SameAs(error));
            Assert.That(warning.StructuredState!.Single(pair => pair.Key == "Place").Value,
                Is.EqualTo(nameof(BackupLocations.Cloud)));
            Assert.That(warning.Message, Does.Contain(UserName).And.Contain(BackupName));
        }
    }

    [Test]
    public async Task Delete_WhileBusy_LogsTheRejectionWithTheAdministrator()
    {
        using var hold = _gate.TryAcquire(BotName, BackupName);

        await _catalog.Delete(BotName, BackupName, BackupLocations.Server, UserName);

        var warning = _logger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Warning);
        Assert.That(warning.Message, Does.Contain(UserName).And.Contain(BackupName));
    }

    [Test]
    public async Task Delete_ACopyFailedBackupFromTheServerOnly_RemovesTheArchivesStoredFailure()
    {
        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Server, UserName);

        Assert.That(result.Server, Is.EqualTo(BackupDeleteOutcome.Deleted));
        await _cloudStore.DidNotReceiveWithAnyArgs().Delete(default!, default!, default);
        await ReceivedFailureRemovalOnce();
    }

    [Test]
    public async Task Delete_WhenNoRequestedPlaceIsCleared_KeepsTheArchivesStoredFailure()
    {
        _local.RemoveBackup(BackupName, BotName).Returns(Result.Fail(
            new ReasonError<BackupOperationFailure>(BackupOperationFailure.Unexpected, "Access denied")));
        _cloudStore.Delete(BotName, BackupName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new CloudStorageException(BackupOperationFailure.Network));

        await _catalog.Delete(BotName, BackupName, BackupLocations.Server | BackupLocations.Cloud, UserName);

        await _statusStore.DidNotReceiveWithAnyArgs().RemoveFailuresAsync(default!, default!, default);
    }

    private async Task ReceivedFailureRemovalOnce()
    {
        await _statusStore.ReceivedWithAnyArgs(1).RemoveFailuresAsync(default!, default!, default);
        await _statusStore.Received(1).RemoveFailuresAsync(
            BotName,
            Arg.Is<IEnumerable<string>>(names => names.SequenceEqual(new[] { BackupName })),
            Arg.Any<CancellationToken>());
    }
}
