using BotFarm.Core.Abstractions;
using BotFarm.Core.Services;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace BotFarm.TestKit;

/// <summary>
/// Builds a <see cref="BackupCatalog"/>, or the <see cref="RemoteArchiveDownloader"/> it uses, from the dependencies a
/// test sets and substitutes or defaults for the rest.
/// </summary>
public sealed class BackupCatalogBuilder
{
    public ILocalBackupHelperService LocalBackups { get; init; } = Substitute.For<ILocalBackupHelperService>();

    public IRemoteBackupStore RemoteStore { get; init; } = Substitute.For<IRemoteBackupStore>();

    public HybridCache Cache { get; init; } = HybridCacheScope.Create().Cache;

    public IRemoteCopyStatusStore StatusStore { get; init; } = Substitute.For<IRemoteCopyStatusStore>();

    public IBackupCopyQueue CopyQueue { get; init; } = Substitute.For<IBackupCopyQueue>();

    public IDiskSpace DiskSpace { get; init; } = Substitute.For<IDiskSpace>();

    public BackupRetentionOptions Retention { get; init; } = new();

    public BackupOperationGate Gate { get; init; } = new();

    public TimeProvider TimeProvider { get; init; } = new ManualTimeProvider();

    public ILogger<BackupCatalog> Logger { get; init; } = NullLogger<BackupCatalog>.Instance;

    public ILogger<RemoteArchiveDownloader> DownloaderLogger { get; init; } = NullLogger<RemoteArchiveDownloader>.Instance;

    /// <summary>
    /// The catalog, with a downloader from <see cref="BuildDownloader"/>.
    /// </summary>
    public BackupCatalog Build() => new(
        LocalBackups,
        RemoteStore,
        Cache,
        StatusStore,
        CopyQueue,
        new ArchiveChecksum(),
        new TestOptionsMonitor<BackupRetentionOptions>(Retention),
        Gate,
        BuildDownloader(),
        TimeProvider,
        Logger);

    /// <summary>
    /// The downloader over <see cref="LocalBackups"/>, <see cref="RemoteStore"/> and <see cref="DiskSpace"/>.
    /// </summary>
    public RemoteArchiveDownloader BuildDownloader() =>
        new(LocalBackups, RemoteStore, DiskSpace, new ArchiveChecksum(), DownloaderLogger);
}
