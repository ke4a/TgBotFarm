using BotFarm.Core.Models;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// Reads, saves and resets the settings that administrators manage from the dashboard. Only authenticated dashboard
/// administrators reach it; it records the user name it is given.
/// </summary>
public interface IAppSettingsService
{
    /// <summary>
    /// Whether saved settings have been read since startup. Until then the defaults are in effect.
    /// </summary>
    bool IsLoaded { get; }

    /// <summary>
    /// The group's saved settings, where a <see langword="null"/> field uses its default, with the last save and its
    /// version (0 when none is saved). An SFTP document has no protected values; its <c>Has*</c> properties tell
    /// which secrets are stored.
    /// </summary>
    AppSettingsDocument GetSettings(AppSettingsGroup group);

    /// <summary>
    /// Whether the group's saved settings were invalid or unreadable, so the defaults apply.
    /// </summary>
    bool IsInvalid(AppSettingsGroup group);

    /// <summary>
    /// Validates <paramref name="settings"/>, stores it as its group's saved settings when the group is still at
    /// <see cref="AppSettingsDocument.Version"/>, and puts it in effect.
    /// </summary>
    /// <param name="settings">The whole document to save; a <see langword="null"/> field is not saved.</param>
    /// <param name="userName">User name of the administrator making the change.</param>
    /// <param name="secrets">What to do with each SFTP secret; ignored for the other groups.</param>
    /// <returns>
    /// <see cref="AppSettingsSaveResult.Saved"/> when stored or when nothing changed,
    /// <see cref="AppSettingsSaveResult.Invalid"/> naming each invalid setting,
    /// <see cref="AppSettingsSaveResult.Conflict"/> when the group changed since it was read,
    /// <see cref="AppSettingsSaveResult.NotLoaded"/> when saved settings have not been read yet, or
    /// <see cref="AppSettingsSaveResult.Failed"/> when the store could not be written. Nothing is thrown for these.
    /// </returns>
    Task<AppSettingsSaveResult> SaveAsync(
        AppSettingsDocument settings,
        string userName,
        SftpSecretChanges? secrets = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the group's saved settings when the group is still at <paramref name="expectedVersion"/>, so every
    /// setting uses its default. Also replaces settings that were invalid or unreadable.
    /// </summary>
    /// <param name="group">The group to reset.</param>
    /// <param name="expectedVersion">The version the administrator read, or 0 when none was saved.</param>
    /// <param name="userName">User name of the administrator making the change.</param>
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
