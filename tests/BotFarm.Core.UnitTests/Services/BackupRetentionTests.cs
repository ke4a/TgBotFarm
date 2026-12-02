using BotFarm.Core.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class BackupRetentionTests
{
    private const string KeepOnServerKey = "Backups:KeepOnServer";
    private const string KeepRemoteKey = "Backups:KeepRemote";

    private FakeLogCollector _logs = null!;

    [SetUp]
    public void SetUp() => _logs = new FakeLogCollector();

    [Test]
    public void Constructor_WithoutTheSettings_UsesTheDefaultsWithoutWarning()
    {
        var retention = Create(new Dictionary<string, string?>());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(retention.KeepOnServer, Is.EqualTo(7));
            Assert.That(retention.KeepRemote, Is.EqualTo(30));
            Assert.That(_logs.GetSnapshot(), Is.Empty);
        }
    }

    [TestCase("")]
    [TestCase("   ")]
    public void Constructor_WithEmptyValues_UsesTheDefaultsWithoutWarning(string value)
    {
        var retention = Create(new Dictionary<string, string?>
        {
            [KeepOnServerKey] = value,
            [KeepRemoteKey] = value
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(retention.KeepOnServer, Is.EqualTo(7));
            Assert.That(retention.KeepRemote, Is.EqualTo(30));
            Assert.That(_logs.GetSnapshot(), Is.Empty);
        }
    }

    [TestCase("1", 1)]
    [TestCase("365", 365)]
    [TestCase("12", 12)]
    public void Constructor_WithValidValues_UsesThem(string value, int expected)
    {
        var retention = Create(new Dictionary<string, string?>
        {
            [KeepOnServerKey] = value,
            [KeepRemoteKey] = value
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(retention.KeepOnServer, Is.EqualTo(expected));
            Assert.That(retention.KeepRemote, Is.EqualTo(expected));
            Assert.That(_logs.GetSnapshot(), Is.Empty);
        }
    }

    [TestCase("0")]
    [TestCase("366")]
    [TestCase("abc")]
    [TestCase("2.5")]
    [TestCase("-1")]
    public void Constructor_WithAnInvalidKeepOnServer_UsesTheDefaultAndWarnsOnce(string value)
    {
        var retention = Create(new Dictionary<string, string?> { [KeepOnServerKey] = value });

        var warning = _logs.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(retention.KeepOnServer, Is.EqualTo(7));
            Assert.That(retention.KeepRemote, Is.EqualTo(30));
            Assert.That(warning.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(warning.Message, Is.EqualTo(
                $"Setting 'Backups:KeepOnServer' has invalid value '{value}'. Use a whole number from 1 to 365; using the default 7."));
        }
    }

    [TestCase("0")]
    [TestCase("366")]
    [TestCase("abc")]
    [TestCase("2.5")]
    [TestCase("-1")]
    public void Constructor_WithAnInvalidKeepRemote_UsesTheDefaultAndWarnsOnce(string value)
    {
        var retention = Create(new Dictionary<string, string?> { [KeepRemoteKey] = value });

        var warning = _logs.GetSnapshot().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(retention.KeepOnServer, Is.EqualTo(7));
            Assert.That(retention.KeepRemote, Is.EqualTo(30));
            Assert.That(warning.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(warning.Message, Is.EqualTo(
                $"Setting 'Backups:KeepRemote' has invalid value '{value}'. Use a whole number from 1 to 365; using the default 30."));
        }
    }

    [Test]
    public void Constructor_WithBothSettingsInvalid_WarnsOncePerSettingWithItsStructuredValues()
    {
        Create(new Dictionary<string, string?>
        {
            [KeepOnServerKey] = "abc",
            [KeepRemoteKey] = "0"
        });

        var warnings = _logs.GetSnapshot();
        Assert.That(warnings, Has.Count.EqualTo(2));
        using (Assert.EnterMultipleScope())
        {
            AssertStructuredValues(warnings[0], KeepOnServerKey, "abc", 7);
            AssertStructuredValues(warnings[1], KeepRemoteKey, "0", 30);
        }
    }

    private static void AssertStructuredValues(FakeLogRecord warning, string setting, string value, int defaultValue)
    {
        Assert.That(warning.GetStructuredStateValue("Setting"), Is.EqualTo(setting));
        Assert.That(warning.GetStructuredStateValue("Value"), Is.EqualTo(value));
        Assert.That(warning.GetStructuredStateValue("Minimum"), Is.EqualTo("1"));
        Assert.That(warning.GetStructuredStateValue("Maximum"), Is.EqualTo("365"));
        Assert.That(warning.GetStructuredStateValue("Default"), Is.EqualTo(defaultValue.ToString()));
    }

    [Test]
    public void Options_ReadSeveralTimes_WarnOnce()
    {
        using var provider = CreateProvider(new Dictionary<string, string?> { [KeepOnServerKey] = "abc" });

        provider.GetRequiredService<BackupRetention>();
        provider.GetRequiredService<IOptions<BackupRetentionOptions>>().Value.ToString();
        provider.GetRequiredService<IOptionsMonitor<BackupRetentionOptions>>().CurrentValue.ToString();

        Assert.That(_logs.GetSnapshot(), Has.Count.EqualTo(1));
    }

    private BackupRetention Create(Dictionary<string, string?> values)
    {
        using var provider = CreateProvider(values);
        return provider.GetRequiredService<BackupRetention>();
    }

    private ServiceProvider CreateProvider(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddOptions<BackupRetentionOptions>();
        services.AddSingleton<IConfigureOptions<BackupRetentionOptions>>(
            new BackupRetentionOptionsSetup(configuration, new FakeLogger<BackupRetention>(_logs)));
        services.AddSingleton<BackupRetention>();
        return services.BuildServiceProvider();
    }
}
