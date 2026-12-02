using Microsoft.Extensions.Options;

namespace BotFarm.HostedServices;

/// <summary>
/// Stops the application after <see cref="ScheduledJobsOptions.ShutdownEveryHours"/> hours, so an external supervisor
/// can restart it. Does nothing when the setting is zero or less.
/// </summary>
public class PeriodicShutdownService : BackgroundService
{
    private readonly IHostApplicationLifetime _appLifetime;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PeriodicShutdownService> _logger;
    private readonly int _shutdownEveryHours;

    /// <summary>
    /// Creates the shutdown service with the shutdown interval from <paramref name="options"/>.
    /// </summary>
    public PeriodicShutdownService(
        IHostApplicationLifetime appLifetime,
        IOptions<ScheduledJobsOptions> options,
        TimeProvider timeProvider,
        ILogger<PeriodicShutdownService> logger)
    {
        _appLifetime = appLifetime;
        _timeProvider = timeProvider;
        _logger = logger;
        _shutdownEveryHours = options.Value.ShutdownEveryHours;
    }

    /// <summary>
    /// Waits for the configured interval and then asks the application to stop.
    /// </summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_shutdownEveryHours <= 0)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromHours(_shutdownEveryHours), _timeProvider);
        try
        {
            if (await timer.WaitForNextTickAsync(stoppingToken))
            {
                _logger.LogWarning("Scheduled shutdown.");
                _appLifetime.StopApplication();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
