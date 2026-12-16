using BotFarm.Core.Services;
using BotFarm.TestKit;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class JsonLocalizationServiceTests
{
    private JsonLocalizationService _service = null!;
    private TempDirectoryScope _folder = null!;
    private string _languagesPath = null!;

    [SetUp]
    public void SetUp()
    {
        _folder = new TempDirectoryScope();
        _languagesPath = _folder.GetPath("Languages");
        var sharedPath = Path.Combine(_languagesPath, "Shared");
        Directory.CreateDirectory(sharedPath);
        Directory.CreateDirectory(Path.Combine(_languagesPath, "Bot1"));
        Directory.CreateDirectory(Path.Combine(_languagesPath, "Bot2"));
        Directory.CreateDirectory(Path.Combine(_languagesPath, "Bot3"));

        File.WriteAllText(Path.Combine(_languagesPath, "Bot1", "en.json"), "{\"hello\": \"Hello\"}");
        File.WriteAllText(Path.Combine(_languagesPath, "Bot1", "es.json"), "{\"hello\": \"Hola\"}");
        File.WriteAllText(Path.Combine(_languagesPath, "Bot2", "en.json"), "{\"hello\": \"Hello\"}");
        File.WriteAllText(Path.Combine(_languagesPath, "Bot3", $"{Constants.DefaultLanguage}.json"),
            "{\"hello\": \"Hello\", \"bye\": \"Bye\", \"botLanguage\": \"Bot default\", " +
            "\"sharedLanguage\": \"Bot default\", \"botDefault\": \"Bot default\"}");
        File.WriteAllText(Path.Combine(_languagesPath, "Bot3", "fr.json"),
            "{\"hello\": \"Bonjour\", \"botLanguage\": \"Bot fr\"}");
        File.WriteAllText(Path.Combine(sharedPath, $"{Constants.DefaultLanguage}.json"),
            "{\"botDefault\": \"Shared default\", \"sharedDefault\": \"Shared default\"}");
        File.WriteAllText(Path.Combine(sharedPath, "fr.json"),
            "{\"botLanguage\": \"Shared fr\", \"sharedLanguage\": \"Shared fr\"}");

        _service = new JsonLocalizationService(_languagesPath);
    }

    [Test]
    public void GetAvailableLanguages_WhenBotHasLanguageFiles_ReturnsLanguageCodes()
    {
        var languages = _service.GetAvailableLanguages("Bot1").ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(languages, Has.Count.EqualTo(2));
            Assert.That(languages, Does.Contain("en"));
            Assert.That(languages, Does.Contain("es"));
        }
    }

    [Test]
    public void GetLocalizedString_WhenKeyExists_ReturnsLocalizedValue()
    {
        var localizedString = _service.GetLocalizedString("Bot1", "hello", "en");
        Assert.That(localizedString, Is.EqualTo("Hello"));

        localizedString = _service.GetLocalizedString("Bot1", "hello", "es");
        Assert.That(localizedString, Is.EqualTo("Hola"));
    }

    [Test]
    public void GetLocalizedString_MatchesBotAndLanguageIgnoringCase()
    {
        Assert.That(_service.GetLocalizedString("bot1", "hello", "ES"), Is.EqualTo("Hola"));
    }

    [Test]
    public void GetLocalizedString_WithMissingKey_ReturnsEmptyString()
    {
        Assert.That(_service.GetLocalizedString("Bot1", "missing", "en"), Is.Empty);
    }

    [TestCase("UnknownBot", "en")]
    [TestCase("Bot2", "es")]
    public void GetLocalizedString_WithUnknownBotOrLanguage_ReturnsEmptyString(string botName, string language)
    {
        Assert.That(_service.GetLocalizedString(botName, "hello", language), Is.Empty);
    }

    [Test]
    public void GetLocalizedString_WithUnknownLanguage_FallsBackToDefaultLanguage()
    {
        Assert.That(_service.GetLocalizedString("Bot3", "hello", "zz"), Is.EqualTo("Hello"));
    }

    [Test]
    public void GetLocalizedString_WithKeyMissingInLanguage_FallsBackToDefaultLanguage()
    {
        Assert.That(_service.GetLocalizedString("Bot3", "bye", "fr"), Is.EqualTo("Bye"));
    }

    [Test]
    public void GetLocalizedString_WithKeyMissingInDefaultLanguageToo_ReturnsEmptyString()
    {
        Assert.That(_service.GetLocalizedString("Bot3", "missing", "fr"), Is.Empty);
    }

    [Test]
    public void GetLocalizedString_WhenTheBotAndTheSharedSetHaveTheKeyInTheLanguage_PrefersTheBot()
    {
        Assert.That(_service.GetLocalizedString("Bot3", "botLanguage", "fr"), Is.EqualTo("Bot fr"));
    }

    [Test]
    public void GetLocalizedString_WhenOnlyTheSharedSetHasTheKeyInTheLanguage_PrefersItToTheBotsDefaultLanguage()
    {
        Assert.That(_service.GetLocalizedString("Bot3", "sharedLanguage", "fr"), Is.EqualTo("Shared fr"));
    }

    [Test]
    public void GetLocalizedString_WhenNeitherHasTheLanguage_PrefersTheBotsDefaultLanguageToTheSharedOne()
    {
        Assert.That(_service.GetLocalizedString("Bot3", "botDefault", "fr"), Is.EqualTo("Bot default"));
    }

    [Test]
    public void GetLocalizedString_WhenOnlyTheSharedDefaultLanguageHasTheKey_ReturnsIt()
    {
        Assert.That(_service.GetLocalizedString("Bot3", "sharedDefault", "fr"), Is.EqualTo("Shared default"));
    }

    [Test]
    public void GetLocalizedString_ForABotWithoutALanguageFile_UsesTheSharedText()
    {
        Assert.That(_service.GetLocalizedString("Bot2", "sharedLanguage", "fr"), Is.EqualTo("Shared fr"));
    }

    [Test]
    public void GetLocalizedString_ForABotWithoutAFolder_UsesTheSharedText()
    {
        Assert.That(_service.GetLocalizedString("UnknownBot", "sharedDefault", "fr"), Is.EqualTo("Shared default"));
    }

    [Test]
    public void GetLocalizedString_WhenABotOverridesASharedText_ReturnsTheBotsText()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_service.GetLocalizedString("Bot3", "botDefault", Constants.DefaultLanguage), Is.EqualTo("Bot default"));
            Assert.That(_service.GetLocalizedString("Bot2", "botDefault", Constants.DefaultLanguage), Is.EqualTo("Shared default"));
        }
    }

    [Test]
    public void GetAvailableLanguages_DoesNotListTheSharedLanguagesForABot()
    {
        Assert.That(_service.GetAvailableLanguages("Bot2"), Is.EqualTo(new[] { "en" }));
    }

    [Test]
    public void GetAvailableLanguages_ForABotWithoutAFolder_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => _service.GetAvailableLanguages("UnknownBot"));
    }

    [Test]
    public void Constructor_WithANonStringValue_ThrowsInvalidDataExceptionNamingTheFile()
    {
        var path = Path.Combine(_languagesPath, "Bot2", "es.json");
        File.WriteAllText(path, "{\"hello\": 1}");

        var exception = Assert.Throws<InvalidDataException>(() => _ = new JsonLocalizationService(_languagesPath));

        Assert.That(exception!.Message, Does.Contain(path).And.Contain("hello"));
    }

    [Test]
    public void Constructor_WithMalformedJson_ThrowsInvalidDataExceptionNamingTheFile()
    {
        var path = Path.Combine(_languagesPath, "Bot2", "es.json");
        File.WriteAllText(path, "{\"hello\": ");

        var exception = Assert.Throws<InvalidDataException>(() => _ = new JsonLocalizationService(_languagesPath));

        Assert.That(exception!.Message, Does.Contain(path));
    }

    [Test]
    public void Constructor_WithoutALanguagesFolder_ThrowsDirectoryNotFoundException()
    {
        Directory.Delete(_languagesPath, true);

        Assert.Throws<DirectoryNotFoundException>(() => _ = new JsonLocalizationService(_languagesPath));
    }

    [TearDown]
    public void TearDown()
    {
        _folder.Dispose();
    }

    [Test]
    public void Constructor_WithoutAPath_LoadsTheSharedTextsShippedWithTheCore()
    {
        var service = new JsonLocalizationService();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(service.GetLocalizedString("AnyBot", "DonateButton", Constants.DefaultLanguage), Is.Not.Empty);
            Assert.That(service.GetLocalizedString("AnyBot", "DonateButton", "uk-UA"), Is.Not.Empty);
        }
    }
}
