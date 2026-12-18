using BotFarm.Core.Abstractions;
using BotFarm.Core.Base;
using BotFarm.Core.Models;
using NSubstitute;
using Telegram.Bot.Types.ReplyMarkups;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class MarkupServiceTests
{
    private const string Spanish = "Espa\u00F1ol";
    private const string French = "Fran\u00E7ais";

    private static readonly IReadOnlyDictionary<string, bool> NoToggleStates = new Dictionary<string, bool>();

    private TestMarkupService _markupService = null!;
    private ILocalizationService _localizationService = null!;

    [SetUp]
    public void SetUp()
    {
        _localizationService = Substitute.For<ILocalizationService>();
        _markupService = new TestMarkupService(_localizationService);
    }

    [Test]
    public void GenerateLanguageMarkup_WithEvenNumberOfLanguages_ReturnsCorrectLayout()
    {
        // Arrange
        const string botName = "TestBot";
        var languages = new[] { "en", "es", "fr", "de" };
        _localizationService.GetAvailableLanguages(botName).Returns(languages);
        _localizationService.GetLocalizedString(botName, "Language", "en").Returns("English");
        _localizationService.GetLocalizedString(botName, "Language", "es").Returns(Spanish);
        _localizationService.GetLocalizedString(botName, "Language", "fr").Returns(French);
        _localizationService.GetLocalizedString(botName, "Language", "de").Returns("Deutsch");

        // Act
        var result = _markupService.GenerateLanguageMarkup("en");

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.Not.Null);
            Assert.That(result.InlineKeyboard.Count(), Is.EqualTo(3));
        }

        // First row
        var firstRow = result.InlineKeyboard?.FirstOrDefault()?.ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(firstRow, Is.Not.Null);
            Assert.That(firstRow, Has.Count.EqualTo(2));
            Assert.That(firstRow?[0].Text, Is.EqualTo("English"));
            Assert.That(firstRow?[0].CallbackData, Is.EqualTo($"{Constants.Callbacks.LanguageSet}:en"));
            Assert.That(firstRow?[1].Text, Is.EqualTo(Spanish));
            Assert.That(firstRow?[1].CallbackData, Is.EqualTo($"{Constants.Callbacks.LanguageSet}:es"));
        }

        // Second row
        var secondRow = result.InlineKeyboard?.Skip(1)?.FirstOrDefault()?.ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(secondRow, Is.Not.Null);
            Assert.That(secondRow, Has.Count.EqualTo(2));
            Assert.That(secondRow?[0].Text, Is.EqualTo(French));
            Assert.That(secondRow?[0].CallbackData, Is.EqualTo($"{Constants.Callbacks.LanguageSet}:fr"));
            Assert.That(secondRow?[1].Text, Is.EqualTo("Deutsch"));
            Assert.That(secondRow?[1].CallbackData, Is.EqualTo($"{Constants.Callbacks.LanguageSet}:de"));
        }

        AssertLastRowIsBack(result);

        _localizationService.Received(1).GetAvailableLanguages(botName);
    }

    [Test]
    public void GenerateLanguageMarkup_WithOddNumberOfLanguages_ReturnsCorrectLayout()
    {
        // Arrange
        const string botName = "TestBot";
        var languages = new[] { "en", "es", "fr" };
        _localizationService.GetAvailableLanguages(botName).Returns(languages);
        _localizationService.GetLocalizedString(botName, "Language", "en").Returns("English");
        _localizationService.GetLocalizedString(botName, "Language", "es").Returns(Spanish);
        _localizationService.GetLocalizedString(botName, "Language", "fr").Returns(French);

        // Act
        var result = _markupService.GenerateLanguageMarkup("en");

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.Not.Null);
            Assert.That(result.InlineKeyboard.Count(), Is.EqualTo(3));
        }

        // First row
        var firstRow = result.InlineKeyboard?.FirstOrDefault()?.ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(firstRow, Is.Not.Null);
            Assert.That(firstRow, Has.Count.EqualTo(2));
            Assert.That(firstRow?[0].Text, Is.EqualTo("English"));
            Assert.That(firstRow?[0].CallbackData, Is.EqualTo($"{Constants.Callbacks.LanguageSet}:en"));
            Assert.That(firstRow?[1].Text, Is.EqualTo(Spanish));
            Assert.That(firstRow?[1].CallbackData, Is.EqualTo($"{Constants.Callbacks.LanguageSet}:es"));
        }

        // Second row
        var secondRow = result.InlineKeyboard?.Skip(1)?.FirstOrDefault()?.ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(secondRow, Is.Not.Null);
            Assert.That(secondRow, Has.Count.EqualTo(1));
            Assert.That(secondRow?[0].Text, Is.EqualTo(French));
            Assert.That(secondRow?[0].CallbackData, Is.EqualTo($"{Constants.Callbacks.LanguageSet}:fr"));
        }

        AssertLastRowIsBack(result);
    }

    [Test]
    public void GenerateLanguageMarkup_WithSingleLanguage_ReturnsSingleButtonMarkup()
    {
        // Arrange
        const string botName = "TestBot";
        var languages = new[] { "en" };
        _localizationService.GetAvailableLanguages(botName).Returns(languages);
        _localizationService.GetLocalizedString(botName, "Language", "en").Returns("English");

        // Act
        var result = _markupService.GenerateLanguageMarkup("en");
        var firstRow = result.InlineKeyboard?.FirstOrDefault()?.ToList();

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.Not.Null);
            Assert.That(result.InlineKeyboard?.Count(), Is.EqualTo(2));
            Assert.That(firstRow, Has.Count.EqualTo(1));
            Assert.That(firstRow?[0].Text, Is.EqualTo("English"));
            Assert.That(firstRow?[0].CallbackData, Is.EqualTo($"{Constants.Callbacks.LanguageSet}:en"));
        }

        AssertLastRowIsBack(result);
    }

    [Test]
    public void GenerateConfigMarkup_ListsLanguageThenBotButtonsTwoPerRow_ThenCloseOnItsOwnRow()
    {
        // Arrange
        ArrangeConfigTexts();
        var first = CreateConfigButton("first", "FirstLabel");
        var second = CreateConfigButton("second", "SecondLabel");

        // Act
        var result = _markupService.GenerateConfigMarkup("en", [first, second], NoToggleStates);

        // Assert
        var rows = result.InlineKeyboard.Select(row => row.ToList()).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rows, Has.Count.EqualTo(3));
            Assert.That(rows.Select(row => row.Count), Is.EqualTo(new[] { 2, 1, 1 }));
            Assert.That(rows[0][0].Text, Is.EqualTo("Language button"));
            Assert.That(rows[0][0].CallbackData, Is.EqualTo(Constants.Callbacks.ConfigLanguage));
            Assert.That(rows[0][1].Text, Is.EqualTo("First label"));
            Assert.That(rows[0][1].CallbackData, Is.EqualTo("first"));
            Assert.That(rows[1][0].Text, Is.EqualTo("Second label"));
            Assert.That(rows[1][0].CallbackData, Is.EqualTo("second"));
            Assert.That(rows[2][0].Text, Is.EqualTo("Close button"));
            Assert.That(rows[2][0].CallbackData, Is.EqualTo(Constants.Callbacks.ConfigClose));
        }
    }

    [Test]
    public void GenerateConfigMarkup_WithEvenButtonCount_FillsEveryRowWithTwo()
    {
        ArrangeConfigTexts();
        var first = CreateConfigButton("first", "FirstLabel");
        var second = CreateConfigButton("second", "SecondLabel");
        var third = CreateConfigButton("third", "SecondLabel");

        var result = _markupService.GenerateConfigMarkup("en", [first, second, third], NoToggleStates);

        Assert.That(
            result.InlineKeyboard.Select(row => row.Select(button => button.CallbackData).ToArray()),
            Is.EqualTo(new[]
            {
                new[] { Constants.Callbacks.ConfigLanguage, "first" },
                new[] { "second", "third" },
                new[] { Constants.Callbacks.ConfigClose },
            }));
    }

    [Test]
    public void GenerateConfigMarkup_WithoutBotButtons_ListsLanguageAndClose()
    {
        ArrangeConfigTexts();

        var result = _markupService.GenerateConfigMarkup("en", [], NoToggleStates);

        Assert.That(
            result.InlineKeyboard.Select(row => row.Single().CallbackData),
            Is.EqualTo(new[] { Constants.Callbacks.ConfigLanguage, Constants.Callbacks.ConfigClose }));
    }

    [Test]
    public void GenerateConfigMarkup_WithLongLabel_GivesItARowOfItsOwnAndKeepsTheOrder()
    {
        ArrangeConfigTexts();
        var first = CreateConfigButton("first", "FirstLabel");
        var longOne = CreateConfigButton("long", "LongLabel");
        var second = CreateConfigButton("second", "SecondLabel");

        var result = _markupService.GenerateConfigMarkup("en", [first, longOne, second], NoToggleStates);

        Assert.That(
            result.InlineKeyboard.Select(row => row.Select(button => button.CallbackData).ToArray()),
            Is.EqualTo(new[]
            {
                new[] { Constants.Callbacks.ConfigLanguage, "first" },
                new[] { "long" },
                new[] { "second" },
                new[] { Constants.Callbacks.ConfigClose },
            }));
    }

    [Test]
    public void GenerateConfigMarkup_WithLongLabelAfterAnUnpairedButton_PutsBothOnRowsOfTheirOwn()
    {
        ArrangeConfigTexts();
        var longOne = CreateConfigButton("long", "LongLabel");

        var result = _markupService.GenerateConfigMarkup("en", [longOne], NoToggleStates);

        Assert.That(
            result.InlineKeyboard.Select(row => row.Select(button => button.CallbackData).ToArray()),
            Is.EqualTo(new[]
            {
                new[] { Constants.Callbacks.ConfigLanguage },
                new[] { "long" },
                new[] { Constants.Callbacks.ConfigClose },
            }));
    }

    [Test]
    public void GenerateConfigMarkup_WithLabelOfExactlyTheLimit_PairsIt()
    {
        ArrangeConfigTexts();
        var fit = CreateConfigButton("fit", "FitLabel");

        var result = _markupService.GenerateConfigMarkup("en", [fit], NoToggleStates);

        Assert.That(
            result.InlineKeyboard.Select(row => row.Select(button => button.CallbackData).ToArray()),
            Is.EqualTo(new[]
            {
                new[] { Constants.Callbacks.ConfigLanguage, "fit" },
                new[] { Constants.Callbacks.ConfigClose },
            }));
    }

    [Test]
    public void GenerateConfigMarkup_LeavesOutUnavailableButtons()
    {
        ArrangeConfigTexts();
        var available = CreateConfigButton("first", "FirstLabel");
        var unavailable = CreateConfigButton("second", "SecondLabel", isAvailable: false);

        var result = _markupService.GenerateConfigMarkup("en", [available, unavailable], NoToggleStates);

        Assert.That(
            result.InlineKeyboard.Select(row => row.Select(button => button.CallbackData).ToArray()),
            Is.EqualTo(new[]
            {
                new[] { Constants.Callbacks.ConfigLanguage, "first" },
                new[] { Constants.Callbacks.ConfigClose },
            }));
    }

    [Test]
    public void GenerateConfigMarkup_WithToggleThatIsOn_ShowsTheOnMarkerAndCarriesTheOffState()
    {
        ArrangeConfigTexts();
        var toggle = CreateConfigToggle("sound", "ToggleLabel");

        var result = _markupService.GenerateConfigMarkup(
            "en", [toggle], new Dictionary<string, bool> { ["sound"] = true });

        var button = result.InlineKeyboard.First().Last();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(button.Text, Is.EqualTo("\u2705 Sound"));
            Assert.That(button.CallbackData, Is.EqualTo("sound:0"));
        }
    }

    [Test]
    public void GenerateConfigMarkup_WithToggleThatIsOff_ShowsTheOffMarkerAndCarriesTheOnState()
    {
        ArrangeConfigTexts();
        var toggle = CreateConfigToggle("sound", "ToggleLabel");

        var result = _markupService.GenerateConfigMarkup(
            "en", [toggle], new Dictionary<string, bool> { ["sound"] = false });

        var button = result.InlineKeyboard.First().Last();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(button.Text, Is.EqualTo("\u274C Sound"));
            Assert.That(button.CallbackData, Is.EqualTo("sound:1"));
        }
    }

    [Test]
    public void GenerateConfigMarkup_LeavesOutUnavailableToggles()
    {
        ArrangeConfigTexts();
        var toggle = CreateConfigToggle("sound", "ToggleLabel", isAvailable: false);

        var result = _markupService.GenerateConfigMarkup("en", [toggle], NoToggleStates);

        Assert.That(
            result.InlineKeyboard.Select(row => row.Select(button => button.CallbackData).ToArray()),
            Is.EqualTo(new[]
            {
                new[] { Constants.Callbacks.ConfigLanguage },
                new[] { Constants.Callbacks.ConfigClose },
            }));
    }

    [Test]
    public void GenerateConfigMarkup_WithTogglesMixedWithButtons_KeepsTheirOrderBetweenLanguageAndClose()
    {
        ArrangeConfigTexts();
        var first = CreateConfigButton("first", "FirstLabel");
        var toggle = CreateConfigToggle("sound", "ToggleLabel");
        var second = CreateConfigButton("second", "SecondLabel");

        var result = _markupService.GenerateConfigMarkup(
            "en", [first, toggle, second], new Dictionary<string, bool> { ["sound"] = true });

        Assert.That(
            result.InlineKeyboard.Select(row => row.Select(button => button.CallbackData).ToArray()),
            Is.EqualTo(new[]
            {
                new[] { Constants.Callbacks.ConfigLanguage, "first" },
                new[] { "sound:0", "second" },
                new[] { Constants.Callbacks.ConfigClose },
            }));
    }

    [Test]
    public void GenerateConfigMarkup_WithToggleLabelOfThirteenTextElements_PairsItAfterTheMarker()
    {
        ArrangeConfigTexts();
        var toggle = CreateConfigToggle("sound", "FitToggleLabel");

        var result = _markupService.GenerateConfigMarkup(
            "en", [toggle], new Dictionary<string, bool> { ["sound"] = true });

        Assert.That(
            result.InlineKeyboard.Select(row => row.Select(button => button.CallbackData).ToArray()),
            Is.EqualTo(new[]
            {
                new[] { Constants.Callbacks.ConfigLanguage, "sound:0" },
                new[] { Constants.Callbacks.ConfigClose },
            }));
    }

    [Test]
    public void GenerateConfigMarkup_WithToggleLabelOfFourteenTextElements_GivesItARowOfItsOwnAfterTheMarker()
    {
        ArrangeConfigTexts();
        var toggle = CreateConfigToggle("sound", "LongToggleLabel");

        var result = _markupService.GenerateConfigMarkup(
            "en", [toggle], new Dictionary<string, bool> { ["sound"] = false });

        Assert.That(
            result.InlineKeyboard.Select(row => row.Select(button => button.CallbackData).ToArray()),
            Is.EqualTo(new[]
            {
                new[] { Constants.Callbacks.ConfigLanguage },
                new[] { "sound:1" },
                new[] { Constants.Callbacks.ConfigClose },
            }));
    }

    [Test]
    public void AddConfigBackButton_AppendsLocalizedBackRowLeadingToTheMainScreen()
    {
        ArrangeConfigTexts();
        var keyboard = new InlineKeyboardMarkup().AddNewRow().AddButton("Existing", "existing");

        var result = _markupService.AddConfigBackButton(keyboard, "en");

        var rows = result.InlineKeyboard.Select(row => row.ToList()).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(rows[0].Single().CallbackData, Is.EqualTo("existing"));
            Assert.That(rows[1].Single().Text, Is.EqualTo("Back button"));
            Assert.That(rows[1].Single().CallbackData, Is.EqualTo(Constants.Callbacks.Config));
        }
    }

    [Test]
    public void AddConfigBackButton_WithBackCallbackData_LeadsThere()
    {
        ArrangeConfigTexts();

        var result = _markupService.AddConfigBackButton(new InlineKeyboardMarkup(), "en", "screen:one");

        Assert.That(result.InlineKeyboard.Single().Single().CallbackData, Is.EqualTo("screen:one"));
    }

    [Test]
    public void AddConfigBackButton_UsesTheGivenLanguageForTheLabel()
    {
        _localizationService.GetLocalizedString("TestBot", "ConfigBackButton", "uk").Returns("Назад");

        var result = _markupService.AddConfigBackButton(new InlineKeyboardMarkup(), "uk");

        Assert.That(result.InlineKeyboard.Single().Single().Text, Is.EqualTo("Назад"));
    }

    private void ArrangeConfigTexts()
    {
        _localizationService.GetLocalizedString("TestBot", "ConfigLanguageButton", "en").Returns("Language button");
        _localizationService.GetLocalizedString("TestBot", "ConfigCloseButton", "en").Returns("Close button");
        _localizationService.GetLocalizedString("TestBot", "ConfigBackButton", "en").Returns("Back button");
        _localizationService.GetLocalizedString("TestBot", "FirstLabel", "en").Returns("First label");
        _localizationService.GetLocalizedString("TestBot", "SecondLabel", "en").Returns("Second label");
        _localizationService.GetLocalizedString("TestBot", "ToggleLabel", "en").Returns("Sound");
        _localizationService.GetLocalizedString("TestBot", "LongLabel", "en").Returns("🗑 Sixteen letter");
        _localizationService.GetLocalizedString("TestBot", "FitLabel", "en").Returns("🗑 Fifteen lette");
        _localizationService.GetLocalizedString("TestBot", "FitToggleLabel", "en").Returns("🔊 Eleven char");
        _localizationService.GetLocalizedString("TestBot", "LongToggleLabel", "en").Returns("🔊 Eleven chars");
    }

    private static IConfigButton CreateConfigButton(string callbackKey, string labelKey, bool isAvailable = true)
    {
        var button = Substitute.For<IConfigButton>();
        button.CallbackKey.Returns(callbackKey);
        button.LabelKey.Returns(labelKey);
        button.IsAvailable.Returns(isAvailable);
        return button;
    }

    private static IConfigToggle CreateConfigToggle(string callbackKey, string labelKey, bool isAvailable = true)
    {
        var toggle = Substitute.For<IConfigToggle>();
        toggle.CallbackKey.Returns(callbackKey);
        toggle.LabelKey.Returns(labelKey);
        toggle.IsAvailable.Returns(isAvailable);
        return toggle;
    }

    private void AssertLastRowIsBack(InlineKeyboardMarkup keyboard)
    {
        var lastRow = keyboard.InlineKeyboard.Last().ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(lastRow, Has.Count.EqualTo(1));
            Assert.That(lastRow[0].CallbackData, Is.EqualTo(Constants.Callbacks.Config));
        }
    }

    private class TestMarkupService : MarkupService
    {
        public TestMarkupService(ILocalizationService localizationService)
            : base(new BotIdentity("TestBot"), localizationService)
        {
        }
    }
}
