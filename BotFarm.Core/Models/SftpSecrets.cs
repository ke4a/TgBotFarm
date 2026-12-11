using System.Text;

namespace BotFarm.Core.Models;

/// <summary>
/// The plain SFTP secrets that go with a stored <see cref="SftpSettingsDocument"/>, for rules that need their values.
/// </summary>
/// <param name="Password">The password, or <see langword="null"/> when none is stored.</param>
/// <param name="PrivateKey">The text of the private key, or <see langword="null"/> when none is stored.</param>
/// <param name="PrivateKeyPassphrase">The passphrase of the private key, or <see langword="null"/> when none is stored.</param>
public sealed record SftpSecrets(string? Password, string? PrivateKey, string? PrivateKeyPassphrase)
{
    /// <summary>No secret is stored.</summary>
    public static SftpSecrets None { get; } = new(null, null, null);

    // The generated ToString prints no member, so a secret never reaches a log or a message.
    private bool PrintMembers(StringBuilder builder) => false;
}
