using Microsoft.Extensions.Options;

namespace BotFarm.Core.Services;

/// <summary>
/// How many backups are kept per bot on the server and in remote storage, from <see cref="BackupRetentionOptions"/>.
/// </summary>
/// <remarks>
/// Both values are read from <see cref="IOptionsMonitor{TOptions}.CurrentValue"/> on each access, so they follow the
/// retention counts saved on the dashboard.
/// </remarks>
public sealed class BackupRetention
{
    private readonly IOptionsMonitor<BackupRetentionOptions> _options;

    /// <summary>
    /// Reads both values from <paramref name="options"/> whenever they are asked for.
    /// </summary>
    public BackupRetention(IOptionsMonitor<BackupRetentionOptions> options)
    {
        _options = options;
    }

    /// <summary>Archives kept per bot on the server.</summary>
    public int KeepOnServer => _options.CurrentValue.KeepOnServer;

    /// <summary>Copies kept per bot in remote storage.</summary>
    public int KeepRemote => _options.CurrentValue.KeepRemote;
}
