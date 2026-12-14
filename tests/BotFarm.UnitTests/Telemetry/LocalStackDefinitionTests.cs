using BotFarm.TestKit;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BotFarm.UnitTests.Telemetry;

/// <summary>
/// Reads the local monitoring stack in <c>monitoring/</c> and the app settings in the repository's <c>BotFarm</c>
/// project, and checks that the stack is pinned and reachable only from the developer's machine, and that the
/// production settings leave export and the Metrics links off.
/// </summary>
/// <remarks>
/// The compose file is read as text with line patterns, so no YAML parser is needed.
/// </remarks>
[TestFixture]
public partial class LocalStackDefinitionTests
{
    private const int GrafanaContainerPort = 3000;
    private const int OtlpHttpContainerPort = 4318;

    private static readonly JsonDocumentOptions SettingsOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private string[] _compose = null!;

    [OneTimeSetUp]
    public void LoadStack()
    {
        _compose = File.ReadAllLines(PathOf("monitoring", "docker-compose.yml"));
    }

    [Test]
    public void Image_IsPinnedToAVersion()
    {
        var images = _compose.Select(line => ImageLine().Match(line)).Where(match => match.Success).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(images, Has.Count.EqualTo(1));
            Assert.That(images.Select(match => match.Groups["name"].Value), Is.All.EqualTo("grafana/otel-lgtm"));
            Assert.That(images.Select(match => match.Groups["tag"].Value), Is.All.Not.Empty);
            Assert.That(images.Select(match => match.Groups["tag"].Value), Is.All.Not.EqualTo("latest"));
        }
    }

    [Test]
    public void EveryPublishedPort_IsBoundToLocalhost()
    {
        var ports = PublishedPorts().ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ports.Select(port => port.ContainerPort),
                Is.SupersetOf(new[] { GrafanaContainerPort, OtlpHttpContainerPort }));
            Assert.That(ports.Select(port => port.Address), Is.All.EqualTo("127.0.0.1"));
        }
    }

    [Test]
    public void ProductionSettings_LeaveExportAndMetricsLinksOff()
    {
        var telemetry = TelemetryOf("appsettings.json");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(StringOf(telemetry?["OtlpEndpoint"]), Is.Empty);
            Assert.That(StringOf(telemetry?["DashboardUrl"]), Is.Empty);
        }
    }

    private static string PathOf(params string[] parts) =>
        Path.Combine([TestContext.CurrentContext.TestDirectory, .. parts]);

    /// <summary>
    /// Returns the <c>Telemetry</c> section of the app settings file <paramref name="fileName"/> in the repository's
    /// <c>BotFarm</c> project, and nothing else of it.
    /// </summary>
    private static JsonObject? TelemetryOf(string fileName)
    {
        var path = Path.Combine(RepositoryRoot.Find(), "BotFarm", fileName);
        var settings = JsonNode.Parse(File.ReadAllText(path), documentOptions: SettingsOptions);
        return settings?["Telemetry"] as JsonObject;
    }

    private static string? StringOf(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>
    /// Returns the port mappings listed under every <c>ports:</c> key of the compose file.
    /// </summary>
    private IEnumerable<(string? Address, int ContainerPort)> PublishedPorts()
    {
        for (var i = 0; i < _compose.Length; i++)
        {
            if (_compose[i].Trim() != "ports:")
            {
                continue;
            }

            var indent = IndentOf(_compose[i]);
            for (var j = i + 1; j < _compose.Length && IndentOf(_compose[j]) > indent; j++)
            {
                var item = ListItem().Match(_compose[j]);
                if (!item.Success)
                {
                    continue;
                }

                var mapping = PortMapping().Match(item.Groups["value"].Value);
                Assert.That(mapping.Success, Is.True, $"Line {j + 1} of the compose file is not a port mapping.");
                yield return (mapping.Groups["address"].Success ? mapping.Groups["address"].Value : null,
                    int.Parse(mapping.Groups["container"].Value));
            }
        }
    }

    private static int IndentOf(string line) =>
        string.IsNullOrWhiteSpace(line) ? int.MaxValue : line.Length - line.TrimStart().Length;

    [GeneratedRegex(@"^\s*image:\s*""?(?<name>[^:""\s]+)(?::(?<tag>[^""\s#]*))?")]
    private static partial Regex ImageLine();

    [GeneratedRegex(@"^\s*-\s*""?(?<value>[^""\s#]+)")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"^(?:(?<address>[^:]+):)?(?<host>\d+):(?<container>\d+)(?:/(?:tcp|udp))?$")]
    private static partial Regex PortMapping();
}
