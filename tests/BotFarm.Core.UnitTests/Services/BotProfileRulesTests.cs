using BotFarm.Core.Models;
using BotFarm.Core.Services;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class BotProfileRulesTests
{
    private static readonly BotProfileLanguage[] Languages = [new(string.Empty), new("uk")];

    private static BotProfileTextChange ChangeOf(BotProfileField field, string text, string languageCode = "") =>
        field switch
        {
            BotProfileField.Name => new BotProfileTextChange { LanguageCode = languageCode, Name = text },
            BotProfileField.ShortDescription =>
                new BotProfileTextChange { LanguageCode = languageCode, ShortDescription = text },
            _ => new BotProfileTextChange { LanguageCode = languageCode, Description = text }
        };

    [Test]
    public void Limits_AreTheOnesTelegramDocuments()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(BotProfileRules.MaxNameLength, Is.EqualTo(64));
            Assert.That(BotProfileRules.MaxShortDescriptionLength, Is.EqualTo(120));
            Assert.That(BotProfileRules.MaxDescriptionLength, Is.EqualTo(512));
        }
    }

    [Test]
    public void Normalize_RemovesLeadingAndTrailingWhiteSpaceOnly()
    {
        Assert.That(BotProfileRules.Normalize(" \t My  bot\r\n "), Is.EqualTo("My  bot"));
    }

    [TestCase(BotProfileField.Name, 64)]
    [TestCase(BotProfileField.ShortDescription, 120)]
    [TestCase(BotProfileField.Description, 512)]
    public void Validate_TextAtItsLimit_HasNoProblems(BotProfileField field, int limit)
    {
        var problems = BotProfileRules.Validate(ChangeOf(field, new string('a', limit)), Languages);

        Assert.That(problems, Is.Empty);
    }

    [TestCase(BotProfileField.Name, 64)]
    [TestCase(BotProfileField.ShortDescription, 120)]
    [TestCase(BotProfileField.Description, 512)]
    public void Validate_TextOneCharacterOverItsLimit_IsTooLong(BotProfileField field, int limit)
    {
        var problems = BotProfileRules.Validate(ChangeOf(field, new string('a', limit + 1)), Languages);

        Assert.That(problems, Is.EqualTo(new[] { new BotProfileProblem(field, BotProfileProblemKind.TooLong) }));
    }

    [TestCase(BotProfileField.Name, 64)]
    [TestCase(BotProfileField.ShortDescription, 120)]
    [TestCase(BotProfileField.Description, 512)]
    public void Validate_TextAtItsLimitWithSurroundingWhiteSpace_HasNoProblems(BotProfileField field, int limit)
    {
        var text = "  " + new string('a', limit) + " \n";

        var problems = BotProfileRules.Validate(ChangeOf(field, text), Languages);

        Assert.That(problems, Is.Empty);
    }

    [Test]
    public void Validate_LengthIsCountedInUtf16CodeUnits()
    {
        // Each emoji is two code units, so 33 of them are 66.
        var name = string.Concat(Enumerable.Repeat("\U0001F916", 33));

        var problems = BotProfileRules.Validate(ChangeOf(BotProfileField.Name, name), Languages);

        Assert.That(
            problems,
            Is.EqualTo(new[] { new BotProfileProblem(BotProfileField.Name, BotProfileProblemKind.TooLong) }));
    }

    [Test]
    public void Validate_EveryTextTooLong_ReportsEachFieldInOrder()
    {
        var change = new BotProfileTextChange
        {
            Name = new string('a', 65),
            ShortDescription = new string('a', 121),
            Description = new string('a', 513)
        };

        var problems = BotProfileRules.Validate(change, Languages);

        Assert.That(problems, Is.EqualTo(new[]
        {
            new BotProfileProblem(BotProfileField.Name, BotProfileProblemKind.TooLong),
            new BotProfileProblem(BotProfileField.ShortDescription, BotProfileProblemKind.TooLong),
            new BotProfileProblem(BotProfileField.Description, BotProfileProblemKind.TooLong)
        }));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("\t\r\n")]
    public void Validate_EmptyOrBlankDefaultName_IsNameRequired(string name)
    {
        var problems = BotProfileRules.Validate(ChangeOf(BotProfileField.Name, name), Languages);

        Assert.That(
            problems,
            Is.EqualTo(new[] { new BotProfileProblem(BotProfileField.Name, BotProfileProblemKind.NameRequired) }));
    }

    [TestCase("")]
    [TestCase("   ")]
    public void Validate_EmptyLanguageName_IsAllowed(string name)
    {
        var problems = BotProfileRules.Validate(ChangeOf(BotProfileField.Name, name, "uk"), Languages);

        Assert.That(problems, Is.Empty);
    }

    [TestCase(BotProfileField.ShortDescription)]
    [TestCase(BotProfileField.Description)]
    public void Validate_EmptyDefaultDescription_IsAllowed(BotProfileField field)
    {
        var problems = BotProfileRules.Validate(ChangeOf(field, string.Empty), Languages);

        Assert.That(problems, Is.Empty);
    }

    [TestCase("de")]
    [TestCase("UK")]
    [TestCase("uk-UA")]
    public void Validate_UnlistedLanguageCode_IsUnknownLanguageWithoutAField(string languageCode)
    {
        var problems = BotProfileRules.Validate(ChangeOf(BotProfileField.Name, "Bot", languageCode), Languages);

        Assert.That(
            problems,
            Is.EqualTo(new[] { new BotProfileProblem(null, BotProfileProblemKind.UnknownLanguage) }));
    }

    [Test]
    public void Validate_UnlistedLanguageCodeAndTooLongText_ReportsBoth()
    {
        var change = ChangeOf(BotProfileField.Description, new string('a', 513), "de");

        var problems = BotProfileRules.Validate(change, Languages);

        Assert.That(problems, Is.EqualTo(new[]
        {
            new BotProfileProblem(BotProfileField.Description, BotProfileProblemKind.TooLong),
            new BotProfileProblem(null, BotProfileProblemKind.UnknownLanguage)
        }));
    }

    [TestCase("")]
    [TestCase("uk")]
    public void Validate_NoTextsSet_HasNoProblems(string languageCode)
    {
        var problems = BotProfileRules.Validate(new BotProfileTextChange { LanguageCode = languageCode }, Languages);

        Assert.That(problems, Is.Empty);
    }

    [Test]
    public void GetLanguages_LocalesOfThreeLanguages_GivesTheDefaultEntryThenEachCodeInOrder()
    {
        var languages = BotProfileRules.GetLanguages(["en-US", "ru-RU", "uk-UA"]);

        Assert.That(languages, Is.EqualTo(new[]
        {
            new BotProfileLanguage(string.Empty),
            new BotProfileLanguage("en"),
            new BotProfileLanguage("ru"),
            new BotProfileLanguage("uk")
        }));
    }

    [Test]
    public void GetLanguages_TwoLocalesWithOneCode_GivesOneEntry()
    {
        var languages = BotProfileRules.GetLanguages(["uk-UA", "en-GB", "EN-us", "en"]);

        Assert.That(languages, Is.EqualTo(new[]
        {
            new BotProfileLanguage(string.Empty),
            new BotProfileLanguage("uk"),
            new BotProfileLanguage("en")
        }));
    }

    [Test]
    public void GetLanguages_NoLocales_GivesOnlyTheDefaultEntry()
    {
        var languages = BotProfileRules.GetLanguages([]);

        Assert.That(languages, Is.EqualTo(new[] { new BotProfileLanguage(string.Empty) }));
    }

    [TestCase("")]
    [TestCase(null)]
    public void ToText_LanguageWithoutAText_IsTheDefaultTextMarkedAsFallback(string? own)
    {
        Assert.That(BotProfileRules.ToText(own, "Default text"), Is.EqualTo(new BotProfileText("Default text", true)));
    }

    [Test]
    public void ToText_LanguageTextEqualToTheDefault_IsMarkedAsFallback()
    {
        Assert.That(
            BotProfileRules.ToText("Default text", "Default text"),
            Is.EqualTo(new BotProfileText("Default text", true)));
    }

    [TestCase("Default text")]
    [TestCase("")]
    [TestCase(null)]
    public void ToText_LanguageTextThatDiffersFromTheDefault_IsTheLanguagesOwn(string? defaultText)
    {
        Assert.That(
            BotProfileRules.ToText("Own text", defaultText),
            Is.EqualTo(new BotProfileText("Own text", false)));
    }

    [Test]
    public void ToText_TextThatDiffersFromTheDefaultOnlyInCase_IsTheLanguagesOwn()
    {
        Assert.That(
            BotProfileRules.ToText("default text", "Default text"),
            Is.EqualTo(new BotProfileText("default text", false)));
    }

    [Test]
    public void ToText_NeitherTextExists_IsAnEmptyFallback()
    {
        Assert.That(BotProfileRules.ToText(string.Empty, null), Is.EqualTo(new BotProfileText(string.Empty, true)));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("Default text")]
    [TestCase("  Default text\n")]
    public void ToStoredValue_TextThatIsEmptyOrEqualToTheDefault_IsEmpty(string text)
    {
        Assert.That(BotProfileRules.ToStoredValue(text, "Default text"), Is.Empty);
    }

    [TestCase("Default text")]
    [TestCase("")]
    [TestCase(null)]
    public void ToStoredValue_TextThatDiffersFromTheDefault_IsTheTextWithoutSurroundingWhiteSpace(string? defaultText)
    {
        Assert.That(BotProfileRules.ToStoredValue("  Own text ", defaultText), Is.EqualTo("Own text"));
    }

    [Test]
    public void MaxPhotoBytes_Is10Mb()
    {
        Assert.That(BotProfileRules.MaxPhotoBytes, Is.EqualTo(10 * 1024 * 1024));
    }

    [TestCase(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00 }, TestName = "IsSupportedPhoto_JpegSignature_IsSupported")]
    [TestCase(new byte[] { 0xFF, 0xD8, 0xFF }, TestName = "IsSupportedPhoto_JpegSignatureAlone_IsSupported")]
    [TestCase(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 }, TestName = "IsSupportedPhoto_PngSignature_IsSupported")]
    public void IsSupportedPhoto_JpegOrPng_IsSupported(byte[] bytes)
    {
        Assert.That(BotProfileRules.IsSupportedPhoto(bytes), Is.True);
    }

    [TestCase(new byte[0], TestName = "IsSupportedPhoto_NoBytes_IsNotSupported")]
    [TestCase(new byte[] { 0xFF, 0xD8 }, TestName = "IsSupportedPhoto_CutOffJpegSignature_IsNotSupported")]
    [TestCase(new byte[] { 0xFF, 0xD8, 0x00, 0xFF }, TestName = "IsSupportedPhoto_WrongThirdJpegByte_IsNotSupported")]
    [TestCase(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A }, TestName = "IsSupportedPhoto_CutOffPngSignature_IsNotSupported")]
    [TestCase(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0B }, TestName = "IsSupportedPhoto_WrongLastPngByte_IsNotSupported")]
    [TestCase(new byte[] { 0x00, 0xFF, 0xD8, 0xFF }, TestName = "IsSupportedPhoto_SignatureNotAtTheStart_IsNotSupported")]
    [TestCase(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, TestName = "IsSupportedPhoto_Gif_IsNotSupported")]
    [TestCase(new byte[] { 0x52, 0x49, 0x46, 0x46, 0x00, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50 }, TestName = "IsSupportedPhoto_WebP_IsNotSupported")]
    public void IsSupportedPhoto_AnythingElse_IsNotSupported(byte[] bytes)
    {
        Assert.That(BotProfileRules.IsSupportedPhoto(bytes), Is.False);
    }

    [TestCase(new[] { 160, 320, 640 }, 160)]
    [TestCase(new[] { 640, 320, 160 }, 160)]
    [TestCase(new[] { 90, 320, 640 }, 320)]
    [TestCase(new[] { 640, 90, 200, 320 }, 200)]
    public void PickPhotoSize_ChoosesTheSmallestSizeOfAtLeast160Pixels(int[] widths, int expected)
    {
        Assert.That(BotProfileRules.PickPhotoSize(Sizes(widths))?.Width, Is.EqualTo(expected));
    }

    [TestCase(new[] { 60, 90, 159 }, 159)]
    [TestCase(new[] { 120, 60, 90 }, 120)]
    [TestCase(new[] { 100 }, 100)]
    public void PickPhotoSize_NoSizeOf160Pixels_ChoosesTheLargest(int[] widths, int expected)
    {
        Assert.That(BotProfileRules.PickPhotoSize(Sizes(widths))?.Width, Is.EqualTo(expected));
    }

    [Test]
    public void PickPhotoSize_NoSizes_ChoosesNone()
    {
        Assert.That(BotProfileRules.PickPhotoSize([]), Is.Null);
    }

    private static Telegram.Bot.Types.PhotoSize[] Sizes(int[] widths) =>
        widths
            .Select(width => new Telegram.Bot.Types.PhotoSize
            {
                FileId = $"file-{width}",
                FileUniqueId = $"unique-{width}",
                Width = width,
                Height = width
            })
            .ToArray();
}
