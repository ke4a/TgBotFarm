using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Reads, saves and resets the settings that administrators manage from the dashboard. Callers must already have
/// authenticated the administrator.
/// </summary>
public interface IAppSettingsService
{
    /// <summary>
    /// Whether saved settings have been read since startup. Until then the defaults are in effect.
    /// </summary>
    bool IsLoaded { get; }

    /// <summary>
    /// The group's saved settings, where a <see langword="null"/> field uses its default. Secrets are never included:
    /// an SFTP document's <c>Has*</c> properties only tell which are stored.
    /// </summary>
    AppSettingsDocument GetSettings(AppSettingsGroup group);

    /// <summary>
    /// Whether the group's saved settings were invalid, so the defaults apply.
    /// </summary>
    bool IsInvalid(AppSettingsGroup group);

    /// <summary>
    /// Validates <paramref name="settings"/>, stores it as its group's saved settings when the group is still at
    /// <see cref="AppSettingsDocument.Version"/>, and puts it in effect.
    /// </summary>
    /// <param name="secrets">What to do with each SFTP secret; ignored for the other groups.</param>
    /// <returns>
    /// The outcome. Failures are reported as results, not thrown; only <see cref="AppSettingsSaveResult.Saved"/>
    /// changes the settings.
    /// </returns>
    Task<AppSettingsSaveResult> SaveAsync(
        AppSettingsDocument settings,
        string userName,
        SftpSecretChanges? secrets = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the group's saved settings when the group is still at <paramref name="expectedVersion"/>, so every
    /// setting uses its default. Also replaces settings that were invalid.
    /// </summary>
    /// <param name="expectedVersion">The version the administrator read from <see cref="GetSettings"/>.</param>
    /// <returns>
    /// <see cref="AppSettingsSaveResult.Saved"/> with the empty settings, or one of the other results of
    /// <see cref="SaveAsync"/>.
    /// </returns>
    Task<AppSettingsSaveResult> ResetAsync(
        AppSettingsGroup group,
        long expectedVersion,
        string userName,
        CancellationToken cancellationToken = default);
}
