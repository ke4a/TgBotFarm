using BotFarm.Core.Services;

namespace BotFarm.TestKit;

/// <summary>
/// Creates <see cref="BackupRetention"/> values for tests.
/// </summary>
public static class TestBackupRetention
{
    /// <summary>
    /// A retention with the given counts; a count left out is the built-in default.
    /// </summary>
    public static BackupRetention Create(
        int keepOnServer = AppSettingsDefaults.KeepOnServer,
        int keepRemote = AppSettingsDefaults.KeepRemote) =>
        Create(new BackupRetentionOptions { KeepOnServer = keepOnServer, KeepRemote = keepRemote });

    /// <summary>
    /// A retention that reads <paramref name="options"/> on every access, so a test that changes the options changes
    /// what the retention returns.
    /// </summary>
    public static BackupRetention Create(BackupRetentionOptions options) =>
        new(new TestOptionsMonitor<BackupRetentionOptions>(options));
}
