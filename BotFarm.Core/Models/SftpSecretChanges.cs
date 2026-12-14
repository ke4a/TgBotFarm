namespace BotFarm.Core.Models;

/// <summary>
/// The changes to the SFTP secrets that go with a saved <see cref="SftpSettingsDocument"/>, which never carries a
/// secret value. Each secret keeps its stored value by default.
/// </summary>
/// <param name="Password">The password to sign in with.</param>
/// <param name="PrivateKey">The text of the private key to sign in with.</param>
/// <param name="PrivateKeyPassphrase">The passphrase of the private key.</param>
public sealed record SftpSecretChanges(
    SecretChange Password = default,
    SecretChange PrivateKey = default,
    SecretChange PrivateKeyPassphrase = default);
