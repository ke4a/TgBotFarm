using BotFarm.Core.Abstractions;
using BotFarm.Core.Localization;
using BotFarm.Core.Models;
using BotFarm.Core.Payments;
using BotFarm.Core.Services;
using BotFarm.Core.Services.WebhookUrlResolvers;
using BotFarm.Core.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;

namespace BotFarm.Core.Extensions;

/// <summary>
/// Registers BotFarm core infrastructure services.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds the shared services used by the host app and bot implementations.
    /// </summary>
    public static IServiceCollection AddCoreServices(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        MongoClassMaps.Register();
        services.AddHybridCache();
        services.AddHttpClient();
        services.TryAddSingleton(TimeProvider.System);
        services.AddMetrics();
        services.TryAddSingleton<UpdateMetrics>();
        services.TryAddSingleton<BotEventMetrics>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<TelemetryOptions>, TelemetryOptionsValidator>());
        services.AddOptions<TelemetryOptions>()
            .Bind(configuration.GetSection(Constants.Telemetry.SectionName))
            .ValidateOnStart();
        services.TryAddSingleton<IMetricsLinks, MetricsLinks>();
        services.AddDataProtection();
        services.AddOptions<SftpOptions>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<SftpOptions>, SftpOptionsSetup>());
        services.AddOptions<WebhookOptions>().Bind(configuration);
        services.AddOptions<BackupRetentionOptions>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IConfigureOptions<BackupRetentionOptions>, BackupRetentionOptionsSetup>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<BotConfig>, BotSettingsOptionsSetup>());
        services.AddSingleton<IOptionsChangeTokenSource<BackupRetentionOptions>>(serviceProvider =>
            new AppSettingsChangeTokenSource<BackupRetentionOptions>(
                serviceProvider.GetRequiredService<AppSettingsProvider>(),
                Options.DefaultName,
                AppSettingsGroup.Backups));
        services.AddSingleton<IOptionsChangeTokenSource<SftpOptions>>(serviceProvider =>
            new AppSettingsChangeTokenSource<SftpOptions>(
                serviceProvider.GetRequiredService<AppSettingsProvider>(),
                Options.DefaultName,
                AppSettingsGroup.Sftp));

        services.AddSingleton<IAppDataPaths>(new AppDataPaths(configuration))
            .AddSingleton<ILocalizationService, JsonLocalizationService>()
            .AddSingleton<ITelegramBotClientFactory, TelegramBotClientFactory>()
            .AddSingleton<ITelegramTokenVerifier, TelegramTokenVerifier>()
            .AddSingleton<IWebhookSecretProvider, WebhookSecretProvider>()
            .AddSingleton<IUpdateDeliveryGuard, UpdateDeliveryGuard>()
            .AddSingleton<IMongoClient>(_ =>
            {
                var connectionString = configuration.GetConnectionString("MongoDb")
                    ?? throw new InvalidOperationException(
                        "MongoDB connection string not found in configuration.");
                return new MongoClient(connectionString);
            })
            .AddSingleton<IBotRegistry, BotRegistry>()
            .AddTransient<INotificationService, TelegramNotificationService>()
            .AddSingleton<IBroadcastService, TelegramBroadcastService>()
            .AddSingleton<IBotProfileService, BotProfileService>()
            .AddTransient<IBackupService, MongoDbBackupService>()
            .AddTransient<ILocalBackupHelperService, LocalBackupHelperService>();

        // Order matters: resolvers are tried in registration order, and StaticWebhookUrlResolver
        // is a catch-all fallback that must come last. The tunnel-based resolvers are only
        // relevant for local development, so they're excluded entirely from production DI.
        if (environment.IsDevelopment())
        {
            services.AddSingleton<IWebhookUrlResolver>(new EnvironmentTunnelWebhookUrlResolver(
                    Constants.WebhookProviders.DevTunnel, Constants.WebhookProviders.DevTunnelVariable))
                .AddSingleton<IWebhookUrlResolver>(new EnvironmentTunnelWebhookUrlResolver(
                    Constants.WebhookProviders.LocalTunnel, Constants.WebhookProviders.LocalTunnelVariable))
                .AddSingleton<IWebhookUrlResolver, NgrokWebhookUrlResolver>();
        }

        services.AddSingleton<IWebhookUrlResolver, StaticWebhookUrlResolver>()
            .AddSingleton<IBotWebhookInitializer, BotWebhookInitializerService>()
            .AddSingleton(serviceProvider => new ControlDatabase(() =>
                serviceProvider.GetRequiredService<IMongoClient>().GetDatabase(ControlDatabase.Name)))
            .AddSingleton<IAdminHistory, MongoAdminHistory>()
            .AddSingleton<IBotControlStateStore, MongoBotControlStateStore>()
            .AddSingleton<IBotSettingsStore, MongoBotSettingsStore>()
            .AddSingleton<IPaymentSettingsStore, MongoPaymentSettingsStore>()
            .AddSingleton<IPaymentsService, PaymentsService>()
            .AddSingleton<DonationMessages>()
            .AddSingleton<PaymentUpdateHandler>()
            .AddSingleton<BotSettingsProtector>()
            .AddSingleton<IAppSettingsStore, MongoAppSettingsStore>()
            .AddSingleton<IAppSettingsValidator, AppSettingsValidator>()
            .AddSingleton<AppSettingsProtector>()
            .AddSingleton<AppSettingsProvider>()
            .AddSingleton<IAppSettingsService, AppSettingsService>()
            .AddSingleton<ArchiveChecksum>()
            .AddSingleton<IDiskSpace, DiskSpace>()
            .AddSingleton<IRemoteCopyStatusStore, MongoRemoteCopyStatusStore>()
            .AddSingleton<IRemoteBackupStore, SftpBackupStore>()
            .AddSingleton<IRemoteStorageStatusService, RemoteStorageStatusService>()
            .AddSingleton<BackupOperationGate>()
            .AddSingleton<RemoteArchiveDownloader>()
            .AddSingleton<BackupCopyWorker>()
            .AddSingleton<IBackupCopyQueue>(serviceProvider => serviceProvider.GetRequiredService<BackupCopyWorker>())
            .AddHostedService(serviceProvider => serviceProvider.GetRequiredService<BackupCopyWorker>())
            .AddSingleton<IBackupCatalog, BackupCatalog>()
            .AddSingleton<BotSettingsProvider>()
            .AddSingleton<IBotSettingsProvider>(serviceProvider =>
                serviceProvider.GetRequiredService<BotSettingsProvider>())
            .AddSingleton<BotControlCoordinator>()
            .AddSingleton<IBotControlService>(serviceProvider =>
                serviceProvider.GetRequiredService<BotControlCoordinator>())
            .AddSingleton<IBotSettingsService>(serviceProvider =>
                serviceProvider.GetRequiredService<BotControlCoordinator>());

        return services;
    }

    /// <summary>
    /// Registers the named bot's <see cref="BotConfig"/>, filled from the bot's stored settings. It is not bound to
    /// configuration.
    /// </summary>
    public static IServiceCollection AddBotConfig(this IServiceCollection services, string botName)
    {
        services.AddOptions<BotConfig>(botName);
        services.AddSingleton<IOptionsChangeTokenSource<BotConfig>>(serviceProvider =>
            new BotSettingsChangeTokenSource(botName, serviceProvider.GetRequiredService<BotSettingsProvider>()));

        return services;
    }

    /// <summary>
    /// Registers the payment command and callback handlers of the named bot, keyed by the bot's name, so its update
    /// service routes them like its own handlers.
    /// </summary>
    public static IServiceCollection AddBotPayments(this IServiceCollection services, string botName)
    {
        services.AddKeyedSingleton<ICallbackHandler>(botName, (provider, _) =>
            ActivatorUtilities.CreateInstance<DonateCallbackHandler>(
                provider, provider.GetRequiredKeyedService<IBotService>(botName)));

        foreach (var key in new[]
                 {
                     PaymentCallbacks.Refund, PaymentCallbacks.RefundConfirm, PaymentCallbacks.RefundCancel
                 })
        {
            services.AddKeyedSingleton<ICallbackHandler>(botName, (provider, _) =>
                ActivatorUtilities.CreateInstance<RefundCallbackHandler>(
                    provider, key, provider.GetRequiredKeyedService<IBotService>(botName)));
        }

        services.AddKeyedSingleton<ICommandHandler>(botName, (provider, _) =>
            ActivatorUtilities.CreateInstance<DonateCommandHandler>(
                provider, provider.GetRequiredKeyedService<IBotService>(botName)));
        services.AddKeyedSingleton<ICommandHandler>(botName, (provider, _) =>
            ActivatorUtilities.CreateInstance<TermsCommandHandler>(
                provider, provider.GetRequiredKeyedService<IBotService>(botName)));
        foreach (var command in new[] { SupportCommandHandler.Support, SupportCommandHandler.PaySupport })
        {
            services.AddKeyedSingleton<ICommandHandler>(botName, (provider, _) =>
                ActivatorUtilities.CreateInstance<SupportCommandHandler>(
                    provider, command, provider.GetRequiredKeyedService<IBotService>(botName)));
        }

        return services;
    }

    /// <summary>
    /// Adds admin UI localization with the languages that have translation files, en-US by default.
    /// </summary>
    /// <param name="root">
    /// The folder that holds the admin translation sets; <c>AdminLanguages</c> under the application base directory
    /// when null.
    /// </param>
    public static IServiceCollection AddAdminLocalization(this IServiceCollection services, string? root = null)
    {
        services.AddLocalization();
        services.AddSingleton(serviceProvider =>
            new JsonAdminStringLocalizerFactory(serviceProvider.GetRequiredService<ILoggerFactory>(), root));
        services.Replace(ServiceDescriptor.Singleton<IStringLocalizerFactory>(serviceProvider =>
            serviceProvider.GetRequiredService<JsonAdminStringLocalizerFactory>()));
        services.AddSingleton<IAdminLanguageCatalog, AdminLanguageCatalog>();

        services.AddOptions<RequestLocalizationOptions>()
            .Configure<IAdminLanguageCatalog>((options, catalog) =>
            {
                var cultures = catalog.Languages.Select(language => language.Culture).ToList();
                options.SupportedCultures = cultures;
                options.SupportedUICultures = cultures;
                options.DefaultRequestCulture = new RequestCulture(catalog.Default.Culture);
                options.RequestCultureProviders =
                [
                    new CookieRequestCultureProvider(),
                    new AcceptLanguageMatchProvider(catalog),
                ];
            });

        return services;
    }
}
