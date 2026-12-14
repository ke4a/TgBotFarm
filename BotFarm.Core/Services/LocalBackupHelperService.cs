using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using Microsoft.Extensions.Logging;

namespace BotFarm.Core.Services;

/// <summary>
/// Handles retention, lookup, and archive paths for on-disk backups.
/// </summary>
public class LocalBackupHelperService : ILocalBackupHelperService
{
    private readonly ILogger<LocalBackupHelperService> _logger;
    private readonly BackupOperationGate _gate;
    private readonly TimeProvider _timeProvider;
    private readonly string backupsPath;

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
        BackupOperationGate gate,
        TimeProvider timeProvider)
    {
        _logger = logger;
        _gate = gate;
        _timeProvider = timeProvider;
        backupsPath = dataPaths.Backups;
    }

    /// <inheritdoc />
    /// <remarks>
    /// A partial download is removed only when it has not been written to for <see cref="StalePartialAge"/>, so a
    /// running download keeps its file.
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
        foreach (var file in new DirectoryInfo(botBackupPath).EnumerateFiles($"*{BackupArchiveName.PartialExtension}"))
        {
            if (file.LastWriteTimeUtc >= staleBefore)
            {
                continue;
            }

            _logger.LogInformation("Deleting stale partial download: '{FileName}'", file.Name);
            file.Delete();
        }
    }

    private static IEnumerable<FileInfo> GetArchiveFiles(string botBackupPath) =>
        new DirectoryInfo(botBackupPath)
            .EnumerateFiles($"*{BackupArchiveName.Extension}")
            .Where(file => BackupArchiveName.HasExtension(file.Name));

    /// <inheritdoc />
    public string CreateArchivePath(string botName)
    {
        Directory.CreateDirectory(GetBotFolder(botName));
        return GetArchivePath(botName, BackupArchiveName.Create(_timeProvider.GetLocalNow().DateTime));
    }

    /// <inheritdoc />
    public IEnumerable<BackupInfo> GetBackupsList(string botName)
    {
        try
        {
            var botBackupPath = GetBotFolder(botName);
            
            if (!Directory.Exists(botBackupPath))
            {
                _logger.LogWarning("Backup folder not found for bot '{BotName}'", botName);
                return [];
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

            return backupFiles;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get backups list.");

            throw new BackupException(BackupOperationFailure.Unexpected, ex);
        }
    }

    /// <inheritdoc />
    public void RemoveBackup(string fileName, string botName)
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
                throw new BackupException(BackupOperationFailure.NotFound);
            }

            File.Delete(filePath);

            _logger.LogInformation(
                "Deleted backup file: '{BackupName}' for bot '{BotName}'",
                fileName,
                botName);
        }
        catch (Exception ex) when (ex is not BackupException)
        {
            _logger.LogError(ex, "Failed to remove backup '{BackupName}'.", fileName);

            throw new BackupException(BackupOperationFailure.Unexpected, ex);
        }
    }

    /// <inheritdoc />
    public string? FindArchivePath(string botName, string backupName)
    {
        if (!BackupArchiveName.IsPlainName(backupName))
        {
            return null;
        }

        var path = GetArchivePath(botName, backupName);
        return File.Exists(path) ? path : null;
    }

    /// <inheritdoc />
    public string? PrepareDownloadPath(string botName, string backupName)
    {
        if (!BackupArchiveName.IsPlainName(backupName))
        {
            return null;
        }

        Directory.CreateDirectory(GetBotFolder(botName));
        return GetArchivePath(botName, backupName + BackupArchiveName.PartialExtension);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The rename never replaces an existing file, so an archive that appears meanwhile is kept.
    /// </remarks>
    public string AddDownloadedArchive(string botName, string partialPath, string backupName)
    {
        var archivePath = GetArchivePath(botName, backupName);
        try
        {
            File.Move(partialPath, archivePath, overwrite: false);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(
                ex,
                "Downloaded backup '{BackupName}' of bot {BotName} could not be added.",
                backupName,
                botName);
            throw new BackupException(BackupOperationFailure.Unexpected, ex);
        }

        _logger.LogInformation(
            "Added downloaded backup '{BackupName}' of bot {BotName}.",
            backupName,
            botName);
        return archivePath;
    }

    private string GetBotFolder(string botName) => Path.Combine(backupsPath, botName);

    private string GetArchivePath(string botName, string backupName) =>
        Path.Combine(GetBotFolder(botName), backupName);
}
