namespace BotFarm.Core.Services;

/// <summary>
/// The <c>Sftp</c> configuration section: the SFTP server that holds the backup copies.
/// </summary>
/// <remarks>
/// <see cref="Password"/>, <see cref="PrivateKey"/>, the private key file and <see cref="PrivateKeyPassphrase"/> are
/// secrets: they belong in environment variables, user secrets, a secrets store or a mounted file, and are never logged
/// or shown.
/// </remarks>
public sealed class SftpOptions
{
    /// <summary>Configuration section that holds the SFTP settings.</summary>
    public const string SectionName = "Sftp";

    /// <summary>The port used when <see cref="Port"/> is not set.</summary>
    public const int DefaultPort = 22;

    /// <summary>The folder used when <see cref="RemoteFolder"/> is not set.</summary>
    public const string DefaultRemoteFolder = "botfarm-backups";

    /// <summary>Host name or address of the SFTP server. Required.</summary>
    public string? Host { get; set; }

    /// <summary>SSH port of the SFTP server; <see cref="DefaultPort"/> when not set or empty.</summary>
    public int? Port { get; set; }

    /// <summary>The port to connect to: <see cref="Port"/>, or <see cref="DefaultPort"/> when it is not set.</summary>
    public int EffectivePort => Port ?? DefaultPort;

    /// <summary>User name to sign in with. Required.</summary>
    public string? UserName { get; set; }

    /// <summary>
    /// Password to sign in with. Required unless <see cref="PrivateKey"/> or <see cref="PrivateKeyPath"/> is set.
    /// </summary>
    public string? Password { get; set; }

    /// <summary>
    /// The text of an OpenSSH private key to sign in with, line breaks included. Used instead of
    /// <see cref="PrivateKeyPath"/> and the password when set.
    /// </summary>
    public string? PrivateKey { get; set; }

    /// <summary>
    /// Path to an OpenSSH private key file to sign in with. Used instead of the password when set and
    /// <see cref="PrivateKey"/> is not.
    /// </summary>
    public string? PrivateKeyPath { get; set; }

    /// <summary>Passphrase of an encrypted private key.</summary>
    public string? PrivateKeyPassphrase { get; set; }

    /// <summary>
    /// The server's host key fingerprint, the <c>SHA256:...</c> value <c>ssh-keygen -lf</c> prints. Required; only a
    /// server whose host key matches it is trusted.
    /// </summary>
    public string? HostKeyFingerprint { get; set; }

    /// <summary>
    /// Folder that holds the copies, relative to the SFTP user's home folder unless absolute.
    /// </summary>
    public string RemoteFolder { get; set; } = DefaultRemoteFolder;

    /// <summary>
    /// The full key of the first required setting that is missing, such as <c>Sftp:Host</c>, or
    /// <see langword="null"/> when every required setting is present.
    /// </summary>
    public string? MissingSetting
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Host))
            {
                return Key(nameof(Host));
            }

            if (string.IsNullOrWhiteSpace(UserName))
            {
                return Key(nameof(UserName));
            }

            if (string.IsNullOrWhiteSpace(Password)
                && string.IsNullOrWhiteSpace(PrivateKey)
                && string.IsNullOrWhiteSpace(PrivateKeyPath))
            {
                return $"{Key(nameof(Password))} / {Key(nameof(PrivateKey))} / {Key(nameof(PrivateKeyPath))}";
            }

            return string.IsNullOrWhiteSpace(HostKeyFingerprint) ? Key(nameof(HostKeyFingerprint)) : null;
        }
    }

    /// <summary>Whether every required setting is present.</summary>
    public bool IsConfigured => MissingSetting == null;

    /// <summary>
    /// The folder that holds the copies, with <see cref="DefaultRemoteFolder"/> when <see cref="RemoteFolder"/> is
    /// empty and without a trailing slash.
    /// </summary>
    public string EffectiveRemoteFolder
    {
        get
        {
            if (string.IsNullOrWhiteSpace(RemoteFolder))
            {
                return DefaultRemoteFolder;
            }

            var trimmed = RemoteFolder.Trim().TrimEnd('/');
            return trimmed.Length == 0 ? "/" : trimmed;
        }
    }

    /// <summary>
    /// Where the copies are stored, as <c>user@host:port/folder</c>. Contains no secret.
    /// </summary>
    public string Target => $"{UserName}@{Host}:{EffectivePort}/{EffectiveRemoteFolder.TrimStart('/')}";

    private static string Key(string setting) => $"{SectionName}:{setting}";
}
