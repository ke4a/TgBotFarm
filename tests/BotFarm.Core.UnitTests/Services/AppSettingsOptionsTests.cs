using BotFarm.Core.Abstractions;
using BotFarm.Core.Extensions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace BotFarm.Core.UnitTests.Services;

/// <summary>
/// Checks that the options filled from the app settings follow the settings the provider holds.
/// </summary>
[TestFixture]
public class AppSettingsOptionsTests
{
    private IAppSettingsStore _store = null!;
    private AppSettingsProtector _protector = null!;
    private AppSettingsProvider _provider = null!;
    private ServiceProvider _services = null!;

    [SetUp]
    public void SetUp()
    {
        _store = Substitute.For<IAppSettingsStore>();
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        var validator = Substitute.For<IAppSettingsValidator>();
        validator.Validate(Arg.Any<AppSettingsDocument>(), Arg.Any<SftpSecrets>()).Returns([]);
        _protector = TestAppSettingsProtector.Create();
        _provider = new AppSettingsProvider(_store, validator, _protector, NullLogger<AppSettingsProvider>.Instance);

        var services = new ServiceCollection();
        services.AddSingleton(_provider);
        services.AddOptions<BackupRetentionOptions>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<BackupRetentionOptions>, BackupRetentionOptionsSetup>());
        services.AddSingleton<IOptionsChangeTokenSource<BackupRetentionOptions>>(serviceProvider =>
            new AppSettingsChangeTokenSource<BackupRetentionOptions>(
                serviceProvider.GetRequiredService<AppSettingsProvider>(),
                Options.DefaultName,
                AppSettingsGroup.Backups));
        services.AddOptions<SftpOptions>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<SftpOptions>, SftpOptionsSetup>());
        services.AddSingleton<IOptionsChangeTokenSource<SftpOptions>>(serviceProvider =>
            new AppSettingsChangeTokenSource<SftpOptions>(
                serviceProvider.GetRequiredService<AppSettingsProvider>(),
                Options.DefaultName,
                AppSettingsGroup.Sftp));
        _services = services.BuildServiceProvider();
    }

    [TearDown]
    public void TearDown() => _services.Dispose();

    [Test]
    public void BackupRetentionOptions_BeforeAnySettingsAreLoaded_HaveTheDefaults()
    {
        var options = _services.GetRequiredService<IOptionsMonitor<BackupRetentionOptions>>().CurrentValue;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.KeepOnServer, Is.EqualTo(7));
            Assert.That(options.KeepRemote, Is.EqualTo(30));
        }
    }

    [Test]
    public async Task BackupRetentionOptions_AfterTheSavedSettingsLoad_HaveTheSavedCountsAndTheDefaultForTheRest()
    {
        var monitor = _services.GetRequiredService<IOptionsMonitor<BackupRetentionOptions>>();
        _ = monitor.CurrentValue;
        _store.GetAllAsync(Arg.Any<CancellationToken>())
            .Returns(StoredAppSettingsFactory.Of(new BackupSettingsDocument { Version = 1, KeepOnServer = 12 }));

        await _provider.LoadAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(monitor.CurrentValue.KeepOnServer, Is.EqualTo(12));
            Assert.That(monitor.CurrentValue.KeepRemote, Is.EqualTo(30));
        }
    }

    [Test]
    public async Task BackupRetentionOptions_AfterASave_HaveTheNewCountsAndRaiseOnChange()
    {
        var monitor = _services.GetRequiredService<IOptionsMonitor<BackupRetentionOptions>>();
        _store.GetAllAsync(Arg.Any<CancellationToken>())
            .Returns(StoredAppSettingsFactory.Of(new BackupSettingsDocument { Version = 1, KeepOnServer = 12, KeepRemote = 40 }));
        await _provider.LoadAsync();
        var changes = new List<BackupRetentionOptions>();
        using var subscription = monitor.OnChange((options, _) => changes.Add(options));

        _provider.Apply(new BackupSettingsDocument { Version = 2, KeepOnServer = 3, KeepRemote = 4 }, SftpSecrets.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(monitor.CurrentValue.KeepOnServer, Is.EqualTo(3));
            Assert.That(monitor.CurrentValue.KeepRemote, Is.EqualTo(4));
            Assert.That(changes.Select(options => (options.KeepOnServer, options.KeepRemote)), Is.EqualTo(new[] { (3, 4) }));
        }
    }

    [Test]
    public void BackupRetentionOptions_WithRetentionInConfiguration_IgnoreIt()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Backups:KeepOnServer"] = "12",
                ["Backups:KeepRemote"] = "40"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreServices(configuration, Substitute.For<IHostEnvironment>());
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptionsMonitor<BackupRetentionOptions>>().CurrentValue;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.KeepOnServer, Is.EqualTo(7));
            Assert.That(options.KeepRemote, Is.EqualTo(30));
        }
    }

    [Test]
    public void SftpOptions_BeforeAnySettingsAreLoaded_HaveTheDefaultsAndAreNotSetUp()
    {
        var options = _services.GetRequiredService<IOptionsMonitor<SftpOptions>>().CurrentValue;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.Host, Is.Null);
            Assert.That(options.Port, Is.EqualTo(22));
            Assert.That(options.RemoteFolder, Is.EqualTo("botfarm-backups"));
            Assert.That(options.Password, Is.Null);
            Assert.That(options.PrivateKey, Is.Null);
            Assert.That(options.IsConfigured, Is.False);
        }
    }

    [Test]
    public async Task SftpOptions_AfterTheSavedSettingsLoad_HaveTheConnectionAndThePlainSecrets()
    {
        var monitor = _services.GetRequiredService<IOptionsMonitor<SftpOptions>>();
        _ = monitor.CurrentValue;
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(new SftpSettingsDocument
        {
            Version = 1,
            Host = "sftp.example.com",
            Port = 2222,
            UserName = "botfarm",
            HostKeyFingerprint = "SHA256:fingerprint",
            ProtectedPassword = _protector.ProtectSftpSecret("the-password"),
            ProtectedPrivateKey = _protector.ProtectSftpSecret("the-key-text"),
            ProtectedPrivateKeyPassphrase = _protector.ProtectSftpSecret("the-passphrase")
        }));

        await _provider.LoadAsync();

        var options = monitor.CurrentValue;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.Host, Is.EqualTo("sftp.example.com"));
            Assert.That(options.Port, Is.EqualTo(2222));
            Assert.That(options.UserName, Is.EqualTo("botfarm"));
            Assert.That(options.RemoteFolder, Is.EqualTo("botfarm-backups"));
            Assert.That(options.HostKeyFingerprint, Is.EqualTo("SHA256:fingerprint"));
            Assert.That(options.Password, Is.EqualTo("the-password"));
            Assert.That(options.PrivateKey, Is.EqualTo("the-key-text"));
            Assert.That(options.PrivateKeyPassphrase, Is.EqualTo("the-passphrase"));
            Assert.That(options.IsConfigured, Is.True);
        }
    }

    [TestCase("upload/botfarm/", "upload/botfarm", "botfarm@sftp.example.com:22/upload/botfarm")]
    [TestCase("  upload/botfarm  ", "upload/botfarm", "botfarm@sftp.example.com:22/upload/botfarm")]
    [TestCase("", "botfarm-backups", "botfarm@sftp.example.com:22/botfarm-backups")]
    [TestCase(" ", "botfarm-backups", "botfarm@sftp.example.com:22/botfarm-backups")]
    [TestCase(null, "botfarm-backups", "botfarm@sftp.example.com:22/botfarm-backups")]
    [TestCase("/srv/backups", "/srv/backups", "botfarm@sftp.example.com:22/srv/backups")]
    [TestCase("/", "/", "botfarm@sftp.example.com:22/")]
    public void SftpOptions_WithASavedFolder_HaveTheNormalizedFolderAndTarget(string? folder, string expected, string target)
    {
        var monitor = _services.GetRequiredService<IOptionsMonitor<SftpOptions>>();

        _provider.Apply(
            new SftpSettingsDocument { Version = 1, Host = "sftp.example.com", UserName = "botfarm", RemoteFolder = folder },
            new SftpSecrets("the-password", null, null));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(monitor.CurrentValue.RemoteFolder, Is.EqualTo(expected));
            Assert.That(monitor.CurrentValue.Target, Is.EqualTo(target));
        }
    }

    [Test]
    public async Task SftpOptions_AfterASaveAndAReset_FollowTheSettingsAndRaiseOnChange()
    {
        var monitor = _services.GetRequiredService<IOptionsMonitor<SftpOptions>>();
        await _provider.LoadAsync();
        var changes = new List<string?>();
        using var subscription = monitor.OnChange((options, _) => changes.Add(options.Host));

        _provider.Apply(
            new SftpSettingsDocument { Version = 1, Host = "sftp.example.com" },
            new SftpSecrets("the-password", null, null));
        var saved = monitor.CurrentValue;
        _provider.Apply(AppSettingsDocument.Empty(AppSettingsGroup.Sftp), SftpSecrets.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.Host, Is.EqualTo("sftp.example.com"));
            Assert.That(saved.Password, Is.EqualTo("the-password"));
            Assert.That(monitor.CurrentValue.Host, Is.Null);
            Assert.That(monitor.CurrentValue.Password, Is.Null);
            Assert.That(changes, Is.EqualTo(new string?[] { "sftp.example.com", null }));
        }
    }

    [Test]
    public void SftpOptions_WithSftpInConfiguration_IgnoreIt()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Sftp:Host"] = "sftp.example.com",
                ["Sftp:UserName"] = "botfarm",
                ["Sftp:Password"] = "from-configuration",
                ["Sftp:RemoteFolder"] = "upload/botfarm"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreServices(configuration, Substitute.For<IHostEnvironment>());
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptionsMonitor<SftpOptions>>().CurrentValue;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.Host, Is.Null);
            Assert.That(options.Password, Is.Null);
            Assert.That(options.RemoteFolder, Is.EqualTo("botfarm-backups"));
            Assert.That(options.IsConfigured, Is.False);
        }
    }
}
