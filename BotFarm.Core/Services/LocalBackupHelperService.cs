using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using FluentResults;
using Microsoft.Extensions.Logging;

namespace BotFarm.Core.Services;

/// <summary>
/// Handles retention, lookup, and archive paths for on-disk backups.
/// </summary>
/// <remarks>
/// Failures are logged and returned; none is sent as an alert.
/// </remarks>
public class LocalBackupHelperService : ILocalBackupHelperService
{
    private readonly ILogger<LocalBackupHelperService> _logger;
    private readonly BackupOperationGate _gate;
    private readonly string backupsPath;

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
        IAppDataPaths dataPaths,
        BackupOperationGate gate)
    {
        _logger = logger;
        _gate = gate;
        backupsPath = dataPaths.Backups;
    }

    /// <summary>
    /// Deletes the bot's archives beyond the newest <paramref name="maxBackupsToKeep"/>, ordered by
    /// <see cref="BackupArchiveName.NewestFirst"/>, and stale partial downloads.
    /// </summary>
    /// <remarks>
    /// An archive is deleted only while its <see cref="BackupOperationGate"/> lock is free, taken without waiting;
    /// an archive another operation holds is kept until a later cleanup. A partial download counts as stale when it
    /// has not been written to for <see cref="StalePartialAge"/>, so a download that is still running keeps its file.
    /// A failed deletion is returned with the archives removed before it and is not logged here.
    /// </remarks>
    public BackupCleanupResult CleanupBackups(string botName, int maxBackupsToKeep)
    {
        var removed = new List<string>();
        try
        {
            var botBackupPath = GetBotFolder(botName);
            
            if (!Directory.Exists(botBackupPath))
            {
                _logger.LogWarning("Backup folder not found for bot '{BotName}'", botName);
                return new BackupCleanupResult(removed, null);
            }

            var archiveNames = GetArchiveFiles(botBackupPath).Select(file => file.Name);
            foreach (var name in BackupArchiveName.SelectExpired(archiveNames, maxBackupsToKeep))
            {
                using var hold = _gate.TryAcquire(botName, name);
                if (hold == null)
                {
                    _logger.LogInformation(
                        "Keeping old backup file '{BackupName}' because another action is running on it.",
                        name);
                    continue;
                }

                _logger.LogInformation("Deleting old backup file: '{BackupName}'", name);
                File.Delete(GetArchivePath(botName, name));
                removed.Add(name);
            }

            RemoveStalePartialFiles(botBackupPath);
        }
        catch (Exception ex)
        {
            return new BackupCleanupResult(removed, ex);
        }

        return new BackupCleanupResult(removed, null);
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

            _logger.LogInformation("Deleting stale partial download: '{FileName}'", file.Name);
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
    /// The path of a new archive in the bot's backups folder, named after the server's local time.
    /// </summary>
    public string CreateArchivePath(string botName)
    {
        Directory.CreateDirectory(GetBotFolder(botName));
        return GetArchivePath(botName, $"{DateTime.Now:yyyyMMddHHmmss}{BackupArchiveName.Extension}");
    }

    /// <summary>
    /// Returns metadata for all backup archives currently stored for a bot, newest first. Each date comes from the
    /// archive name, or from the file's last write time when the name holds none.
    /// </summary>
    public Result<IEnumerable<BackupInfo>> GetBackupsList(string botName)
    {
        try
        {
            var botBackupPath = GetBotFolder(botName);
            
            if (!Directory.Exists(botBackupPath))
            {
                _logger.LogWarning("Backup folder not found for bot '{BotName}'", botName);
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
            _logger.LogError(ex, "Failed to get backups list.");

            return Result.Fail(BackupOperationFailure.Unexpected.ToFailure());
        }
    }

    /// <summary>
    /// Deletes a single backup archive from disk.
    /// </summary>
    /// <remarks>
    /// The archive is looked up with <see cref="FindArchivePath"/>.
    /// </remarks>
    public Result RemoveBackup(string fileName, string botName)
    {
        try
        {
            var filePath = FindArchivePath(botName, fileName);

            if (filePath == null)
            {
                _logger.LogWarning(
                    "Backup file '{BackupName}' not found for bot '{BotName}'.",
                    fileName,
                    botName);
                return Result.Fail(BackupOperationFailure.NotFound.ToFailure());
            }

            File.Delete(filePath);

            _logger.LogInformation(
                "Deleted backup file: '{BackupName}' for bot '{BotName}'",
                fileName,
                botName);

            return Result.Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to remove backup '{BackupName}'.", fileName);

            return Result.Fail(BackupOperationFailure.Unexpected.ToFailure());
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
    /// fails. Failures are logged as warnings.
    /// </remarks>
    public Result<string> AddDownloadedArchive(string botName, string partialPath, string backupName)
    {
        if (!IsPlainFileName(backupName))
        {
            _logger.LogWarning(
                "Downloaded archive name '{BackupName}' of bot {BotName} is not a plain file name.",
                backupName,
                botName);
            return Result.Fail<string>(BackupOperationFailure.NotFound.ToFailure());
        }

        var botFolder = Path.GetFullPath(GetBotFolder(botName));
        var fullPartialPath = Path.GetFullPath(partialPath);
        if (!string.Equals(Path.GetDirectoryName(fullPartialPath), botFolder, StringComparison.Ordinal))
        {
            _logger.LogWarning(
                "Downloaded file for backup '{BackupName}' is not in the backups folder of bot {BotName}.",
                backupName,
                botName);
            return Result.Fail<string>(BackupOperationFailure.Unexpected.ToFailure());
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
                "Downloaded backup '{BackupName}' of bot {BotName} could not be added.",
                backupName,
                botName);
            return Result.Fail<string>(BackupOperationFailure.Unexpected.ToFailure());
        }

        _logger.LogInformation(
            "Added downloaded backup '{BackupName}' of bot {BotName}.",
            backupName,
            botName);
        return Result.Ok(archivePath);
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
}
