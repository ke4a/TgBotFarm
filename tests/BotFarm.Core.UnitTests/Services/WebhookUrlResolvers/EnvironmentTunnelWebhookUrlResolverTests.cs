using BotFarm.Core.Services.WebhookUrlResolvers;

namespace BotFarm.Core.UnitTests.Services.WebhookUrlResolvers;

[TestFixture]
public class EnvironmentTunnelWebhookUrlResolverTests
{
    private const string DevTunnelVariable = "VS_TUNNEL_URL";
    private const string LocalTunnelVariable = "LOCALTUNNEL_URL";
    private readonly Dictionary<string, string?> _originalValues = [];

    [SetUp]
    public void SetUp()
    {
        foreach (var variable in new[] { DevTunnelVariable, LocalTunnelVariable })
        {
            _originalValues[variable] = Environment.GetEnvironmentVariable(variable);
        }
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var (variable, value) in _originalValues)
        {
            Environment.SetEnvironmentVariable(variable, value);
        }
    }

    [TestCase(Constants.WebhookProviders.DevTunnel, DevTunnelVariable)]
    [TestCase(Constants.WebhookProviders.LocalTunnel, LocalTunnelVariable)]
    public void CanResolve_WithItsKeyword_ReturnsTrue(string keyword, string variable)
    {
        var resolver = new EnvironmentTunnelWebhookUrlResolver(keyword, variable);

        Assert.That(resolver.CanResolve(keyword), Is.True);
    }

    [TestCase(Constants.WebhookProviders.DevTunnel, DevTunnelVariable, Constants.WebhookProviders.LocalTunnel)]
    [TestCase(Constants.WebhookProviders.DevTunnel, DevTunnelVariable, Constants.WebhookProviders.Ngrok)]
    [TestCase(Constants.WebhookProviders.DevTunnel, DevTunnelVariable, "https://example.com")]
    [TestCase(Constants.WebhookProviders.DevTunnel, DevTunnelVariable, "")]
    [TestCase(Constants.WebhookProviders.LocalTunnel, LocalTunnelVariable, Constants.WebhookProviders.DevTunnel)]
    [TestCase(Constants.WebhookProviders.LocalTunnel, LocalTunnelVariable, Constants.WebhookProviders.Ngrok)]
    [TestCase(Constants.WebhookProviders.LocalTunnel, LocalTunnelVariable, "https://example.com")]
    [TestCase(Constants.WebhookProviders.LocalTunnel, LocalTunnelVariable, "")]
    public void CanResolve_WithOtherValues_ReturnsFalse(string keyword, string variable, string webHookUrl)
    {
        var resolver = new EnvironmentTunnelWebhookUrlResolver(keyword, variable);

        Assert.That(resolver.CanResolve(webHookUrl), Is.False);
    }

    [TestCase(Constants.WebhookProviders.DevTunnel, DevTunnelVariable, "https://foo.devtunnels.ms/", "https://foo.devtunnels.ms")]
    [TestCase(Constants.WebhookProviders.LocalTunnel, LocalTunnelVariable, "https://botfarm-webhook.loca.lt/", "https://botfarm-webhook.loca.lt")]
    public async Task Resolve_WithVariableSet_ReturnsTrimmedUrl(string keyword, string variable, string value, string expected)
    {
        Environment.SetEnvironmentVariable(variable, value);
        var resolver = new EnvironmentTunnelWebhookUrlResolver(keyword, variable);

        var result = await resolver.Resolve(keyword);

        Assert.That(result, Is.EqualTo(expected));
    }

    [TestCase(Constants.WebhookProviders.DevTunnel, DevTunnelVariable, null)]
    [TestCase(Constants.WebhookProviders.DevTunnel, DevTunnelVariable, "   ")]
    [TestCase(Constants.WebhookProviders.LocalTunnel, LocalTunnelVariable, null)]
    [TestCase(Constants.WebhookProviders.LocalTunnel, LocalTunnelVariable, "   ")]
    public async Task Resolve_WithVariableMissingOrBlank_ThrowsNamingTheVariable(string keyword, string variable, string? value)
    {
        Environment.SetEnvironmentVariable(variable, value);
        var resolver = new EnvironmentTunnelWebhookUrlResolver(keyword, variable);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.Resolve(keyword));

        Assert.That(exception!.Message, Does.Contain(variable));
    }
}
