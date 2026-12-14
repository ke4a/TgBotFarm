using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BotFarm.Core.Abstractions;

/// <summary>
/// A bot's entry point into the host: registers the bot's services and tells the host where its pages live. Each bot
/// project has exactly one, declared with <c>[assembly: BotModule(typeof(...))]</c>.
/// </summary>
/// <remarks>
/// Implementations need a public parameterless constructor.
/// </remarks>
public interface IBotModule
{
    /// <summary>
    /// The bot's unique name: the key of its stored settings, routes and keyed services.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Registers the bot's services and keyed registrations.
    /// </summary>
    void AddServices(IServiceCollection services, IConfiguration configuration);

    /// <summary>
    /// Adds the bot's own health checks to the shared health-check pipeline. Adds nothing by default.
    /// </summary>
    void AddHealthChecks(IHealthChecksBuilder healthChecks)
    {
    }

    /// <summary>
    /// The assembly holding the bot's routable pages and components. Defaults to the module's own assembly.
    /// </summary>
    Assembly ComponentsAssembly => GetType().Assembly;
}
