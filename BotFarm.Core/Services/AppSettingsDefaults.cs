namespace BotFarm.Core.Services;

/// <summary>
/// The built-in value of every app setting an administrator can change; it applies to each setting that has no
/// saved value.
/// </summary>
public static class AppSettingsDefaults
{
    /// <summary>Whether the nightly backup runs.</summary>
    public const bool NightlyBackupEnabled = true;

    /// <summary>The time of day the nightly backup runs, as 24-hour <c>HH:mm</c>.</summary>
    public const string BackupTime = "05:00";

    /// <summary>The IANA ID of the time zone the backup time is read in.</summary>
    public const string TimeZone = "UTC";

    /// <summary>Archives kept per bot on the server.</summary>
    public const int KeepOnServer = 7;

    /// <summary>Copies kept per bot on the SFTP server.</summary>
    public const int KeepRemote = 30;

    /// <summary>SSH port of the SFTP server.</summary>
    public const int SftpPort = 22;

    /// <summary>Folder on the SFTP server that holds the copies.</summary>
    public const string SftpRemoteFolder = "botfarm-backups";

    /// <summary>Working set, in megabytes, at which the memory health check fails.</summary>
    public const long MemoryThresholdMb = 400;

    /// <summary>Hours after which the app stops so a supervisor can restart it; 0 turns this off.</summary>
    public const int RestartEveryHours = 0;

    /// <summary>The minimum log level when the settings file does not set one.</summary>
    public const string MinimumLogLevel = "Information";
}
