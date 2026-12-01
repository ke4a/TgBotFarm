using BotFarm.Core.Models;
using BotFarm.Shared.Utilities;
using BotFarm.TestKit;
using FluentResults;
using Microsoft.Extensions.Localization;

namespace BotFarm.Shared.UnitTests.Utilities;

[TestFixture]
public class FailureMessagesTests : AdminUiTestFixture
{
    private const string Fallback = "Generic failure";
    private const string RawMessage = "[SomeService] Raw English log text.";

    private static readonly IStringLocalizer<SharedResources> L =
        AdminLocalizationTestExtensions.CreateAdminLocalizer<SharedResources>();

    private static readonly string[] Cultures = ["en-US", "ru-RU", "uk-UA"];

    private static IEnumerable<TestCaseData> EveryReasonInEveryCulture() =>
        from culture in Cultures
        from reason in Enum.GetValues<BackupOperationFailure>()
        select new TestCaseData(culture, reason);

    private static IEnumerable<TestCaseData> EveryReasonInEveryTranslation() =>
        from culture in Cultures.Where(culture => culture != "en-US")
        from reason in Enum.GetValues<BackupOperationFailure>()
        select new TestCaseData(culture, reason);

    [TestCaseSource(nameof(EveryReasonInEveryCulture))]
    public void GetFailureMessage_ForEveryBackupReason_ReturnsItsTranslatedText(string culture, BackupOperationFailure reason)
    {
        using var _ = new CultureScope(culture);
        var result = Result.Fail(new ReasonError<BackupOperationFailure>(reason, RawMessage));

        var message = L.GetFailureMessage<BackupOperationFailure>(result, "BackupFailure", Fallback);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(L[$"BackupFailure.{reason}"].ResourceNotFound, Is.False);
            Assert.That(message, Is.EqualTo(L[$"BackupFailure.{reason}"].Value));
            Assert.That(message, Is.Not.EqualTo(Fallback));
            Assert.That(message, Does.Not.Contain(RawMessage));
        }
    }

    [TestCaseSource(nameof(EveryReasonInEveryTranslation))]
    public void BackupReasonTexts_AreTranslatedFromEnglish(string culture, BackupOperationFailure reason)
    {
        string english;
        using (new CultureScope("en-US"))
        {
            english = L[$"BackupFailure.{reason}"];
        }

        using var _ = new CultureScope(culture);

        Assert.That(L[$"BackupFailure.{reason}"].Value, Is.Not.EqualTo(english));
    }

    [Test]
    public void GetFailureMessage_WithoutAReasonError_ReturnsTheFallbackAndNotTheMessage()
    {
        var message = L.GetFailureMessage<BackupOperationFailure>(Result.Fail(RawMessage), "BackupFailure", Fallback);

        Assert.That(message, Is.EqualTo(Fallback));
    }

    [Test]
    public void GetFailureMessage_WithAReasonOfAnotherEnum_ReturnsTheFallback()
    {
        var result = Result.Fail(new ReasonError<DayOfWeek>(DayOfWeek.Monday, RawMessage));

        var message = L.GetFailureMessage<BackupOperationFailure>(result, "BackupFailure", Fallback);

        Assert.That(message, Is.EqualTo(Fallback));
    }

    [Test]
    public void GetFailureMessage_WhenTheReasonHasNoText_ReturnsTheFallback()
    {
        var result = Result.Fail(new ReasonError<BackupOperationFailure>(BackupOperationFailure.Busy, RawMessage));

        var message = L.GetFailureMessage<BackupOperationFailure>(result, "NoSuchPrefix", Fallback);

        Assert.That(message, Is.EqualTo(Fallback));
    }

    [Test]
    public void GetFailureMessage_WithSeveralErrors_UsesTheFirstReasonError()
    {
        using var _ = new CultureScope("en-US");
        var result = Result.Fail(RawMessage)
            .WithError(new ReasonError<BackupOperationFailure>(BackupOperationFailure.NotFound, RawMessage))
            .WithError(new ReasonError<BackupOperationFailure>(BackupOperationFailure.Busy, RawMessage));

        var message = L.GetFailureMessage<BackupOperationFailure>(result, "BackupFailure", Fallback);

        Assert.That(message, Is.EqualTo(L["BackupFailure.NotFound"].Value));
    }
}
