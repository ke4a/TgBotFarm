using BotFarm.Core.Abstractions;
using BotFarm.Core.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BotTemplate.Services;

namespace BotTemplate.UnitTests;

[TestFixture]
public class BotTemplateModuleTests
{
    [Test]
    public void Discover_FindsBotTemplateModuleInBotTemplateAssembly()
    {
        var modules = BotModuleDiscovery.Discover(new[] { typeof(BotTemplateModule).Assembly });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(modules.Select(module => module.GetType()), Is.EqualTo(new[] { typeof(BotTemplateModule) }));
            Assert.That(modules[0].Name, Is.EqualTo(Constants.Name));
            Assert.That(modules[0].ComponentsAssembly, Is.SameAs(typeof(BotTemplateModule).Assembly));
        }
    }

    [Test]
    public void AddServices_RegistersBotTemplateServicesUnderItsName()
    {
        var services = new ServiceCollection();

        new BotTemplateModule().AddServices(services, new ConfigurationBuilder().Build());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(services.Any(descriptor =>
                descriptor.ServiceType == typeof(IUpdateService)
                && Equals(descriptor.ServiceKey, Constants.Name)
                && descriptor.KeyedImplementationType == typeof(BotTemplateUpdateService)), Is.True);
            Assert.That(services.Any(descriptor =>
                descriptor.ServiceType == typeof(IBotService)
                && Equals(descriptor.ServiceKey, Constants.Name)
                && descriptor.KeyedImplementationType == typeof(BotTemplateService)), Is.True);
        }
    }

}
