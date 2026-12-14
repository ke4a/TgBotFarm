using System.Text;

namespace BotFarm.Core.Models;

/// <summary>
/// The plain SFTP secrets that go with a stored <see cref="SftpSettingsDocument"/>; <see langword="null"/> for each one
/// that is not stored.
/// </summary>
public sealed record SftpSecrets(string? Password, string? PrivateKey, string? PrivateKeyPassphrase)
{
    /// <summary>No secret is stored.</summary>
    public static SftpSecrets None { get; } = new(null, null, null);

    // The generated ToString prints no member, so a secret never reaches a log or a message.
    private bool PrintMembers(StringBuilder builder) => false;
}
