using System.Security.Cryptography;
using BotFarm.Core.Services;
using Microsoft.AspNetCore.DataProtection;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class AppSettingsProtectorTests
{
    private const string Secret = "sftp-secret-value";

    [Test]
    public void Unprotect_ValueProtectedByTheSameKeyRing_ReturnsTheOriginalAndTheProtectedFormHidesIt()
    {
        var protector = new AppSettingsProtector(new EphemeralDataProtectionProvider());

        var protectedValue = protector.ProtectSftpSecret(Secret);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(protectedValue.Contains(Secret, StringComparison.Ordinal), Is.False);
            Assert.That(protector.UnprotectSftpSecret(protectedValue) == Secret, Is.True);
        }
    }

    [Test]
    public void Unprotect_ValueProtectedForAnotherSubPurpose_Throws()
    {
        var keyRing = new EphemeralDataProtectionProvider();
        var other = keyRing.CreateProtector(AppSettingsProtector.Purpose, "other").Protect(Secret);

        Assert.Catch<CryptographicException>(() => new AppSettingsProtector(keyRing).UnprotectSftpSecret(other));
    }

    [Test]
    public void Unprotect_ValueProtectedForBotSettings_Throws()
    {
        var keyRing = new EphemeralDataProtectionProvider();
        var botValue = new BotSettingsProtector(keyRing).Protect("TestBot", Secret);

        Assert.Catch<CryptographicException>(() => new AppSettingsProtector(keyRing).UnprotectSftpSecret(botValue));
    }

    [Test]
    public void Unprotect_WithADifferentKeyRing_Throws()
    {
        var protectedValue = new AppSettingsProtector(new EphemeralDataProtectionProvider()).ProtectSftpSecret(Secret);
        var otherKeyRing = new AppSettingsProtector(new EphemeralDataProtectionProvider());

        Assert.Catch<CryptographicException>(() => otherKeyRing.UnprotectSftpSecret(protectedValue));
    }

    [Test]
    public void Unprotect_ValueThatWasNeverProtected_Throws()
    {
        var protector = new AppSettingsProtector(new EphemeralDataProtectionProvider());

        Assert.Catch<CryptographicException>(() => protector.UnprotectSftpSecret(Secret));
    }
}
