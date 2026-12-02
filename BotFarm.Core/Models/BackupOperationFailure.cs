namespace BotFarm.Core.Models;

/// <summary>
/// Why creating, listing, copying, downloading, restoring or deleting a backup, or checking remote storage, failed.
/// </summary>
public enum BackupOperationFailure
{
    /// <summary>Another action is running on this backup.</summary>
    Busy,

    /// <summary>The server does not have enough free disk space for the archive.</summary>
    NotEnoughSpace,

    /// <summary>Remote storage could not be reached or failed temporarily.</summary>
    Network,

    /// <summary>Remote storage reported that it has no space left.</summary>
    StorageFull,

    /// <summary>Remote storage rejected the sign-in or denied access.</summary>
    AccessRejected,

    /// <summary>Remote storage presented a host key that does not match the configured fingerprint.</summary>
    HostKeyMismatch,

    /// <summary>The configured private key for signing in to remote storage could not be read or decrypted.</summary>
    PrivateKeyUnreadable,

    /// <summary>The size or MD5 checksum of the transferred file did not match.</summary>
    ChecksumMismatch,

    /// <summary>The backup does not exist in the place it was looked for.</summary>
    NotFound,

    /// <summary>The bot has no database to back up.</summary>
    NoDatabase,

    /// <summary>The bot's updates could not be paused, so the backup or restore did not start.</summary>
    UpdatesNotPaused,

    /// <summary>The backup archive could not be written.</summary>
    BackupFailed,

    /// <summary>The backup could not be restored into the bot's database.</summary>
    RestoreFailed,

    /// <summary>Backup copies to remote storage are not set up.</summary>
    NotConfigured,

    /// <summary>Any other error.</summary>
    Unexpected
}

/// <summary>
/// English texts of <see cref="BackupOperationFailure"/> for alerts and logs.
/// </summary>
public static class BackupOperationFailureTexts
{
    /// <summary>
    /// Returns one short English sentence describing <paramref name="failure"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="failure"/> is not a defined value.</exception>
    public static string ToEnglishText(this BackupOperationFailure failure) => failure switch
    {
        BackupOperationFailure.Busy => "Another action is running on this backup.",
        BackupOperationFailure.NotEnoughSpace => "The server does not have enough free disk space.",
        BackupOperationFailure.Network => "The SFTP server could not be reached or failed temporarily.",
        BackupOperationFailure.StorageFull => "The SFTP server has no space left.",
        BackupOperationFailure.AccessRejected => "The SFTP server rejected the sign-in or denied access.",
        BackupOperationFailure.HostKeyMismatch => "The SFTP server's host key does not match the configured fingerprint.",
        BackupOperationFailure.PrivateKeyUnreadable => "The private key for signing in to the SFTP server could not be read.",
        BackupOperationFailure.ChecksumMismatch => "The transferred file did not match the original.",
        BackupOperationFailure.NotFound => "The backup was not found.",
        BackupOperationFailure.NoDatabase => "The bot has no database to back up.",
        BackupOperationFailure.UpdatesNotPaused => "The bot's updates could not be paused.",
        BackupOperationFailure.BackupFailed => "The backup could not be written.",
        BackupOperationFailure.RestoreFailed => "The backup could not be restored.",
        BackupOperationFailure.NotConfigured => "Backup copies to the SFTP server are not set up.",
        BackupOperationFailure.Unexpected => "An unexpected error occurred.",
        _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, null)
    };
}
