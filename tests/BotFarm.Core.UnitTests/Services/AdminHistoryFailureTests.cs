using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using MongoDB.Driver;
using Telegram.Bot.Exceptions;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class AdminHistoryFailureTests
{
    private static IEnumerable<TestCaseData> Refusals()
    {
        yield return new TestCaseData(new BotControlBusyException("TestBot")).SetArgDisplayNames("bot busy");
        yield return new TestCaseData(new BotNotConfiguredException("TestBot")).SetArgDisplayNames("not configured");
        yield return new TestCaseData(new BackupException(BackupOperationFailure.Busy)).SetArgDisplayNames("backup busy");
    }

    private static IEnumerable<TestCaseData> Failures()
    {
        yield return Case("refused by Telegram", new ApiRequestException("Forbidden", 403),
            AdminActions.Reasons.RefusedByTelegram);
        yield return Case("Telegram request", new RequestException("No answer"), AdminActions.Reasons.Unreachable);
        yield return Case("Telegram request timeout",
            new RequestException("Request timed out", new TimeoutException()), AdminActions.Reasons.Unreachable);
        yield return Case("HTTP request", new HttpRequestException("No route"), AdminActions.Reasons.Unreachable);
        yield return Case("persistence", new PersistenceException("Could not store."),
            AdminActions.Reasons.StoreUnavailable);
        yield return Case("MongoDB",
            new MongoConnectionException(MongoErrorFactory.CreateConnectionId(), "down"),
            AdminActions.Reasons.StoreUnavailable);
        yield return Case("timeout", new TimeoutException(), AdminActions.Reasons.StoreUnavailable);
        yield return Case("wrapped persistence",
            new InvalidOperationException("Failed.", new PersistenceException("Could not store.")),
            AdminActions.Reasons.StoreUnavailable);
        yield return Case("wrapped MongoDB",
            new InvalidOperationException("Failed.", new MongoException("down")),
            AdminActions.Reasons.StoreUnavailable);
        yield return Case("wrapped timeout",
            new InvalidOperationException("Failed.", new TimeoutException()),
            AdminActions.Reasons.StoreUnavailable);
        yield return Case("anything else", new InvalidOperationException("Failed."), AdminActions.Reasons.Unexpected);
    }

    [TestCaseSource(nameof(Refusals))]
    public void From_ARefusedAction_ReturnsNull(Exception exception)
    {
        Assert.That(AdminHistoryFailure.From(exception), Is.Null);
    }

    [TestCaseSource(nameof(Failures))]
    public void From_AFailedAction_ReturnsItsReason(Exception exception, string reason)
    {
        Assert.That(AdminHistoryFailure.From(exception), Is.EqualTo(reason));
    }

    private static IEnumerable<BackupOperationFailure> BackupFailures() =>
        Enum.GetValues<BackupOperationFailure>().Where(failure => failure != BackupOperationFailure.Busy);

    [TestCaseSource(nameof(BackupFailures))]
    public void From_ABackupFailureOtherThanBusy_ReturnsTheFailureName(BackupOperationFailure failure)
    {
        Assert.That(
            AdminHistoryFailure.From(new BackupException(failure, new TimeoutException())),
            Is.EqualTo(failure.ToString()));
    }

    private static TestCaseData Case(string name, Exception exception, string reason) =>
        new TestCaseData(exception, reason).SetArgDisplayNames(name);
}
