namespace BotFarm.Core.Models;

/// <summary>
/// One setting that a change could not save.
/// </summary>
/// <param name="Field">
/// The name of the property of the rejected setting on the settings document, or <c>Password</c>, <c>PrivateKey</c> or
/// <c>PrivateKeyPassphrase</c> for an SFTP secret.
/// </param>
/// <param name="Message">What is wrong and which values are allowed. It never contains a secret.</param>
public sealed record AppSettingsFieldFailure(string Field, string Message);

/// <summary>
/// Outcome of saving or resetting a settings group.
/// </summary>
public abstract record AppSettingsSaveResult
{
    private AppSettingsSaveResult()
    {
    }

    /// <summary>
    /// The settings were stored and are in effect.
    /// </summary>
    /// <param name="Settings">The settings now saved, without protected values.</param>
    public sealed record Saved(AppSettingsDocument Settings) : AppSettingsSaveResult;

    /// <summary>
    /// The settings were not stored; one failure is listed per invalid setting.
    /// </summary>
    /// <param name="Failures">One failure per invalid setting.</param>
    public sealed record Invalid(IReadOnlyList<AppSettingsFieldFailure> Failures) : AppSettingsSaveResult;

    /// <summary>
    /// The settings changed since the administrator loaded them; nothing was stored.
    /// </summary>
    /// <param name="Settings">The settings saved now, without protected values.</param>
    public sealed record Conflict(AppSettingsDocument Settings) : AppSettingsSaveResult;

    /// <summary>
    /// Saved settings have not been read yet; nothing was stored.
    /// </summary>
    public sealed record NotLoaded : AppSettingsSaveResult;

    /// <summary>
    /// The settings could not be written; nothing was stored.
    /// </summary>
    /// <param name="Message">A description of the problem. It never contains a secret.</param>
    public sealed record Failed(string Message) : AppSettingsSaveResult;
}
