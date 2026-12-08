using BotFarm.Core.Models;
using BotFarm.Shared.Utilities;
using BotFarm.TestKit;
using Microsoft.Extensions.Localization;

namespace BotFarm.Shared.UnitTests.Utilities;

[TestFixture]
public class BotProfileFailureTextTests : AdminUiTestFixture
{
    private static readonly IStringLocalizer<SharedResources> L =
        AdminLocalizationTestExtensions.CreateAdminLocalizer<SharedResources>();

    private static readonly string[] Translations = ["ru-RU", "uk-UA"];

    private static BotProfileFailure RateLimited(TimeSpan? wait) => new(BotProfileFailureKind.RateLimited, 429, wait);

    private static IEnumerable<TestCaseData> EveryKindInEveryTranslation() =>
        from culture in Translations
        from failure in new[]
        {
            RateLimited(null),
            RateLimited(TimeSpan.FromMinutes(5)),
            RateLimited(TimeSpan.FromHours(2)),
            RateLimited(TimeSpan.FromMinutes(125)),
            new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null),
            new BotProfileFailure(BotProfileFailureKind.Unreachable, null, null)
        }
        select new TestCaseData(culture, failure);

    [Test]
    public void RateLimitedWithoutAWait_SaysChangedTooOften()
    {
        Assert.That(L.FailureText(RateLimited(null)), Is.EqualTo("Changed too often. Try again later."));
    }

    [TestCase(1, "1 min")]
    [TestCase(60, "1 min")]
    [TestCase(61, "2 min")]
    [TestCase(59 * 60, "59 min")]
    [TestCase(3600, "1 h")]
    [TestCase(3601, "1 h 1 min")]
    [TestCase(2 * 3600 + 5 * 60, "2 h 5 min")]
    [TestCase(30 * 3600, "30 h")]
    public void RateLimitedWithAWait_NamesItAsHoursAndMinutesRoundedUp(int seconds, string wait)
    {
        var text = L.FailureText(RateLimited(TimeSpan.FromSeconds(seconds)));

        Assert.That(text, Is.EqualTo($"Changed too often. Try again in {wait}."));
    }

    [Test]
    public void RateLimitedWithAZeroWait_NamesNoWait()
    {
        Assert.That(L.FailureText(RateLimited(TimeSpan.Zero)), Is.EqualTo("Changed too often. Try again later."));
    }

    [TestCase(400)]
    [TestCase(403)]
    public void RefusedByTelegram_NamesTheErrorCode(int errorCode)
    {
        var text = L.FailureText(new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, errorCode, null));

        Assert.That(text, Is.EqualTo($"Refused by Telegram (error {errorCode})."));
    }

    [TestCase(BotProfileFailureKind.Unreachable)]
    [TestCase(BotProfileFailureKind.TimedOut)]
    public void UnreachableAndTimedOut_SayTelegramCouldNotBeReached(BotProfileFailureKind kind)
    {
        Assert.That(L.FailureText(new BotProfileFailure(kind, null, null)), Is.EqualTo("Telegram could not be reached."));
    }

    [TestCaseSource(nameof(EveryKindInEveryTranslation))]
    public void EveryMessage_IsTranslatedFromEnglish(string culture, BotProfileFailure failure)
    {
        var english = L.FailureText(failure);

        using var _ = new CultureScope(culture);
        var translated = L.FailureText(failure);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(translated, Is.Not.EqualTo(english));
            Assert.That(translated, Does.Not.Contain("BotProfile.Failure"));
            if (failure.ErrorCode is { } errorCode && failure.Kind == BotProfileFailureKind.RefusedByTelegram)
            {
                Assert.That(translated, Does.Contain(errorCode.ToString()));
            }
        }
    }
}
