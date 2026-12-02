using BotFarm.Core.Models;
using BotFarm.Core.Services;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class BackupOperationGateTests
{
    private const string BotName = "TestBot";
    private const string BackupName = "20261128050000.zip";

    private BackupOperationGate _gate = null!;

    [SetUp]
    public void SetUp() => _gate = new BackupOperationGate();

    [Test]
    public void TryAcquire_WhileTheSameBackupIsHeld_Fails()
    {
        using var first = _gate.TryAcquire(BotName, BackupName);

        var second = _gate.TryAcquire(BotName, BackupName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.Null);
        }
    }

    [Test]
    public async Task AcquireAsync_WhileTheSameBackupIsHeld_WaitsUntilItIsReleased()
    {
        var first = _gate.TryAcquire(BotName, BackupName)!;

        var waiting = _gate.AcquireAsync(BotName, BackupName, CancellationToken.None);
        await Task.Delay(50);
        Assert.That(waiting.IsCompleted, Is.False);

        first.Dispose();
        using var second = await waiting.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.That(_gate.TryAcquire(BotName, BackupName), Is.Null);
    }

    [Test]
    public async Task AcquireAsync_WhenCancelledWhileWaiting_ThrowsAndLeavesTheHolderInPlace()
    {
        using var first = _gate.TryAcquire(BotName, BackupName)!;
        using var cancellation = new CancellationTokenSource();

        var waiting = _gate.AcquireAsync(BotName, BackupName, cancellation.Token);
        await cancellation.CancelAsync();

        await Assert.CatchAsync<OperationCanceledException>(() => waiting);
        Assert.That(_gate.TryAcquire(BotName, BackupName), Is.Null);
    }

    [Test]
    public void TryAcquire_ForAnotherBackupOrBot_Succeeds()
    {
        using var held = _gate.TryAcquire(BotName, BackupName);

        using var otherBackup = _gate.TryAcquire(BotName, "20261127050000.zip");
        using var otherBot = _gate.TryAcquire("OtherBot", BackupName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(otherBackup, Is.Not.Null);
            Assert.That(otherBot, Is.Not.Null);
        }
    }

    [Test]
    public async Task AcquireAsync_ForAnotherBackup_DoesNotWait()
    {
        using var held = _gate.TryAcquire(BotName, BackupName);

        var other = _gate.AcquireAsync(BotName, "20261127050000.zip", CancellationToken.None);

        using var lease = await other.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(lease, Is.Not.Null);
    }

    [Test]
    public void TryAcquire_AfterRelease_Succeeds()
    {
        _gate.TryAcquire(BotName, BackupName)!.Dispose();

        using var again = _gate.TryAcquire(BotName, BackupName);

        Assert.That(again, Is.Not.Null);
    }

    [Test]
    public void Release_Twice_ReleasesOnce()
    {
        var first = _gate.TryAcquire(BotName, BackupName)!;
        first.Dispose();
        using var second = _gate.TryAcquire(BotName, BackupName)!;

        first.Dispose();

        Assert.That(_gate.TryAcquire(BotName, BackupName), Is.Null);
    }

    [Test]
    public void TryAcquire_ForABotNameInAnotherCase_Succeeds()
    {
        using var held = _gate.TryAcquire(BotName, BackupName);

        using var other = _gate.TryAcquire(BotName.ToUpperInvariant(), BackupName);

        Assert.That(other, Is.Not.Null);
    }

    [Test]
    public void TryHold_WhenFree_ReturnsAHoldThatReleasesTheLock()
    {
        var hold = _gate.TryHold(BotName, BackupName);

        Assert.That(hold.IsSuccess, Is.True);
        Assert.That(_gate.TryAcquire(BotName, BackupName), Is.Null);

        hold.Value.Dispose();
        using var again = _gate.TryAcquire(BotName, BackupName);
        Assert.That(again, Is.Not.Null);
    }

    [Test]
    public void TryHold_WhileTheSameBackupIsHeld_FailsWithBusy()
    {
        using var held = _gate.TryAcquire(BotName, BackupName);

        var hold = _gate.TryHold(BotName, BackupName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(hold.IsFailed, Is.True);
            Assert.That(hold.GetReason<BackupOperationFailure>(), Is.EqualTo(BackupOperationFailure.Busy));
        }
    }
}
