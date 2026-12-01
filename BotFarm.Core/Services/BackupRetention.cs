using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace BotFarm.Core.Services;

/// <summary>
/// How many backups are kept per bot on the server and in cloud storage, from the <c>Backups</c> configuration
/// section.
/// </summary>
/// <remarks>
/// Both values are read once, when the instance is created. Each must be a whole number from
/// <see cref="MinimumKeep"/> to <see cref="MaximumKeep"/>. A missing or empty value uses the default; any other value
/// outside that rule uses the default and logs one warning naming the setting, the value, the range and the default.
/// </remarks>
public sealed class BackupRetention
{
    /// <summary>Configuration section that holds the retention settings.</summary>
    public const string SectionName = "Backups";

    /// <summary>Setting for the number of archives kept per bot on the server.</summary>
    public const string KeepOnServerKey = SectionName + ":KeepOnServer";

    /// <summary>Setting for the number of copies kept per bot in cloud storage.</summary>
    public const string KeepInCloudKey = SectionName + ":KeepRemote";

    /// <summary>Archives kept per bot on the server when <see cref="KeepOnServerKey"/> is not set.</summary>
    public const int DefaultKeepOnServer = 7;

    /// <summary>Copies kept per bot in cloud storage when <see cref="KeepInCloudKey"/> is not set.</summary>
    public const int DefaultKeepInCloud = 30;

    /// <summary>The smallest allowed value of either setting.</summary>
    public const int MinimumKeep = 1;

    /// <summary>The largest allowed value of either setting.</summary>
    public const int MaximumKeep = 365;

    /// <summary>
    /// Reads both settings from <paramref name="configuration"/>, logging a warning for each invalid one.
    /// </summary>
    public BackupRetention(IConfiguration configuration, ILogger<BackupRetention> logger)
    {
        KeepOnServer = Read(configuration, logger, KeepOnServerKey, DefaultKeepOnServer);
        KeepInCloud = Read(configuration, logger, KeepInCloudKey, DefaultKeepInCloud);
    }

    /// <summary>Archives kept per bot on the server.</summary>
    public int KeepOnServer { get; }

    /// <summary>Copies kept per bot in cloud storage.</summary>
    public int KeepInCloud { get; }

    private static int Read(IConfiguration configuration, ILogger logger, string key, int defaultValue)
    {
        var value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultValue;
        }

        if (int.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
                CultureInfo.InvariantCulture, out var keep)
            && keep is >= MinimumKeep and <= MaximumKeep)
        {
            return keep;
        }

        logger.LogWarning(
            "Setting '{Setting}' has invalid value '{Value}'. Use a whole number from {Minimum} to {Maximum}; using the default {Default}.",
            key,
            value,
            MinimumKeep,
            MaximumKeep,
            defaultValue);

        return defaultValue;
    }
}
