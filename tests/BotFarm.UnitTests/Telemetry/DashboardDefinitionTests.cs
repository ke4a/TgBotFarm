using BotFarm.Core.Telemetry;
using BotFarm.Health;
using BotFarm.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BotFarm.UnitTests.Telemetry;

/// <summary>
/// Reads the Grafana dashboard committed in <c>monitoring/grafana/dashboards/botfarm-dashboard.json</c> and checks that it
/// has the BotFarm UID, queries only the metrics the app exports and reaches them through the datasource variable.
/// </summary>
[TestFixture]
public partial class DashboardDefinitionTests
{
    private const string DatasourceUid = "${datasource}";

    /// <summary>
    /// The metric names as the monitoring service stores them, from the app's instruments.
    /// </summary>
    private static readonly IReadOnlyList<string> StoredMetricNames = ReadStoredMetricNames();

    private JsonObject _dashboard = null!;

    [OneTimeSetUp]
    public void LoadDashboard()
    {
        var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "monitoring", "grafana",
            "dashboards", "botfarm-dashboard.json");
        _dashboard = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    }

    /// <summary>
    /// Creates the app's instruments on a meter factory of its own and names each as the monitoring service stores it.
    /// </summary>
    private static List<string> ReadStoredMetricNames()
    {
        using var provider = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meterFactory = provider.GetRequiredService<IMeterFactory>();
        var instruments = new List<Instrument>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, _) =>
            {
                if (ReferenceEquals(instrument.Meter.Scope, meterFactory))
                {
                    instruments.Add(instrument);
                }
            }
        };
        listener.Start();

        _ = new UpdateMetrics(meterFactory);
        _ = new BotEventMetrics(meterFactory);
        _ = new AppMemoryMetrics(meterFactory, Substitute.For<IOptionsMonitor<MemoryCheckOptions>>());

        return instruments.SelectMany(StoredNames).ToList();
    }

    /// <summary>
    /// The names under which the monitoring service stores <paramref name="instrument"/>: dots become underscores,
    /// the unit and the kind are appended, and a histogram is stored as its buckets, sum and count.
    /// </summary>
    private static IEnumerable<string> StoredNames(Instrument instrument)
    {
        var unit = instrument.Unit switch
        {
            "s" => "_seconds",
            "By" => "_bytes",
            ['{', .., '}'] => "",
            _ => throw new NotSupportedException($"'{instrument.Name}' has the unit '{instrument.Unit}'.")
        };
        var name = instrument.Name.Replace('.', '_') + unit;
        var kind = instrument.GetType().GetGenericTypeDefinition();

        if (kind == typeof(Counter<>))
        {
            return [name + "_total"];
        }

        if (kind == typeof(Histogram<>))
        {
            return [name + "_bucket", name + "_sum", name + "_count"];
        }

        if (kind == typeof(ObservableGauge<>))
        {
            return [name];
        }

        throw new NotSupportedException($"'{instrument.Name}' is a {instrument.GetType().Name}.");
    }

    private IEnumerable<JsonObject> Panels => _dashboard["panels"]!.AsArray().Select(panel => panel!.AsObject());

    private IEnumerable<JsonObject> QueryAnnotations =>
        _dashboard["annotations"]!["list"]!.AsArray().Select(annotation => annotation!.AsObject())
            .Where(annotation => annotation["datasource"]?["type"]?.GetValue<string>() == "prometheus");

    private IEnumerable<JsonObject> Variables =>
        _dashboard["templating"]!["list"]!.AsArray().Select(variable => variable!.AsObject());

    [Test]
    public void Uid_IsBotfarm()
    {
        Assert.That(_dashboard["uid"]?.GetValue<string>(), Is.EqualTo("botfarm"));
    }

    [Test]
    public void EveryPanelAndQuery_UsesTheDatasourceVariable()
    {
        using (Assert.EnterMultipleScope())
        {
            foreach (var panel in Panels)
            {
                Assert.That(DatasourceUidOf(panel), Is.EqualTo(DatasourceUid), Title(panel));
                Assert.That(panel["datasource"]?["type"]?.GetValue<string>(), Is.EqualTo("prometheus"), Title(panel));
                foreach (var target in Targets(panel))
                {
                    Assert.That(DatasourceUidOf(target), Is.EqualTo(DatasourceUid), Title(panel));
                }
            }
        }
    }

    [Test]
    public void EveryQuery_UsesOnlyExportedMetricNames()
    {
        var queries = Panels.SelectMany(Targets).Select(target => target["expr"]!.GetValue<string>())
            .Concat(Variables.Select(QueryOf).OfType<string>())
            .Concat(QueryAnnotations.Select(annotation => annotation["expr"]!.GetValue<string>()))
            .ToList();
        var names = queries.SelectMany(query => MetricName().Matches(query).Select(match => match.Value)) .Distinct() .ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(names, Is.Not.Empty);
            Assert.That(names, Is.SubsetOf(StoredMetricNames));
        }
    }

    private static IEnumerable<JsonObject> Targets(JsonObject panel) =>
        panel["targets"]!.AsArray().Select(target => target!.AsObject());

    private static string? Title(JsonObject panel) => panel["title"]?.GetValue<string>();

    private static string? DatasourceUidOf(JsonObject node) => node["datasource"]?["uid"]?.GetValue<string>();

    private static string? QueryOf(JsonObject variable) => variable["query"] switch
    {
        JsonObject query => query["query"]?.GetValue<string>(),
        JsonValue query => query.GetValue<string>(),
        _ => null
    };

    [GeneratedRegex(@"\bbotfarm_[a-z_]+")]
    private static partial Regex MetricName();
}
