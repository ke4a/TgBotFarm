using System.Security.Cryptography;

namespace BotFarm.TestKit;

/// <summary>
/// Host key fingerprints in the forms <c>ssh-keygen -lf</c> prints, for settings that are validated.
/// </summary>
public static class TestHostKeyFingerprints
{
    /// <summary>The unpadded base64 of a 32-byte hash, without the <c>SHA256:</c> prefix.</summary>
    public static string Unprefixed { get; } = Convert.ToBase64String(SHA256.HashData([1, 2, 3])).TrimEnd('=');

    /// <summary>The same fingerprint with the <c>SHA256:</c> prefix, as <c>ssh-keygen -lf</c> prints it.</summary>
    public static string Prefixed { get; } = "SHA256:" + Unprefixed;

    /// <summary>The same fingerprint with base64 padding and without the prefix.</summary>
    public static string Padded { get; } = Convert.ToBase64String(SHA256.HashData([1, 2, 3]));
}
