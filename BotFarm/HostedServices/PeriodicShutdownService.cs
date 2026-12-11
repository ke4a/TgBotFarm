using Microsoft.Extensions.Options;

namespace BotFarm.HostedServices;

/// <summary>
/// Stops the application after <see cref="ScheduledJobsOptions.ShutdownEveryHours"/> hours, so an external supervisor
/// can restart it. Does nothing while the setting is zero.
/// </summary>
/// <remarks>
/// A new interval counts from the moment the options change, so shortening it never stops the application at once.
/// A change that leaves the interval as it is does not restart the count.
/// </remarks>
public class PeriodicShutdownService : BackgroundService
{
    private readonly IHostApplicationLifetime _appLifetime;
    private readonly IOptionsMonitor<ScheduledJobsOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PeriodicShutdownService> _logger;

    /// <summary>
    /// Creates the shutdown service, which reads the interval from <paramref name="options"/> and follows its changes.
    /// </summary>
    public PeriodicShutdownService(
        IHostApplicationLifetime appLifetime,
        IOptionsMonitor<ScheduledJobsOptions> options,
        TimeProvider timeProvider,
        ILogger<PeriodicShutdownService> logger)
    {
        _appLifetime = appLifetime;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Waits for the interval to pass, or for the options to change, and asks the application to stop once it has
    /// passed.
    /// </summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var hours = 0;
        var countedFrom = _timeProvider.GetUtcNow();
        try
        {
            while (true)
            {
                // Subscribe before reading, so a change made while the options are read is not missed.
                var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using var subscription = _options.OnChange((_, _) => changed.TrySetResult());
                var current = _options.CurrentValue.ShutdownEveryHours;
                if (current != hours)
                {
                    hours = current;
                    countedFrom = _timeProvider.GetUtcNow();
                }

                if (hours <= 0)
                {
                    await changed.Task.WaitAsync(stoppingToken);
                    continue;
                }

                var remaining = countedFrom + TimeSpan.FromHours(hours) - _timeProvider.GetUtcNow();
                try
                {
                    await changed.Task.WaitAsync(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero, _timeProvider, stoppingToken);
                }
                catch (TimeoutException)
                {
                    _logger.LogWarning("Scheduled shutdown.");
                    _appLifetime.StopApplication();
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
