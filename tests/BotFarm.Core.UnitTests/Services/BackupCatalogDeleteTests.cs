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

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class BackupCatalogDeleteTests
{
    private const string BotName = "TestBot";
    private const string BackupName = "20261128050000.zip";
    private const string UserName = "admin";

    private ILocalBackupHelperService _local = null!;
    private IRemoteBackupStore _remoteStore = null!;
    private IRemoteCopyStatusStore _statusStore = null!;
    private IBackupCopyQueue _copyQueue = null!;
    private BackupOperationGate _gate = null!;
    private FakeLogger<BackupCatalog> _logger = null!;
    private BackupCatalog _catalog = null!;

    [SetUp]
    public void SetUp()
    {
        _local = Substitute.For<ILocalBackupHelperService>();
        _local.RemoveBackup(BackupName, BotName).Returns(Result.Ok());
        _remoteStore = Substitute.For<IRemoteBackupStore>();
        _statusStore = Substitute.For<IRemoteCopyStatusStore>();
        _copyQueue = Substitute.For<IBackupCopyQueue>();
        _gate = new BackupOperationGate();
        _logger = new FakeLogger<BackupCatalog>();

        _catalog = new BackupCatalogBuilder
        {
            LocalBackups = _local,
            RemoteStore = _remoteStore,
            StatusStore = _statusStore,
            CopyQueue = _copyQueue,
            Gate = _gate,
            Logger = _logger
        }.Build();
    }

    [Test]
    public async Task Delete_FromBothPlaces_DeletesEachAndReportsBothDeleted()
    {
        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Server | BackupLocations.Remote, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.Deleted,
            Remote = BackupDeleteOutcome.Deleted
        }));
        _local.Received(1).RemoveBackup(BackupName, BotName);
        await _remoteStore.Received(1).Delete(BotName, BackupName, Arg.Any<CancellationToken>());
        await ReceivedFailureRemovalOnce();
    }

    [TestCase(BackupOperationFailure.Network)]
    [TestCase(BackupOperationFailure.AccessRejected)]
    [TestCase(BackupOperationFailure.Unexpected)]
    public async Task Delete_WhenTheRemoteDeleteFails_StillDeletesTheServerArchiveAndReportsTheRemoteReason(
        BackupOperationFailure reason)
    {
        _remoteStore.Delete(BotName, BackupName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new RemoteStorageException(reason));

        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Server | BackupLocations.Remote, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.Deleted,
            Remote = BackupDeleteOutcome.Failed,
            RemoteFailure = reason
        }));
        _local.Received(1).RemoveBackup(BackupName, BotName);
        await ReceivedFailureRemovalOnce();
    }

    [Test]
    public async Task Delete_WhenTheServerDeleteFails_StillDeletesTheRemoteCopyAndReportsTheServerFailure()
    {
        _local.RemoveBackup(BackupName, BotName).Returns(Result.Fail(
            new ReasonError<BackupOperationFailure>(BackupOperationFailure.Unexpected, "Access denied")));

        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Server | BackupLocations.Remote, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.Failed,
            ServerFailure = BackupOperationFailure.Unexpected,
            Remote = BackupDeleteOutcome.Deleted
        }));
        await _remoteStore.Received(1).Delete(BotName, BackupName, Arg.Any<CancellationToken>());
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
    public async Task Delete_FromTheServerOnly_ReportsTheRemoteAsNotRequestedAndLeavesTheCopy()
    {
        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Server, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.Deleted,
            Remote = BackupDeleteOutcome.NotRequested
        }));
        await _remoteStore.DidNotReceiveWithAnyArgs().Delete(default!, default!, default);
        await ReceivedFailureRemovalOnce();
    }

    [Test]
    public async Task Delete_FromTheRemoteOnly_ReportsTheServerAsNotRequestedAndQueuesNoCopy()
    {
        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Remote, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.NotRequested,
            Remote = BackupDeleteOutcome.Deleted
        }));
        _local.DidNotReceiveWithAnyArgs().RemoveBackup(default!, default!);
        _copyQueue.DidNotReceiveWithAnyArgs().QueueArchive(default!, default!);
    }

    [Test]
    public async Task Delete_WithNoPlace_DeletesNothing()
    {
        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.None, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult()));
        _local.DidNotReceiveWithAnyArgs().RemoveBackup(default!, default!);
        await _remoteStore.DidNotReceiveWithAnyArgs().Delete(default!, default!, default);
        await _statusStore.DidNotReceiveWithAnyArgs().RemoveFailuresAsync(default!, default!, default);
    }

    [Test]
    public async Task Delete_WhenNeitherPlaceHasTheBackup_ReportsBothNotFound()
    {
        _local.RemoveBackup(BackupName, BotName).Returns(Result.Fail(
            new ReasonError<BackupOperationFailure>(BackupOperationFailure.NotFound, "Not found")));
        _remoteStore.Delete(BotName, BackupName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new RemoteStorageException(BackupOperationFailure.NotFound));

        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Server | BackupLocations.Remote, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.NotFound,
            Remote = BackupDeleteOutcome.NotFound
        }));
        await ReceivedFailureRemovalOnce();
    }

    [Test]
    public async Task Delete_WhileAnotherActionHoldsTheBackup_ReportsEachRequestedPlaceAsBusyWithoutDeleting()
    {
        using var hold = _gate.TryAcquire(BotName, BackupName);

        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Server | BackupLocations.Remote, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.Failed,
            ServerFailure = BackupOperationFailure.Busy,
            Remote = BackupDeleteOutcome.Failed,
            RemoteFailure = BackupOperationFailure.Busy
        }));
        _local.DidNotReceiveWithAnyArgs().RemoveBackup(default!, default!);
        await _remoteStore.DidNotReceiveWithAnyArgs().Delete(default!, default!, default);
        await _statusStore.DidNotReceiveWithAnyArgs().RemoveFailuresAsync(default!, default!, default);
    }

    [Test]
    public async Task Delete_WhileAnotherActionHoldsTheBackup_ReportsAPlaceNotRequestedAsNotRequested()
    {
        using var hold = _gate.TryAcquire(BotName, BackupName);

        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Remote, UserName);

        Assert.That(result, Is.EqualTo(new BackupDeleteResult
        {
            Server = BackupDeleteOutcome.NotRequested,
            Remote = BackupDeleteOutcome.Failed,
            RemoteFailure = BackupOperationFailure.Busy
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
        _remoteStore.Delete(BotName, BackupName, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            concurrentHold = _gate.TryAcquire(BotName, BackupName);
            return Task.CompletedTask;
        });

        await _catalog.Delete(BotName, BackupName, BackupLocations.Remote, UserName);

        Assert.That(concurrentHold, Is.Null);
    }

    [Test]
    public async Task Delete_FromTheRemote_RemovesTheArchivesStoredFailure()
    {
        await _catalog.Delete(BotName, BackupName, BackupLocations.Remote, UserName);

        await ReceivedFailureRemovalOnce();
    }

    [Test]
    public async Task Delete_WhenTheRemoteCopyIsAlreadyGone_RemovesTheArchivesStoredFailure()
    {
        _remoteStore.Delete(BotName, BackupName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new RemoteStorageException(BackupOperationFailure.NotFound));

        await _catalog.Delete(BotName, BackupName, BackupLocations.Remote, UserName);

        await ReceivedFailureRemovalOnce();
    }

    [Test]
    public async Task Delete_WhenTheStoredFailureCannotBeRemoved_StillReportsTheCopyDeletedAndLogsTheError()
    {
        var error = new PersistenceException("The store is down.");
        _statusStore.RemoveFailuresAsync(BotName, Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(error);

        var result = await _catalog.Delete(BotName, BackupName, BackupLocations.Remote, UserName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Remote, Is.EqualTo(BackupDeleteOutcome.Deleted));
            Assert.That(_logger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Error).Exception,
                Is.SameAs(error));
        }
    }

    [Test]
    public async Task Delete_LogsEachDeleteWithThePlaceAndTheAdministrator()
    {
        await _catalog.Delete(BotName, BackupName, BackupLocations.Server | BackupLocations.Remote, UserName);

        var deletes = _logger.Collector.GetSnapshot()
            .Where(entry => entry.Level == LogLevel.Information)
            .ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(deletes, Has.Count.EqualTo(2));
            Assert.That(deletes.Select(entry => entry.StructuredState!.Single(pair => pair.Key == "Place").Value),
                Is.EquivalentTo(new[] { nameof(BackupLocations.Server), nameof(BackupLocations.Remote) }));
            Assert.That(deletes.Select(entry => entry.Message),
                Has.All.Contains(BotName).And.All.Contains(BackupName).And.All.Contains(UserName));
        }
    }

    [Test]
    public async Task Delete_WhenTheRemoteDeleteFails_LogsTheExceptionWithThePlaceAndTheAdministrator()
    {
        var error = new RemoteStorageException(BackupOperationFailure.Network);
        _remoteStore.Delete(BotName, BackupName, Arg.Any<CancellationToken>()).ThrowsAsync(error);

        await _catalog.Delete(BotName, BackupName, BackupLocations.Remote, UserName);

        var warning = _logger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Warning);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(warning.Exception, Is.SameAs(error));
            Assert.That(warning.StructuredState!.Single(pair => pair.Key == "Place").Value,
                Is.EqualTo(nameof(BackupLocations.Remote)));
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
        await _remoteStore.DidNotReceiveWithAnyArgs().Delete(default!, default!, default);
        await ReceivedFailureRemovalOnce();
    }

    [Test]
    public async Task Delete_WhenNoRequestedPlaceIsCleared_KeepsTheArchivesStoredFailure()
    {
        _local.RemoveBackup(BackupName, BotName).Returns(Result.Fail(
            new ReasonError<BackupOperationFailure>(BackupOperationFailure.Unexpected, "Access denied")));
        _remoteStore.Delete(BotName, BackupName, Arg.Any<CancellationToken>())
            .ThrowsAsync(new RemoteStorageException(BackupOperationFailure.Network));

        await _catalog.Delete(BotName, BackupName, BackupLocations.Server | BackupLocations.Remote, UserName);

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
