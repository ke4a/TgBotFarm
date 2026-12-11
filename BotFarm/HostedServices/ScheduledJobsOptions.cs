using BotFarm.Core.Models;
using BotFarm.Core.Services;
using Microsoft.Extensions.Options;

namespace BotFarm.HostedServices;

/// <summary>
/// When the nightly backup runs and how often the app stops itself.
/// </summary>
/// <remarks>
/// The fields come from the backup and app settings saved on the dashboard.
/// </remarks>
public sealed class ScheduledJobsOptions
{
    /// <summary>Whether the nightly backup runs.</summary>
    public bool NightlyBackupEnabled { get; set; } = AppSettingsDefaults.NightlyBackupEnabled;

    /// <summary>
    /// The time of day the nightly backup runs, in <see cref="BackupSchedule.TimeFormat"/> and read in
    /// <see cref="TimeZone"/>.
    /// </summary>
    public string BackupTime { get; set; } = AppSettingsDefaults.BackupTime;

    /// <summary>The IANA ID of the time zone <see cref="BackupTime"/> is read in.</summary>
    public string TimeZone { get; set; } = AppSettingsDefaults.TimeZone;

    /// <summary>
    /// The number of hours after which the app stops, so an external supervisor can restart it; zero turns this off.
    /// </summary>
    public int ShutdownEveryHours { get; set; } = AppSettingsDefaults.RestartEveryHours;
}

/// <summary>
/// Fills <see cref="ScheduledJobsOptions"/> from the backup and app settings the <see cref="AppSettingsProvider"/>
/// holds.
/// </summary>
internal sealed class ScheduledJobsOptionsSetup : IConfigureOptions<ScheduledJobsOptions>
{
    private readonly AppSettingsProvider _provider;

    public ScheduledJobsOptionsSetup(AppSettingsProvider provider)
    {
        _provider = provider;
    }

    public void Configure(ScheduledJobsOptions options)
    {
        var backups = (BackupSettingsDocument)_provider.GetSettings(AppSettingsGroup.Backups);
        options.NightlyBackupEnabled = backups.NightlyBackupEnabled ?? AppSettingsDefaults.NightlyBackupEnabled;
        options.BackupTime = backups.BackupTime ?? AppSettingsDefaults.BackupTime;
        options.TimeZone = backups.TimeZone ?? AppSettingsDefaults.TimeZone;
        var app = (AppGroupSettingsDocument)_provider.GetSettings(AppSettingsGroup.App);
        options.ShutdownEveryHours = app.RestartEveryHours ?? AppSettingsDefaults.RestartEveryHours;
    }
}
