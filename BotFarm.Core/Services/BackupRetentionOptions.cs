using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BotFarm.Core.Services;

/// <summary>
/// The <c>Backups</c> configuration section: how many backups are kept per bot on the server and on the SFTP server.
/// </summary>
/// <remarks>
/// Each value is a whole number from <see cref="MinimumKeep"/> to <see cref="MaximumKeep"/>; a missing or invalid
/// value is replaced with its default.
/// </remarks>
public sealed class BackupRetentionOptions
{
    /// <summary>Configuration section that holds the retention settings.</summary>
    public const string SectionName = "Backups";

    /// <summary>Archives kept per bot on the server when <see cref="KeepOnServer"/> is not set.</summary>
    public const int DefaultKeepOnServer = 7;

    /// <summary>Copies kept per bot on the SFTP server when <see cref="KeepRemote"/> is not set.</summary>
    public const int DefaultKeepRemote = 30;

    /// <summary>The smallest allowed value of either setting.</summary>
    public const int MinimumKeep = 1;

    /// <summary>The largest allowed value of either setting.</summary>
    public const int MaximumKeep = 365;

    /// <summary>Archives kept per bot on the server.</summary>
    public int KeepOnServer { get; set; } = DefaultKeepOnServer;

    /// <summary>Copies kept per bot on the SFTP server.</summary>
    public int KeepRemote { get; set; } = DefaultKeepRemote;
}

/// <summary>
/// Fills <see cref="BackupRetentionOptions"/> from the <c>Backups</c> configuration section.
/// </summary>
/// <remarks>
/// Each value is read as text, so a value that is not a number falls back to its default instead of failing the
/// options. A missing or empty value uses the default; any other value that is not a whole number from
/// <see cref="BackupRetentionOptions.MinimumKeep"/> to <see cref="BackupRetentionOptions.MaximumKeep"/> uses the
/// default and logs a warning naming the setting, the value, the range and the default. The settings are read on the
/// first <see cref="Configure"/> and reused afterwards, so each warning is logged once however many options instances
/// are built.
/// </remarks>
public sealed class BackupRetentionOptionsSetup : IConfigureOptions<BackupRetentionOptions>
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<BackupRetention> _logger;
    private readonly Lazy<(int KeepOnServer, int KeepRemote)> _values;

    public BackupRetentionOptionsSetup(IConfiguration configuration, ILogger<BackupRetention> logger)
    {
        _configuration = configuration;
        _logger = logger;
        _values = new Lazy<(int, int)>(ReadValues);
    }

    /// <inheritdoc />
    public void Configure(BackupRetentionOptions options)
    {
        (options.KeepOnServer, options.KeepRemote) = _values.Value;
    }

    private (int KeepOnServer, int KeepRemote) ReadValues()
    {
        var section = _configuration.GetSection(BackupRetentionOptions.SectionName);
        return (
            Read(section, nameof(BackupRetentionOptions.KeepOnServer), BackupRetentionOptions.DefaultKeepOnServer),
            Read(section, nameof(BackupRetentionOptions.KeepRemote), BackupRetentionOptions.DefaultKeepRemote));
    }

    private int Read(IConfigurationSection section, string setting, int defaultValue)
    {
        var value = section[setting];
        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultValue;
        }

        if (int.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
                CultureInfo.InvariantCulture, out var keep)
            && keep is >= BackupRetentionOptions.MinimumKeep and <= BackupRetentionOptions.MaximumKeep)
        {
            return keep;
        }

        _logger.LogWarning(
            "Setting '{Setting}' has invalid value '{Value}'. Use a whole number from {Minimum} to {Maximum}; using the default {Default}.",
            ConfigurationPath.Combine(BackupRetentionOptions.SectionName, setting),
            value,
            BackupRetentionOptions.MinimumKeep,
            BackupRetentionOptions.MaximumKeep,
            defaultValue);

        return defaultValue;
    }
}
