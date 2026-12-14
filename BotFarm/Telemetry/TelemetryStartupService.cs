using BotFarm.Core.Abstractions;
using BotFarm.Core.Telemetry;

namespace BotFarm.Telemetry;

/// <summary>
/// Starts every registered bot's counts at zero when the app starts, so an idle bot reports zero rather than no data
/// and the first update is counted. Also creates the <see cref="AppMemoryMetrics"/> gauges.
/// </summary>
/// <remarks>
/// Must be registered after the OpenTelemetry services, whose hosted service starts the meter provider, so the zeros
/// are recorded while the provider listens.
/// </remarks>
internal sealed class TelemetryStartupService : IHostedService
{
    private readonly IEnumerable<IBotModule> _botModules;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly UpdateMetrics _metrics;
    private readonly BotEventMetrics _eventMetrics;
    private readonly ILogger<TelemetryStartupService> _logger;

    /// <param name="memoryMetrics">Not used further: taking the gauges creates them with this service, so they exist
    /// once the host has started.</param>
    public TelemetryStartupService(
        IEnumerable<IBotModule> botModules,
        IServiceScopeFactory scopeFactory,
        UpdateMetrics metrics,
        BotEventMetrics eventMetrics,
        AppMemoryMetrics memoryMetrics,
        ILogger<TelemetryStartupService> logger)
    {
        _botModules = botModules;
        _scopeFactory = scopeFactory;
        _metrics = metrics;
        _eventMetrics = eventMetrics;
        _logger = logger;
    }

    /// <summary>
    /// Records the zeros of every registered bot.
    /// </summary>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var botModule in _botModules)
        {
            _eventMetrics.RecordZeros(botModule.Name);

            IReadOnlyCollection<string> commandKeys;
            try
            {
                using var scope = _scopeFactory.CreateScope();
                commandKeys = scope.ServiceProvider.GetRequiredKeyedService<IUpdateService>(botModule.Name).CommandKeys;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Could not read the commands of bot {BotName}; its metrics start when it first handles an update.",
                    botModule.Name);
                continue;
            }

            _metrics.RecordZeros(botModule.Name, commandKeys);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
