namespace BotFarm.Core.Services;

/// <summary>
/// The SHA256 fingerprint of an SFTP server's host key, as <c>ssh-keygen -lf</c> prints it: base64 of the 32-byte
/// SHA256 hash of the key, with or without the <c>SHA256:</c> prefix and with or without base64 padding.
/// </summary>
/// <remarks>
/// Saving a fingerprint and comparing it with the one a server presents use the same parsing, so exactly the same
/// text is accepted by both.
/// </remarks>
internal static class SftpHostKeyFingerprint
{
    private const string Prefix = "SHA256:";
    private const int HashLength = 32;

    /// <summary>
    /// Reads <paramref name="text"/> as a fingerprint. The surrounding white space and a <c>SHA256:</c> prefix in any
    /// case are ignored; the rest must be base64 of exactly 32 bytes, with optional padding and no inner white space.
    /// </summary>
    /// <param name="text">The text to read.</param>
    /// <param name="hash">The 32-byte hash when the text is a fingerprint; otherwise empty.</param>
    /// <returns><see langword="true"/> when the text is a fingerprint.</returns>
    public static bool TryParse(string? text, out byte[] hash)
    {
        hash = [];
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        if (value.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = value[Prefix.Length..];
        }

        var unpadded = value.TrimEnd('=');
        if (unpadded.Length == 0 || unpadded.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var padded = unpadded + new string('=', (4 - unpadded.Length % 4) % 4);
        var buffer = new byte[HashLength * 2];
        if (!Convert.TryFromBase64String(padded, buffer, out var written) || written != HashLength)
        {
            return false;
        }

        hash = buffer[..HashLength];
        return true;
    }

    /// <summary>
    /// Whether <paramref name="presented"/>, the fingerprint a server shows, is the same hash as
    /// <paramref name="configured"/>. Neither being a fingerprint never matches.
    /// </summary>
    public static bool Matches(string configured, string presented) =>
        TryParse(configured, out var expected)
        && TryParse(presented, out var actual)
        && expected.AsSpan().SequenceEqual(actual);
}
