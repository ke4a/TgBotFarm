using System.Reflection;
using System.Text;
using Microsoft.Extensions.Logging;

namespace BotFarm.Core.Models;

/// <summary>
/// A group of settings that administrators edit together and that is stored as one document.
/// </summary>
public enum AppSettingsGroup
{
    /// <summary>Nightly backup schedule and backup retention.</summary>
    Backups,

    /// <summary>The SFTP server that holds backup copies.</summary>
    Sftp,

    /// <summary>Memory threshold and restart interval.</summary>
    App,

    /// <summary>Minimum log level.</summary>
    Logging
}

/// <summary>
/// Stored settings of one <see cref="AppSettingsGroup"/>. Every settings field is optional: a field that is
/// <see langword="null"/> has no saved value, so its default applies.
/// </summary>
public abstract record AppSettingsDocument
{
    private protected AppSettingsDocument()
    {
    }

    /// <summary>The group these settings belong to.</summary>
    public abstract AppSettingsGroup Group { get; }

    /// <summary>
    /// A document of <paramref name="group"/> that saves no setting.
    /// </summary>
    internal static AppSettingsDocument Empty(AppSettingsGroup group) => group switch
    {
        AppSettingsGroup.Backups => new BackupSettingsDocument(),
        AppSettingsGroup.Sftp => new SftpSettingsDocument(),
        AppSettingsGroup.App => new AppGroupSettingsDocument(),
        AppSettingsGroup.Logging => new LoggingSettingsDocument(),
        _ => throw new ArgumentOutOfRangeException(nameof(group), group, "The settings group is not known.")
    };

    /// <summary>
    /// Whether <paramref name="other"/> saves the same settings, whatever its version and last save.
    /// </summary>
    internal bool HasSameSettingsAs(AppSettingsDocument other) =>
        this with { Version = other.Version, UpdatedAtUtc = other.UpdatedAtUtc, UpdatedBy = other.UpdatedBy } == other;

    /// <summary>
    /// The names of the group's settings whose values differ from those of <paramref name="other"/>, a document of the
    /// same group. Protected secrets are left out.
    /// </summary>
    internal IEnumerable<string> NamesOfSettingsDifferingFrom(AppSettingsDocument other) =>
        GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(property => property.CanWrite && !property.Name.StartsWith("Protected", StringComparison.Ordinal))
            .Where(property => !Equals(property.GetValue(this), property.GetValue(other)))
            .Select(property => property.Name);

    /// <summary>Rises by one with every save and reset, which shows whether settings read earlier are still current.</summary>
    public long Version { get; init; }

    /// <summary>Time of the last accepted save.</summary>
    public DateTime UpdatedAtUtc { get; init; }

    /// <summary>User name of the administrator who made the last accepted save.</summary>
    public string UpdatedBy { get; init; } = string.Empty;
}

/// <summary>
/// Stored backup schedule and retention settings.
/// </summary>
public sealed record BackupSettingsDocument : AppSettingsDocument
{
    /// <inheritdoc />
    public override AppSettingsGroup Group => AppSettingsGroup.Backups;

    /// <summary>Whether the nightly backup runs.</summary>
    public bool? NightlyBackupEnabled { get; init; }

    /// <summary>The time of day the nightly backup runs, as 24-hour <c>HH:mm</c>.</summary>
    public string? BackupTime { get; init; }

    /// <summary>The IANA ID of the time zone <see cref="BackupTime"/> is read in.</summary>
    public string? TimeZone { get; init; }

    /// <summary>Archives kept per bot on the server.</summary>
    public int? KeepOnServer { get; init; }

    /// <summary>Copies kept per bot on the SFTP server.</summary>
    public int? KeepRemote { get; init; }
}

/// <summary>
/// Stored settings of the SFTP server that holds backup copies. Secrets are kept only in protected form.
/// </summary>
public sealed record SftpSettingsDocument : AppSettingsDocument
{
    /// <inheritdoc />
    public override AppSettingsGroup Group => AppSettingsGroup.Sftp;

    /// <summary>Host name or address of the SFTP server.</summary>
    public string? Host { get; init; }

    /// <summary>SSH port of the SFTP server.</summary>
    public int? Port { get; init; }

    /// <summary>User name to sign in with.</summary>
    public string? UserName { get; init; }

    /// <summary>Folder that holds the copies.</summary>
    public string? RemoteFolder { get; init; }

    /// <summary>The server's host key fingerprint, the <c>SHA256:...</c> value.</summary>
    public string? HostKeyFingerprint { get; init; }

    /// <summary>The password protected for this use, or <see langword="null"/> when none is stored.</summary>
    public string? ProtectedPassword { get; init; }

    /// <summary>The private key text protected for this use, or <see langword="null"/> when none is stored.</summary>
    public string? ProtectedPrivateKey { get; init; }

    /// <summary>The private key passphrase protected for this use, or <see langword="null"/> when none is stored.</summary>
    public string? ProtectedPrivateKeyPassphrase { get; init; }

    /// <summary>Whether a password is stored.</summary>
    public bool HasPassword => ProtectedPassword is not null;

    /// <summary>Whether a private key is stored.</summary>
    public bool HasPrivateKey => ProtectedPrivateKey is not null;

    /// <summary>Whether a private key passphrase is stored.</summary>
    public bool HasPrivateKeyPassphrase => ProtectedPrivateKeyPassphrase is not null;

    /// <summary>
    /// This document with each stored secret replaced by an empty string, so the dashboard learns only whether one is
    /// stored.
    /// </summary>
    internal SftpSettingsDocument WithoutSecrets() => this with
    {
        ProtectedPassword = HasPassword ? string.Empty : null,
        ProtectedPrivateKey = HasPrivateKey ? string.Empty : null,
        ProtectedPrivateKeyPassphrase = HasPrivateKeyPassphrase ? string.Empty : null
    };

    // The generated ToString prints the settings and only whether each secret is stored, so no protected value reaches
    // a log or a message.
    protected override bool PrintMembers(StringBuilder builder)
    {
        base.PrintMembers(builder);
        builder.Append(", Host = ").Append(Host)
            .Append(", Port = ").Append(Port)
            .Append(", UserName = ").Append(UserName)
            .Append(", RemoteFolder = ").Append(RemoteFolder)
            .Append(", HostKeyFingerprint = ").Append(HostKeyFingerprint)
            .Append(", HasPassword = ").Append(HasPassword)
            .Append(", HasPrivateKey = ").Append(HasPrivateKey)
            .Append(", HasPrivateKeyPassphrase = ").Append(HasPrivateKeyPassphrase);
        return true;
    }
}

/// <summary>
/// Stored memory threshold and restart interval.
/// </summary>
public sealed record AppGroupSettingsDocument : AppSettingsDocument
{
    /// <inheritdoc />
    public override AppSettingsGroup Group => AppSettingsGroup.App;

    /// <summary>Working set, in megabytes, at which the memory health check fails.</summary>
    public long? MemoryThresholdMb { get; init; }

    /// <summary>Hours after which the app stops so a supervisor can restart it; 0 turns this off.</summary>
    public int? RestartEveryHours { get; init; }
}

/// <summary>
/// Stored log level.
/// </summary>
public sealed record LoggingSettingsDocument : AppSettingsDocument
{
    /// <inheritdoc />
    public override AppSettingsGroup Group => AppSettingsGroup.Logging;

    /// <summary>The levels <see cref="MinimumLevel"/> can name, from the most to the least detailed.</summary>
    public static IReadOnlyList<LogLevel> Levels { get; } =
        [LogLevel.Trace, LogLevel.Debug, LogLevel.Information, LogLevel.Warning, LogLevel.Error, LogLevel.Critical];

    /// <summary>The lowest level that is logged, such as <c>Information</c>.</summary>
    public string? MinimumLevel { get; init; }

    /// <summary>
    /// Finds the level in <see cref="Levels"/> that <paramref name="name"/> names, ignoring case.
    /// </summary>
    public static bool TryParseLevel(string? name, out LogLevel level)
    {
        foreach (var candidate in Levels)
        {
            if (string.Equals(candidate.ToString(), name, StringComparison.OrdinalIgnoreCase))
            {
                level = candidate;
                return true;
            }
        }

        level = default;
        return false;
    }
}
