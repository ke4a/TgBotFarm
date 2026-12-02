using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Extensions.Options;

namespace BotFarm.HostedServices;

/// <summary>
/// The <c>ScheduledJobs</c> configuration section: when the nightly backup runs and how often the app stops itself.
/// </summary>
public sealed class ScheduledJobsOptions
{
    /// <summary>Configuration section that holds the scheduled job settings.</summary>
    public const string SectionName = "ScheduledJobs";

    /// <summary>The format of <see cref="BackupTime"/>: 24-hour hours and minutes.</summary>
    internal const string BackupTimeFormat = "HH:mm";

    private const string DefaultBackupTime = "05:00";
    private const string DefaultTimeZone = "UTC";

    /// <summary>
    /// The time of day the nightly backup runs, in <see cref="BackupTimeFormat"/> and read in <see cref="TimeZone"/>;
    /// 05:00 when not set.
    /// </summary>
    public string BackupTime { get; set => field = value ?? DefaultBackupTime; } = DefaultBackupTime;

    /// <summary>The IANA ID of the time zone <see cref="BackupTime"/> is read in; UTC when not set.</summary>
    public string TimeZone { get; set => field = value ?? DefaultTimeZone; } = DefaultTimeZone;

    /// <summary>
    /// The number of hours after which the app stops, so an external supervisor can restart it; zero or less turns
    /// this off.
    /// </summary>
    public int ShutdownEveryHours { get; set; }

    /// <summary>Reads <see cref="BackupTime"/>.</summary>
    /// <returns>Whether it is a valid time in <see cref="BackupTimeFormat"/>.</returns>
    internal bool TryGetBackupTime(out TimeOnly time) =>
        TimeOnly.TryParseExact(BackupTime, BackupTimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    /// <summary>Finds the time zone named by <see cref="TimeZone"/>.</summary>
    /// <returns>Whether this system knows the time zone.</returns>
    internal bool TryGetTimeZone([NotNullWhen(true)] out TimeZoneInfo? timeZone) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out timeZone);
}

/// <summary>
/// Checks <see cref="ScheduledJobsOptions"/> so that an invalid backup time or time zone stops the app at startup with
/// a message naming the setting and its value.
/// </summary>
internal sealed class ScheduledJobsOptionsValidator : IValidateOptions<ScheduledJobsOptions>
{
    public ValidateOptionsResult Validate(string? name, ScheduledJobsOptions options)
    {
        var failures = new List<string>();

        if (!options.TryGetBackupTime(out _))
        {
            failures.Add(
                $"Setting '{ScheduledJobsOptions.SectionName}:{nameof(ScheduledJobsOptions.BackupTime)}' has invalid value '{options.BackupTime}'. Use 24-hour HH:mm format, for example 05:00.");
        }

        if (!options.TryGetTimeZone(out _))
        {
            failures.Add(
                $"Setting '{ScheduledJobsOptions.SectionName}:{nameof(ScheduledJobsOptions.TimeZone)}' has invalid value '{options.TimeZone}'. Use an IANA time zone ID, for example Europe/Berlin or UTC.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
