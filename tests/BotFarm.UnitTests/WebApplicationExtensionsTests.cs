using BotFarm.Core.Abstractions;
using BotFarm.Core.Base;
using BotFarm.Core.Localization;
using BotFarm.Core.Models;
using BotFarm.Core.Payments;
using BotFarm.Core.Services;
using BotFarm.Extensions;
using BotFarm.TestKit;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using NSubstitute;
using System.Text.Encodings.Web;

namespace BotFarm.UnitTests;

[TestFixture]
public class WebApplicationExtensionsTests
{
    [Test]
    public void AddBotFarm_UsesTheConfigurationProvidedByTheHost()
    {
        using var dataFolder = new TempDirectoryScope();
        var builder = CreateBuilder(dataFolder);

        builder.AddBotFarm();

        using var provider = builder.Services.BuildServiceProvider();
        Assert.That(provider.GetRequiredService<IAppDataPaths>().Root, Is.EqualTo(Path.GetFullPath(dataFolder.RootPath)));
    }

    [Test]
    public void AddBotFarm_DoesNotReadBotSettingsFromConfiguration()
    {
        using var dataFolder = new TempDirectoryScope();
        var builder = CreateBuilder(dataFolder);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Bots:TestBot:BotConfig:Token"] = "123456:FromHostConfiguration",
            ["Bots:TestBot:BotConfig:AdminChatId"] = "42"
        });

        builder.AddBotFarm();

        using var provider = builder.Services.BuildServiceProvider();
        var botConfig = provider.GetRequiredService<IOptionsMonitor<BotConfig>>().Get(TestBot.Constants.Name);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(botConfig.Token, Is.Empty);
            Assert.That(botConfig.AdminChatId, Is.Zero);
        }
    }

    [Test]
    public void AddBotFarm_RegistersTheReferencedBotModulesAndTheirServices()
    {
        using var dataFolder = new TempDirectoryScope();
        var builder = CreateBuilder(dataFolder);

        builder.AddBotFarm();

        using var provider = builder.Services.BuildServiceProvider();
        var modules = provider.GetServices<IBotModule>().ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(modules.Select(module => module.GetType()), Is.EqualTo(new[] { typeof(TestBot.TestBotModule) }));
            Assert.That(builder.Services.Any(descriptor =>
                descriptor.ServiceType == typeof(IUpdateService)
                && Equals(descriptor.ServiceKey, TestBot.Constants.Name)), Is.True);
        }
    }

    [Test]
    public async Task AddBotFarm_GivesEveryBotModuleAStatsHealthCheckOnItsKeyedDatabaseService()
    {
        using var dataFolder = new TempDirectoryScope();
        var builder = CreateBuilder(dataFolder);

        builder.AddBotFarm();

        var databaseService = Substitute.For<IDatabaseService>();
        databaseService.GetChatCount().Returns(5L);
        builder.Services.AddKeyedSingleton(TestBot.Constants.Name, databaseService);
        await using var provider = builder.Services.BuildServiceProvider();
        var registrations = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;
        var modules = provider.GetServices<IBotModule>().ToList();
        var testBotCheck = registrations.Single(registration => registration.Name == $"{TestBot.Constants.Name}Stats");
        var result = await testBotCheck.Factory(provider)
            .CheckHealthAsync(new HealthCheckContext { Registration = testBotCheck });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(modules, Is.Not.Empty);
            foreach (var module in modules)
            {
                var check = registrations.SingleOrDefault(registration => registration.Name == $"{module.Name}Stats");
                Assert.That(check, Is.Not.Null, $"{module.Name}Stats");
                Assert.That(check?.Tags, Is.EquivalentTo(new[] { module.Name }));
                Assert.That(check?.FailureStatus, Is.EqualTo(HealthStatus.Unhealthy));
            }

            Assert.That(result.Status, Is.EqualTo(HealthStatus.Healthy));
            Assert.That(result.Data["ChatsCount"], Is.EqualTo(5L));
        }
    }

    [Test]
    public void AddBotFarm_RegistersEveryBotModulesBotConfig()
    {
        using var dataFolder = new TempDirectoryScope();
        var builder = CreateBuilder(dataFolder);

        builder.AddBotFarm();

        using var provider = builder.Services.BuildServiceProvider();
        var moduleNames = provider.GetServices<IBotModule>().Select(module => module.Name).ToList();
        var botConfigNames = provider.GetServices<IOptionsChangeTokenSource<BotConfig>>().Select(source => source.Name);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(moduleNames, Is.Not.Empty);
            Assert.That(botConfigNames, Is.EquivalentTo(moduleNames));
        }
    }

    [Test]
    public void AddBotFarm_RegistersThePaymentServices()
    {
        using var dataFolder = new TempDirectoryScope();
        var builder = CreateBuilder(dataFolder);

        builder.AddBotFarm();

        using var provider = builder.Services.BuildServiceProvider();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.GetRequiredService<IPaymentsService>(), Is.Not.Null);
            Assert.That(provider.GetRequiredService<IPaymentSettingsStore>(), Is.Not.Null);
            Assert.That(provider.GetRequiredService<PaymentUpdateHandler>(), Is.Not.Null);
        }
    }

    [Test]
    public void AddBotFarm_HtmlEncoderLeavesCyrillicUnescapedAndEscapesMarkup()
    {
        using var dataFolder = new TempDirectoryScope();
        var builder = CreateBuilder(dataFolder);

        builder.AddBotFarm();

        using var provider = builder.Services.BuildServiceProvider();
        var encoder = provider.GetRequiredService<HtmlEncoder>();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(encoder.Encode("Вхід ґєії"), Is.EqualTo("Вхід ґєії"));
            Assert.That(encoder.Encode("«Ім’я…»"), Is.EqualTo("«Ім’я…»"));
            Assert.That(encoder.Encode("<script>\"&'</script>"),
                Is.EqualTo("&lt;script&gt;&quot;&amp;&#x27;&lt;/script&gt;"));
        }
    }

    [Test]
    public void AddBotFarm_RegistersEachBotsIdentityKeyedByName()
    {
        using var dataFolder = new TempDirectoryScope();
        var builder = CreateBuilder(dataFolder);

        builder.AddBotFarm();

        using var provider = builder.Services.BuildServiceProvider();
        var keyed = provider.GetRequiredKeyedService<BotIdentity>(TestBot.Constants.Name);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(keyed.Name, Is.EqualTo(TestBot.Constants.Name));
            Assert.That(provider.GetServices<BotIdentity>(), Is.Empty);
        }
    }

    [Test]
    public void AddBotFarm_TestBotServicesReceiveTheBotsIdentity()
    {
        using var dataFolder = new TempDirectoryScope();
        var builder = CreateBuilder(dataFolder);

        builder.AddBotFarm();

        using var provider = builder.Services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(services.GetRequiredKeyedService<IBotService>(TestBot.Constants.Name).Name,
                Is.EqualTo(TestBot.Constants.Name));
            Assert.That(services.GetRequiredKeyedService<IUpdateService>(TestBot.Constants.Name).Name,
                Is.EqualTo(TestBot.Constants.Name));
            Assert.That(((MarkupService)services.GetRequiredService<TestBot.Abstractions.ITestBotMarkupService>()).Name,
                Is.EqualTo(TestBot.Constants.Name));
            Assert.That(services.GetRequiredService<TestBot.Services.TestBotDatabaseService>(), Is.Not.Null);
            Assert.That(
                services.GetKeyedServices<ICommandHandler>(TestBot.Constants.Name).Select(handler => handler.Command),
                Is.EquivalentTo(new[]
                {
                    TestBot.Constants.Commands.ClearChatData, TestBot.Constants.Commands.GetLastGif,
                    TestBot.Constants.Commands.Donate,
                    "/terms", "/support", "/paysupport"
                }));
            Assert.That(
                services.GetKeyedServices<ICallbackHandler>(TestBot.Constants.Name).Select(handler => handler.CallbackKey),
                Is.EquivalentTo(new[]
                {
                    TestBot.Constants.Callbacks.ChatDataClear, "pay-donate", "pay-refund", "pay-refund-yes", "pay-refund-no"
                }));
        }
    }

    [Test]
    public void AddBotFarm_EveryBotsCommandMenusAreWithinTelegramLimits()
    {
        using var dataFolder = new TempDirectoryScope();
        var builder = CreateBuilder(dataFolder);

        builder.AddBotFarm();

        using var provider = builder.Services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var localization = provider.GetRequiredService<ILocalizationService>();
        var menus = provider.GetServices<IBotModule>().ToDictionary(
            module => module.Name,
            module => BotCommandMenu.Build(
                module.Name,
                scope.ServiceProvider.GetKeyedServices<ICommandHandler>(module.Name),
                localization));

        var testBotGroupMenu = menus[TestBot.Constants.Name]
            .Single(list => list.Scope is Telegram.Bot.Types.BotCommandScopeAllGroupChats && list.LanguageCode == null);
        var testBotAdminMenu = menus[TestBot.Constants.Name]
            .Single(list => list.Scope is Telegram.Bot.Types.BotCommandScopeAllChatAdministrators && list.LanguageCode == null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(testBotGroupMenu.Commands.Select(command => command.Command),
                Is.EqualTo(new[] { "changelanguage", "getlastgif", "donate" }));
            Assert.That(testBotAdminMenu.Commands.Select(command => command.Command),
                Is.EqualTo(new[] { "changelanguage", "clearchatdata", "getlastgif", "donate" }));
        }
    }

    [Test]
    public void AddBotFarm_RegistersTestBotsCoreServicesKeyedOnly()
    {
        using var dataFolder = new TempDirectoryScope();
        var builder = CreateBuilder(dataFolder);

        builder.AddBotFarm();

        using var provider = builder.Services.BuildServiceProvider();
        var databaseService = provider.GetRequiredService<TestBot.Services.TestBotDatabaseService>();
        var registry = provider.GetRequiredService<IBotRegistry>();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.GetRequiredKeyedService<IDatabaseService>(TestBot.Constants.Name), Is.SameAs(databaseService));
            Assert.That(provider.GetRequiredKeyedService<IMongoDbDatabaseService>(TestBot.Constants.Name), Is.SameAs(databaseService));
            Assert.That(provider.GetRequiredKeyedService<IBotService>(TestBot.Constants.Name),
                Is.InstanceOf<TestBot.Services.TestBotService>());
            Assert.That(provider.GetServices<IDatabaseService>(), Is.Empty);
            Assert.That(provider.GetServices<IMongoDbDatabaseService>(), Is.Empty);
            Assert.That(provider.GetServices<IBotService>(), Is.Empty);
            Assert.That(registry.GetServicesForAllBots<IBotService>(),
                Is.EqualTo(new[] { provider.GetRequiredKeyedService<IBotService>(TestBot.Constants.Name) }));
            Assert.That(provider.GetRequiredService<BotControlCoordinator>().GetStatuses().Select(status => status.BotName),
                Is.EqualTo(new[] { TestBot.Constants.Name }));
        }
    }

    [Test]
    public void AddBotFarm_RegistersAdminLocalizationOverTheShippedTranslationFiles()
    {
        using var dataFolder = new TempDirectoryScope();
        var builder = CreateBuilder(dataFolder);

        builder.AddBotFarm();

        using var provider = builder.Services.BuildServiceProvider();
        var catalog = provider.GetRequiredService<IAdminLanguageCatalog>();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.GetRequiredService<IStringLocalizerFactory>(),
                Is.SameAs(provider.GetRequiredService<JsonAdminStringLocalizerFactory>()));
            Assert.That(catalog.Default.Culture.Name, Is.EqualTo("en-US"));
            Assert.That(catalog.Languages.Select(language => language.Culture.Name),
                Is.EqualTo(new[] { "en-US", "ru-RU", "uk-UA" }));
        }
    }

    [Test]
    public void AddBotFarm_InProduction_MarksTheSignInCookieSecure()
    {
        using var dataFolder = new TempDirectoryScope();
        var builder = CreateBuilder(dataFolder);

        builder.AddBotFarm();

        using var provider = builder.Services.BuildServiceProvider();
        var cookieOptions = provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);
        Assert.That(cookieOptions.Cookie.SecurePolicy, Is.EqualTo(CookieSecurePolicy.Always));
    }

    [Test]
    public void AddBotFarm_AcceptsForwardedSchemeAndClientIpFromAnyProxy()
    {
        using var dataFolder = new TempDirectoryScope();
        var builder = CreateBuilder(dataFolder);

        builder.AddBotFarm();

        using var provider = builder.Services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.ForwardedHeaders,
                Is.EqualTo(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto));
            Assert.That(options.KnownIPNetworks, Is.Empty);
            Assert.That(options.KnownProxies, Is.Empty);
        }
    }

    [Test]
    public void Discover_FromTheHostAssembly_FindsTestBotModule()
    {
        var modules = BotModuleDiscovery.Discover(typeof(Program).Assembly);

        Assert.That(modules.Select(module => module.Name), Is.EqualTo(new[] { TestBot.Constants.Name }));
    }

    private static WebApplicationBuilder CreateBuilder(TempDirectoryScope dataFolder)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ContentRootPath = dataFolder.RootPath
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DataPath"] = dataFolder.RootPath,
            ["ConnectionStrings:MongoDb"] = "mongodb://localhost:1"
        });
        return builder;
    }
}
