using System.Security.Cryptography;
using System.Text;

namespace BotFarm.TestKit;

/// <summary>
/// Private key text that SSH.NET can read, generated once per test run so no key is kept in the repository.
/// </summary>
public static class TestPrivateKeys
{
    private static readonly Lazy<byte[]> KeyDer = new(() =>
    {
        using var rsa = RSA.Create(2048);
        return rsa.ExportRSAPrivateKey();
    });

    /// <summary>
    /// An RSA private key in PEM form that needs no passphrase.
    /// </summary>
    public static string Unencrypted() => ToPem(KeyDer.Value, headers: null);

    /// <summary>
    /// The same RSA private key in the encrypted PEM form OpenSSL writes (<c>AES-128-CBC</c>), which needs
    /// <paramref name="passphrase"/> to be read.
    /// </summary>
    public static string Encrypted(string passphrase)
    {
        var iv = RandomNumberGenerator.GetBytes(16);
        var key = DeriveKey(passphrase, iv.AsSpan(0, 8));
        using var aes = Aes.Create();
        aes.Key = key;
        var cipher = aes.EncryptCbc(KeyDer.Value, iv, PaddingMode.PKCS7);
        return ToPem(cipher, $"Proc-Type: 4,ENCRYPTED\nDEK-Info: AES-128-CBC,{Convert.ToHexString(iv)}\n\n");
    }

    // OpenSSL's key derivation for a legacy encrypted PEM: one round of MD5 over the passphrase and the salt, which
    // is the first 8 bytes of the IV, gives the 16 bytes of an AES-128 key.
    private static byte[] DeriveKey(string passphrase, ReadOnlySpan<byte> salt)
    {
        var input = new byte[Encoding.UTF8.GetByteCount(passphrase) + salt.Length];
        var length = Encoding.UTF8.GetBytes(passphrase, input);
        salt.CopyTo(input.AsSpan(length));
        return MD5.HashData(input);
    }

    private static string ToPem(byte[] der, string? headers) =>
        "-----BEGIN RSA PRIVATE KEY-----\n"
        + headers
        + Convert.ToBase64String(der, Base64FormattingOptions.InsertLineBreaks).Replace("\r\n", "\n")
        + "\n-----END RSA PRIVATE KEY-----\n";
}
