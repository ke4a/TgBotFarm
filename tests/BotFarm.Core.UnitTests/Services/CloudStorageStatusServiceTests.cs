using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using FluentResults;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class CloudStorageStatusServiceTests
{
    private static readonly DateTime SuccessAt = new(2026, 11, 28, 5, 0, 0, DateTimeKind.Utc);

    private ICloudCopyStatusStore _statusStore = null!;
    private ICloudBackupStore _cloudStore = null!;
    private FakeLogger<CloudStorageStatusService> _logger = null!;
    private CloudStorageStatusService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _statusStore = Substitute.For<ICloudCopyStatusStore>();
        _cloudStore = Substitute.For<ICloudBackupStore>();
        _cloudStore.Setup.Returns(new CloudStorageSetup
        {
            IsConfigured = true,
            Target = "botfarm@sftp.example.com:2222/upload/botfarm"
        });
        _logger = new FakeLogger<CloudStorageStatusService>();
        _service = new CloudStorageStatusService(_statusStore, _cloudStore, _logger);
    }

    [Test]
    public async Task GetView_WhenSetUp_ShowsTheTarget()
    {
        var view = await _service.GetView();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(view.Availability, Is.EqualTo(CloudStorageAvailability.Configured));
            Assert.That(view.MissingSetting, Is.Null);
            Assert.That(view.Target, Is.EqualTo("botfarm@sftp.example.com:2222/upload/botfarm"));
        }
    }

    [Test]
    public async Task GetView_WhenNotSetUp_IsNotConfiguredAndNamesTheMissingSetting()
    {
        _cloudStore.Setup.Returns(new CloudStorageSetup { MissingSetting = "Sftp:HostKeyFingerprint" });

        var view = await _service.GetView();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(view.Availability, Is.EqualTo(CloudStorageAvailability.NotConfigured));
            Assert.That(view.MissingSetting, Is.EqualTo("Sftp:HostKeyFingerprint"));
            Assert.That(view.Target, Is.Null);
        }
    }

    [Test]
    public async Task GetView_WithNoStoredOutcome_HasNoTimes()
    {
        var view = await _service.GetView();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(view.LastSuccessAt, Is.Null);
            Assert.That(view.LastFailure, Is.Null);
        }
    }

    [Test]
    public async Task GetView_WhenTheNewestFailureIsLaterThanTheLastSuccess_ShowsIt()
    {
        _statusStore.GetAsync(Arg.Any<CancellationToken>()).Returns(new CloudCopyStatus
        {
            LastSuccessAt = SuccessAt,
            FailedCopies = new Dictionary<string, IReadOnlyList<BackupCopyFailure>>
            {
                ["TestBot"] = [Failure("20261127050000.zip", BackupOperationFailure.Network, SuccessAt.AddHours(-1))],
                ["OtherBot"] = [Failure("20261128050000.zip", BackupOperationFailure.HostKeyMismatch, SuccessAt.AddHours(1))]
            }
        });

        var view = await _service.GetView();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(view.LastSuccessAt, Is.EqualTo(SuccessAt));
            Assert.That(view.LastFailure, Is.EqualTo(new LastCopyFailure
            {
                At = SuccessAt.AddHours(1),
                BotName = "OtherBot",
                BackupName = "20261128050000.zip",
                Reason = BackupOperationFailure.HostKeyMismatch
            }));
        }
    }

    [Test]
    public async Task GetView_WhenTheLastSuccessIsNewerThanEveryFailure_ShowsNoFailure()
    {
        _statusStore.GetAsync(Arg.Any<CancellationToken>()).Returns(new CloudCopyStatus
        {
            LastSuccessAt = SuccessAt,
            FailedCopies = new Dictionary<string, IReadOnlyList<BackupCopyFailure>>
            {
                ["TestBot"] = [Failure("20261127050000.zip", BackupOperationFailure.Network, SuccessAt.AddHours(-1))]
            }
        });

        var view = await _service.GetView();

        Assert.That(view.LastFailure, Is.Null);
    }

    [Test]
    public async Task GetView_WhenTheStatusCannotBeRead_Throws()
    {
        _statusStore.GetAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new PersistenceException("down"));

        await Assert.ThrowsAsync<PersistenceException>(() => _service.GetView());
    }

    [Test]
    public async Task CheckConnection_WhenTheStoreCanBeWritten_SucceedsAndLogsTheTargetAndAdministrator()
    {
        var result = await _service.CheckConnection("admin");

        Assert.That(result.IsSuccess, Is.True);
        await _cloudStore.Received(1).CheckAccess(Arg.Any<CancellationToken>());
        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(entry.Message, Does.Contain("admin").And.Contain("botfarm@sftp.example.com:2222/upload/botfarm"));
        }
    }

    [TestCase(BackupOperationFailure.AccessRejected)]
    [TestCase(BackupOperationFailure.HostKeyMismatch)]
    [TestCase(BackupOperationFailure.PrivateKeyUnreadable)]
    [TestCase(BackupOperationFailure.Network)]
    public async Task CheckConnection_WhenTheCheckFails_ReturnsTheReasonAndLogsTheException(BackupOperationFailure reason)
    {
        var exception = new CloudStorageException(reason);
        _cloudStore.CheckAccess(Arg.Any<CancellationToken>()).ThrowsAsync(exception);

        var result = await _service.CheckConnection("admin");

        var entry = _logger.Collector.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Errors.OfType<ReasonError<BackupOperationFailure>>().Single().Reason, Is.EqualTo(reason));
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(entry.Exception, Is.SameAs(exception));
            Assert.That(entry.Message, Does.Contain("admin").And.Contain(reason.ToEnglishText()));
        }
    }

    [Test]
    public async Task CheckConnection_WhenTheCheckThrowsAnythingElse_FailsAsUnexpected()
    {
        _cloudStore.CheckAccess(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("boom"));

        var result = await _service.CheckConnection("admin");

        Assert.That(result.Errors.OfType<ReasonError<BackupOperationFailure>>().Single().Reason,
            Is.EqualTo(BackupOperationFailure.Unexpected));
    }

    [Test]
    public async Task CheckConnection_WhenNotSetUp_FailsWithoutContactingTheStore()
    {
        _cloudStore.Setup.Returns(new CloudStorageSetup { MissingSetting = "Sftp:Host" });

        var result = await _service.CheckConnection("admin");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsFailed, Is.True);
            Assert.That(result.Errors.OfType<ReasonError<BackupOperationFailure>>(), Is.Empty);
        }

        await _cloudStore.DidNotReceiveWithAnyArgs().CheckAccess(default);
    }

    private static BackupCopyFailure Failure(string name, BackupOperationFailure reason, DateTime at) =>
        new() { BackupName = name, Reason = reason, At = at };
}
