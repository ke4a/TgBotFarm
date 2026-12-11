using BotFarm.Core.Services;
using Microsoft.AspNetCore.DataProtection;

namespace BotFarm.TestKit;

/// <summary>
/// Creates an <see cref="AppSettingsProtector"/> over a key ring that lives only as long as the protector.
/// </summary>
public static class TestAppSettingsProtector
{
    /// <summary>
    /// A protector with a new key ring; only values it protected itself can be unprotected with it.
    /// </summary>
    public static AppSettingsProtector Create() => new(new EphemeralDataProtectionProvider());
}
