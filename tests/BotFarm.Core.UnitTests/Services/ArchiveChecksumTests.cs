using System.Text;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class ArchiveChecksumTests
{
    // MD5 of the ASCII text "hello".
    private const string HelloMd5 = "5d41402abc4b2a76b9719d911017c592";

    // MD5 of the ASCII text "world".
    private const string WorldMd5 = "7d793037a0760186574b0282f2f435e7";

    private TempDirectoryScope _directory = null!;
    private ArchiveChecksum _checksum = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = new TempDirectoryScope("BotFarmChecksumTests");
        _checksum = new ArchiveChecksum();
    }

    [TearDown]
    public void TearDown() => _directory.Dispose();

    [Test]
    public async Task GetMd5Async_ReturnsTheLowercaseHexMd5OfTheFile()
    {
        var path = WriteFile("20261128050000.zip", "hello");

        Assert.That(await _checksum.GetMd5Async(path, CancellationToken.None), Is.EqualTo(HelloMd5));
    }

    [Test]
    public async Task GetMd5Async_ForAnUnchangedFile_ReadsItOnce()
    {
        var path = WriteFile("20261128050000.zip", "hello");
        var lastWrite = File.GetLastWriteTimeUtc(path);
        await _checksum.GetMd5Async(path, CancellationToken.None);

        // Same size and last write time: a second read would see "world".
        await File.WriteAllTextAsync(path, "world");
        File.SetLastWriteTimeUtc(path, lastWrite);

        Assert.That(await _checksum.GetMd5Async(path, CancellationToken.None), Is.EqualTo(HelloMd5));
    }

    [Test]
    public async Task GetMd5Async_AfterTheLastWriteTimeChanged_Recomputes()
    {
        var path = WriteFile("20261128050000.zip", "hello");
        var lastWrite = File.GetLastWriteTimeUtc(path);
        await _checksum.GetMd5Async(path, CancellationToken.None);

        await File.WriteAllTextAsync(path, "world");
        File.SetLastWriteTimeUtc(path, lastWrite.AddMinutes(1));

        Assert.That(await _checksum.GetMd5Async(path, CancellationToken.None), Is.EqualTo(WorldMd5));
    }

    [Test]
    public async Task GetMd5Async_AfterTheSizeChanged_Recomputes()
    {
        var path = WriteFile("20261128050000.zip", "hello");
        var lastWrite = File.GetLastWriteTimeUtc(path);
        await _checksum.GetMd5Async(path, CancellationToken.None);

        await File.WriteAllTextAsync(path, "hello!");
        File.SetLastWriteTimeUtc(path, lastWrite);

        Assert.That(
            await _checksum.GetMd5Async(path, CancellationToken.None),
            Is.EqualTo("5a8dd3ad0756a93ded72b823b19dd877"));
    }

    [Test]
    public async Task HasContentOf_CopyWithTheSameSizeAndMd5_IgnoringHexCase_ReturnsTrue()
    {
        var path = WriteFile("20261128050000.zip", "hello");

        var matches = await _checksum.HasContentOf(path, Copy("20261128050000.zip", 5, HelloMd5.ToUpperInvariant()), CancellationToken.None);

        Assert.That(matches, Is.True);
    }

    [Test]
    public async Task HasContentOf_CopyWithAnotherName_ReturnsTrue()
    {
        var path = WriteFile("20261128050000.zip.partial", "hello");

        Assert.That(
            await _checksum.HasContentOf(path, Copy("20261128050000.zip", 5, HelloMd5), CancellationToken.None),
            Is.True);
    }

    [Test]
    public async Task HasContentOf_CopyThatDiffersInSizeOrMd5_ReturnsFalse()
    {
        var path = WriteFile("20261128050000.zip", "hello");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                await _checksum.HasContentOf(path, Copy("20261128050000.zip", 6, HelloMd5), CancellationToken.None),
                Is.False);
            Assert.That(
                await _checksum.HasContentOf(path, Copy("20261128050000.zip", 5, WorldMd5), CancellationToken.None),
                Is.False);
        }
    }

    [Test]
    public async Task HasContentOf_WhenTheLocalFileIsMissing_ReturnsFalse()
    {
        var path = _directory.GetPath("20261128050000.zip");

        Assert.That(
            await _checksum.HasContentOf(path, Copy("20261128050000.zip", 5, HelloMd5), CancellationToken.None),
            Is.False);
    }

    private string WriteFile(string name, string content)
    {
        var path = _directory.GetPath(name);
        File.WriteAllText(path, content, Encoding.ASCII);
        return path;
    }

    private static RemoteBackupCopy Copy(string name, long size, string md5) =>
        new() { Name = name, Size = size, Md5 = md5, Date = DateTime.Now };
}
