using BotFarm.Core.Abstractions;
using BotFarm.Core.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace BotFarm.TestKit;

/// <summary>
/// Builds a <see cref="BackupCatalog"/>, or the <see cref="CloudArchiveDownloader"/> it uses, from the dependencies a
/// test sets and substitutes or defaults for the rest.
/// </summary>
public sealed class BackupCatalogBuilder
{
    public ILocalBackupHelperService LocalBackups { get; init; } = Substitute.For<ILocalBackupHelperService>();

    public ICloudBackupStore CloudStore { get; init; } = Substitute.For<ICloudBackupStore>();

    public ICloudCopyStatusStore StatusStore { get; init; } = Substitute.For<ICloudCopyStatusStore>();

    public IBackupCopyQueue CopyQueue { get; init; } = Substitute.For<IBackupCopyQueue>();

    public IDiskSpace DiskSpace { get; init; } = Substitute.For<IDiskSpace>();

    public BackupRetentionOptions Retention { get; init; } = new();

    public BackupOperationGate Gate { get; init; } = new();

    public TimeProvider TimeProvider { get; init; } = new ManualTimeProvider();

    public ILogger<BackupCatalog> Logger { get; init; } = NullLogger<BackupCatalog>.Instance;

    public ILogger<CloudArchiveDownloader> DownloaderLogger { get; init; } = NullLogger<CloudArchiveDownloader>.Instance;

    /// <summary>
    /// The catalog, with a downloader from <see cref="BuildDownloader"/>.
    /// </summary>
    public BackupCatalog Build() => new(
        LocalBackups,
        CloudStore,
        StatusStore,
        CopyQueue,
        new ArchiveChecksum(),
        new BackupRetention(Options.Create(Retention)),
        Gate,
        BuildDownloader(),
        TimeProvider,
        Logger);

    /// <summary>
    /// The downloader over <see cref="LocalBackups"/>, <see cref="CloudStore"/> and <see cref="DiskSpace"/>.
    /// </summary>
    public CloudArchiveDownloader BuildDownloader() =>
        new(LocalBackups, CloudStore, DiskSpace, new ArchiveChecksum(), DownloaderLogger);
}
