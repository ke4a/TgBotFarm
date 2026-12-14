using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Telemetry;
using Microsoft.Extensions.Caching.Hybrid;
using ICSharpCode.SharpZipLib.Zip;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;

namespace BotFarm.Core.Services;

/// <summary>
/// Creates and restores MongoDB backup archives for bot databases.
/// </summary>
public sealed class MongoDbBackupService : IBackupService
{
    internal const int RestoreBatchSize = 500;

    /// <summary>
    /// The archive folder that holds each collection's index definitions, next to the collection data files.
    /// </summary>
    internal const string IndexesFolder = "indexes/";

    private readonly IBotRegistry _botRegistry;
    private readonly IBotControlService _botControlService;
    private readonly ILogger<MongoDbBackupService> _logger;
    private readonly INotificationService _notificationService;
    private readonly ILocalBackupHelperService _localBackupHelperService;
    private readonly HybridCache _cache;
    private readonly BotEventMetrics _eventMetrics;
    private readonly IOptionsMonitor<BackupRetentionOptions> _retention;
    private readonly IBackupCopyQueue _copyQueue;
    private readonly IRemoteCopyStatusStore _statusStore;
    private readonly BackupOperationGate _gate;
    private readonly RemoteArchiveDownloader _downloader;
    private readonly string tempPath;

    /// <summary>
    /// Creates the backup coordinator and ensures the shared temporary folder exists.
    /// </summary>
    public MongoDbBackupService(
        IBotRegistry botRegistry,
        IBotControlService botControlService,
        ILogger<MongoDbBackupService> logger,
        INotificationService notificationService,
        ILocalBackupHelperService localBackupHelperService,
        HybridCache cache,
        IAppDataPaths dataPaths,
        BotEventMetrics eventMetrics,
        IOptionsMonitor<BackupRetentionOptions> retention,
        IBackupCopyQueue copyQueue,
        IRemoteCopyStatusStore statusStore,
        BackupOperationGate gate,
        RemoteArchiveDownloader downloader)
    {
        _botRegistry = botRegistry;
        _botControlService = botControlService;
        _logger = logger;
        _notificationService = notificationService;
        _localBackupHelperService = localBackupHelperService;
        _cache = cache;
        _eventMetrics = eventMetrics;
        _retention = retention;
        _copyQueue = copyQueue;
        _statusStore = statusStore;
        _gate = gate;
        _downloader = downloader;
        tempPath = dataPaths.Temp;

        Directory.CreateDirectory(tempPath);
    }

    /// <summary>
    /// Pauses incoming webhook deliveries while writing every collection and its index definitions from the bot
    /// database into a new zip archive.
    /// </summary>
    /// <remarks>
    /// After a successful backup, the bot's archives beyond <see cref="BackupRetentionOptions.KeepOnServer"/> are removed
    /// along with their stored copy failures, then the new archive, and only that one, is queued for copying to remote
    /// storage. When the copy failures cannot be removed, this is logged and the backup still succeeds. A failed
    /// backup, and a failed removal of old archives, are each logged with their exception and sent as one alert.
    /// Cancelling stops the backup, removes the partial archive and resumes the bot's updates. A finished backup is
    /// counted as <see cref="BotEvent.BackupCreated"/> or <see cref="BotEvent.BackupFailed"/>; a cancelled one is not
    /// counted.
    /// </remarks>
    public async Task<string> BackupDatabase(string botName, CancellationToken cancellationToken = default)
    {
        string fileName;
        try
        {
            fileName = await CreateBackup(botName, cancellationToken);
        }
        catch (BackupException)
        {
            _eventMetrics.Record(botName, BotEvent.BackupFailed);
            throw;
        }

        _eventMetrics.Record(botName, BotEvent.BackupCreated);
        return fileName;
    }

    private async Task<string> CreateBackup(string botName, CancellationToken cancellationToken)
    {
        if (!_botRegistry.HasService<IBotService>(botName))
        {
            _logger.LogWarning("No databases found for bot {BotName}.", botName);

            throw new BackupException(BackupOperationFailure.NoDatabase);
        }

        string archivePath;
        try
        {
            archivePath = await _botControlService.RunWithUpdatesPausedAsync(botName, token =>
            {
                _logger.LogInformation("Starting database backup.");
                return CreateBackupArchive(botName, token);
            }, cancellationToken);
        }
        catch (BotUpdatesPauseException ex)
        {
            var failMessage = "Database backup could not start because bot updates could not be paused.";
            _logger.LogError(
                "Database backup could not start because bot updates could not be paused.");
            await _notificationService.SendErrorNotification(failMessage, botName);

            throw new BackupException(BackupOperationFailure.UpdatesNotPaused, ex);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create backup.");
            await _notificationService.SendErrorNotification($"Failed to create backup. Error: '{ex.Message}'", botName);

            throw new BackupException(BackupOperationFailure.BackupFailed, ex);
        }

        var cleanup = _localBackupHelperService.CleanupBackups(botName, _retention.CurrentValue.KeepOnServer);
        if (cleanup.Error != null)
        {
            _logger.LogError(cleanup.Error, "Failed to clean up backups.");
            await _notificationService.SendErrorNotification(
                $"Failed to clean up backups. Error: '{cleanup.Error.Message}'",
                botName);
        }

        await RemoveCopyFailures(botName, cleanup.Removed);

        var fileName = Path.GetFileName(archivePath);
        _copyQueue.QueueArchive(botName, fileName);

        _logger.LogInformation("Database backup finished successfully.");
        return fileName;
    }

    /// <summary>
    /// Removes the stored copy failures of the archives <paramref name="removed"/> by server retention.
    /// </summary>
    private async Task RemoveCopyFailures(string botName, IReadOnlyList<string> removed)
    {
        if (removed.Count == 0)
        {
            return;
        }

        try
        {
            await _statusStore.RemoveFailuresAsync(botName, removed);
        }
        catch (PersistenceException ex)
        {
            _logger.LogError(
                ex,
                "The copy failures of the backups removed by server retention for bot {BotName} could not be removed.",
                botName);
        }
    }

    /// <summary>
    /// Writes every collection of the bot's database and its indexes to a new archive and returns its path. A
    /// partially written archive is removed before the exception propagates.
    /// </summary>
    private async Task<string> CreateBackupArchive(string botName, CancellationToken cancellationToken)
    {
        var archivePath = _localBackupHelperService.CreateArchivePath(botName);
        try
        {
            using (var fileStream = File.Create(archivePath))
            using (var zipStream = new ZipOutputStream(fileStream))
            {
                zipStream.IsStreamOwner = true;
                var dbService = _botRegistry.GetService<IMongoDbDatabaseService>(botName);
                _logger.LogInformation("Writing backup data to '{ArchivePath}'.", archivePath);

                foreach (var name in await dbService!.GetCollectionNames())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    _logger.LogInformation("Backing up collection '{CollectionName}'.", name);
                    var collectionData = dbService.GetCollectionData(name, cancellationToken);

                    zipStream.PutNextEntry(new ZipEntry($"{name}.bson"));
                    await foreach (var document in collectionData)
                    {
                        WriteDocument(zipStream, document);
                    }

                    zipStream.CloseEntry();

                    // Written even when the collection has no indexes, so a restore knows the list is complete.
                    zipStream.PutNextEntry(new ZipEntry(IndexEntryName(name)));
                    foreach (var index in await dbService.GetIndexDefinitions(name))
                    {
                        WriteDocument(zipStream, index);
                    }

                    zipStream.CloseEntry();
                }

                _logger.LogInformation("Ended writing backup data to '{ArchivePath}'.", archivePath);
            }

            return archivePath;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Database backup for bot {BotName} was cancelled.", botName);
            DeletePartialArchive(archivePath);

            throw;
        }
        catch
        {
            DeletePartialArchive(archivePath);

            throw;
        }
    }

    /// <summary>
    /// The archive entry that holds the index definitions of <paramref name="collectionName"/>.
    /// </summary>
    private static string IndexEntryName(string collectionName) => $"{IndexesFolder}{collectionName}.bson";

    private static void WriteDocument(Stream stream, BsonDocument document)
    {
        // BSON serialization backpatches document length, so each document needs a seekable buffer.
        using var documentStream = new MemoryStream();
        using (var bsonWriter = new BsonBinaryWriter(documentStream))
        {
            BsonSerializer.Serialize(bsonWriter, document);
        }

        documentStream.WriteTo(stream);
    }

    private static void DeletePartialArchive(string archivePath)
    {
        if (File.Exists(archivePath))
        {
            File.Delete(archivePath);
        }
    }

    /// <summary>
    /// Pauses the bot, restores each collection and its indexes from the selected archive, clears the bot's cached
    /// chat settings, and re-applies the bot's desired state.
    /// </summary>
    /// <remarks>
    /// The backup's lock from <see cref="BackupOperationGate"/> is held for the whole restore; while another action
    /// holds it, the request fails with <see cref="BackupOperationFailure.Busy"/>. The result is counted as
    /// <see cref="BotEvent.BackupRestored"/> or <see cref="BotEvent.RestoreFailed"/>.
    /// </remarks>
    public Task RestoreBackup(string backupName, string botName) =>
        CountRestore(botName, () => Restore(backupName, botName));

    /// <summary>
    /// Downloads the remote copy through <see cref="RemoteArchiveDownloader"/>, then restores the downloaded archive
    /// the same way as <see cref="RestoreBackup"/>.
    /// </summary>
    /// <remarks>
    /// The backup's lock from <see cref="BackupOperationGate"/> is held once, across the download and the restore;
    /// while another action holds it, the request fails with <see cref="BackupOperationFailure.Busy"/>. A failed
    /// download restores nothing. The result is counted as <see cref="BotEvent.BackupRestored"/> or
    /// <see cref="BotEvent.RestoreFailed"/>, a failed download included.
    /// </remarks>
    public Task RestoreFromRemote(string backupName, string botName, string userName) =>
        CountRestore(botName, () => RestoreFromRemoteHeld(backupName, botName, userName));

    /// <summary>
    /// Runs <paramref name="restore"/> and counts it as <see cref="BotEvent.BackupRestored"/> or, when it throws a
    /// <see cref="BackupException"/>, as <see cref="BotEvent.RestoreFailed"/>.
    /// </summary>
    private async Task CountRestore(string botName, Func<Task> restore)
    {
        try
        {
            await restore();
        }
        catch (BackupException)
        {
            _eventMetrics.Record(botName, BotEvent.RestoreFailed);
            throw;
        }

        _eventMetrics.Record(botName, BotEvent.BackupRestored);
    }

    private async Task RestoreFromRemoteHeld(string backupName, string botName, string userName)
    {
        using var held = _gate.TryAcquire(botName, backupName);
        if (held == null)
        {
            _logger.LogWarning(
                "Backup '{BackupName}' of bot {BotName} was not restored from remote storage for {UserName}: {Reason}",
                backupName,
                botName,
                userName,
                BackupOperationFailure.Busy.ToEnglishText());
            throw new BackupException(BackupOperationFailure.Busy);
        }

        var archivePath = await _downloader.Download(botName, backupName, userName, CancellationToken.None);
        try
        {
            await RestoreArchive(archivePath, botName);
        }
        catch (BackupException)
        {
            _logger.LogWarning(
                "Backup '{BackupName}' of bot {BotName} downloaded from remote storage for {UserName} could not be restored.",
                backupName,
                botName,
                userName);
            throw;
        }

        _logger.LogInformation(
            "Restored backup '{BackupName}' of bot {BotName} from remote storage for {UserName}.",
            backupName,
            botName,
            userName);
    }

    private async Task Restore(string backupName, string botName)
    {
        using var held = _gate.TryAcquire(botName, backupName);
        if (held == null)
        {
            _logger.LogWarning(
                "Backup '{BackupName}' of bot {BotName} was not restored: {Reason}",
                backupName,
                botName,
                BackupOperationFailure.Busy.ToEnglishText());
            throw new BackupException(BackupOperationFailure.Busy);
        }

        var backupPath = _localBackupHelperService.FindArchivePath(botName, backupName);
        if (backupPath == null)
        {
            _logger.LogWarning(
                "Backup '{BackupName}' of bot {BotName} was not restored: {Reason}",
                backupName,
                botName,
                BackupOperationFailure.NotFound.ToEnglishText());
            throw new BackupException(BackupOperationFailure.NotFound);
        }

        await RestoreArchive(backupPath, botName);
    }

    private async Task RestoreArchive(string backupPath, string botName)
    {
        var dbService = _botRegistry.GetService<IMongoDbDatabaseService>(botName);
        bool restored;
        try
        {
            restored = await _botControlService.RunWithUpdatesPausedAsync(botName, async _ =>
            {
                try
                {
                    using (var zipFile = new ZipFile(backupPath))
                    {
                        foreach (ZipEntry entry in zipFile)
                        {
                            // Index definitions are read together with their collection's data.
                            if (entry.Name.StartsWith(IndexesFolder, StringComparison.Ordinal))
                            {
                                continue;
                            }

                            var collectionName = Path.GetFileNameWithoutExtension(entry.Name);
                            _logger.LogInformation("Restoring collection '{CollectionName}'.", collectionName);

                            var tempFilePath = Path.Combine(tempPath, entry.Name);
                            var stagingCollectionName = $"_restore_{Guid.NewGuid():N}";
                            var stagingCollectionCreated = false;
                            try
                            {
                                // Extract BSON file to temp location
                                using (var zipStream = zipFile.GetInputStream(entry))
                                using (var fileStream = File.Create(tempFilePath))
                                {
                                    await zipStream.CopyToAsync(fileStream);
                                }

                                var hasDocuments = false;
                                foreach (var documents in ReadBsonDocumentBatches(tempFilePath))
                                {
                                    stagingCollectionCreated = true;
                                    await dbService.CreateAndPopulateCollection(stagingCollectionName, documents);
                                    hasDocuments = true;
                                }

                                if (!hasDocuments)
                                {
                                    stagingCollectionCreated = true;
                                    await dbService.CreateCollection(stagingCollectionName);
                                }

                                if (stagingCollectionCreated)
                                {
                                    // Archives made before index definitions were saved have none, so the
                                    // collection keeps the indexes it has now.
                                    var indexes = await ReadIndexDefinitions(zipFile, collectionName)
                                                  ?? await dbService.GetIndexDefinitions(collectionName);
                                    if (indexes.Count > 0)
                                    {
                                        await dbService.CreateIndexes(stagingCollectionName, indexes);
                                    }

                                    await dbService.RenameCollection(stagingCollectionName, collectionName, dropTarget: true);
                                    stagingCollectionCreated = false;
                                }
                            }
                            finally
                            {
                                if (stagingCollectionCreated)
                                {
                                    await DropStagingCollection(dbService, stagingCollectionName);
                                }

                                if (File.Exists(tempFilePath))
                                {
                                    File.Delete(tempFilePath);
                                }
                            }
                        }
                    }

                    return true;
                }
                catch (Exception ex)
                {
                    var message = $"Could not restore backup. Error: '{ex.Message}'";
                    _logger.LogError(ex, "Could not restore backup.");
                    await _notificationService.SendErrorNotification(message, botName);

                    return false;
                }
                finally
                {
                    // Cached chat settings may no longer match the restored data, even after a partial restore.
                    await _cache.RemoveByTagAsync(botName);
                }
            });
        }
        catch (BotUpdatesPauseException ex)
        {
            _logger.LogError(
                "Database restore could not start because bot updates could not be paused.");
            _logger.LogError("Database restore finished with errors.");
            throw new BackupException(BackupOperationFailure.UpdatesNotPaused, ex);
        }

        if (!restored)
        {
            _logger.LogError("Database restore finished with errors.");
            throw new BackupException(BackupOperationFailure.RestoreFailed);
        }

        _logger.LogInformation("Database restore finished successfully.");
    }

    /// <summary>
    /// Removes a staging collection left by a failed restore step. A failure is logged and does not replace the
    /// error that ended the step.
    /// </summary>
    private async Task DropStagingCollection(IMongoDbDatabaseService dbService, string stagingCollectionName)
    {
        try
        {
            await dbService.DropCollection(stagingCollectionName);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to remove temporary restore collection '{CollectionName}'.",
                stagingCollectionName);
        }
    }

    /// <summary>
    /// Reads the index definitions the archive holds for <paramref name="collectionName"/>, or returns
    /// <see langword="null"/> when the archive has none for it.
    /// </summary>
    private static async Task<IReadOnlyList<BsonDocument>?> ReadIndexDefinitions(ZipFile zipFile, string collectionName)
    {
        var entry = zipFile.GetEntry(IndexEntryName(collectionName));
        if (entry == null)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        using (var entryStream = zipFile.GetInputStream(entry))
        {
            await entryStream.CopyToAsync(buffer);
        }

        buffer.Position = 0;
        using var bsonReader = new BsonBinaryReader(buffer);
        var indexes = new List<BsonDocument>();
        while (buffer.Position < buffer.Length)
        {
            indexes.Add(BsonSerializer.Deserialize<BsonDocument>(bsonReader));
        }

        return indexes;
    }

    private static IEnumerable<List<BsonDocument>> ReadBsonDocumentBatches(string filePath)
    {
        using var fileStream = File.OpenRead(filePath);
        using var bsonReader = new BsonBinaryReader(fileStream);
        var batch = new List<BsonDocument>(RestoreBatchSize);
        while (fileStream.Position < fileStream.Length)
        {
            batch.Add(BsonSerializer.Deserialize<BsonDocument>(bsonReader));
            if (batch.Count == RestoreBatchSize)
            {
                yield return batch;
                batch = new List<BsonDocument>(RestoreBatchSize);
            }
        }

        if (batch.Count > 0)
        {
            yield return batch;
        }
    }
}