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
    /// <param name="document">The settings to check.</param>
    /// <param name="plainSecrets">
    /// The plain SFTP secrets that go with <paramref name="document"/>, for rules that need their values;
    /// <see cref="SftpSecrets.None"/> when none are stored.
    /// </param>
    /// <returns>
    /// One failure per invalid setting, whose message states the allowed values and never contains a secret; empty
    /// when every saved setting is valid.
    /// </returns>
    IReadOnlyList<AppSettingsFieldFailure> Validate(AppSettingsDocument document, SftpSecrets plainSecrets);
}
