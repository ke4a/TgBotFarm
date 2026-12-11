namespace BotFarm.Core.Services;

/// <summary>
/// How many backups are kept per bot on the server and on the SFTP server, from the backup settings saved on the
/// dashboard.
/// </summary>
/// <remarks>
/// Each value is a whole number from <see cref="MinimumKeep"/> to <see cref="MaximumKeep"/>.
/// </remarks>
public sealed class BackupRetentionOptions
{
    /// <summary>The smallest allowed value of either setting.</summary>
    public const int MinimumKeep = 1;

    /// <summary>The largest allowed value of either setting.</summary>
    public const int MaximumKeep = 365;

    /// <summary>Archives kept per bot on the server.</summary>
    public int KeepOnServer { get; set; } = AppSettingsDefaults.KeepOnServer;

    /// <summary>Copies kept per bot on the SFTP server.</summary>
    public int KeepRemote { get; set; } = AppSettingsDefaults.KeepRemote;
}
