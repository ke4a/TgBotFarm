using BotFarm.Core.Abstractions;
using BotFarm.Core.Extensions;
using BotFarm.Core.Services;
using BotFarm.Core.Services.WebhookUrlResolvers;
using BotFarm.Core.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using NSubstitute;

namespace BotFarm.Core.UnitTests.Extensions;

[TestFixture]
public class CoreServicesDependencyInjectionTests
{
    [Test]
    public void AddCoreServices_RegistersMongoClientAsSingleton()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:MongoDb"] = "mongodb://localhost:27017"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddCoreServices(configuration, Substitute.For<IHostEnvironment>());

        using var provider = services.BuildServiceProvider();

        var firstClient = provider.GetRequiredService<IMongoClient>();
        var secondClient = provider.GetRequiredService<IMongoClient>();

        Assert.That(secondClient, Is.SameAs(firstClient));
    }

    [Test]
    public void AddCoreServices_ThrowsWhenMongoConnectionStringIsMissing()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddCoreServices(configuration, Substitute.For<IHostEnvironment>());

        using var provider = services.BuildServiceProvider();

        var exception = Assert.Throws<InvalidOperationException>(
            () => provider.GetRequiredService<IMongoClient>());

        Assert.That(exception!.Message, Is.EqualTo("MongoDB connection string not found in configuration."));
    }

    [Test]
    public void AddCoreServices_ResolvesControlStoresWithoutAConnectionStringUntilTheDatabaseIsUsed()
    {
        var services = new ServiceCollection();
        services.AddCoreServices(new ConfigurationBuilder().Build(), Substitute.For<IHostEnvironment>());

        using var provider = services.BuildServiceProvider();

        var controlDatabase = provider.GetRequiredService<ControlDatabase>();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.GetRequiredService<IBotControlStateStore>(), Is.InstanceOf<MongoBotControlStateStore>());
            Assert.That(provider.GetRequiredService<IBotSettingsStore>(), Is.InstanceOf<MongoBotSettingsStore>());
            Assert.That(provider.GetRequiredService<IRemoteCopyStatusStore>(), Is.InstanceOf<MongoRemoteCopyStatusStore>());
            Assert.That(provider.GetRequiredService<ControlDatabase>(), Is.SameAs(controlDatabase));
            Assert.That(() => controlDatabase.Database, Throws.InvalidOperationException);
        }
    }

    [Test]
    public void AddCoreServices_UsesTheBotFarmControlDatabase()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:MongoDb"] = "mongodb://localhost:27017"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddCoreServices(configuration, Substitute.For<IHostEnvironment>());

        using var provider = services.BuildServiceProvider();

        var database = provider.GetRequiredService<ControlDatabase>().Database;
        Assert.That(database.DatabaseNamespace.DatabaseName, Is.EqualTo("BotFarmControl"));
    }

    [Test]
    public void AddCoreServices_RegistersWebhookSecretProviderAsSingleton()
    {
        var services = new ServiceCollection();
        services.AddOptions();
        services.AddCoreServices(new ConfigurationBuilder().Build(), Substitute.For<IHostEnvironment>());

        using var provider = services.BuildServiceProvider();

        var first = provider.GetRequiredService<IWebhookSecretProvider>();
        var second = provider.GetRequiredService<IWebhookSecretProvider>();

        Assert.That(second, Is.SameAs(first));
    }

    [Test]
    public void AddCoreServices_InDevelopment_RegistersTunnelResolversBeforeStaticFallback()
    {
        var resolvers = GetResolvers(Environments.Development);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(resolvers.Select(resolver => resolver.GetType()), Is.EqualTo(new[]
            {
                typeof(EnvironmentTunnelWebhookUrlResolver),
                typeof(EnvironmentTunnelWebhookUrlResolver),
                typeof(NgrokWebhookUrlResolver),
                typeof(StaticWebhookUrlResolver)
            }));
            Assert.That(resolvers[0].CanResolve(Constants.WebhookProviders.DevTunnel), Is.True);
            Assert.That(resolvers[1].CanResolve(Constants.WebhookProviders.LocalTunnel), Is.True);
        }
    }

    [Test]
    public void AddCoreServices_InProduction_RegistersOnlyStaticResolver()
    {
        var resolverTypes = GetResolvers(Environments.Production).Select(resolver => resolver.GetType());

        Assert.That(resolverTypes, Is.EqualTo(new[] { typeof(StaticWebhookUrlResolver) }));
    }

    [Test]
    public void AddCoreServices_ResolvesBotControlAndSettingsServicesAsTheCoordinatorSingleton()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddCoreServices(new ConfigurationBuilder().Build(), Substitute.For<IHostEnvironment>());
        // The coordinator's webhook initializer needs one; the JSON one reads a Languages folder this project lacks.
        services.AddSingleton(Substitute.For<ILocalizationService>());

        using var provider = services.BuildServiceProvider();

        var coordinator = provider.GetRequiredService<BotControlCoordinator>();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.GetRequiredService<IBotControlService>(), Is.SameAs(coordinator));
            Assert.That(provider.GetRequiredService<IBotSettingsService>(), Is.SameAs(coordinator));
            Assert.That(provider.GetRequiredService<ITelegramTokenVerifier>(), Is.Not.Null);
        }
    }

    private static IWebhookUrlResolver[] GetResolvers(string environmentName)
    {
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(environmentName);
        var services = new ServiceCollection();
        services.AddCoreServices(new ConfigurationBuilder().Build(), environment);

        using var provider = services.BuildServiceProvider();

        return provider.GetServices<IWebhookUrlResolver>().ToArray();
    }

    [Test]
    public void AddCoreServices_RegistersDataPathsFromConfiguration()
    {
        var dataPath = Path.Combine(Path.GetTempPath(), "botfarm-data");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DataPath"] = dataPath })
            .Build();
        var services = new ServiceCollection();
        services.AddCoreServices(configuration, Substitute.For<IHostEnvironment>());

        using var provider = services.BuildServiceProvider();

        var first = provider.GetRequiredService<IAppDataPaths>();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.GetRequiredService<IAppDataPaths>(), Is.SameAs(first));
            Assert.That(first.Root, Is.EqualTo(dataPath));
        }
    }

    [Test]
    public void AddCoreServices_RegistersUpdateDeliveryGuardAsSingleton()
    {
        var services = new ServiceCollection();
        services.AddCoreServices(new ConfigurationBuilder().Build(), Substitute.For<IHostEnvironment>());

        using var provider = services.BuildServiceProvider();

        var first = provider.GetRequiredService<IUpdateDeliveryGuard>();
        var second = provider.GetRequiredService<IUpdateDeliveryGuard>();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(second, Is.SameAs(first));
            Assert.That(provider.GetRequiredService<TimeProvider>(), Is.SameAs(TimeProvider.System));
        }
    }

    [Test]
    public void AddCoreServices_RegistersUpdateMetricsAsSingleton()
    {
        var services = new ServiceCollection();
        services.AddCoreServices(new ConfigurationBuilder().Build(), Substitute.For<IHostEnvironment>());

        using var provider = services.BuildServiceProvider();

        var first = provider.GetRequiredService<UpdateMetrics>();
        Assert.That(provider.GetRequiredService<UpdateMetrics>(), Is.SameAs(first));
    }

    [Test]
    public void AddCoreServices_BindsTelemetryOptionsFromTheTelemetrySection()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Telemetry:OtlpEndpoint"] = "http://localhost:4318",
                ["Telemetry:DashboardUrl"] = "http://localhost:3000/d/botfarm/botfarm"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddCoreServices(configuration, Substitute.For<IHostEnvironment>());

        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<TelemetryOptions>>().Value;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.OtlpEndpoint, Is.EqualTo("http://localhost:4318"));
            Assert.That(options.OtlpHeaders, Is.Null);
            Assert.That(options.DashboardUrl, Is.EqualTo("http://localhost:3000/d/botfarm/botfarm"));
            Assert.That(provider.GetServices<IValidateOptions<TelemetryOptions>>(),
                Has.One.InstanceOf<TelemetryOptionsValidator>());
        }
    }

    [Test]
    public void AddCoreServices_RegistersMetricsLinksFromTheDashboardUrl()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Telemetry:DashboardUrl"] = "http://localhost:3000/d/botfarm/botfarm"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddCoreServices(configuration, Substitute.For<IHostEnvironment>());

        using var provider = services.BuildServiceProvider();

        var links = provider.GetRequiredService<IMetricsLinks>();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.GetRequiredService<IMetricsLinks>(), Is.SameAs(links));
            Assert.That(links.ForBot("TestBot"), Is.EqualTo("http://localhost:3000/d/botfarm/botfarm?var-bot=TestBot"));
        }
    }

    [Test]
    public void AddCoreServices_RegistersTheBackupRetentionAndRemoteStorageBuildingBlocks()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Backups:KeepOnServer"] = "12",
                ["Backups:KeepRemote"] = "40",
                ["Sftp:Host"] = "sftp.example.com",
                ["Sftp:Port"] = "2222",
                ["Sftp:UserName"] = "botfarm",
                ["Sftp:RemoteFolder"] = "upload/botfarm"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreServices(configuration, Substitute.For<IHostEnvironment>());

        using var provider = services.BuildServiceProvider();

        var retention = provider.GetRequiredService<BackupRetention>();
        var options = provider.GetRequiredService<IOptions<SftpOptions>>().Value;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.GetRequiredService<BackupRetention>(), Is.SameAs(retention));
            Assert.That(retention.KeepOnServer, Is.EqualTo(12));
            Assert.That(retention.KeepRemote, Is.EqualTo(40));
            Assert.That(options.Host, Is.EqualTo("sftp.example.com"));
            Assert.That(options.Port, Is.EqualTo(2222));
            Assert.That(options.RemoteFolder, Is.EqualTo("upload/botfarm"));
            Assert.That(options.MissingSetting, Is.EqualTo("Sftp:Password / Sftp:PrivateKey / Sftp:PrivateKeyPath"));
            Assert.That(provider.GetRequiredService<ArchiveChecksum>(),
                Is.SameAs(provider.GetRequiredService<ArchiveChecksum>()));
            Assert.That(provider.GetRequiredService<IDiskSpace>(), Is.InstanceOf<DiskSpace>());
            Assert.That(provider.GetRequiredService<IRemoteCopyStatusStore>(), Is.InstanceOf<MongoRemoteCopyStatusStore>()
                .And.SameAs(provider.GetRequiredService<IRemoteCopyStatusStore>()));
            Assert.That(provider.GetRequiredService<IRemoteBackupStore>(), Is.InstanceOf<SftpBackupStore>()
                .And.SameAs(provider.GetRequiredService<IRemoteBackupStore>()));
            Assert.That(provider.GetRequiredService<IRemoteStorageStatusService>(), Is.InstanceOf<RemoteStorageStatusService>()
                .And.SameAs(provider.GetRequiredService<IRemoteStorageStatusService>()));
        }
    }

    [Test]
    public void AddCoreServices_WithoutAnSftpSection_UsesTheDefaultsAndIsNotSetUp()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreServices(new ConfigurationBuilder().Build(), Substitute.For<IHostEnvironment>());

        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<SftpOptions>>().Value;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.EffectivePort, Is.EqualTo(22));
            Assert.That(options.RemoteFolder, Is.EqualTo("botfarm-backups"));
            Assert.That(options.MissingSetting, Is.EqualTo("Sftp:Host"));
        }
    }

    [Test]
    public void AddCoreServices_WithEmptySftpValues_UsesTheDefaultPortAndFolder()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Sftp:Host"] = "sftp.example.com",
                ["Sftp:Port"] = "",
                ["Sftp:UserName"] = "botfarm",
                ["Sftp:RemoteFolder"] = ""
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreServices(configuration, Substitute.For<IHostEnvironment>());

        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<SftpOptions>>().Value;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.EffectivePort, Is.EqualTo(22));
            Assert.That(options.Target, Is.EqualTo("botfarm@sftp.example.com:22/botfarm-backups"));
        }
    }

    [Test]
    public void AddCoreServices_RegistersTheSshTransientErrorClassifierOnce()
    {
        var services = new ServiceCollection();
        services.AddCoreServices(new ConfigurationBuilder().Build(), Substitute.For<IHostEnvironment>());
        services.AddCoreServices(new ConfigurationBuilder().Build(), Substitute.For<IHostEnvironment>());

        using var provider = services.BuildServiceProvider();

        var classifiers = provider.GetServices<ITransientErrorClassifier>().Select(classifier => classifier.GetType());
        Assert.That(classifiers, Is.EquivalentTo(new[]
        {
            typeof(MongoTransientErrorClassifier),
            typeof(SshTransientErrorClassifier)
        }));
    }

    [Test]
    public void AddCoreServices_RegistersOneCopyWorkerAsTheCopyQueueAndAHostedService()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreServices(new ConfigurationBuilder().Build(), Substitute.For<IHostEnvironment>());

        using var provider = services.BuildServiceProvider();

        var queue = provider.GetRequiredService<IBackupCopyQueue>();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(queue, Is.InstanceOf<BackupCopyWorker>());
            Assert.That(provider.GetRequiredService<IBackupCopyQueue>(), Is.SameAs(queue));
            Assert.That(provider.GetServices<IHostedService>(), Has.One.SameAs(queue));
            Assert.That(provider.GetRequiredService<BackupOperationGate>(),
                Is.SameAs(provider.GetRequiredService<BackupOperationGate>()));
            Assert.That(provider.GetRequiredService<IBackupCatalog>(), Is.InstanceOf<BackupCatalog>());
            Assert.That(provider.GetRequiredService<RemoteArchiveDownloader>(),
                Is.SameAs(provider.GetRequiredService<RemoteArchiveDownloader>()));
        }
    }
}
