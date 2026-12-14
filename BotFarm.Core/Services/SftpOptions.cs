namespace BotFarm.Core.Services;

/// <summary>
/// The SFTP server that holds the backup copies, as the administrator saved it on the dashboard.
/// </summary>
/// <remarks>
/// <see cref="Password"/>, <see cref="PrivateKey"/> and <see cref="PrivateKeyPassphrase"/> are secrets: they are stored
/// protected, and are never logged or shown.
/// </remarks>
public sealed class SftpOptions
{
    /// <summary>Host name or address of the SFTP server. Required.</summary>
    public string? Host { get; set; }

    /// <summary>SSH port of the SFTP server.</summary>
    public int Port { get; set; } = AppSettingsDefaults.SftpPort;

    /// <summary>User name to sign in with. Required.</summary>
    public string? UserName { get; set; }

    /// <summary>
    /// Password to sign in with. Required unless <see cref="PrivateKey"/> is set.
    /// </summary>
    public string? Password { get; set; }

    /// <summary>
    /// The text of a private key to sign in with, line breaks included. Used instead of the password when set.
    /// </summary>
    public string? PrivateKey { get; set; }

    /// <summary>Passphrase of an encrypted private key.</summary>
    public string? PrivateKeyPassphrase { get; set; }

    /// <summary>
    /// The server's host key fingerprint, the <c>SHA256:...</c> value <c>ssh-keygen -lf</c> prints. Required; only a
    /// server whose host key matches it is trusted.
    /// </summary>
    public string? HostKeyFingerprint { get; set; }

    /// <summary>
    /// Folder that holds the copies, relative to the SFTP user's home folder unless absolute. Has no trailing slash,
    /// except for the root folder <c>/</c>.
    /// </summary>
    public string RemoteFolder { get; set; } = AppSettingsDefaults.SftpRemoteFolder;

    /// <summary>Whether the SFTP host is set, so backups are copied.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Host);

    /// <summary>
    /// Where the copies are stored, as <c>user@host:port/folder</c>. Contains no secret.
    /// </summary>
    public string Target => $"{UserName}@{Host}:{Port}/{RemoteFolder.TrimStart('/')}";
}
