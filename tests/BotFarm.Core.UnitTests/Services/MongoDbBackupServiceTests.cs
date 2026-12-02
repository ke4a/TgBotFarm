using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Core.Telemetry;
using BotFarm.TestKit;
using FluentResults;
using ICSharpCode.SharpZipLib.Zip;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class MongoDbBackupServiceTests
{
    private MongoDbBackupService _service = null!;
    private ILogger<MongoDbBackupService> _logger = null!;
    private INotificationService _notificationService = null!;
    private ILocalBackupHelperService _localBackupHelperService = null!;
    private IBotRegistry _botRegistry = null!;
    private IBotControlService _botControlService = null!;
    private IBackupCopyQueue _copyQueue = null!;
    private ICloudCopyStatusStore _statusStore = null!;
    private ICloudBackupStore _cloudStore = null!;
    private IDiskSpace _diskSpace = null!;
    private BackupOperationGate _gate = null!;
    private IBotService _mockBotService = null!;
    private IMongoDbDatabaseService _mockDatabaseService = null!;
    private HybridCache _cache = null!;
    private ServiceProvider _metricsProvider = null!;
    private MetricCollector<long> _events = null!;
    private string _testTempPath = null!;
    private string _configuredTempPath = null!;
    private const string TestBotName = "TestBot";
    private const int ConfiguredKeepOnServer = 12;

    [SetUp]
    public void SetUp()
    {
        _logger = Substitute.For<ILogger<MongoDbBackupService>>();
        _notificationService = Substitute.For<INotificationService>();
        _localBackupHelperService = Substitute.For<ILocalBackupHelperService>();
        _copyQueue = Substitute.For<IBackupCopyQueue>();
        _statusStore = Substitute.For<ICloudCopyStatusStore>();
        _localBackupHelperService.CleanupBackups(Arg.Any<string>(), Arg.Any<int>()).Returns(new BackupCleanupResult([], null));
        _cloudStore = Substitute.For<ICloudBackupStore>();
        _diskSpace = Substitute.For<IDiskSpace>();
        _diskSpace.GetAvailableBytes(Arg.Any<string>()).Returns(long.MaxValue);
        _gate = new BackupOperationGate();
        _cache = Substitute.For<HybridCache>();
        _mockBotService = Substitute.For<IBotService>();
        _mockBotService.Name.Returns(TestBotName);
        _mockDatabaseService = Substitute.For<IMongoDbDatabaseService>();
        _mockDatabaseService.Name.Returns(TestBotName);

        _botRegistry = Substitute.For<IBotRegistry>();
        _botRegistry.HasService<IBotService>(Arg.Is<string>(n => n.Equals(TestBotName, StringComparison.OrdinalIgnoreCase))).Returns(true);
        _botRegistry.GetService<IBotService>(Arg.Is<string>(n => n.Equals(TestBotName, StringComparison.OrdinalIgnoreCase))).Returns(_mockBotService);
        _botRegistry.GetService<IMongoDbDatabaseService>(Arg.Is<string>(n => n.Equals(TestBotName, StringComparison.OrdinalIgnoreCase))).Returns(_mockDatabaseService);

        _botControlService = Substitute.For<IBotControlService>();
        SetupMaintenance<string>();
        SetupMaintenance<bool>();

        _testTempPath = Path.Combine(Path.GetTempPath(), "BotFarm_Tests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(_testTempPath);
        _configuredTempPath = Path.Combine(_testTempPath, "data", "tmp");
        var dataPaths = Substitute.For<IAppDataPaths>();
        dataPaths.Temp.Returns(_configuredTempPath);
        _service = new MongoDbBackupService(
            _botRegistry,
            _botControlService,
            _logger,
            _notificationService,
            _localBackupHelperService,
            _cache,
            dataPaths,
            CreateEventMetrics(),
            CreateRetention(),
            _copyQueue,
            _statusStore,
            _gate,
            new CloudArchiveDownloader(
                _localBackupHelperService,
                _cloudStore,
                _diskSpace,
                new ArchiveChecksum(),
                Substitute.For<ILogger<CloudArchiveDownloader>>()));
    }

    private static BackupRetention CreateRetention()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Backups:KeepOnServer"] = ConfiguredKeepOnServer.ToString()
            })
            .Build();

        return new BackupRetention(configuration, Substitute.For<ILogger<BackupRetention>>());
    }

    private BotEventMetrics CreateEventMetrics()
    {
        _metricsProvider = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meterFactory = _metricsProvider.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>();
        _events = new MetricCollector<long>(meterFactory, UpdateMetrics.MeterName, "botfarm.bot.events");

        return new BotEventMetrics(meterFactory);
    }

    /// <summary>The events counted so far, by their <c>event</c> tag.</summary>
    private IEnumerable<object?> RecordedEvents() =>
        _events.GetMeasurementSnapshot().Where(m => m.Value > 0).Select(m => m.Tags["event"]);

    [TearDown]
    public void TearDown()
    {
        _events.Dispose();
        _metricsProvider.Dispose();
        if (Directory.Exists(_testTempPath))
        {
            Directory.Delete(_testTempPath, true);
        }
    }

    private void SetupMaintenance<T>()
    {
        _botControlService.RunWithUpdatesPausedAsync(
                Arg.Any<string>(),
                Arg.Any<Func<CancellationToken, Task<T>>>(),
                Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Func<CancellationToken, Task<T>>>()(CancellationToken.None));
    }

    private void SetupPauseFailure()
    {
        _botControlService.RunWithUpdatesPausedAsync(
                Arg.Any<string>(),
                Arg.Any<Func<CancellationToken, Task<string>>>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<string>>(_ => throw new BotUpdatesPauseException(TestBotName));
        _botControlService.RunWithUpdatesPausedAsync(
                Arg.Any<string>(),
                Arg.Any<Func<CancellationToken, Task<bool>>>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<bool>>(_ => throw new BotUpdatesPauseException(TestBotName));
    }

    private Task<T> AssertRanWithUpdatesPaused<T>()
    {
        return _botControlService.Received(1).RunWithUpdatesPausedAsync(
            Arg.Is<string>(name => name.Equals(TestBotName, StringComparison.OrdinalIgnoreCase)),
            Arg.Any<Func<CancellationToken, Task<T>>>(),
            Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// The reason of the single <see cref="ReasonError{TReason}"/> in the failed <paramref name="result"/>.
    /// </summary>
    private static BackupOperationFailure? FailureOf(ResultBase result)
    {
        Assert.That(result.IsFailed, Is.True);
        return result.GetReason<BackupOperationFailure>();
    }

    private void AssertBotWebhookNotTouchedDirectly()
    {
        _ = _mockBotService.DidNotReceiveWithAnyArgs().Pause(default);
        _ = _mockBotService.DidNotReceiveWithAnyArgs().InitializeWebHook(default!, default);
    }

    [Test]
    public async Task BackupDatabase_WithNonExistentBot_ReturnsFailure()
    {
        // Arrange
        var nonExistentBot = "NonExistentBot";

        // Act
        var result = await _service.BackupDatabase(nonExistentBot);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsFailed, Is.True);
            Assert.That(FailureOf(result), Is.EqualTo(BackupOperationFailure.NoDatabase));
            Assert.That(RecordedEvents(), Is.EqualTo(new[] { "backup_failed" }));
        }
    }

    [Test]
    public async Task BackupDatabase_WhenBotPauseFails_ReturnsFailureWithoutCreatingArchive()
    {
        SetupPauseFailure();

        var result = await _service.BackupDatabase(TestBotName);

        Assert.That(FailureOf(result), Is.EqualTo(BackupOperationFailure.UpdatesNotPaused));
        await AssertRanWithUpdatesPaused<string>();
        AssertBotWebhookNotTouchedDirectly();
        _localBackupHelperService.DidNotReceive().CreateArchivePath(Arg.Any<string>());
        await _mockDatabaseService.DidNotReceive().GetCollectionNames();
        await _notificationService.Received(1).SendErrorNotification(
            Arg.Is<string>(message => message.Contains("could not be paused", StringComparison.Ordinal)),
            TestBotName);
    }

    [Test]
    public async Task BackupDatabase_WithSuccessfulBackup_ReturnsSuccessWithFileName()
    {
        // Arrange
        var fileName = "20240101120000.zip";
        var archivePath = Path.Combine(_testTempPath, fileName);
        _localBackupHelperService.CreateArchivePath(TestBotName).Returns(archivePath);
        var collections = new List<string> { "collection1", "collection2", "collection3" };
        var tempFilesObservedDuringRead = new List<bool>();
        _mockDatabaseService.GetCollectionNames().Returns(Task.FromResult<IEnumerable<string>>(collections));
        foreach (var collection in collections)
        {
            var tempFilePath = Path.Combine(_configuredTempPath, $"{collection}.bson");
            _mockDatabaseService.GetCollectionData(collection).Returns(ObserveCollectionRead(collection, () =>
                tempFilesObservedDuringRead.Add(File.Exists(tempFilePath))));
        }

        // Create actual zip file
        using (var fs = File.Create(archivePath))
        using (var zipStream = new ZipOutputStream(fs))
        {
            zipStream.Close();
        }

        // Act
        var result = await _service.BackupDatabase(TestBotName);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Value, Is.EqualTo(fileName));
            Assert.That(RecordedEvents(), Is.EqualTo(new[] { "backup_created" }));
            Assert.That(tempFilesObservedDuringRead, Has.Count.EqualTo(collections.Count));
            Assert.That(tempFilesObservedDuringRead.All(fileExists => !fileExists), Is.True);
        }

        using (var zipFile = new ZipFile(archivePath))
        {
            // One data entry and one index entry per collection.
            Assert.That(zipFile.Count, Is.EqualTo(collections.Count * 2));
            foreach (var collection in collections)
            {
                var entry = zipFile.GetEntry($"{collection}.bson");
                Assert.That(entry, Is.Not.Null);

                using var entryStream = zipFile.GetInputStream(entry!);
                using var documentStream = new MemoryStream();
                entryStream.CopyTo(documentStream);
                documentStream.Position = 0;
                using var bsonReader = new BsonBinaryReader(documentStream);
                var documents = new[]
                {
                    BsonSerializer.Deserialize<BsonDocument>(bsonReader),
                    BsonSerializer.Deserialize<BsonDocument>(bsonReader)
                };
                Assert.That(documents.Select(document => document["_id"].AsInt32), Is.EqualTo(new[] { 1, 2 }));
                Assert.That(documents.All(document => document["name"].AsString == collection), Is.True);
            }
        }

        _localBackupHelperService.Received(1).CreateArchivePath(TestBotName);
        await AssertRanWithUpdatesPaused<string>();
        AssertBotWebhookNotTouchedDirectly();
        await _mockDatabaseService.Received(1).GetCollectionNames();
        foreach (var collection in collections)
        {
            _mockDatabaseService.Received(1).GetCollectionData(collection);
        }
        _localBackupHelperService.Received(1).CleanupBackups(TestBotName, ConfiguredKeepOnServer);
    }

    [Test]
    public async Task BackupDatabase_WithSuccessfulBackup_QueuesOnlyTheNewArchiveAfterCleanup()
    {
        var fileName = "20240101120000.zip";
        var archivePath = Path.Combine(_testTempPath, fileName);
        _localBackupHelperService.CreateArchivePath(TestBotName).Returns(archivePath);
        _mockDatabaseService.GetCollectionNames().Returns(Task.FromResult<IEnumerable<string>>(["collection1"]));
        _mockDatabaseService.GetCollectionData("collection1")
            .Returns(AsyncEnumerableFactory.Create(new[] { new BsonDocument { ["_id"] = 1 } }));

        var result = await _service.BackupDatabase(TestBotName);

        Assert.That(result.IsSuccess, Is.True);
        Received.InOrder(() =>
        {
            _localBackupHelperService.CleanupBackups(TestBotName, ConfiguredKeepOnServer);
            _copyQueue.QueueArchive(TestBotName, fileName);
        });
        _copyQueue.Received(1).QueueArchive(Arg.Any<string>(), Arg.Any<string>());
    }

    [Test]
    public async Task BackupDatabase_WhenCleanupRemovesArchives_RemovesTheirCopyFailures()
    {
        SetupSuccessfulBackup();
        string[] removed = ["20240101100000.zip", "20240101110000.zip"];
        _localBackupHelperService.CleanupBackups(TestBotName, ConfiguredKeepOnServer).Returns(new BackupCleanupResult(removed, null));

        var result = await _service.BackupDatabase(TestBotName);

        Assert.That(result.IsSuccess, Is.True);
        await _statusStore.Received(1).RemoveFailuresAsync(
            TestBotName,
            Arg.Is<IEnumerable<string>>(names => names.SequenceEqual(removed)),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task BackupDatabase_WhenCleanupStops_LogsAndAlertsOnceAndStillQueuesTheNewArchive()
    {
        var fileName = SetupSuccessfulBackup();
        var cleanupError = new IOException("File in use.");
        string[] removed = ["20240101100000.zip"];
        _localBackupHelperService.CleanupBackups(TestBotName, ConfiguredKeepOnServer)
            .Returns(new BackupCleanupResult(removed, cleanupError));

        var result = await _service.BackupDatabase(TestBotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(_logger.LoggedEntries().Single(entry => entry.Level == LogLevel.Error).Exception,
                Is.SameAs(cleanupError));
        }

        await _notificationService.Received(1).SendErrorNotification(Arg.Any<string>(), Arg.Any<string>());
        await _notificationService.Received(1).SendErrorNotification(
            "Failed to clean up backups. Error: 'File in use.'",
            TestBotName);
        await _statusStore.Received(1).RemoveFailuresAsync(
            TestBotName,
            Arg.Is<IEnumerable<string>>(names => names.SequenceEqual(removed)),
            Arg.Any<CancellationToken>());
        _copyQueue.Received(1).QueueArchive(TestBotName, fileName);
    }

    [Test]
    public async Task BackupDatabase_WhenCleanupRemovesNothing_LeavesTheCopyFailures()
    {
        SetupSuccessfulBackup();

        var result = await _service.BackupDatabase(TestBotName);

        Assert.That(result.IsSuccess, Is.True);
        await _statusStore.DidNotReceiveWithAnyArgs().RemoveFailuresAsync(default!, default!, default);
    }

    [Test]
    public async Task BackupDatabase_WhenTheCopyFailuresCannotBeRemoved_LogsItAndStillQueuesTheNewArchive()
    {
        var fileName = SetupSuccessfulBackup();
        _localBackupHelperService.CleanupBackups(TestBotName, ConfiguredKeepOnServer).Returns(new BackupCleanupResult(["20240101100000.zip"], null));
        var storeFailure = new PersistenceException("Store down.");
        _statusStore.RemoveFailuresAsync(TestBotName, Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(storeFailure);

        var result = await _service.BackupDatabase(TestBotName);

        Assert.That(result.IsSuccess, Is.True);
        _copyQueue.Received(1).QueueArchive(TestBotName, fileName);
        var error = _logger.LoggedEntries().Single(entry => entry.Level == LogLevel.Error);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(error.Exception, Is.SameAs(storeFailure));
            Assert.That(error.Contains(TestBotName), Is.True);
        }
    }

    /// <summary>
    /// Makes the next backup of the test bot succeed with one collection.
    /// </summary>
    /// <returns>The new archive's file name.</returns>
    private string SetupSuccessfulBackup()
    {
        var fileName = "20240101120000.zip";
        _localBackupHelperService.CreateArchivePath(TestBotName).Returns(Path.Combine(_testTempPath, fileName));
        _mockDatabaseService.GetCollectionNames().Returns(Task.FromResult<IEnumerable<string>>(["collection1"]));
        _mockDatabaseService.GetCollectionData("collection1")
            .Returns(AsyncEnumerableFactory.Create(new[] { new BsonDocument { ["_id"] = 1 } }));
        return fileName;
    }

    [Test]
    public async Task BackupDatabase_WhenTheBackupFails_QueuesNothing()
    {
        var archivePath = Path.Combine(_testTempPath, "failed-backup.zip");
        _localBackupHelperService.CreateArchivePath(TestBotName).Returns(archivePath);
        _mockDatabaseService.GetCollectionNames()
            .Returns<Task<IEnumerable<string>>>(_ => throw new InvalidOperationException("Collection listing failed."));

        var result = await _service.BackupDatabase(TestBotName);

        Assert.That(result.IsFailed, Is.True);
        _copyQueue.DidNotReceiveWithAnyArgs().QueueArchive(default!, default!);
    }

    [Test]
    public async Task BackupDatabase_WhenPausingFails_QueuesNothing()
    {
        SetupPauseFailure();

        await _service.BackupDatabase(TestBotName);

        _copyQueue.DidNotReceiveWithAnyArgs().QueueArchive(default!, default!);
    }

    [Test]
    public async Task BackupDatabase_WhenCollectionListingFails_ReturnsFailureWithOneAlert()
    {
        var archivePath = Path.Combine(_testTempPath, "failed-backup.zip");
        _localBackupHelperService.CreateArchivePath(TestBotName).Returns(archivePath);
        _mockDatabaseService.GetCollectionNames()
            .Returns<Task<IEnumerable<string>>>(_ => throw new InvalidOperationException("Collection listing failed."));
        using (var fileStream = File.Create(archivePath))
        using (var zipStream = new ZipOutputStream(fileStream))
        {
            zipStream.Close();
        }

        var result = await _service.BackupDatabase(TestBotName);

        Assert.That(FailureOf(result), Is.EqualTo(BackupOperationFailure.BackupFailed));
        Assert.That(File.Exists(archivePath), Is.False);
        await AssertRanWithUpdatesPaused<string>();
        AssertBotWebhookNotTouchedDirectly();
        await _notificationService.Received(1).SendErrorNotification(Arg.Any<string>(), Arg.Any<string>());
        await _notificationService.Received(1).SendErrorNotification(
            "Failed to create backup. Error: 'Collection listing failed.'",
            TestBotName);
        var error = _logger.LoggedEntries().Single(entry => entry.Level == LogLevel.Error && entry.Exception != null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(error.Message, Is.EqualTo("Failed to create backup."));
            Assert.That(error.Exception, Is.TypeOf<InvalidOperationException>());
        }
    }

    [Test]
    public async Task BackupDatabase_WhenCollectionReadFails_ReturnsFailureRemovesArchiveAndAlertsOnce()
    {
        var archivePath = Path.Combine(_testTempPath, "failed-backup.zip");
        _localBackupHelperService.CreateArchivePath(TestBotName).Returns(archivePath);
        _mockDatabaseService.GetCollectionNames().Returns(Task.FromResult<IEnumerable<string>>(["collection1"]));
        _mockDatabaseService.GetCollectionData("collection1").Returns(FailAfterDocument());
        using (var fileStream = File.Create(archivePath))
        using (var zipStream = new ZipOutputStream(fileStream))
        {
            zipStream.Close();
        }

        var result = await _service.BackupDatabase(TestBotName);

        Assert.That(result.IsFailed, Is.True);
        Assert.That(File.Exists(archivePath), Is.False);
        await AssertRanWithUpdatesPaused<string>();
        AssertBotWebhookNotTouchedDirectly();
        await _notificationService.Received(1).SendErrorNotification(Arg.Any<string>(), Arg.Any<string>());
        await _notificationService.Received(1).SendErrorNotification(
            Arg.Is<string>(message => message.Contains("Collection read failed", StringComparison.Ordinal)),
            TestBotName);
    }

    [Test]
    public async Task BackupDatabase_PassesCancellationTokenToPauseAndCollectionReads()
    {
        using var cts = new CancellationTokenSource();
        SetupMaintenanceWithCallerToken();
        var archivePath = Path.Combine(_testTempPath, "token-backup.zip");
        _localBackupHelperService.CreateArchivePath(TestBotName).Returns(archivePath);
        _mockDatabaseService.GetCollectionNames().Returns(Task.FromResult<IEnumerable<string>>(["collection1"]));
        _mockDatabaseService.GetCollectionData("collection1", cts.Token)
            .Returns(AsyncEnumerableFactory.Create(new[] { new BsonDocument { ["_id"] = 1 } }));

        var result = await _service.BackupDatabase(TestBotName, cts.Token);

        Assert.That(result.IsSuccess, Is.True);
        await _botControlService.Received(1).RunWithUpdatesPausedAsync(
            TestBotName,
            Arg.Any<Func<CancellationToken, Task<string>>>(),
            cts.Token);
        _ = _mockDatabaseService.Received(1).GetCollectionData("collection1", cts.Token);
    }

    [Test]
    public async Task BackupDatabase_WhenCancelledDuringCollectionRead_ThrowsAndRemovesPartialArchiveWithoutAlert()
    {
        using var cts = new CancellationTokenSource();
        SetupMaintenanceWithCallerToken();
        var archivePath = Path.Combine(_testTempPath, "cancelled-backup.zip");
        _localBackupHelperService.CreateArchivePath(TestBotName).Returns(archivePath);
        _mockDatabaseService.GetCollectionNames().Returns(Task.FromResult<IEnumerable<string>>(["collection1"]));
        _mockDatabaseService.GetCollectionData("collection1", cts.Token).Returns(CancelAfterDocument(cts));

        await Assert.CatchAsync<OperationCanceledException>(() => _service.BackupDatabase(TestBotName, cts.Token));

        Assert.That(File.Exists(archivePath), Is.False);
        Assert.That(RecordedEvents(), Is.Empty);
        await _notificationService.DidNotReceiveWithAnyArgs().SendErrorNotification(default!, default!);
        _localBackupHelperService.DidNotReceiveWithAnyArgs().CleanupBackups(default!, default);
        _copyQueue.DidNotReceiveWithAnyArgs().QueueArchive(default!, default!);
    }

    private void SetupMaintenanceWithCallerToken()
    {
        _botControlService.RunWithUpdatesPausedAsync(
                Arg.Any<string>(),
                Arg.Any<Func<CancellationToken, Task<string>>>(),
                Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Func<CancellationToken, Task<string>>>()(call.ArgAt<CancellationToken>(2)));
    }

    private static async IAsyncEnumerable<BsonDocument> CancelAfterDocument(CancellationTokenSource cts)
    {
        yield return new BsonDocument { ["_id"] = 1 };
        await cts.CancelAsync();
        cts.Token.ThrowIfCancellationRequested();
    }

    [Test]
    public async Task BackupDatabase_WhenTheBackupsFolderCannotBeCreated_ReturnsFailureWithOneAlert()
    {
        var folderError = new UnauthorizedAccessException("Access denied.");
        _localBackupHelperService.CreateArchivePath(TestBotName).Throws(folderError);

        var result = await _service.BackupDatabase(TestBotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(FailureOf(result), Is.EqualTo(BackupOperationFailure.BackupFailed));
            Assert.That(result.Errors.Single().Message, Is.EqualTo(BackupOperationFailure.BackupFailed.ToEnglishText()));
            Assert.That(_logger.LoggedEntries().Single(entry => entry.Level == LogLevel.Error).Exception,
                Is.SameAs(folderError));
        }

        await _notificationService.Received(1).SendErrorNotification(Arg.Any<string>(), Arg.Any<string>());
        await _notificationService.Received(1).SendErrorNotification(
            "Failed to create backup. Error: 'Access denied.'",
            TestBotName);
        _localBackupHelperService.DidNotReceiveWithAnyArgs().CleanupBackups(default!, default);
    }

    [Test]
    public async Task BackupDatabase_CaseInsensitiveBotName_WorksCorrectly()
    {
        // Arrange
        var archivePath = Path.Combine(_testTempPath, "20240101120000.zip");
        _localBackupHelperService.CreateArchivePath(Arg.Any<string>()).Returns(archivePath);
        _mockDatabaseService.GetCollectionNames().Returns(Task.FromResult<IEnumerable<string>>(["collection1"]));
        _mockDatabaseService.GetCollectionData("collection1").Returns(AsyncEnumerableFactory.Create(new[]
        {
            new BsonDocument { ["_id"] = 1 }
        }));
        using (var fs = File.Create(archivePath))
        using (var zipStream = new ZipOutputStream(fs))
        {
            zipStream.Close();
        }

        // Act
        var result = await _service.BackupDatabase(TestBotName.ToLower()); // lowercase

        // Assert
        Assert.That(result.IsSuccess, Is.True);
    }

    [Test]
    public async Task RestoreBackup_WhenBotPauseFails_ReturnsFailure()
    {
        // Arrange
        var backupName = "backup.zip";
        SetupPauseFailure();
        _localBackupHelperService.FindArchivePath(TestBotName, backupName).Returns("somepath.zip");

        // Act
        var result = await _service.RestoreBackup(backupName, TestBotName);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(FailureOf(result), Is.EqualTo(BackupOperationFailure.UpdatesNotPaused));
            Assert.That(RecordedEvents(), Is.EqualTo(new[] { "restore_failed" }));
        }
        await AssertRanWithUpdatesPaused<bool>();
        AssertBotWebhookNotTouchedDirectly();
        await _mockDatabaseService.DidNotReceive().DropCollection(Arg.Any<string>());
        await _mockDatabaseService.DidNotReceive().CreateAndPopulateCollection(Arg.Any<string>(), Arg.Any<IEnumerable<BsonDocument>>());
    }

    [Test]
    public async Task RestoreBackup_WithSuccessfulRestore_ReturnsSuccess()
    {
        // Arrange
        var backupName = "backup.zip";
        var backupPath = Path.Combine(_testTempPath, backupName);
        _localBackupHelperService.FindArchivePath(TestBotName, backupName).Returns(backupPath);
        var collections = new Dictionary<string, BsonDocument[]>
        {
            { "collection1", new[] { new BsonDocument { ["_id"] = 1 } } },
            { "collection2", new[] { new BsonDocument { ["_id"] = 2 } } },
            { "collection3", new[] { new BsonDocument { ["_id"] = 3 } } }
        };
        CreateTestBackupFile(backupPath, collections);

        // Act
        var result = await _service.RestoreBackup(backupName, TestBotName);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Successes, Is.Empty);
            Assert.That(RecordedEvents(), Is.EqualTo(new[] { "backup_restored" }));
        }
        await AssertRanWithUpdatesPaused<bool>();
        AssertBotWebhookNotTouchedDirectly();
        await _mockDatabaseService.Received(collections.Count).CreateAndPopulateCollection(
            Arg.Is<string>(name => name.StartsWith("_restore_", StringComparison.Ordinal)),
            Arg.Any<IEnumerable<BsonDocument>>());
        foreach (var collection in collections.Keys)
        {
            await _mockDatabaseService.Received(1).RenameCollection(
                Arg.Is<string>(name => name.StartsWith("_restore_", StringComparison.Ordinal)),
                collection,
                dropTarget: true);
        }
        await _cache.Received(1).RemoveByTagAsync(TestBotName, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task BackupDatabase_WritesEachCollectionsIndexDefinitions()
    {
        var archivePath = Path.Combine(_testTempPath, "20240101120000.zip");
        _localBackupHelperService.CreateArchivePath(TestBotName).Returns(archivePath);
        _mockDatabaseService.GetCollectionNames().Returns(Task.FromResult<IEnumerable<string>>(["withIndex", "withoutIndex"]));
        _mockDatabaseService.GetCollectionData(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(AsyncEnumerableFactory.Create(Array.Empty<BsonDocument>()));
        _mockDatabaseService.GetIndexDefinitions("withIndex").Returns([UniqueIndex("userId")]);
        _mockDatabaseService.GetIndexDefinitions("withoutIndex").Returns([]);

        var result = await _service.BackupDatabase(TestBotName);

        Assert.That(result.IsSuccess, Is.True);
        using var zipFile = new ZipFile(archivePath);
        var withIndex = ReadEntryDocuments(zipFile, $"{MongoDbBackupService.IndexesFolder}withIndex.bson");
        var withoutIndex = ReadEntryDocuments(zipFile, $"{MongoDbBackupService.IndexesFolder}withoutIndex.bson");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(withIndex, Is.EqualTo(new[] { UniqueIndex("userId") }));
            Assert.That(withoutIndex, Is.Empty);
        }
    }

    [Test]
    public async Task RestoreBackup_CreatesTheArchivedIndexesBeforeReplacingTheCollection()
    {
        var backupPath = Path.Combine(_testTempPath, "backup.zip");
        _localBackupHelperService.FindArchivePath(TestBotName, "backup.zip").Returns(backupPath);
        CreateTestBackupFile(
            backupPath,
            new Dictionary<string, BsonDocument[]> { ["collection1"] = [new BsonDocument("_id", 1)] },
            new Dictionary<string, BsonDocument[]> { ["collection1"] = [UniqueIndex("userId")] });

        var result = await _service.RestoreBackup("backup.zip", TestBotName);

        Assert.That(result.IsSuccess, Is.True);
        Received.InOrder(() =>
        {
            _mockDatabaseService.CreateIndexes(
                Arg.Is<string>(name => name.StartsWith("_restore_", StringComparison.Ordinal)),
                Arg.Is<IReadOnlyList<BsonDocument>>(indexes => indexes.SequenceEqual(new[] { UniqueIndex("userId") })));
            _mockDatabaseService.RenameCollection(
                Arg.Is<string>(name => name.StartsWith("_restore_", StringComparison.Ordinal)),
                "collection1",
                dropTarget: true);
        });
        await _mockDatabaseService.DidNotReceive().GetIndexDefinitions(Arg.Any<string>());
    }

    [Test]
    public async Task RestoreBackup_FromArchiveWithoutIndexDefinitions_KeepsTheCollectionsCurrentIndexes()
    {
        var backupPath = Path.Combine(_testTempPath, "backup.zip");
        _localBackupHelperService.FindArchivePath(TestBotName, "backup.zip").Returns(backupPath);
        CreateTestBackupFile(
            backupPath,
            new Dictionary<string, BsonDocument[]> { ["collection1"] = [new BsonDocument("_id", 1)] });
        _mockDatabaseService.GetIndexDefinitions("collection1").Returns([UniqueIndex("userId")]);

        var result = await _service.RestoreBackup("backup.zip", TestBotName);

        Assert.That(result.IsSuccess, Is.True);
        await _mockDatabaseService.Received(1).CreateIndexes(
            Arg.Is<string>(name => name.StartsWith("_restore_", StringComparison.Ordinal)),
            Arg.Is<IReadOnlyList<BsonDocument>>(indexes => indexes.SequenceEqual(new[] { UniqueIndex("userId") })));
    }

    [Test]
    public async Task RestoreBackup_WhenIndexCreationFails_LeavesTargetAndCleansStagingCollection()
    {
        var backupPath = Path.Combine(_testTempPath, "backup.zip");
        _localBackupHelperService.FindArchivePath(TestBotName, "backup.zip").Returns(backupPath);
        CreateTestBackupFile(
            backupPath,
            new Dictionary<string, BsonDocument[]> { ["collection1"] = [new BsonDocument("_id", 1)] },
            new Dictionary<string, BsonDocument[]> { ["collection1"] = [UniqueIndex("userId")] });
        _mockDatabaseService.CreateIndexes(Arg.Any<string>(), Arg.Any<IReadOnlyList<BsonDocument>>())
            .ThrowsAsync(new InvalidOperationException("index creation failed"));

        var result = await _service.RestoreBackup("backup.zip", TestBotName);

        Assert.That(result.IsFailed, Is.True);
        await _mockDatabaseService.DidNotReceive().RenameCollection(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>());
        await _mockDatabaseService.Received(1).DropCollection(
            Arg.Is<string>(name => name.StartsWith("_restore_", StringComparison.Ordinal)));
    }

    [Test]
    public void Constructor_CreatesConfiguredTempFolder()
    {
        Assert.That(Directory.Exists(_configuredTempPath), Is.True);
    }

    [Test]
    public async Task RestoreBackup_ExtractsCollectionsIntoConfiguredTempFolder()
    {
        // Arrange
        var backupName = "backup.zip";
        var backupPath = Path.Combine(_testTempPath, backupName);
        _localBackupHelperService.FindArchivePath(TestBotName, backupName).Returns(backupPath);
        CreateTestBackupFile(backupPath, new Dictionary<string, BsonDocument[]>
        {
            { "collection1", new[] { new BsonDocument { ["_id"] = 1 } } }
        });
        var extractedFile = Path.Combine(_configuredTempPath, "collection1.bson");
        var extractedFileExistedDuringRestore = false;
        _mockDatabaseService.CreateAndPopulateCollection(Arg.Any<string>(), Arg.Any<IEnumerable<BsonDocument>>())
            .Returns(_ =>
            {
                extractedFileExistedDuringRestore = File.Exists(extractedFile);
                return Task.CompletedTask;
            });

        // Act
        var result = await _service.RestoreBackup(backupName, TestBotName);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(extractedFileExistedDuringRestore, Is.True);
            Assert.That(File.Exists(extractedFile), Is.False);
        }
    }

    [Test]
    public async Task RestoreBackup_WithLargeCollection_InsertsDocumentsInBatches()
    {
        // Arrange
        var backupName = "backup.zip";
        var backupPath = Path.Combine(_testTempPath, backupName);
        _localBackupHelperService.FindArchivePath(TestBotName, backupName).Returns(backupPath);
        var documents = Enumerable.Range(1, MongoDbBackupService.RestoreBatchSize + 1)
            .Select(id => new BsonDocument { ["_id"] = id })
            .ToArray();
        CreateTestBackupFile(backupPath, new Dictionary<string, BsonDocument[]>
        {
            { "collection1", documents }
        });
        List<int> batchSizes = [];
        _mockDatabaseService.CreateAndPopulateCollection(
                Arg.Is<string>(name => name.StartsWith("_restore_", StringComparison.Ordinal)),
                Arg.Do<IEnumerable<BsonDocument>>(batch => batchSizes.Add(batch.Count())))
            .Returns(Task.CompletedTask);

        // Act
        var result = await _service.RestoreBackup(backupName, TestBotName);

        // Assert
        Assert.That(result.IsSuccess, Is.True);
        Assert.That(batchSizes, Is.EqualTo(new[] { MongoDbBackupService.RestoreBatchSize, 1 }));
        await _mockDatabaseService.Received(1).RenameCollection(
            Arg.Is<string>(name => name.StartsWith("_restore_", StringComparison.Ordinal)),
            "collection1",
            dropTarget: true);
    }

    [Test]
    public async Task RestoreBackup_WhenRenameFails_LeavesTargetAndCleansStagingCollection()
    {
        // Arrange
        var backupName = "backup.zip";
        var backupPath = Path.Combine(_testTempPath, backupName);
        _localBackupHelperService.FindArchivePath(TestBotName, backupName).Returns(backupPath);
        CreateTestBackupFile(backupPath, new Dictionary<string, BsonDocument[]>
        {
            { "collection1", new[] { new BsonDocument { ["_id"] = 1 } } }
        });
        _mockDatabaseService.RenameCollection(
            Arg.Any<string>(),
            "collection1",
            dropTarget: true).ThrowsAsync(new InvalidOperationException("rename failed"));

        // Act
        var result = await _service.RestoreBackup(backupName, TestBotName);

        // Assert
        Assert.That(result.IsFailed, Is.True);
        await _mockDatabaseService.Received(1).CreateAndPopulateCollection(
            Arg.Is<string>(name => name.StartsWith("_restore_", StringComparison.Ordinal)),
            Arg.Any<IEnumerable<BsonDocument>>());
        await _mockDatabaseService.Received(1).DropCollection(
            Arg.Is<string>(name => name.StartsWith("_restore_", StringComparison.Ordinal)));
        await _mockDatabaseService.DidNotReceive().DropCollection("collection1");
        await _cache.Received(1).RemoveByTagAsync(TestBotName, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RestoreBackup_WhenStagingInsertFails_LeavesTargetAndCleansStagingCollection()
    {
        // Arrange
        var backupName = "backup.zip";
        var backupPath = Path.Combine(_testTempPath, backupName);
        _localBackupHelperService.FindArchivePath(TestBotName, backupName).Returns(backupPath);
        CreateTestBackupFile(backupPath, new Dictionary<string, BsonDocument[]>
        {
            { "collection1", new[] { new BsonDocument { ["_id"] = 1 } } }
        });
        _mockDatabaseService.CreateAndPopulateCollection(Arg.Any<string>(), Arg.Any<IEnumerable<BsonDocument>>())
            .ThrowsAsync(new InvalidOperationException("insert failed"));

        // Act
        var result = await _service.RestoreBackup(backupName, TestBotName);

        // Assert
        Assert.That(result.IsFailed, Is.True);
        await _mockDatabaseService.Received(1).DropCollection(
            Arg.Is<string>(name => name.StartsWith("_restore_", StringComparison.Ordinal)));
        await _mockDatabaseService.DidNotReceive().DropCollection("collection1");
        await _mockDatabaseService.DidNotReceive().RenameCollection(
            Arg.Any<string>(),
            "collection1",
            dropTarget: true);
    }

    [Test]
    public async Task RestoreBackup_WithEmptyCollection_ReplacesTarget()
    {
        // Arrange
        var backupName = "backup.zip";
        var backupPath = Path.Combine(_testTempPath, backupName);
        _localBackupHelperService.FindArchivePath(TestBotName, backupName).Returns(backupPath);
        CreateTestBackupFile(backupPath, new Dictionary<string, BsonDocument[]>
        {
            { "collection1", Array.Empty<BsonDocument>() }
        });

        // Act
        var result = await _service.RestoreBackup(backupName, TestBotName);

        // Assert
        Assert.That(result.IsSuccess, Is.True);
        await _mockDatabaseService.Received(1).CreateCollection(
            Arg.Is<string>(name => name.StartsWith("_restore_", StringComparison.Ordinal)));
        await _mockDatabaseService.Received(1).RenameCollection(
            Arg.Is<string>(name => name.StartsWith("_restore_", StringComparison.Ordinal)),
            "collection1",
            dropTarget: true);
        await _mockDatabaseService.DidNotReceive().DropCollection(Arg.Any<string>());
        await _mockDatabaseService.DidNotReceive().CreateAndPopulateCollection(Arg.Any<string>(), Arg.Any<IEnumerable<BsonDocument>>());
    }

    [Test]
    public async Task RestoreBackup_WhenCreatingEmptyStagingCollectionFails_LeavesTargetAndCleansStagingCollection()
    {
        // Arrange
        var backupName = "backup.zip";
        var backupPath = Path.Combine(_testTempPath, backupName);
        _localBackupHelperService.FindArchivePath(TestBotName, backupName).Returns(backupPath);
        CreateTestBackupFile(backupPath, new Dictionary<string, BsonDocument[]>
        {
            { "collection1", Array.Empty<BsonDocument>() }
        });
        _mockDatabaseService.CreateCollection(Arg.Any<string>()).ThrowsAsync(new InvalidOperationException("create failed"));

        // Act
        var result = await _service.RestoreBackup(backupName, TestBotName);

        // Assert
        Assert.That(result.IsFailed, Is.True);
        await _mockDatabaseService.Received(1).DropCollection(
            Arg.Is<string>(name => name.StartsWith("_restore_", StringComparison.Ordinal)));
        await _mockDatabaseService.DidNotReceive().RenameCollection(
            Arg.Any<string>(),
            "collection1",
            dropTarget: true);
    }

    [Test]
    public async Task RestoreBackup_WhenExceptionOccurs_SendsNotificationAndResumesBot()
    {
        // Arrange
        var backupName = "backup.zip";
        var invalidPath = "invalid\\path\\backup.zip";
        _localBackupHelperService.FindArchivePath(TestBotName, backupName).Returns(invalidPath);

        // Act
        var result = await _service.RestoreBackup(backupName, TestBotName);

        // Assert
        Assert.That(FailureOf(result), Is.EqualTo(BackupOperationFailure.RestoreFailed));
        await _notificationService.Received(1).SendErrorNotification(
            Arg.Is<string>(s => s.Contains("Could not restore backup")),
            TestBotName);
        await AssertRanWithUpdatesPaused<bool>();
        AssertBotWebhookNotTouchedDirectly();
    }

    [Test]
    public async Task RestoreBackup_WhenACollectionOperationFails_LogsItAndSendsExactlyOneAlert()
    {
        // Arrange
        var backupName = "backup.zip";
        var backupPath = Path.Combine(_testTempPath, backupName);
        _localBackupHelperService.FindArchivePath(TestBotName, backupName).Returns(backupPath);
        CreateTestBackupFile(backupPath, new Dictionary<string, BsonDocument[]>
        {
            { "collection1", new[] { new BsonDocument { ["_id"] = 1 } } }
        });
        var failure = new InvalidOperationException("rename failed");
        _mockDatabaseService.RenameCollection(Arg.Any<string>(), "collection1", dropTarget: true).ThrowsAsync(failure);
        _mockDatabaseService.DropCollection(Arg.Any<string>()).ThrowsAsync(new InvalidOperationException("drop failed"));

        // Act
        var result = await _service.RestoreBackup(backupName, TestBotName);

        // Assert
        var errors = _logger.LoggedEntries().Where(entry => entry.Level == LogLevel.Error).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(FailureOf(result), Is.EqualTo(BackupOperationFailure.RestoreFailed));
            Assert.That(errors.Any(entry => ReferenceEquals(entry.Exception, failure)), Is.True);
            Assert.That(errors.Any(entry => entry.Message.Contains("Failed to remove temporary restore collection")
                                            && entry.Exception?.Message == "drop failed"), Is.True);
        }
        await _notificationService.Received(1).SendErrorNotification(Arg.Any<string>(), Arg.Any<string>());
        await _notificationService.Received(1).SendErrorNotification(
            Arg.Is<string>(message => message.Contains("Could not restore backup")),
            TestBotName);
    }

    [Test]
    public async Task RestoreBackup_WhenTheArchiveIsMissing_ReturnsNotFoundWithoutAlertOrPause()
    {
        // Arrange
        _localBackupHelperService.FindArchivePath(TestBotName, "missing.zip").Returns((string?)null);

        // Act
        var result = await _service.RestoreBackup("missing.zip", TestBotName);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(FailureOf(result), Is.EqualTo(BackupOperationFailure.NotFound));
            Assert.That(RecordedEvents(), Is.EqualTo(new[] { "restore_failed" }));
        }
        await _notificationService.DidNotReceiveWithAnyArgs().SendErrorNotification(default!, default!);
        await _botControlService.DidNotReceive().RunWithUpdatesPausedAsync(
            Arg.Any<string>(),
            Arg.Any<Func<CancellationToken, Task<bool>>>(),
            Arg.Any<CancellationToken>());
        await _mockDatabaseService.DidNotReceiveWithAnyArgs().CreateAndPopulateCollection(default!, default!);
    }

    [Test]
    public async Task RestoreBackup_WhileAnotherActionHoldsTheBackup_FailsAsBusyWithoutRestoring()
    {
        // Arrange
        var backupName = "20261128050000.zip";
        using var hold = _gate.TryAcquire(TestBotName, backupName);

        // Act
        var result = await _service.RestoreBackup(backupName, TestBotName);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(FailureOf(result), Is.EqualTo(BackupOperationFailure.Busy));
            Assert.That(RecordedEvents(), Is.EqualTo(new[] { "restore_failed" }));
        }

        _localBackupHelperService.DidNotReceiveWithAnyArgs().FindArchivePath(default!, default!);
        await _botControlService.DidNotReceive().RunWithUpdatesPausedAsync(
            Arg.Any<string>(),
            Arg.Any<Func<CancellationToken, Task<bool>>>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RestoreBackup_ReleasesTheBackupWhenItEnds()
    {
        // Arrange
        _localBackupHelperService.FindArchivePath(TestBotName, "missing.zip").Returns((string?)null);

        // Act
        await _service.RestoreBackup("missing.zip", TestBotName);

        // Assert
        using var again = _gate.TryAcquire(TestBotName, "missing.zip");
        Assert.That(again, Is.Not.Null);
    }

    [Test]
    public async Task RestoreBackup_CaseInsensitiveBotName_WorksCorrectly()
    {
        // Arrange
        var backupName = "backup.zip";
        var backupPath = Path.Combine(_testTempPath, backupName);
        _localBackupHelperService.FindArchivePath(Arg.Any<string>(), backupName).Returns(backupPath);
        CreateTestBackupFile(backupPath, new Dictionary<string, BsonDocument[]>
        {
            { "collection1", new[] { new BsonDocument { ["_id"] = 1 } } }
        });

        // Act
        var result = await _service.RestoreBackup(backupName, TestBotName.ToLower()); // lowercase

        // Assert
        Assert.That(result.IsSuccess, Is.True);
    }

    [Test]
    public async Task RestoreFromCloud_DownloadsThenRestoresInsideOneHoldOfTheBackup()
    {
        // Arrange
        var backupName = "20261128050000.zip";
        var archivePath = SetupCloudCopy(backupName);
        var heldDuringDownload = false;
        var heldDuringRestore = false;
        var steps = new List<string>();
        _cloudStore.When(store => store.Download(TestBotName, backupName, Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(_ =>
            {
                steps.Add("download");
                heldDuringDownload = IsHeld(backupName);
            });
        _botControlService.RunWithUpdatesPausedAsync(
                Arg.Any<string>(),
                Arg.Any<Func<CancellationToken, Task<bool>>>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                steps.Add("restore");
                heldDuringRestore = IsHeld(backupName);
                return call.Arg<Func<CancellationToken, Task<bool>>>()(CancellationToken.None);
            });

        // Act
        var result = await _service.RestoreFromCloud(backupName, TestBotName, "admin");

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(steps, Is.EqualTo(new[] { "download", "restore" }));
            Assert.That(heldDuringDownload, Is.True);
            Assert.That(heldDuringRestore, Is.True);
            Assert.That(IsHeld(backupName), Is.False);
            Assert.That(File.Exists(archivePath), Is.True, "The downloaded archive stays on the server.");
        }

        await _mockDatabaseService.Received(1).RenameCollection(
            Arg.Is<string>(name => name.StartsWith("_restore_", StringComparison.Ordinal)),
            "collection1",
            dropTarget: true);
        await _cache.Received(1).RemoveByTagAsync(TestBotName, Arg.Any<CancellationToken>());
        AssertBotWebhookNotTouchedDirectly();
    }

    [Test]
    public async Task RestoreFromCloud_WhenTheDownloadFails_RunsNoRestoreAndRecordsRestoreFailed()
    {
        // Arrange
        var backupName = "20261128050000.zip";
        SetupCloudCopy(backupName);
        _cloudStore.Download(TestBotName, backupName, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new CloudStorageException(BackupOperationFailure.Network));

        // Act
        var result = await _service.RestoreFromCloud(backupName, TestBotName, "admin");

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.GetReason<BackupOperationFailure>(),
                Is.EqualTo(BackupOperationFailure.Network));
            Assert.That(RecordedEvents(), Is.EqualTo(new[] { "restore_failed" }));
            Assert.That(IsHeld(backupName), Is.False);
        }

        await _botControlService.DidNotReceive().RunWithUpdatesPausedAsync(
            Arg.Any<string>(),
            Arg.Any<Func<CancellationToken, Task<bool>>>(),
            Arg.Any<CancellationToken>());
        await _mockDatabaseService.DidNotReceiveWithAnyArgs().RenameCollection(default!, default!, default);
    }

    [Test]
    public async Task RestoreFromCloud_WhileAnotherActionHoldsTheBackup_FailsAsBusyWithoutDownloading()
    {
        // Arrange
        var backupName = "20261128050000.zip";
        SetupCloudCopy(backupName);
        using var hold = _gate.TryAcquire(TestBotName, backupName);

        // Act
        var result = await _service.RestoreFromCloud(backupName, TestBotName, "admin");

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.GetReason<BackupOperationFailure>(),
                Is.EqualTo(BackupOperationFailure.Busy));
            Assert.That(RecordedEvents(), Is.EqualTo(new[] { "restore_failed" }));
        }

        await _cloudStore.DidNotReceiveWithAnyArgs().Download(default!, default!, default!, default);
        await _botControlService.DidNotReceive().RunWithUpdatesPausedAsync(
            Arg.Any<string>(),
            Arg.Any<Func<CancellationToken, Task<bool>>>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RestoreFromCloud_WhenTheRestoreSucceeds_RecordsBackupRestored()
    {
        // Arrange
        var backupName = "20261128050000.zip";
        SetupCloudCopy(backupName);

        // Act
        var result = await _service.RestoreFromCloud(backupName, TestBotName, "admin");

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(RecordedEvents(), Is.EqualTo(new[] { "backup_restored" }));
        }
    }

    [Test]
    public async Task RestoreFromCloud_WhenTheRestoreFails_RecordsRestoreFailed()
    {
        // Arrange
        var backupName = "20261128050000.zip";
        SetupCloudCopy(backupName);
        _mockDatabaseService.RenameCollection(Arg.Any<string>(), Arg.Any<string>(), dropTarget: true)
            .ThrowsAsync(new InvalidOperationException("rename failed"));

        // Act
        var result = await _service.RestoreFromCloud(backupName, TestBotName, "admin");

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(FailureOf(result), Is.EqualTo(BackupOperationFailure.RestoreFailed));
            Assert.That(RecordedEvents(), Is.EqualTo(new[] { "restore_failed" }));
        }
    }

    [Test]
    public async Task RestoreFromCloud_LogsTheBotTheArchiveAndTheAdministrator()
    {
        // Arrange
        var backupName = "20261128050000.zip";
        SetupCloudCopy(backupName);

        // Act
        await _service.RestoreFromCloud(backupName, TestBotName, "admin");

        // Assert
        var entry = _logger.LoggedEntries().Single(entry => entry.Level == LogLevel.Information
            && entry.Contains("admin"));
        Assert.That(entry.Message, Does.Contain(TestBotName).And.Contain(backupName).And.Contain("admin"));
    }

    /// <summary>
    /// Puts a restorable copy of <paramref name="backupName"/> in the substitute cloud store and lets the substitute
    /// local helper place downloads in a test folder.
    /// </summary>
    /// <returns>Where the downloaded archive ends up.</returns>
    private string SetupCloudCopy(string backupName)
    {
        var sourcePath = Path.Combine(_testTempPath, "cloud-" + backupName);
        CreateTestBackupFile(sourcePath, new Dictionary<string, BsonDocument[]>
        {
            { "collection1", new[] { new BsonDocument { ["_id"] = 1 } } }
        });
        var bytes = File.ReadAllBytes(sourcePath);
        _cloudStore.List(TestBotName, Arg.Any<CancellationToken>()).Returns(new List<CloudBackupCopy>
        {
            new()
            {
                Name = backupName,
                Size = bytes.Length,
                Date = new DateTime(2026, 11, 28, 5, 0, 0, DateTimeKind.Local),
                Md5 = Convert.ToHexStringLower(MD5.HashData(bytes))
            }
        });
        _cloudStore.Download(TestBotName, backupName, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                File.Copy(sourcePath, call.ArgAt<string>(2), overwrite: true);
                return Task.CompletedTask;
            });

        var botFolder = Path.Combine(_testTempPath, "backups", TestBotName);
        Directory.CreateDirectory(botFolder);
        var archivePath = Path.Combine(botFolder, backupName);
        var partialPath = archivePath + LocalBackupHelperService.PartialExtension;
        _localBackupHelperService.PrepareDownloadPath(TestBotName, backupName).Returns(partialPath);
        _localBackupHelperService.FindArchivePath(TestBotName, backupName)
            .Returns(_ => File.Exists(archivePath) ? archivePath : null);
        _localBackupHelperService.AddDownloadedArchive(TestBotName, partialPath, backupName).Returns(_ =>
        {
            File.Move(partialPath, archivePath);
            return Result.Ok(archivePath);
        });

        return archivePath;
    }

    private bool IsHeld(string backupName)
    {
        using var hold = _gate.TryAcquire(TestBotName, backupName);
        return hold == null;
    }

    private void CreateTestBackupFile(
        string path,
        Dictionary<string, BsonDocument[]> collections,
        Dictionary<string, BsonDocument[]>? indexes = null)
    {
        using var zipFile = ZipFile.Create(path);
        zipFile.BeginUpdate();

        foreach (var kvp in collections)
        {
            zipFile.Add(new CustomStaticDataSource(ToBson(kvp.Value)), $"{kvp.Key}.bson");
        }

        foreach (var kvp in indexes ?? [])
        {
            zipFile.Add(
                new CustomStaticDataSource(ToBson(kvp.Value)),
                $"{MongoDbBackupService.IndexesFolder}{kvp.Key}.bson");
        }

        zipFile.CommitUpdate();
        zipFile.Close();
    }

    private static byte[] ToBson(IEnumerable<BsonDocument> documents)
    {
        using var memoryStream = new MemoryStream();
        using var binaryWriter = new BsonBinaryWriter(memoryStream);
        foreach (var document in documents)
        {
            BsonSerializer.Serialize(binaryWriter, document);
        }

        return memoryStream.ToArray();
    }

    private static List<BsonDocument> ReadEntryDocuments(ZipFile zipFile, string entryName)
    {
        var entry = zipFile.GetEntry(entryName);
        Assert.That(entry, Is.Not.Null, $"Archive entry '{entryName}' is missing.");

        using var entryStream = zipFile.GetInputStream(entry!);
        using var buffer = new MemoryStream();
        entryStream.CopyTo(buffer);
        buffer.Position = 0;
        using var bsonReader = new BsonBinaryReader(buffer);
        var documents = new List<BsonDocument>();
        while (buffer.Position < buffer.Length)
        {
            documents.Add(BsonSerializer.Deserialize<BsonDocument>(bsonReader));
        }

        return documents;
    }

    private static BsonDocument UniqueIndex(string field) =>
        new() { ["key"] = new BsonDocument(field, 1), ["name"] = $"{field}_1", ["unique"] = true };

    private static async IAsyncEnumerable<BsonDocument> FailAfterDocument()
    {
        yield return new BsonDocument { ["_id"] = 1 };
        await Task.Yield();
        throw new InvalidOperationException("Collection read failed.");
    }

    private static async IAsyncEnumerable<BsonDocument> ObserveCollectionRead(string collection, Action onRead)
    {
        onRead();
        yield return new BsonDocument { ["_id"] = 1, ["name"] = collection };
        yield return new BsonDocument { ["_id"] = 2, ["name"] = collection };
        await Task.Yield();
    }

    private class CustomStaticDataSource : IStaticDataSource
    {
        private readonly byte[] _data;

        public CustomStaticDataSource(byte[] data)
        {
            _data = data;
        }
        public Stream GetSource()
        {
            return new MemoryStream(_data);
        }
    }
}