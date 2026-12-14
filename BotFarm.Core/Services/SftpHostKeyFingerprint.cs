namespace BotFarm.Core.Services;

/// <summary>
/// The SHA256 fingerprint of an SFTP server's host key, as <c>ssh-keygen -lf</c> prints it. The <c>SHA256:</c> prefix
/// and the base64 padding are optional.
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
    /// Reads <paramref name="text"/> as a fingerprint, ignoring the surrounding white space.
    /// </summary>
    /// <param name="hash">The 32-byte hash when the text is a fingerprint; otherwise empty.</param>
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
    /// Whether both texts are fingerprints of the same hash. Text that is not a fingerprint never matches.
    /// </summary>
    public static bool Matches(string configured, string presented) =>
        TryParse(configured, out var expected)
        && TryParse(presented, out var actual)
        && expected.AsSpan().SequenceEqual(actual);
}
