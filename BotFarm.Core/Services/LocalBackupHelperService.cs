using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using FluentResults;
using ICSharpCode.SharpZipLib.Zip;
using Microsoft.Extensions.Logging;

namespace BotFarm.Core.Services;

/// <summary>
/// Handles retention, lookup, and archive file creation for on-disk backups.
/// </summary>
public class LocalBackupHelperService : ILocalBackupHelperService
{
    private readonly ILogger<LocalBackupHelperService> _logger;
    private readonly INotificationService _notificationService;
    private readonly string backupsPath;
    private const string logPrefix = $"[{nameof(LocalBackupHelperService)}]";

    /// <summary>
    /// The extension added to an archive's name while it is being downloaded, as in <c>20261128050000.zip.partial</c>.
    /// </summary>
    public const string PartialExtension = ".partial";

    /// <summary>
    /// How long a partial download must go unwritten before cleanup removes it.
    /// </summary>
    internal static readonly TimeSpan StalePartialAge = TimeSpan.FromHours(1);

    /// <summary>
    /// Creates the local backup helper that stores archives in the configured backups folder.
    /// </summary>
    public LocalBackupHelperService(
        ILogger<LocalBackupHelperService> logger,
        INotificationService notificationService,
        IAppDataPaths dataPaths)
    {
        _logger = logger;
        _notificationService = notificationService;
        backupsPath = dataPaths.Backups;
    }

    /// <summary>
    /// Deletes the bot's archives beyond the newest <paramref name="maxBackupsToKeep"/>, ordered by
    /// <see cref="BackupArchiveName.NewestFirst"/>, and stale partial downloads.
    /// </summary>
    /// <remarks>
    /// A partial download counts as stale when it has not been written to for <see cref="StalePartialAge"/>, so a
    /// download that is still running keeps its file. When a deletion fails, the failure is logged and sent to the
    /// bot's admin chat, and the archives removed before it are returned.
    /// </remarks>
    public async Task<IReadOnlyList<string>> CleanupBackups(string botName, int maxBackupsToKeep)
    {
        var removed = new List<string>();
        try
        {
            var botBackupPath = GetBotFolder(botName);
            
            if (!Directory.Exists(botBackupPath))
            {
                _logger.LogWarning("{LogPrefix} Backup folder not found for bot '{BotName}'", logPrefix, botName);
                return removed;
            }

            var archiveNames = GetArchiveFiles(botBackupPath).Select(file => file.Name);
            foreach (var name in BackupArchiveName.SelectExpired(archiveNames, maxBackupsToKeep))
            {
                _logger.LogInformation("{LogPrefix} Deleting old backup file: '{BackupName}'", logPrefix, name);
                File.Delete(GetArchivePath(botName, name));
                removed.Add(name);
            }

            RemoveStalePartialFiles(botBackupPath);
        }
        catch (Exception ex)
        {
            var message = $"{logPrefix} Failed to clean up backups. Error: '{ex.Message}'";
            _logger.LogError(ex, "{LogPrefix} Failed to clean up backups. Error: '{ErrorMessage}'", logPrefix, ex.Message);
            await _notificationService.SendErrorNotification(message, botName);
        }

        return removed;
    }

    private void RemoveStalePartialFiles(string botBackupPath)
    {
        var staleBefore = DateTime.UtcNow - StalePartialAge;
        foreach (var file in new DirectoryInfo(botBackupPath).EnumerateFiles($"*{PartialExtension}"))
        {
            if (file.LastWriteTimeUtc >= staleBefore)
            {
                continue;
            }

            _logger.LogInformation("{LogPrefix} Deleting stale partial download: '{FileName}'", logPrefix, file.Name);
            file.Delete();
        }
    }

    /// <summary>
    /// The bot folder's backup archives, leaving out partial downloads and other files.
    /// </summary>
    private static IEnumerable<FileInfo> GetArchiveFiles(string botBackupPath) =>
        new DirectoryInfo(botBackupPath)
            .EnumerateFiles($"*{BackupArchiveName.Extension}")
            .Where(file => file.Name.EndsWith(BackupArchiveName.Extension, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Creates an empty timestamped zip archive for a bot.
    /// </summary>
    public async Task<string> CreateArchive(string botName)
    {
        try
        {
            Directory.CreateDirectory(GetBotFolder(botName));
            var archivePath = GetArchivePath(botName, $"{DateTime.Now:yyyyMMddHHmmss}{BackupArchiveName.Extension}");

            using (FileStream fs = File.Create(archivePath)) //create empty archive
            using (ZipOutputStream zipStream = new(fs))
            {
                zipStream.IsStreamOwner = true;
                zipStream.Close();
            }

            return archivePath;
        }
        catch (Exception ex)
        {
            var message = $"{logPrefix} Failed to create backup archive. Error: '{ex.Message}'";
            _logger.LogError(
                ex,
                "{LogPrefix} Failed to create backup archive. Error: '{ErrorMessage}'",
                logPrefix,
                ex.Message);
            await _notificationService.SendErrorNotification(message, botName);

            return string.Empty;
        }
    }

    /// <summary>
    /// Returns metadata for all backup archives currently stored for a bot, newest first. Each date comes from the
    /// archive name, or from the file's last write time when the name holds none.
    /// </summary>
    public async Task<Result<IEnumerable<BackupInfo>>> GetBackupsList(string botName)
    {
        try
        {
            var botBackupPath = GetBotFolder(botName);
            
            if (!Directory.Exists(botBackupPath))
            {
                _logger.LogWarning("{LogPrefix} Backup folder not found for bot '{BotName}'", logPrefix, botName);
                return Result.Ok(Enumerable.Empty<BackupInfo>());
            }

            var backupFiles = GetArchiveFiles(botBackupPath)
                .Select(fileInfo => new BackupInfo
                {
                    Name = fileInfo.Name,
                    Size = fileInfo.Length,
                    Date = BackupArchiveName.GetDate(fileInfo.Name, fileInfo.LastWriteTime)
                })
                .OrderBy(backup => backup.Name, BackupArchiveName.NewestFirst)
                .ToList();

            return Result.Ok<IEnumerable<BackupInfo>>(backupFiles);
        }
        catch (Exception ex)
        {
            var message = $"{logPrefix} Failed to get backups list. Error: '{ex.Message}'";
            _logger.LogError(ex, "{LogPrefix} Failed to get backups list. Error: '{ErrorMessage}'", logPrefix, ex.Message);
            await _notificationService.SendErrorNotification(message, botName);

            return Result.Fail(new ReasonError<BackupOperationFailure>(
                BackupOperationFailure.Unexpected,
                BackupOperationFailure.Unexpected.ToEnglishText()));
        }
    }

    /// <summary>
    /// Deletes a single backup archive from disk.
    /// </summary>
    /// <remarks>
    /// The archive is looked up with <see cref="FindArchivePath"/>. Failures are logged and send no alert; the caller
    /// reports them.
    /// </remarks>
    public Task<Result> RemoveBackup(string fileName, string botName)
    {
        try
        {
            var filePath = FindArchivePath(botName, fileName);

            if (filePath == null)
            {
                _logger.LogWarning(
                    "{LogPrefix} Backup file '{BackupName}' not found for bot '{BotName}'.",
                    logPrefix,
                    fileName,
                    botName);
                return Task.FromResult(Result.Fail(
                    new ReasonError<BackupOperationFailure>(
                        BackupOperationFailure.NotFound,
                        BackupOperationFailure.NotFound.ToEnglishText())));
            }

            File.Delete(filePath);

            var successMessage = $"{logPrefix} Deleted backup file: '{fileName}' for bot '{botName}'";
            _logger.LogInformation(
                "{LogPrefix} Deleted backup file: '{BackupName}' for bot '{BotName}'",
                logPrefix,
                fileName,
                botName);

            return Task.FromResult(Result.Ok().WithSuccess(successMessage));
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "{LogPrefix} Failed to remove backup '{BackupName}'. Error: '{ErrorMessage}'",
                logPrefix,
                fileName,
                ex.Message);

            return Task.FromResult(Result.Fail(
                new ReasonError<BackupOperationFailure>(
                    BackupOperationFailure.Unexpected,
                    BackupOperationFailure.Unexpected.ToEnglishText())));
        }
    }

    /// <summary>
    /// The full path of the bot's archive <paramref name="backupName"/> in the backups folder, or
    /// <see langword="null"/> when the name is not a plain file name or the file does not exist.
    /// </summary>
    public string? FindArchivePath(string botName, string backupName)
    {
        if (!IsPlainFileName(backupName))
        {
            return null;
        }

        var path = GetArchivePath(botName, backupName);
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// The bot's archive <paramref name="backupName"/> with <see cref="PartialExtension"/> added, in the bot's
    /// backups folder, which is created when missing.
    /// </summary>
    public string? PrepareDownloadPath(string botName, string backupName)
    {
        if (!IsPlainFileName(backupName))
        {
            return null;
        }

        Directory.CreateDirectory(GetBotFolder(botName));
        return GetArchivePath(botName, backupName + PartialExtension);
    }

    /// <summary>
    /// Renames the verified partial download at <paramref name="partialPath"/> to the bot's archive
    /// <paramref name="backupName"/>.
    /// </summary>
    /// <remarks>
    /// The rename never replaces an existing file, so an archive that appears meanwhile is kept and the rename
    /// fails. Failures are logged as warnings and send no alert; the caller reports them.
    /// </remarks>
    public Task<Result> AddDownloadedArchive(string botName, string partialPath, string backupName)
    {
        if (!IsPlainFileName(backupName))
        {
            _logger.LogWarning(
                "{LogPrefix} Downloaded archive name '{BackupName}' of bot {BotName} is not a plain file name.",
                logPrefix,
                backupName,
                botName);
            return Task.FromResult(Result.Fail($"{logPrefix} Backup name '{backupName}' is not a plain file name."));
        }

        var botFolder = Path.GetFullPath(GetBotFolder(botName));
        var fullPartialPath = Path.GetFullPath(partialPath);
        if (!string.Equals(Path.GetDirectoryName(fullPartialPath), botFolder, StringComparison.Ordinal))
        {
            _logger.LogWarning(
                "{LogPrefix} Downloaded file for backup '{BackupName}' is not in the backups folder of bot {BotName}.",
                logPrefix,
                backupName,
                botName);
            return Task.FromResult(Result.Fail(
                $"{logPrefix} The downloaded file is not in the backups folder of bot '{botName}'."));
        }

        var archivePath = GetArchivePath(botName, backupName);
        try
        {
            File.Move(fullPartialPath, archivePath, overwrite: false);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(
                ex,
                "{LogPrefix} Downloaded backup '{BackupName}' of bot {BotName} could not be added.",
                logPrefix,
                backupName,
                botName);
            return Task.FromResult(Result.Fail(
                $"{logPrefix} Downloaded backup '{backupName}' of bot '{botName}' could not be added."));
        }

        _logger.LogInformation(
            "{LogPrefix} Added downloaded backup '{BackupName}' of bot {BotName}.",
            logPrefix,
            backupName,
            botName);
        return Task.FromResult(Result.Ok());
    }

    /// <summary>
    /// The bot's folder in the backups folder.
    /// </summary>
    private string GetBotFolder(string botName) => Path.Combine(backupsPath, botName);

    /// <summary>
    /// Where the bot's archive <paramref name="backupName"/> is stored, whether or not it exists.
    /// </summary>
    private string GetArchivePath(string botName, string backupName) =>
        Path.Combine(GetBotFolder(botName), backupName);

    /// <summary>
    /// Whether <paramref name="name"/> names a file directly in a folder, without any folder part.
    /// </summary>
    private static bool IsPlainFileName(string name) =>
        !string.IsNullOrWhiteSpace(name)
        && name is not ("." or "..")
        && name.IndexOfAny(['/', '\\']) < 0
        && Path.GetFileName(name) == name;

    /// <summary>
    /// Resolves a backup archive path and reports a missing file through notifications.
    /// </summary>
    public async Task<string> GetBackupPath(string fileName, string botName)
    {
        var filePath = FindArchivePath(botName, fileName);

        if (filePath == null)
        {
            var notFoundMessage = $"{logPrefix} Backup file '{fileName}' not found for bot '{botName}'.";
            _logger.LogWarning(
                "{LogPrefix} Backup file '{BackupName}' not found for bot '{BotName}'.",
                logPrefix,
                fileName,
                botName);
            await _notificationService.SendErrorNotification(notFoundMessage, botName);

            return string.Empty;
        }

        return filePath;
    }
}
