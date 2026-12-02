using BotFarm.Core.Models;
using BotFarm.Shared.Components;
using BotFarm.TestKit;
using FluentResults;
using Microsoft.Extensions.Localization;

namespace BotFarm.Shared.UnitTests.Components;

[TestFixture]
public class DashboardComponentBaseTests : AdminUiTestFixture
{
    private class TestDashboardComponent : DashboardComponentBase
    {
        protected override IStringLocalizer Localizer { get; } =
            AdminLocalizationTestExtensions.CreateAdminLocalizer<DashboardComponentBase>();

        public string InvokeGetFailureMessage(ResultBase result, string keyPrefix, string fallback)
            => GetFailureMessage<BackupOperationFailure>(result, keyPrefix, fallback);
    }

    [Test]
    public void GetFailureMessage_WithAReason_ReturnsTheComponentsTranslationOfIt()
    {
        using var _ = new CultureScope("ru-RU");
        var result = Result.Fail(new ReasonError<BackupOperationFailure>(BackupOperationFailure.Busy, "[Service] Busy."));
        var component = new TestDashboardComponent();

        var message = component.InvokeGetFailureMessage(result, "BackupFailure", "Failure fallback");

        Assert.That(
            message,
            Is.EqualTo(AdminLocalizationTestExtensions.CreateAdminLocalizer<DashboardComponentBase>()["BackupFailure.Busy"].Value));
    }

    [Test]
    public void GetFailureMessage_WithoutAReason_ReturnsTheFallback()
    {
        var component = new TestDashboardComponent();

        var message = component.InvokeGetFailureMessage(Result.Fail("[Service] Raw."), "BackupFailure", "Failure fallback");

        Assert.That(message, Is.EqualTo("Failure fallback"));
    }
}
