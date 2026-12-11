using Microsoft.AspNetCore.DataProtection;

namespace BotFarm.Core.Services;

/// <summary>
/// Protects and unprotects the SFTP secrets in the stored app settings with the host's data-protection key ring.
/// A value protected for another purpose cannot be unprotected here.
/// </summary>
public sealed class AppSettingsProtector
{
    /// <summary>
    /// The purpose every app settings protector is created with, followed by the sub-purpose of the secret's group.
    /// </summary>
    public const string Purpose = "BotFarm.AppSettings.v1";

    /// <summary>
    /// The sub-purpose of the SFTP secrets.
    /// </summary>
    public const string SftpSubPurpose = "sftp";

    private readonly IDataProtectionProvider _dataProtectionProvider;

    public AppSettingsProtector(IDataProtectionProvider dataProtectionProvider)
    {
        _dataProtectionProvider = dataProtectionProvider;
    }

    /// <summary>
    /// Protects an SFTP secret.
    /// </summary>
    public string ProtectSftpSecret(string value) => CreateSftpProtector().Protect(value);

    /// <summary>
    /// Unprotects an SFTP secret that <see cref="ProtectSftpSecret"/> protected.
    /// </summary>
    /// <exception cref="System.Security.Cryptography.CryptographicException">
    /// The value was protected for another purpose, with a key the key ring no longer has, or was altered.
    /// </exception>
    public string UnprotectSftpSecret(string protectedValue) => CreateSftpProtector().Unprotect(protectedValue);

    private IDataProtector CreateSftpProtector() => _dataProtectionProvider.CreateProtector(Purpose, SftpSubPurpose);
}
