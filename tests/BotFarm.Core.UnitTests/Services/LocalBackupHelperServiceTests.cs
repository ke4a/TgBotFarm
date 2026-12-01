using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using FluentResults;
using Microsoft.Extensions.Logging;
using NSubstitute;
using System.Runtime.Versioning;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class LocalBackupHelperServiceTests
{
    private LocalBackupHelperService _service = null!;
    private ILogger<LocalBackupHelperService> _logger = null!;
    private INotificationService _notificationService = null!;
    private string _testBackupsPath = null!;
    private const string TestBotName = "TestBot";

    [SetUp]
    public void SetUp()
    {
        _logger = Substitute.For<ILogger<LocalBackupHelperService>>();
        _notificationService = Substitute.For<INotificationService>();
        _testBackupsPath = Path.Combine(Path.GetTempPath(), "BotFarm_Tests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(_testBackupsPath);
        var dataPaths = Substitute.For<IAppDataPaths>();
        dataPaths.Backups.Returns(_testBackupsPath);
        _service = new LocalBackupHelperService(
            _logger,
            _notificationService,
            dataPaths);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_testBackupsPath))
        {
            Directory.Delete(_testBackupsPath, true);
        }
    }

    [Test]
    public async Task CleanupBackups_WithNoBackupDirectory_RemovesNothing()
    {
        // Arrange
        var nonExistentBot = "NonExistentBot";

        // Act
        var removed = await _service.CleanupBackups(nonExistentBot, maxBackupsToKeep: 7);

        Assert.That(removed, Is.Empty);
    }

    [Test]
    public async Task CleanupBackups_WithFewerBackupsThanMax_DoesNotDeleteAny()
    {
        // Arrange
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        CreateTestBackupFiles(botBackupPath, 5);
        var initialFileCount = Directory.GetFiles(botBackupPath, "*.zip").Length;

        // Act
        var removed = await _service.CleanupBackups(TestBotName, maxBackupsToKeep: 7);

        // Assert
        var finalFileCount = Directory.GetFiles(botBackupPath, "*.zip").Length;
        Assert.That(finalFileCount, Is.EqualTo(initialFileCount));
        Assert.That(removed, Is.Empty);
    }

    [Test]
    public async Task CleanupBackups_KeepsTheNewestArchivesByNameDate_WhateverTheFileTimesAre()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var files = CreateTestBackupFiles(botBackupPath, 10);

        // The file times run the other way round: the oldest name has the newest file times.
        for (var i = 0; i < files.Count; i++)
        {
            var time = DateTime.Now.AddDays(-i);
            files[i].CreationTime = time;
            files[i].LastWriteTime = time;
        }

        var removed = await _service.CleanupBackups(TestBotName, maxBackupsToKeep: 3);

        var remainingFiles = Directory.GetFiles(botBackupPath, "*.zip").Select(Path.GetFileName).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(remainingFiles, Is.EquivalentTo(files.TakeLast(3).Select(file => file.Name)));
            Assert.That(removed, Is.EquivalentTo(files.SkipLast(3).Select(file => file.Name)));
        }
    }

    [Test]
    public async Task CleanupBackups_RemovesArchivesWhoseNamesDoNotParseBeforeDatedOnes()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        CreateTestBackupFiles(botBackupPath, 2);
        File.WriteAllText(Path.Combine(botBackupPath, "manual-copy.zip"), "manual");

        var removed = await _service.CleanupBackups(TestBotName, maxBackupsToKeep: 2);

        Assert.That(removed, Is.EqualTo(new[] { "manual-copy.zip" }));
        Assert.That(File.Exists(Path.Combine(botBackupPath, "manual-copy.zip")), Is.False);
        Assert.That(Directory.GetFiles(botBackupPath, "*.zip"), Has.Length.EqualTo(2));
    }

    [Test]
    public async Task CleanupBackups_RemovesStalePartialFiles()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        CreateTestBackupFiles(botBackupPath, 1);
        var stalePartial = Path.Combine(botBackupPath, "20261101050000.zip.partial");
        File.WriteAllText(stalePartial, "interrupted download");
        File.SetLastWriteTime(stalePartial, DateTime.Now.AddDays(-1));

        var removed = await _service.CleanupBackups(TestBotName, maxBackupsToKeep: 7);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(removed, Is.Empty);
            Assert.That(File.Exists(stalePartial), Is.False);
            Assert.That(Directory.GetFiles(botBackupPath, "*.zip"), Has.Length.EqualTo(1));
        }
    }

    [Test]
    public async Task CleanupBackups_KeepsAPartialFileThatIsStillBeingWritten()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var activePartial = Path.Combine(botBackupPath, "20261101050000.zip.partial");
        File.WriteAllText(activePartial, "download in progress");

        await _service.CleanupBackups(TestBotName, maxBackupsToKeep: 7);

        Assert.That(File.Exists(activePartial), Is.True);
    }

    [Test]
    public async Task CreateArchive_WithValidBotName_CreatesZipFileAndReturnsPath()
    {
        // Act
        var archivePath = await _service.CreateArchive(TestBotName);
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Directory.Exists(botBackupPath), Is.True);
            Assert.That(archivePath, Is.Not.Empty);
            Assert.That(File.Exists(archivePath), Is.True);
            Assert.That(Path.GetExtension(archivePath), Is.EqualTo(".zip"));
            Assert.That(archivePath, Does.Contain(TestBotName));
        }
    }

    [Test]
    public async Task CreateArchive_CreatesValidZipFile()
    {
        // Act
        var archivePath = await _service.CreateArchive(TestBotName);
        var fileName = Path.GetFileNameWithoutExtension(archivePath);

        // Assert
        Assert.That(fileName, Does.Match(@"^\d{14}$")); // yyyyMMddHHmmss format
        // Verify file can be opened as zip
        Assert.DoesNotThrow(() =>
        {
            using var fileStream = File.OpenRead(archivePath);
            using var zipStream = new ICSharpCode.SharpZipLib.Zip.ZipInputStream(fileStream);
        });
    }

    [Test]
    public async Task GetBackupsList_WithNoBackupDirectory_ReturnsEmptyList()
    {
        // Act
        var result = await _service.GetBackupsList("NonExistentBot");

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Value, Is.Empty);
        }
    }

    [Test]
    public async Task GetBackupsList_WithBackupFiles_ReturnsBackupInfoList()
    {
        // Arrange
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        CreateTestBackupFiles(botBackupPath, 3);

        // Act
        var result = await _service.GetBackupsList(TestBotName);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Value.Count(), Is.EqualTo(3));

            foreach (var backup in result.Value)
            {
                Assert.That(backup.Name, Is.Not.Null);
                Assert.That(backup.Size, Is.GreaterThan(0));
                Assert.That(backup.Date, Is.GreaterThan(DateTime.MinValue));
            }
        }
    }

    [Test]
    public async Task GetBackupsList_ReturnsBackupsNewestFirstByNameDate()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var files = CreateTestBackupFiles(botBackupPath, 5);
        File.WriteAllText(Path.Combine(botBackupPath, "manual-copy.zip"), "manual");

        var result = await _service.GetBackupsList(TestBotName);

        var expected = files.Select(file => file.Name).Reverse().Append("manual-copy.zip");
        Assert.That(result.Value.Select(backup => backup.Name), Is.EqualTo(expected));
    }

    [Test]
    public async Task GetBackupsList_TakesDatesFromArchiveNames()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var path = Path.Combine(botBackupPath, "20261128050000.zip");
        File.WriteAllText(path, "backup");
        File.SetCreationTime(path, new DateTime(2025, 1, 1));
        File.SetLastWriteTime(path, new DateTime(2025, 1, 1));

        var result = await _service.GetBackupsList(TestBotName);

        Assert.That(result.Value.Single().Date, Is.EqualTo(new DateTime(2026, 11, 28, 5, 0, 0)));
    }

    [Test]
    public async Task GetBackupsList_ForANameThatDoesNotParse_UsesTheLastWriteTime()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var path = Path.Combine(botBackupPath, "manual-copy.zip");
        File.WriteAllText(path, "backup");
        var lastWrite = new DateTime(2025, 3, 4, 5, 6, 7, DateTimeKind.Local);
        File.SetLastWriteTime(path, lastWrite);

        var result = await _service.GetBackupsList(TestBotName);

        Assert.That(result.Value.Single().Date, Is.EqualTo(lastWrite));
    }

    [Test]
    public async Task GetBackupsList_LeavesOutPartialFiles()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        CreateTestBackupFiles(botBackupPath, 1);
        File.WriteAllText(Path.Combine(botBackupPath, "20261101050000.zip.partial"), "download");

        var result = await _service.GetBackupsList(TestBotName);

        Assert.That(result.Value.Select(backup => backup.Name), Has.None.EndsWith(".partial"));
        Assert.That(result.Value.Count(), Is.EqualTo(1));
    }

    [Test]
    public async Task GetBackupsList_OnlyReturnsZipFiles()
    {
        // Arrange
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        CreateTestBackupFiles(botBackupPath, 2);
        File.WriteAllText(Path.Combine(botBackupPath, "notazip.txt"), "test");
        File.WriteAllText(Path.Combine(botBackupPath, "alsonotazip.db"), "test");

        // Act
        var result = await _service.GetBackupsList(TestBotName);

        // Assert
        Assert.That(result.Value.Count(), Is.EqualTo(2));
    }

    [Test]
    [UnsupportedOSPlatform("windows")]
    public async Task GetBackupsList_WhenTheBackupFolderCannotBeRead_FailsAsUnexpectedAndAlerts()
    {
        Assume.That(OperatingSystem.IsWindows(), Is.False, "Folder permissions are set with Unix file modes.");

        // Arrange
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        CreateTestBackupFiles(botBackupPath, 1);
        var originalMode = File.GetUnixFileMode(botBackupPath);
        File.SetUnixFileMode(botBackupPath, UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        try
        {
            // Act
            var result = await _service.GetBackupsList(TestBotName);

            // Assert
            using (Assert.EnterMultipleScope())
            {
                Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.Unexpected));
                Assert.That(result.Errors[0].Message, Is.EqualTo(BackupOperationFailure.Unexpected.ToEnglishText()));
            }

            await _notificationService.Received(1).SendErrorNotification(
                Arg.Is<string>(message => message.Contains("Failed to get backups list", StringComparison.Ordinal)),
                TestBotName);
        }
        finally
        {
            File.SetUnixFileMode(botBackupPath, originalMode);
        }
    }

    [Test]
    public async Task RemoveBackup_WithExistingFile_DeletesFileAndReturnsSuccess()
    {
        // Arrange
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var fileName = "backup.zip";
        var filePath = Path.Combine(botBackupPath, fileName);
        File.WriteAllText(filePath, "test backup");

        // Act
        var result = await _service.RemoveBackup(fileName, TestBotName);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(File.Exists(filePath), Is.False);
        }
    }

    [Test]
    public async Task RemoveBackup_WithNonExistentFile_ReturnsFailure()
    {
        // Arrange
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var fileName = "nonexistent.zip";

        // Act
        var result = await _service.RemoveBackup(fileName, TestBotName);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsFailed, Is.True);
            Assert.That(result.Errors[0].Message, Is.EqualTo(BackupOperationFailure.NotFound.ToEnglishText()));
            Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.NotFound));
        }

        await _notificationService.DidNotReceiveWithAnyArgs().SendErrorNotification(default!, default!);
    }

    [Test]
    [UnsupportedOSPlatform("windows")]
    public async Task RemoveBackup_WhenTheFileCannotBeDeleted_FailsAsUnexpectedWithoutAnAlert()
    {
        Assume.That(OperatingSystem.IsWindows(), Is.False, "Folder permissions are set with Unix file modes.");

        // Arrange
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var fileName = "backup.zip";
        File.WriteAllText(Path.Combine(botBackupPath, fileName), "test backup");
        var originalMode = File.GetUnixFileMode(botBackupPath);
        File.SetUnixFileMode(botBackupPath, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        try
        {
            // Act
            var result = await _service.RemoveBackup(fileName, TestBotName);

            // Assert
            Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.Unexpected));
            Assert.That(result.Errors[0].Message, Is.EqualTo(BackupOperationFailure.Unexpected.ToEnglishText()));
            await _notificationService.DidNotReceiveWithAnyArgs().SendErrorNotification(default!, default!);
        }
        finally
        {
            File.SetUnixFileMode(botBackupPath, originalMode);
        }
    }

    private static BackupOperationFailure? ReasonOf(ResultBase result) =>
        result.Errors.OfType<ReasonError<BackupOperationFailure>>().SingleOrDefault()?.Reason;

    [Test]
    public async Task GetBackupPath_WithExistingFile_ReturnsFilePath()
    {
        // Arrange
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var fileName = "backup.zip";
        var expectedPath = Path.Combine(botBackupPath, fileName);
        File.WriteAllText(expectedPath, "test");

        // Act
        var result = await _service.GetBackupPath(fileName, TestBotName);

        // Assert
        Assert.That(result, Is.EqualTo(expectedPath));
    }

    [Test]
    public async Task GetBackupPath_WithNonExistentFile_ReturnsEmptyString()
    {
        // Arrange
        var fileName = "nonexistent.zip";

        // Act
        var result = await _service.GetBackupPath(fileName, TestBotName);

        // Assert
        Assert.That(result, Is.Empty);
        await _notificationService.Received(1).SendErrorNotification(
            Arg.Is<string>(s => s.Contains($"Backup file '{fileName}' not found")),
            TestBotName);
    }

    /// <summary>
    /// Creates <paramref name="count"/> archives named a day apart, oldest first.
    /// </summary>
    private static List<FileInfo> CreateTestBackupFiles(string directory, int count)
    {
        var files = new List<FileInfo>();
        var first = new DateTime(2026, 11, 1, 5, 0, 0);

        for (var i = 0; i < count; i++)
        {
            var filePath = Path.Combine(directory, $"{first.AddDays(i):yyyyMMddHHmmss}.zip");
            File.WriteAllText(filePath, $"Test backup content {i}");
            files.Add(new FileInfo(filePath));
        }

        return files;
    }

    [Test]
    public void FindArchivePath_ForAnExistingArchive_ReturnsItsFullPath()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var archivePath = Path.Combine(botBackupPath, "20261128050000.zip");
        File.WriteAllText(archivePath, "archive");

        Assert.That(_service.FindArchivePath(TestBotName, "20261128050000.zip"), Is.EqualTo(archivePath));
    }

    [Test]
    public async Task FindArchivePath_ForAMissingArchive_ReturnsNullWithoutAlertOrLog()
    {
        Directory.CreateDirectory(Path.Combine(_testBackupsPath, TestBotName));

        var path = _service.FindArchivePath(TestBotName, "20261128050000.zip");

        Assert.That(path, Is.Null);
        await _notificationService.DidNotReceiveWithAnyArgs().SendErrorNotification(default!, default!);
        Assert.That(_logger.ReceivedCalls(), Is.Empty);
    }

    [TestCase("..")]
    [TestCase(".")]
    [TestCase("../secret.zip")]
    [TestCase("..\\secret.zip")]
    [TestCase("nested/20261128050000.zip")]
    [TestCase("")]
    public void FindArchivePath_ForANameThatIsNotAPlainFileName_ReturnsNull(string name)
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(Path.Combine(botBackupPath, "nested"));
        File.WriteAllText(Path.Combine(botBackupPath, "nested", "20261128050000.zip"), "archive");
        File.WriteAllText(Path.Combine(_testBackupsPath, "secret.zip"), "outside the bot folder");

        Assert.That(_service.FindArchivePath(TestBotName, name), Is.Null);
    }

    [Test]
    public void PrepareDownloadPath_CreatesTheBotFolderAndReturnsThePartialPathOfTheBackup()
    {
        var path = _service.PrepareDownloadPath(TestBotName, "20261128050000.zip");

        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Directory.Exists(botBackupPath), Is.True);
            Assert.That(Path.GetDirectoryName(path), Is.EqualTo(botBackupPath));
            Assert.That(path, Is.EqualTo(Path.Combine(botBackupPath, "20261128050000.zip" + LocalBackupHelperService.PartialExtension)));
            Assert.That(File.Exists(path), Is.False);
        }
    }

    [TestCase("..")]
    [TestCase("../secret.zip")]
    [TestCase("nested/20261128050000.zip")]
    [TestCase("")]
    public void PrepareDownloadPath_ForANameThatIsNotAPlainFileName_ReturnsNull(string name)
    {
        Assert.That(_service.PrepareDownloadPath(TestBotName, name), Is.Null);
    }

    [Test]
    public async Task AddDownloadedArchive_RenamesThePartialFileToTheBackupName()
    {
        var partialPath = _service.PrepareDownloadPath(TestBotName, "20261128050000.zip")!;
        File.WriteAllText(partialPath, "archive");

        var result = await _service.AddDownloadedArchive(TestBotName, partialPath, "20261128050000.zip");

        var archivePath = Path.Combine(_testBackupsPath, TestBotName, "20261128050000.zip");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(File.Exists(partialPath), Is.False);
            Assert.That(File.ReadAllText(archivePath), Is.EqualTo("archive"));
            Assert.That(_service.FindArchivePath(TestBotName, "20261128050000.zip"), Is.EqualTo(archivePath));
        }
    }

    [Test]
    public async Task AddDownloadedArchive_WhenTheBackupNameExists_FailsAndLeavesBothFiles()
    {
        var partialPath = _service.PrepareDownloadPath(TestBotName, "20261128050000.zip")!;
        File.WriteAllText(partialPath, "downloaded");
        var archivePath = Path.Combine(_testBackupsPath, TestBotName, "20261128050000.zip");
        File.WriteAllText(archivePath, "existing");

        var result = await _service.AddDownloadedArchive(TestBotName, partialPath, "20261128050000.zip");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsFailed, Is.True);
            Assert.That(File.ReadAllText(partialPath), Is.EqualTo("downloaded"));
            Assert.That(File.ReadAllText(archivePath), Is.EqualTo("existing"));
        }
    }

    [TestCase("../20261128050000.zip")]
    [TestCase("nested/20261128050000.zip")]
    [TestCase("..")]
    public async Task AddDownloadedArchive_ForANameOutsideTheBotFolder_FailsAndMovesNothing(string name)
    {
        var partialPath = _service.PrepareDownloadPath(TestBotName, "20261128050000.zip")!;
        File.WriteAllText(partialPath, "downloaded");
        Directory.CreateDirectory(Path.Combine(_testBackupsPath, TestBotName, "nested"));

        var result = await _service.AddDownloadedArchive(TestBotName, partialPath, name);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsFailed, Is.True);
            Assert.That(File.ReadAllText(partialPath), Is.EqualTo("downloaded"));
            Assert.That(File.Exists(Path.Combine(_testBackupsPath, "20261128050000.zip")), Is.False);
            Assert.That(File.Exists(Path.Combine(_testBackupsPath, TestBotName, "nested", "20261128050000.zip")), Is.False);
        }
    }

    [Test]
    public async Task AddDownloadedArchive_ForAPartialFileOutsideTheBotFolder_FailsAndMovesNothing()
    {
        var outsidePath = Path.Combine(_testBackupsPath, "20261128050000.zip" + LocalBackupHelperService.PartialExtension);
        File.WriteAllText(outsidePath, "downloaded");
        Directory.CreateDirectory(Path.Combine(_testBackupsPath, TestBotName));

        var result = await _service.AddDownloadedArchive(TestBotName, outsidePath, "20261128050000.zip");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsFailed, Is.True);
            Assert.That(File.Exists(outsidePath), Is.True);
            Assert.That(_service.FindArchivePath(TestBotName, "20261128050000.zip"), Is.Null);
        }
    }
}
