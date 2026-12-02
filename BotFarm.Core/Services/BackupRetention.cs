using Microsoft.Extensions.Options;

namespace BotFarm.Core.Services;

/// <summary>
/// How many backups are kept per bot on the server and in remote storage, from <see cref="BackupRetentionOptions"/>.
/// </summary>
/// <remarks>
/// Both values are read once, when the instance is created, so any invalid setting is reported then.
/// </remarks>
public sealed class BackupRetention
{
    /// <summary>
    /// Reads both values from <paramref name="options"/>.
    /// </summary>
    public BackupRetention(IOptions<BackupRetentionOptions> options)
    {
        var values = options.Value;
        KeepOnServer = values.KeepOnServer;
        KeepRemote = values.KeepRemote;
    }

    /// <summary>Archives kept per bot on the server.</summary>
    public int KeepOnServer { get; }

    /// <summary>Copies kept per bot in remote storage.</summary>
    public int KeepRemote { get; }
}
