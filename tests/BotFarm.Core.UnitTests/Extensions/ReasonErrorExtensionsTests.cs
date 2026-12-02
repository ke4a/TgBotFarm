using BotFarm.Core.Models;
using FluentResults;

namespace BotFarm.Core.UnitTests.Extensions;

[TestFixture]
public class ReasonErrorExtensionsTests
{
    [Test]
    public void ToFailure_ReturnsAnErrorWithTheReasonAndItsEnglishText()
    {
        var error = BackupOperationFailure.Busy.ToFailure();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error.Reason, Is.EqualTo(BackupOperationFailure.Busy));
            Assert.That(error.Message, Is.EqualTo(BackupOperationFailure.Busy.ToEnglishText()));
        }
    }

    [Test]
    public void GetReason_WithSeveralErrors_ReturnsTheFirstReason()
    {
        var result = Result.Fail("Plain error")
            .WithError(BackupOperationFailure.NotFound.ToFailure())
            .WithError(BackupOperationFailure.Busy.ToFailure());

        Assert.That(result.GetReason<BackupOperationFailure>(), Is.EqualTo(BackupOperationFailure.NotFound));
    }

    [Test]
    public void GetReason_WithoutAReasonOfThatType_ReturnsNull()
    {
        var result = Result.Fail(new ReasonError<DayOfWeek>(DayOfWeek.Monday, "Monday"));

        Assert.That(result.GetReason<BackupOperationFailure>(), Is.Null);
    }

    [Test]
    public void GetReason_OfASuccessfulResult_ReturnsNull()
    {
        Assert.That(Result.Ok().GetReason<BackupOperationFailure>(), Is.Null);
    }
}
