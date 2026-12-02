using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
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
    private BackupOperationGate _gate = null!;
    private ManualTimeProvider _time = null!;
    private string _testBackupsPath = null!;
    private const string TestBotName = "TestBot";

    [SetUp]
    public void SetUp()
    {
        _logger = Substitute.For<ILogger<LocalBackupHelperService>>();
        _testBackupsPath = Path.Combine(Path.GetTempPath(), "BotFarm_Tests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(_testBackupsPath);
        var dataPaths = Substitute.For<IAppDataPaths>();
        dataPaths.Backups.Returns(_testBackupsPath);
        _gate = new BackupOperationGate();
        _time = new ManualTimeProvider();
        _service = new LocalBackupHelperService(_logger, dataPaths, _gate, _time);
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
    public void CleanupBackups_WithNoBackupDirectory_RemovesNothing()
    {
        // Arrange
        var nonExistentBot = "NonExistentBot";

        // Act
        var removed = _service.CleanupBackups(nonExistentBot, maxBackupsToKeep: 7).Removed;

        Assert.That(removed, Is.Empty);
    }

    [Test]
    public void CleanupBackups_WithFewerBackupsThanMax_DoesNotDeleteAny()
    {
        // Arrange
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        CreateTestBackupFiles(botBackupPath, 5);
        var initialFileCount = Directory.GetFiles(botBackupPath, "*.zip").Length;

        // Act
        var removed = _service.CleanupBackups(TestBotName, maxBackupsToKeep: 7).Removed;

        // Assert
        var finalFileCount = Directory.GetFiles(botBackupPath, "*.zip").Length;
        Assert.That(finalFileCount, Is.EqualTo(initialFileCount));
        Assert.That(removed, Is.Empty);
    }

    [Test]
    public void CleanupBackups_KeepsTheNewestArchivesByNameDate_WhateverTheFileTimesAre()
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

        var removed = _service.CleanupBackups(TestBotName, maxBackupsToKeep: 3).Removed;

        var remainingFiles = Directory.GetFiles(botBackupPath, "*.zip").Select(Path.GetFileName).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(remainingFiles, Is.EquivalentTo(files.TakeLast(3).Select(file => file.Name)));
            Assert.That(removed, Is.EquivalentTo(files.SkipLast(3).Select(file => file.Name)));
        }
    }

    [Test]
    public void CleanupBackups_SkipsAnArchiveAnotherOperationHolds()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var files = CreateTestBackupFiles(botBackupPath, 4);
        using var held = _gate.TryAcquire(TestBotName, files[0].Name);

        var removed = _service.CleanupBackups(TestBotName, maxBackupsToKeep: 2).Removed;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(removed, Is.EqualTo(new[] { files[1].Name }));
            Assert.That(File.Exists(files[0].FullName), Is.True);
            Assert.That(_gate.TryAcquire(TestBotName, files[1].Name), Is.Not.Null);
        }
    }

    [Test]
    public void CleanupBackups_RemovesArchivesWhoseNamesDoNotParseBeforeDatedOnes()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        CreateTestBackupFiles(botBackupPath, 2);
        File.WriteAllText(Path.Combine(botBackupPath, "manual-copy.zip"), "manual");

        var removed = _service.CleanupBackups(TestBotName, maxBackupsToKeep: 2).Removed;

        Assert.That(removed, Is.EqualTo(new[] { "manual-copy.zip" }));
        Assert.That(File.Exists(Path.Combine(botBackupPath, "manual-copy.zip")), Is.False);
        Assert.That(Directory.GetFiles(botBackupPath, "*.zip"), Has.Length.EqualTo(2));
    }

    [Test]
    public void CleanupBackups_RemovesStalePartialFiles()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        CreateTestBackupFiles(botBackupPath, 1);
        var stalePartial = Path.Combine(botBackupPath, "20261101050000.zip.partial");
        File.WriteAllText(stalePartial, "interrupted download");
        File.SetLastWriteTime(stalePartial, DateTime.Now.AddDays(-1));

        var removed = _service.CleanupBackups(TestBotName, maxBackupsToKeep: 7).Removed;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(removed, Is.Empty);
            Assert.That(File.Exists(stalePartial), Is.False);
            Assert.That(Directory.GetFiles(botBackupPath, "*.zip"), Has.Length.EqualTo(1));
        }
    }

    [Test]
    public void CleanupBackups_KeepsAPartialFileThatIsStillBeingWritten()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var activePartial = Path.Combine(botBackupPath, "20261101050000.zip.partial");
        File.WriteAllText(activePartial, "download in progress");

        _service.CleanupBackups(TestBotName, maxBackupsToKeep: 7);

        Assert.That(File.Exists(activePartial), Is.True);
    }

    [Test]
    [UnsupportedOSPlatform("windows")]
    public void CleanupBackups_WhenAnArchiveCannotBeDeleted_ReturnsTheErrorAndKeepsTheArchives()
    {
        Assume.That(OperatingSystem.IsWindows(), Is.False, "Folder permissions are set with Unix file modes.");

        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        CreateTestBackupFiles(botBackupPath, 3);
        var originalMode = File.GetUnixFileMode(botBackupPath);
        File.SetUnixFileMode(botBackupPath, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        try
        {
            var cleanup = _service.CleanupBackups(TestBotName, maxBackupsToKeep: 1);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(cleanup.Removed, Is.Empty);
                Assert.That(cleanup.Error, Is.InstanceOf<UnauthorizedAccessException>().Or.InstanceOf<IOException>());
                Assert.That(Directory.GetFiles(botBackupPath, "*.zip"), Has.Length.EqualTo(3));
            }
        }
        finally
        {
            File.SetUnixFileMode(botBackupPath, originalMode);
        }
    }

    [Test]
    public void CreateArchivePath_CreatesTheBotFolderAndReturnsAPathNamedAfterTheLocalTimeWithoutAFile()
    {
        var archivePath = _service.CreateArchivePath(TestBotName);

        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Directory.Exists(botBackupPath), Is.True);
            Assert.That(Path.GetDirectoryName(archivePath), Is.EqualTo(botBackupPath));
            Assert.That(
                Path.GetFileName(archivePath),
                Is.EqualTo(BackupArchiveName.Create(_time.GetLocalNow().DateTime)));
            Assert.That(File.Exists(archivePath), Is.False);
        }
    }

    [Test]
    public void GetBackupsList_WithNoBackupDirectory_ReturnsEmptyList()
    {
        // Act
        var result = _service.GetBackupsList("NonExistentBot");

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Value, Is.Empty);
        }
    }

    [Test]
    public void GetBackupsList_WithBackupFiles_ReturnsBackupInfoList()
    {
        // Arrange
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        CreateTestBackupFiles(botBackupPath, 3);

        // Act
        var result = _service.GetBackupsList(TestBotName);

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
    public void GetBackupsList_ReturnsBackupsNewestFirstByNameDate()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var files = CreateTestBackupFiles(botBackupPath, 5);
        File.WriteAllText(Path.Combine(botBackupPath, "manual-copy.zip"), "manual");

        var result = _service.GetBackupsList(TestBotName);

        var expected = files.Select(file => file.Name).Reverse().Append("manual-copy.zip");
        Assert.That(result.Value.Select(backup => backup.Name), Is.EqualTo(expected));
    }

    [Test]
    public void GetBackupsList_TakesDatesFromArchiveNames()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var path = Path.Combine(botBackupPath, "20261128050000.zip");
        File.WriteAllText(path, "backup");
        File.SetCreationTime(path, new DateTime(2025, 1, 1));
        File.SetLastWriteTime(path, new DateTime(2025, 1, 1));

        var result = _service.GetBackupsList(TestBotName);

        Assert.That(result.Value.Single().Date, Is.EqualTo(new DateTime(2026, 11, 28, 5, 0, 0)));
    }

    [Test]
    public void GetBackupsList_ForANameThatDoesNotParse_UsesTheLastWriteTime()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var path = Path.Combine(botBackupPath, "manual-copy.zip");
        File.WriteAllText(path, "backup");
        var lastWrite = new DateTime(2025, 3, 4, 5, 6, 7, DateTimeKind.Local);
        File.SetLastWriteTime(path, lastWrite);

        var result = _service.GetBackupsList(TestBotName);

        Assert.That(result.Value.Single().Date, Is.EqualTo(lastWrite));
    }

    [Test]
    public void GetBackupsList_LeavesOutPartialFiles()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        CreateTestBackupFiles(botBackupPath, 1);
        File.WriteAllText(Path.Combine(botBackupPath, "20261101050000.zip.partial"), "download");

        var result = _service.GetBackupsList(TestBotName);

        Assert.That(result.Value.Select(backup => backup.Name), Has.None.EndsWith(".partial"));
        Assert.That(result.Value.Count(), Is.EqualTo(1));
    }

    [Test]
    public void GetBackupsList_OnlyReturnsZipFiles()
    {
        // Arrange
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        CreateTestBackupFiles(botBackupPath, 2);
        File.WriteAllText(Path.Combine(botBackupPath, "notazip.txt"), "test");
        File.WriteAllText(Path.Combine(botBackupPath, "alsonotazip.db"), "test");

        // Act
        var result = _service.GetBackupsList(TestBotName);

        // Assert
        Assert.That(result.Value.Count(), Is.EqualTo(2));
    }

    [Test]
    public void GetBackupsList_LeavesOutAnArchiveWithAnUpperCaseExtension()
    {
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        CreateTestBackupFiles(botBackupPath, 1);
        File.WriteAllText(Path.Combine(botBackupPath, "20261201050000.ZIP"), "test");

        var result = _service.GetBackupsList(TestBotName);

        Assert.That(result.Value.Select(backup => backup.Name), Is.EqualTo(new[] { "20261101050000.zip" }));
    }

    [Test]
    [UnsupportedOSPlatform("windows")]
    public void GetBackupsList_WhenTheBackupFolderCannotBeRead_FailsAsUnexpectedAndLogsTheException()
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
            var result = _service.GetBackupsList(TestBotName);

            // Assert
            using (Assert.EnterMultipleScope())
            {
                Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.Unexpected));
                Assert.That(result.Errors[0].Message, Is.EqualTo(BackupOperationFailure.Unexpected.ToEnglishText()));
            }

            var error = _logger.LoggedEntries().Single(entry => entry.Level == LogLevel.Error);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(error.Message, Is.EqualTo("Failed to get backups list."));
                Assert.That(error.Exception, Is.Not.Null);
            }
        }
        finally
        {
            File.SetUnixFileMode(botBackupPath, originalMode);
        }
    }

    [Test]
    public void RemoveBackup_WithExistingFile_DeletesFileAndReturnsSuccess()
    {
        // Arrange
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var fileName = "backup.zip";
        var filePath = Path.Combine(botBackupPath, fileName);
        File.WriteAllText(filePath, "test backup");

        // Act
        var result = _service.RemoveBackup(fileName, TestBotName);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(File.Exists(filePath), Is.False);
        }
    }

    [Test]
    public void RemoveBackup_WithNonExistentFile_ReturnsFailure()
    {
        // Arrange
        var botBackupPath = Path.Combine(_testBackupsPath, TestBotName);
        Directory.CreateDirectory(botBackupPath);
        var fileName = "nonexistent.zip";

        // Act
        var result = _service.RemoveBackup(fileName, TestBotName);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsFailed, Is.True);
            Assert.That(result.Errors[0].Message, Is.EqualTo(BackupOperationFailure.NotFound.ToEnglishText()));
            Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.NotFound));
        }

    }

    [Test]
    [UnsupportedOSPlatform("windows")]
    public void RemoveBackup_WhenTheFileCannotBeDeleted_FailsAsUnexpected()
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
            var result = _service.RemoveBackup(fileName, TestBotName);

            // Assert
            Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.Unexpected));
            Assert.That(result.Errors[0].Message, Is.EqualTo(BackupOperationFailure.Unexpected.ToEnglishText()));
        }
        finally
        {
            File.SetUnixFileMode(botBackupPath, originalMode);
        }
    }

    private static BackupOperationFailure? ReasonOf(ResultBase result) =>
        result.GetReason<BackupOperationFailure>();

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
    public void FindArchivePath_ForAMissingArchive_ReturnsNullWithoutALog()
    {
        Directory.CreateDirectory(Path.Combine(_testBackupsPath, TestBotName));

        var path = _service.FindArchivePath(TestBotName, "20261128050000.zip");

        Assert.That(path, Is.Null);
        Assert.That(_logger.LoggedEntries(), Is.Empty);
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
            Assert.That(path, Is.EqualTo(Path.Combine(botBackupPath, "20261128050000.zip" + BackupArchiveName.PartialExtension)));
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
    public void AddDownloadedArchive_RenamesThePartialFileToTheBackupName()
    {
        var partialPath = _service.PrepareDownloadPath(TestBotName, "20261128050000.zip")!;
        File.WriteAllText(partialPath, "archive");

        var result = _service.AddDownloadedArchive(TestBotName, partialPath, "20261128050000.zip");

        var archivePath = Path.Combine(_testBackupsPath, TestBotName, "20261128050000.zip");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Value, Is.EqualTo(archivePath));
            Assert.That(File.Exists(partialPath), Is.False);
            Assert.That(File.ReadAllText(archivePath), Is.EqualTo("archive"));
            Assert.That(_service.FindArchivePath(TestBotName, "20261128050000.zip"), Is.EqualTo(archivePath));
        }
    }

    [Test]
    public void AddDownloadedArchive_WhenTheBackupNameExists_FailsAndLeavesBothFiles()
    {
        var partialPath = _service.PrepareDownloadPath(TestBotName, "20261128050000.zip")!;
        File.WriteAllText(partialPath, "downloaded");
        var archivePath = Path.Combine(_testBackupsPath, TestBotName, "20261128050000.zip");
        File.WriteAllText(archivePath, "existing");

        var result = _service.AddDownloadedArchive(TestBotName, partialPath, "20261128050000.zip");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.Unexpected));
            Assert.That(File.ReadAllText(partialPath), Is.EqualTo("downloaded"));
            Assert.That(File.ReadAllText(archivePath), Is.EqualTo("existing"));
        }
    }

    [TestCase("../20261128050000.zip")]
    [TestCase("nested/20261128050000.zip")]
    [TestCase("..")]
    public void AddDownloadedArchive_ForANameOutsideTheBotFolder_FailsAndMovesNothing(string name)
    {
        var partialPath = _service.PrepareDownloadPath(TestBotName, "20261128050000.zip")!;
        File.WriteAllText(partialPath, "downloaded");
        Directory.CreateDirectory(Path.Combine(_testBackupsPath, TestBotName, "nested"));

        var result = _service.AddDownloadedArchive(TestBotName, partialPath, name);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.NotFound));
            Assert.That(File.ReadAllText(partialPath), Is.EqualTo("downloaded"));
            Assert.That(File.Exists(Path.Combine(_testBackupsPath, "20261128050000.zip")), Is.False);
            Assert.That(File.Exists(Path.Combine(_testBackupsPath, TestBotName, "nested", "20261128050000.zip")), Is.False);
        }
    }

    [Test]
    public void AddDownloadedArchive_ForAPartialFileOutsideTheBotFolder_FailsAndMovesNothing()
    {
        var outsidePath = Path.Combine(_testBackupsPath, "20261128050000.zip" + BackupArchiveName.PartialExtension);
        File.WriteAllText(outsidePath, "downloaded");
        Directory.CreateDirectory(Path.Combine(_testBackupsPath, TestBotName));

        var result = _service.AddDownloadedArchive(TestBotName, outsidePath, "20261128050000.zip");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReasonOf(result), Is.EqualTo(BackupOperationFailure.Unexpected));
            Assert.That(File.Exists(outsidePath), Is.True);
            Assert.That(_service.FindArchivePath(TestBotName, "20261128050000.zip"), Is.Null);
        }
    }
}
