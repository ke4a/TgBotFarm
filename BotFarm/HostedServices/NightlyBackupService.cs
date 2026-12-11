using System.Globalization;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using Microsoft.Extensions.Options;

namespace BotFarm.HostedServices;

/// <summary>
/// Backs up every bot's database once a day at <see cref="ScheduledJobsOptions.BackupTime"/>, read in
/// <see cref="ScheduledJobsOptions.TimeZone"/>, while <see cref="ScheduledJobsOptions.NightlyBackupEnabled"/> is on.
/// </summary>
/// <remarks>
/// The next run is planned from the current options and replanned whenever they change, so a new time, time zone or
/// on/off switch applies without a restart, including settings that are loaded after the service started. A change
/// never cancels a backup that is running: the backup finishes and the next run is planned from the options as they
/// are then. While the nightly backup is off, the service waits only for the options to change.
/// </remarks>
public class NightlyBackupService : BackgroundService
{
    private readonly IBackupService _backupService;
    private readonly IEnumerable<IBotModule> _botModules;
    private readonly INotificationService _notificationService;
    private readonly IOptionsMonitor<ScheduledJobsOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NightlyBackupService> _logger;

    /// <summary>
    /// Creates the backup service, which reads the schedule from <paramref name="options"/> each time it plans a run.
    /// </summary>
    public NightlyBackupService(
        IBackupService backupService,
        IEnumerable<IBotModule> botModules,
        INotificationService notificationService,
        IOptionsMonitor<ScheduledJobsOptions> options,
        TimeProvider timeProvider,
        ILogger<NightlyBackupService> logger)
    {
        _backupService = backupService;
        _botModules = botModules;
        _notificationService = notificationService;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Waits for each scheduled time or a change of the options and backs up all bots at each scheduled time, until
    /// the application stops.
    /// </summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var offLogged = false;
            DateTimeOffset? loggedRun = null;
            while (true)
            {
                // Subscribe before reading, so a change made while the options are read is not missed.
                var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using var subscription = _options.OnChange((_, _) => changed.TrySetResult());
                var settings = _options.CurrentValue;

                if (!settings.NightlyBackupEnabled)
                {
                    if (!offLogged)
                    {
                        _logger.LogInformation("The nightly backup is off; no backup runs until it is turned on.");
                        offLogged = true;
                    }

                    loggedRun = null;

                    await changed.Task.WaitAsync(stoppingToken);
                    continue;
                }

                offLogged = false;

                var backupTime = TimeOnly.ParseExact(settings.BackupTime, BackupSchedule.TimeFormat, CultureInfo.InvariantCulture);
                var timeZone = TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZone);
                var now = _timeProvider.GetUtcNow();
                var nextRun = GetNextRun(now, backupTime, timeZone);

                // Options change for unrelated saves too, such as the restart interval; log only a new plan.
                if (nextRun != loggedRun)
                {
                    _logger.LogInformation(
                        "Next nightly backup is scheduled for {NextRun:yyyy-MM-dd HH:mm zzz} ({TimeZone}).",
                        TimeZoneInfo.ConvertTime(nextRun, timeZone),
                        timeZone.Id);
                    loggedRun = nextRun;
                }

                if (await WaitForRunAsync(nextRun - now, changed.Task, stoppingToken))
                {
                    await BackupAllBotsAsync(stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// Waits for <paramref name="delay"/> or until <paramref name="changed"/> completes, whichever comes first.
    /// </summary>
    /// <returns><see langword="true"/> when the delay elapsed; <see langword="false"/> when the options changed.</returns>
    private async Task<bool> WaitForRunAsync(TimeSpan delay, Task changed, CancellationToken stoppingToken)
    {
        using var delayCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var elapsed = Task.Delay(delay, _timeProvider, delayCancellation.Token);
        if (await Task.WhenAny(elapsed, changed) == elapsed)
        {
            await elapsed;
            return true;
        }

        await delayCancellation.CancelAsync();
        try
        {
            await elapsed;
        }
        catch (OperationCanceledException)
        {
            stoppingToken.ThrowIfCancellationRequested();
        }

        return false;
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
