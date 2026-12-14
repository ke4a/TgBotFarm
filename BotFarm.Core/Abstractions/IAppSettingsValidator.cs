using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Checks saved app settings against the rules of each setting.
/// </summary>
public interface IAppSettingsValidator
{
    /// <summary>
    /// Checks every setting that <paramref name="document"/> saves; a setting without a saved value has nothing to
    /// check.
    /// </summary>
    /// <param name="plainSecrets">The plain SFTP secrets that go with <paramref name="document"/>;
    /// <see cref="SftpSecrets.None"/> when none are stored.</param>
    /// <returns>One failure per invalid setting; its message never contains a secret.</returns>
    IReadOnlyList<AppSettingsFieldFailure> Validate(AppSettingsDocument document, SftpSecrets plainSecrets);
}
