using BotFarm.Core.Services;

namespace BotFarm.HostedServices;

/// <summary>
/// Loads the app settings that administrators saved from the dashboard as soon as the host starts.
/// </summary>
/// <remarks>
/// The host does not wait for the load: readers start on the defaults and read their options again once the saved
/// settings are in effect. A failed load is retried with a delay that doubles up to <see cref="MaximumRetryDelay"/>.
/// </remarks>
public class AppSettingsStartupService : BackgroundService
{
    /// <summary>The wait before the first retry.</summary>
    public static readonly TimeSpan InitialRetryDelay = TimeSpan.FromSeconds(5);

    /// <summary>The longest wait between two retries.</summary>
    public static readonly TimeSpan MaximumRetryDelay = TimeSpan.FromMinutes(5);

    private readonly AppSettingsProvider _provider;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AppSettingsStartupService> _logger;

    public AppSettingsStartupService(
        AppSettingsProvider provider,
        TimeProvider timeProvider,
        ILogger<AppSettingsStartupService> logger)
    {
        _provider = provider;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var delay = InitialRetryDelay;
            while (!await _provider.LoadAsync(stoppingToken))
            {
                _logger.LogInformation("Reading the saved app settings again in {Delay}.", delay);
                await Task.Delay(delay, _timeProvider, stoppingToken);
                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaximumRetryDelay.Ticks));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
