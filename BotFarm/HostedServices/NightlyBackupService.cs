using System.Globalization;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using Microsoft.Extensions.Options;

namespace BotFarm.HostedServices;

/// <summary>
/// Backs up every bot's database once a day at <see cref="ScheduledJobsOptions.BackupTime"/>, read in
/// <see cref="ScheduledJobsOptions.TimeZone"/>.
/// </summary>
public class NightlyBackupService : BackgroundService
{
    private readonly IBackupService _backupService;
    private readonly IEnumerable<IBotModule> _botModules;
    private readonly INotificationService _notificationService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NightlyBackupService> _logger;
    private readonly TimeOnly _backupTime;
    private readonly TimeZoneInfo _timeZone;

    /// <summary>
    /// Creates the backup service with the backup time and time zone from <paramref name="options"/>.
    /// </summary>
    /// <param name="retention">
    /// Taken so the retention settings are read, and any invalid one reported, when the service starts.
    /// </param>
    /// <exception cref="OptionsValidationException">The backup time or time zone setting is not valid.</exception>
    public NightlyBackupService(
        IBackupService backupService,
        IEnumerable<IBotModule> botModules,
        INotificationService notificationService,
        IOptions<ScheduledJobsOptions> options,
        TimeProvider timeProvider,
        ILogger<NightlyBackupService> logger,
        BackupRetention retention)
    {
        _backupService = backupService;
        _botModules = botModules;
        _notificationService = notificationService;
        _timeProvider = timeProvider;
        _logger = logger;

        var settings = options.Value;
        _backupTime = TimeOnly.ParseExact(settings.BackupTime, ScheduledJobsOptions.BackupTimeFormat, CultureInfo.InvariantCulture);
        _timeZone = TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZone);
    }

    /// <summary>
    /// Waits for each scheduled time and backs up all bots, until the application stops.
    /// </summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                var now = _timeProvider.GetUtcNow();
                var nextRun = GetNextRun(now, _backupTime, _timeZone);
                _logger.LogInformation(
                    "Next nightly backup is scheduled for {NextRun:yyyy-MM-dd HH:mm zzz} ({TimeZone}).",
                    TimeZoneInfo.ConvertTime(nextRun, _timeZone),
                    _timeZone.Id);

                await Task.Delay(nextRun - now, _timeProvider, stoppingToken);
                await BackupAllBotsAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// Finds the first moment after <paramref name="utcNow"/> when the clock in <paramref name="timeZone"/>
    /// shows <paramref name="time"/>.
    /// </summary>
    /// <remarks>
    /// On the day clocks move forward, a time that does not exist runs right after the jump, shifted
    /// forward by the length of the jump. On the day clocks move back, a time that occurs twice runs only
    /// at its first occurrence.
    /// </remarks>
    internal static DateTimeOffset GetNextRun(DateTimeOffset utcNow, TimeOnly time, TimeZoneInfo timeZone)
    {
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, timeZone).DateTime);
        while (true)
        {
            var local = date.ToDateTime(time, DateTimeKind.Unspecified);
            TimeSpan offset;
            if (timeZone.IsInvalidTime(local))
            {
                // Read the time with the offset in effect before the clocks jumped.
                offset = timeZone.GetUtcOffset(local.AddDays(-1));
            }
            else if (timeZone.IsAmbiguousTime(local))
            {
                // The larger offset belongs to the earlier of the two moments.
                offset = timeZone.GetAmbiguousTimeOffsets(local).Max();
            }
            else
            {
                offset = timeZone.GetUtcOffset(local);
            }

            var candidate = new DateTimeOffset(local, offset).ToUniversalTime();
            if (candidate > utcNow)
            {
                return candidate;
            }

            date = date.AddDays(1);
        }
    }

    private async Task BackupAllBotsAsync(CancellationToken stoppingToken)
    {
        foreach (var bot in _botModules)
        {
            stoppingToken.ThrowIfCancellationRequested();
            _logger.LogInformation("Scheduled database backup for bot {BotName}.", bot.Name);
            try
            {
                await _backupService.BackupDatabase(bot.Name, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (BackupException exception)
            {
                // The backup service sends its own alerts for the failures it reports.
                _logger.LogWarning(
                    exception,
                    "Scheduled database backup for bot {BotName} failed: {Reason}",
                    bot.Name,
                    exception.Reason.ToEnglishText());
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Scheduled database backup for bot {BotName} threw an exception.", bot.Name);
                await _notificationService.SendErrorNotification(
                    $"Scheduled database backup failed: {exception.Message}",
                    bot.Name);
            }
        }
    }
}
