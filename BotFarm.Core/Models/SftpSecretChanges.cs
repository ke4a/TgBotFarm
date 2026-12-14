namespace BotFarm.Core.Models;

/// <summary>
/// The changes to the SFTP secrets that go with a saved <see cref="SftpSettingsDocument"/>, which never carries a
/// secret value.
/// </summary>
public sealed record SftpSecretChanges(
    SecretChange Password = default,
    SecretChange PrivateKey = default,
    SecretChange PrivateKeyPassphrase = default);
