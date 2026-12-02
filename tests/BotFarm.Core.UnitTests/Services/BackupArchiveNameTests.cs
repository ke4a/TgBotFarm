using BotFarm.Core.Services;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class BackupArchiveNameTests
{
    private static readonly DateTime Fallback = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Local);

    [Test]
    public void TryParseDate_ArchiveName_ReturnsTheLocalTimeInTheName()
    {
        var parsed = BackupArchiveName.TryParseDate("20261128050000.zip", out var date);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(parsed, Is.True);
            Assert.That(date, Is.EqualTo(new DateTime(2026, 11, 28, 5, 0, 0)));
            Assert.That(date.Kind, Is.EqualTo(DateTimeKind.Local));
        }
    }

    [TestCase("backup.zip")]
    [TestCase("20261128050000.ZIP")]
    [TestCase("20261128050000.zip.partial")]
    [TestCase("20261128050000.tar")]
    [TestCase("20261332050000.zip")]
    [TestCase("2026112805000.zip")]
    [TestCase("")]
    public void TryParseDate_NameWithoutAnArchiveTime_ReturnsFalse(string name)
    {
        Assert.That(BackupArchiveName.TryParseDate(name, out _), Is.False);
    }

    [Test]
    public void Create_NamesTheArchiveAfterTheTime()
    {
        var name = BackupArchiveName.Create(new DateTime(2026, 11, 28, 5, 4, 3));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(name, Is.EqualTo("20261128050403.zip"));
            Assert.That(BackupArchiveName.TryParseDate(name, out var date), Is.True);
            Assert.That(date, Is.EqualTo(new DateTime(2026, 11, 28, 5, 4, 3)));
        }
    }

    [TestCase("20261128050000.zip")]
    [TestCase("manual copy.zip")]
    [TestCase("20261128050000.zip.partial")]
    public void IsPlainName_FileName_ReturnsTrue(string name)
    {
        Assert.That(BackupArchiveName.IsPlainName(name), Is.True);
    }

    [TestCase("")]
    [TestCase(" ")]
    [TestCase(".")]
    [TestCase("..")]
    [TestCase("../20261128050000.zip")]
    [TestCase("folder/20261128050000.zip")]
    [TestCase("folder\\20261128050000.zip")]
    public void IsPlainName_NameWithAFolderPart_ReturnsFalse(string name)
    {
        Assert.That(BackupArchiveName.IsPlainName(name), Is.False);
    }

    [TestCase("20261128050000.zip", true)]
    [TestCase("manual-copy.zip", true)]
    [TestCase("20261128050000.ZIP", false)]
    [TestCase("20261128050000.zip.partial", false)]
    [TestCase("20261128050000.zip.md5", false)]
    public void HasExtension_MatchesTheLowerCaseZipExtensionOnly(string name, bool expected)
    {
        Assert.That(BackupArchiveName.HasExtension(name), Is.EqualTo(expected));
    }

    [Test]
    public void GetDate_ArchiveName_IgnoresTheFallback()
    {
        Assert.That(
            BackupArchiveName.GetDate("20261128050000.zip", Fallback),
            Is.EqualTo(new DateTime(2026, 11, 28, 5, 0, 0)));
    }

    [Test]
    public void GetDate_NameThatDoesNotParse_ReturnsTheFallback()
    {
        Assert.That(BackupArchiveName.GetDate("manual-copy.zip", Fallback), Is.EqualTo(Fallback));
    }

    [Test]
    public void NewestFirst_OrdersParsedNamesNewestFirstAndUnparsedNamesLast()
    {
        string[] names =
        [
            "manual-copy.zip",
            "20261126050000.zip",
            "20261128050000.zip",
            "99999999999999.zip",
            "20261127050000.zip"
        ];

        var ordered = names.Order(BackupArchiveName.NewestFirst).ToList();

        Assert.That(ordered, Is.EqualTo(new[]
        {
            "20261128050000.zip",
            "20261127050000.zip",
            "20261126050000.zip",
            "manual-copy.zip",
            "99999999999999.zip"
        }));
    }

    [Test]
    public void SelectExpired_ReturnsEverythingAfterTheNewestKeptByNameDate()
    {
        string[] names =
        [
            "20261125050000.zip",
            "manual-copy.zip",
            "20261128050000.zip",
            "20261126050000.zip",
            "20261127050000.zip"
        ];

        var expired = BackupArchiveName.SelectExpired(names, keep: 2);

        Assert.That(expired, Is.EquivalentTo(new[]
        {
            "20261126050000.zip",
            "20261125050000.zip",
            "manual-copy.zip"
        }));
    }

    [TestCase(3)]
    [TestCase(4)]
    public void SelectExpired_WithKeepOrFewerNames_ReturnsNothing(int keep)
    {
        string[] names = ["20261126050000.zip", "20261127050000.zip", "20261128050000.zip"];

        Assert.That(BackupArchiveName.SelectExpired(names, keep), Is.Empty);
    }
}
