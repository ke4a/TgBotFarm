using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using NSubstitute;
using TestBot.Services;

namespace TestBot.UnitTests.Services;

[TestFixture]
public class TestBotMarkupServiceTests
{
    [Test]
    public void GenerateClearChatDataMarkup_ReturnsYesNoAndBackButtons()
    {
        var localizationService = Substitute.For<ILocalizationService>();
        localizationService.GetLocalizedString(Constants.Name, "Yes", "en").Returns("Yes");
        localizationService.GetLocalizedString(Constants.Name, "No", "en").Returns("No");
        localizationService.GetLocalizedString(Constants.Name, "ConfigBackButton", "en").Returns("Back");
        var service = new TestBotMarkupService(new BotIdentity(Constants.Name), localizationService);

        var result = service.GenerateClearChatDataMarkup("en");
        var rows = result.InlineKeyboard.Select(row => row.ToList()).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(rows[0], Has.Count.EqualTo(2));
            Assert.That(rows[0][0].Text, Is.EqualTo("Yes"));
            Assert.That(rows[0][0].CallbackData, Is.EqualTo($"{Constants.Callbacks.ChatDataClear}:yes"));
            Assert.That(rows[0][1].Text, Is.EqualTo("No"));
            Assert.That(rows[0][1].CallbackData, Is.EqualTo(BotFarm.Core.Constants.Callbacks.Config));
            Assert.That(rows[1], Has.Count.EqualTo(1));
            Assert.That(rows[1][0].Text, Is.EqualTo("Back"));
            Assert.That(rows[1][0].CallbackData, Is.EqualTo(BotFarm.Core.Constants.Callbacks.Config));
        }
    }

    [Test]
    public void Name_IsTheInjectedIdentitysName()
    {
        var service = new TestBotMarkupService(new BotIdentity("OtherBot"), Substitute.For<ILocalizationService>());

        Assert.That(service.Name, Is.EqualTo("OtherBot"));
    }
}
