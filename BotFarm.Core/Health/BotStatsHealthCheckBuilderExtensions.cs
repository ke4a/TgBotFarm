using BotFarm.Core.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BotFarm.Core.Health;

/// <summary>
/// Registration helpers for bot statistics health checks.
/// </summary>
public static class BotStatsHealthCheckBuilderExtensions
{
    /// <summary>
    /// Adds a health check named <c>{botName}Stats</c> and tagged with <paramref name="botName"/> that reports the
    /// chat count of the bot's <see cref="IDatabaseService"/>, registered keyed by <paramref name="botName"/>.
    /// </summary>
    /// <param name="builder">The health-check builder.</param>
    /// <param name="botName">The bot name used for the service key, the check name, tag, and description.</param>
    /// <returns>The health-check builder.</returns>
    public static IHealthChecksBuilder AddBotStatsHealthCheck(this IHealthChecksBuilder builder, string botName)
    {
        builder.Add(new HealthCheckRegistration(
            $"{botName}Stats",
            serviceProvider => new BotStatsHealthCheck(
                serviceProvider.GetRequiredKeyedService<IDatabaseService>(botName),
                botName),
            HealthStatus.Unhealthy,
            [botName]));

        return builder;
    }
}
