using BotFarm.Core.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using BotTemplate.Abstractions;
using BotTemplate.Services;

namespace BotTemplate.Extensions;

/// <summary>
/// Registers BotTemplate with dependency injection.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds BotTemplate services and keyed registrations.
    /// </summary>
    /// <remarks>
    /// Command and callback handlers are registered as keyed <see cref="ICommandHandler"/> and
    /// <see cref="ICallbackHandler"/> services under <see cref="Constants.Name"/>.
    /// A config button (an entry of the <c>/config</c> dialog) is an <see cref="IConfigButton"/> registered as a keyed
    /// <see cref="ICallbackHandler"/>; a button for an on/off chat setting is an <see cref="IConfigToggle"/>,
    /// registered the same way. See docs/creating-a-bot.md.
    /// </remarks>
    public static IServiceCollection AddBotTemplateServices(this IServiceCollection services)
    {
        services.AddScoped<IBotTemplateMarkupService, BotTemplateMarkupService>()
                .AddKeyedScoped<IUpdateService, BotTemplateUpdateService>(Constants.Name)
                .AddSingleton<BotTemplateDatabaseService>()
                .AddKeyedSingleton<IDatabaseService>(Constants.Name, (s, _) => s.GetRequiredService<BotTemplateDatabaseService>())
                .AddKeyedSingleton<IMongoDbDatabaseService>(Constants.Name, (s, _) => s.GetRequiredService<BotTemplateDatabaseService>())
                .AddSingleton<IBotTemplateDatabaseService>(s => s.GetRequiredService<BotTemplateDatabaseService>())
                .AddKeyedSingleton<IBotService, BotTemplateService>(Constants.Name);
        return services;
    }
}
