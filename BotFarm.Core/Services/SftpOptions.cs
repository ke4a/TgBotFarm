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
    /// <summary>The <see cref="MissingSetting"/> value when neither a password nor a private key is set.</summary>
    public const string PasswordOrPrivateKeySetting = "Password / PrivateKey";

    /// <summary>Host name or address of the SFTP server. Required.</summary>
    public string? Host { get; set; }

    /// <summary>SSH port of the SFTP server; <see cref="AppSettingsDefaults.SftpPort"/> when not set or empty.</summary>
    public int? Port { get; set; }

    /// <summary>The port to connect to: <see cref="Port"/>, or <see cref="AppSettingsDefaults.SftpPort"/> when it is not set.</summary>
    public int EffectivePort => Port ?? AppSettingsDefaults.SftpPort;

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
    /// Folder that holds the copies, relative to the SFTP user's home folder unless absolute.
    /// </summary>
    public string RemoteFolder { get; set; } = AppSettingsDefaults.SftpRemoteFolder;

    /// <summary>
    /// The name of the first required setting that is missing, such as <c>Host</c>, or
    /// <see cref="PasswordOrPrivateKeySetting"/> when the sign-in is missing, or <see langword="null"/> when every
    /// required setting is present.
    /// </summary>
    public string? MissingSetting
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Host))
            {
                return nameof(Host);
            }

            if (string.IsNullOrWhiteSpace(UserName))
            {
                return nameof(UserName);
            }

            if (string.IsNullOrWhiteSpace(Password) && string.IsNullOrWhiteSpace(PrivateKey))
            {
                return PasswordOrPrivateKeySetting;
            }

            return string.IsNullOrWhiteSpace(HostKeyFingerprint) ? nameof(HostKeyFingerprint) : null;
        }
    }

    /// <summary>Whether every required setting is present.</summary>
    public bool IsConfigured => MissingSetting == null;

    /// <summary>
    /// The folder that holds the copies, with <see cref="AppSettingsDefaults.SftpRemoteFolder"/> when <see cref="RemoteFolder"/> is
    /// empty and without a trailing slash.
    /// </summary>
    public string EffectiveRemoteFolder
    {
        get
        {
            if (string.IsNullOrWhiteSpace(RemoteFolder))
            {
                return AppSettingsDefaults.SftpRemoteFolder;
            }

            var trimmed = RemoteFolder.Trim().TrimEnd('/');
            return trimmed.Length == 0 ? "/" : trimmed;
        }
    }

    /// <summary>
    /// Where the copies are stored, as <c>user@host:port/folder</c>. Contains no secret.
    /// </summary>
    public string Target => $"{UserName}@{Host}:{EffectivePort}/{EffectiveRemoteFolder.TrimStart('/')}";
}
