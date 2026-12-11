using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class AppSettingsProviderTests
{
    private static readonly DateTime SavedAt = new(2026, 12, 2, 7, 6, 5, DateTimeKind.Utc);

    private IAppSettingsStore _store = null!;
    private IAppSettingsValidator _validator = null!;
    private FakeLogCollector _logs = null!;
    private AppSettingsProtector _protector = null!;
    private AppSettingsProvider _provider = null!;

    [SetUp]
    public void SetUp()
    {
        _store = Substitute.For<IAppSettingsStore>();
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        _validator = Substitute.For<IAppSettingsValidator>();
        _validator.Validate(Arg.Any<AppSettingsDocument>(), Arg.Any<SftpSecrets>()).Returns([]);
        _logs = new FakeLogCollector();
        _protector = TestAppSettingsProtector.Create();
        _provider = new AppSettingsProvider(_store, _validator, _protector, new FakeLogger<AppSettingsProvider>(_logs));
    }

    [Test]
    public void BeforeLoad_NothingIsLoadedAndEveryGroupIsEmptyAtVersionZero()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_provider.IsLoaded, Is.False);
            foreach (var group in Enum.GetValues<AppSettingsGroup>())
            {
                var state = _provider.Get(group);
                Assert.That(state.Document, Is.EqualTo(AppSettingsDocument.Empty(group)));
                Assert.That(state.Document.Version, Is.Zero);
                Assert.That(state.Secrets, Is.EqualTo(SftpSecrets.None));
                Assert.That(state.IsInvalid, Is.False);
            }
        }
    }

    [Test]
    public async Task LoadAsync_WithoutStoredDocuments_IsLoadedWithEmptyGroups()
    {
        var loaded = await _provider.LoadAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(loaded, Is.True);
            Assert.That(_provider.IsLoaded, Is.True);
            Assert.That(_provider.GetSettings(AppSettingsGroup.Backups), Is.EqualTo(new BackupSettingsDocument()));
        }
    }

    [Test]
    public async Task LoadAsync_SwapsInTheStoredDocumentOfEveryGroup()
    {
        var backups = new BackupSettingsDocument
        {
            Version = 3,
            UpdatedAtUtc = SavedAt,
            UpdatedBy = "alice",
            NightlyBackupEnabled = false,
            BackupTime = "03:30",
            TimeZone = "Europe/Berlin",
            KeepOnServer = 5
        };
        var sftp = new SftpSettingsDocument
        {
            Version = 1,
            UpdatedAtUtc = SavedAt,
            UpdatedBy = "bob",
            Host = "sftp.example.test",
            Port = 2222,
            ProtectedPassword = _protector.ProtectSftpSecret("plain-password")
        };
        var app = new AppGroupSettingsDocument { Version = 2, UpdatedAtUtc = SavedAt, UpdatedBy = "carol", MemoryThresholdMb = 1024 };
        var logging = new LoggingSettingsDocument { Version = 4, UpdatedAtUtc = SavedAt, UpdatedBy = "dave", MinimumLevel = "Debug" };
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(backups, sftp, app, logging));

        await _provider.LoadAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_provider.GetSettings(AppSettingsGroup.Backups), Is.EqualTo(backups));
            Assert.That(_provider.GetSettings(AppSettingsGroup.Sftp), Is.EqualTo(sftp));
            Assert.That(_provider.GetSettings(AppSettingsGroup.App), Is.EqualTo(app));
            Assert.That(_provider.GetSettings(AppSettingsGroup.Logging), Is.EqualTo(logging));
            Assert.That(Enum.GetValues<AppSettingsGroup>().Select(group => _provider.Get(group).IsInvalid), Is.All.False);
        }
    }

    [Test]
    public async Task LoadAsync_FiresTheChangeTokenOfEveryGroup()
    {
        var fired = new List<AppSettingsGroup>();
        RegisterAll(fired);

        await _provider.LoadAsync();

        Assert.That(fired, Is.EquivalentTo(Enum.GetValues<AppSettingsGroup>()));
    }

    [Test]
    public async Task LoadAsync_WhenNothingChangedSinceTheLastLoad_FiresNoToken()
    {
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(
            new BackupSettingsDocument { Version = 2, UpdatedBy = "alice", KeepRemote = 12 },
            new SftpSettingsDocument { Version = 1, Host = "sftp.example.test", ProtectedPassword = _protector.ProtectSftpSecret("plain-password") }));
        await _provider.LoadAsync();
        var fired = new List<AppSettingsGroup>();
        RegisterAll(fired);

        await _provider.LoadAsync();

        Assert.That(fired, Is.Empty);
    }

    [Test]
    public async Task LoadAsync_WhenOnlyOneGroupChangedSinceTheLastLoad_FiresOnlyItsToken()
    {
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(
            new BackupSettingsDocument { Version = 2, KeepRemote = 12 },
            new AppGroupSettingsDocument { Version = 1, RestartEveryHours = 24 }));
        await _provider.LoadAsync();
        var fired = new List<AppSettingsGroup>();
        RegisterAll(fired);
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(
            new BackupSettingsDocument { Version = 2, KeepRemote = 12 },
            new AppGroupSettingsDocument { Version = 2, RestartEveryHours = 12 }));

        await _provider.LoadAsync();

        Assert.That(fired, Is.EqualTo(new[] { AppSettingsGroup.App }));
    }

    [Test]
    public async Task LoadAsync_WhenOnlyTheGroupBecameInvalid_FiresItsToken()
    {
        var stored = new BackupSettingsDocument { Version = 2, KeepOnServer = 400 };
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(stored));
        await _provider.LoadAsync();
        var fired = new List<AppSettingsGroup>();
        RegisterAll(fired);
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns([new StoredAppSettings(stored, new FormatException("Unreadable."))]);

        await _provider.LoadAsync();

        Assert.That(fired, Is.EqualTo(new[] { AppSettingsGroup.Backups }));
    }

    [Test]
    public async Task LoadAsync_WhenAListenerThrows_StillLoadsLogsTheExceptionAndFiresTheOtherTokens()
    {
        var failure = new InvalidOperationException("The listener failed.");
        var fired = new List<AppSettingsGroup>();
        _provider.GetChangeToken(AppSettingsGroup.Backups).RegisterChangeCallback(_ => throw failure, null);
        _provider.GetChangeToken(AppSettingsGroup.Sftp).RegisterChangeCallback(_ => fired.Add(AppSettingsGroup.Sftp), null);
        _provider.GetChangeToken(AppSettingsGroup.Logging).RegisterChangeCallback(_ => fired.Add(AppSettingsGroup.Logging), null);

        var loaded = await _provider.LoadAsync();

        var error = _logs.GetSnapshot().Single(entry => entry.Level == LogLevel.Error);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(loaded, Is.True);
            Assert.That(_provider.IsLoaded, Is.True);
            Assert.That(fired, Is.EquivalentTo(new[] { AppSettingsGroup.Sftp, AppSettingsGroup.Logging }));
            Assert.That(error.Exception, Is.TypeOf<AggregateException>().And.Property("InnerExceptions").Contains(failure));
            Assert.That(error.Message, Does.Contain("Backups"));
        }
    }

    [Test]
    public async Task Apply_WhenAListenerThrows_StillSwapsTheGroupAndLogsTheException()
    {
        await _provider.LoadAsync();
        var failure = new InvalidOperationException("The listener failed.");
        _provider.GetChangeToken(AppSettingsGroup.App).RegisterChangeCallback(_ => throw failure, null);

        _provider.Apply(new AppGroupSettingsDocument { Version = 1, RestartEveryHours = 24 }, SftpSecrets.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(((AppGroupSettingsDocument)_provider.GetSettings(AppSettingsGroup.App)).RestartEveryHours, Is.EqualTo(24));
            Assert.That(
                _logs.GetSnapshot().Single(entry => entry.Level == LogLevel.Error).Exception,
                Is.TypeOf<AggregateException>().And.Property("InnerExceptions").Contains(failure));
        }
    }

    [Test]
    public async Task LoadAsync_ADocumentThatCouldNotBeRead_IsInvalidWithItsVersionAndLogsTheException()
    {
        var failure = new FormatException("The version is not a number.");
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new StoredAppSettings(new BackupSettingsDocument { Version = 3 }, failure),
            new StoredAppSettings(new LoggingSettingsDocument { Version = 1, MinimumLevel = "Debug" })
        ]);

        var loaded = await _provider.LoadAsync();

        var error = _logs.GetSnapshot().Single(entry => entry.Level == LogLevel.Error);
        var logging = _provider.Get(AppSettingsGroup.Logging);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(loaded, Is.True);
            Assert.That(_provider.Get(AppSettingsGroup.Backups), Is.EqualTo(
                new AppSettingsProvider.GroupState(new BackupSettingsDocument { Version = 3 }, SftpSecrets.None, true)));
            Assert.That(error.Exception, Is.SameAs(failure));
            Assert.That(error.Message, Does.Contain("Backups"));
            Assert.That(logging.IsInvalid, Is.False);
            Assert.That(((LoggingSettingsDocument)logging.Document).MinimumLevel, Is.EqualTo("Debug"));
        }
    }

    [Test]
    public async Task LoadAsync_ADocumentThatFailsValidation_IsInvalidAsAWholeKeepsItsLastSaveAndLogsAnError()
    {
        var savedAt = new DateTime(2026, 11, 28, 5, 0, 0, DateTimeKind.Utc);
        var stored = new BackupSettingsDocument { Version = 2, UpdatedBy = "alice", UpdatedAtUtc = savedAt, KeepOnServer = 400, KeepRemote = 12 };
        var logging = new LoggingSettingsDocument { Version = 1, MinimumLevel = "Debug" };
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(stored, logging));
        _validator.Validate(stored, Arg.Any<SftpSecrets>())
            .Returns([new AppSettingsFieldFailure("KeepOnServer", "Use a whole number from 1 to 365.")]);

        await _provider.LoadAsync();

        var error = _logs.GetSnapshot().Single(entry => entry.Level == LogLevel.Error);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_provider.Get(AppSettingsGroup.Backups), Is.EqualTo(
                new AppSettingsProvider.GroupState(
                    new BackupSettingsDocument { Version = 2, UpdatedBy = "alice", UpdatedAtUtc = savedAt },
                    SftpSecrets.None,
                    true)));
            Assert.That(error.Message, Does.Contain("Backups").And.Contain("Use a whole number from 1 to 365."));
            Assert.That(_provider.Get(AppSettingsGroup.Logging).Document, Is.EqualTo(logging));
            Assert.That(_provider.Get(AppSettingsGroup.Logging).IsInvalid, Is.False);
        }
    }

    [Test]
    public async Task LoadAsync_SftpSecrets_AreUnprotectedForTheOptionsAndKeptOutOfTheLogs()
    {
        var stored = new SftpSettingsDocument
        {
            Version = 2,
            Host = "sftp.example.com",
            ProtectedPassword = _protector.ProtectSftpSecret("plain-password"),
            ProtectedPrivateKey = _protector.ProtectSftpSecret("plain-key")
        };
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(stored));

        await _provider.LoadAsync();

        var state = _provider.Get(AppSettingsGroup.Sftp);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(state.Secrets, Is.EqualTo(new SftpSecrets("plain-password", "plain-key", null)));
            Assert.That(state.Document, Is.EqualTo(stored));
            Assert.That(state.IsInvalid, Is.False);
            Assert.That(state.Secrets.ToString(), Does.Not.Contain("plain-"));
            Assert.That(_logs.GetSnapshot(), Is.Empty);
        }
    }

    [Test]
    public async Task LoadAsync_ChecksTheSftpSettingsWithTheirPlainSecrets()
    {
        var stored = new SftpSettingsDocument
        {
            Version = 2,
            ProtectedPrivateKey = _protector.ProtectSftpSecret("plain-key"),
            ProtectedPrivateKeyPassphrase = _protector.ProtectSftpSecret("plain-passphrase")
        };
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(stored));

        await _provider.LoadAsync();

        _validator.Received(1).Validate(stored, new SftpSecrets(null, "plain-key", "plain-passphrase"));
    }

    [Test]
    public async Task LoadAsync_ASecretThatCannotBeUnprotected_IsLoggedAsAnErrorWithItsExceptionAndTreatedAsNotStored()
    {
        var otherKeyRing = TestAppSettingsProtector.Create();
        var stored = new SftpSettingsDocument
        {
            Version = 2,
            Host = "sftp.example.com",
            ProtectedPassword = otherKeyRing.ProtectSftpSecret("lost-password"),
            ProtectedPrivateKey = _protector.ProtectSftpSecret("plain-key")
        };
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(stored));

        var loaded = await _provider.LoadAsync();

        var error = _logs.GetSnapshot().Single(entry => entry.Level == LogLevel.Error);
        var state = _provider.Get(AppSettingsGroup.Sftp);
        var messages = string.Join('\n', _logs.GetSnapshot().Select(entry => entry.Message + entry.Exception?.Message));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(loaded, Is.True);
            Assert.That(error.Exception, Is.InstanceOf<System.Security.Cryptography.CryptographicException>());
            Assert.That(error.Message, Does.Contain("Password").And.Contain("Sftp"));
            Assert.That(state.Document, Is.EqualTo(stored with { ProtectedPassword = null }));
            Assert.That(state.Secrets, Is.EqualTo(new SftpSecrets(null, "plain-key", null)));
            Assert.That(state.IsInvalid, Is.False);
            Assert.That(messages, Does.Not.Contain("lost-password").And.Not.Contain("plain-key"));
        }
    }

    [Test]
    public async Task LoadAsync_FillsOptionsThatReadTheProvider_AndTheTokenSourceRefreshesThem()
    {
        var options = new ServiceCollection()
            .AddSingleton(_provider)
            .AddOptions<DemoOptions>()
            .Services
            .AddSingleton<IConfigureOptions<DemoOptions>>(serviceProvider =>
                new ConfigureOptions<DemoOptions>(demo =>
                    demo.KeepOnServer = ((BackupSettingsDocument)serviceProvider.GetRequiredService<AppSettingsProvider>()
                        .GetSettings(AppSettingsGroup.Backups)).KeepOnServer ?? 7))
            .AddSingleton<IOptionsChangeTokenSource<DemoOptions>>(serviceProvider =>
                new AppSettingsChangeTokenSource<DemoOptions>(
                    serviceProvider.GetRequiredService<AppSettingsProvider>(),
                    Options.DefaultName,
                    AppSettingsGroup.Backups))
            .BuildServiceProvider();
        var monitor = options.GetRequiredService<IOptionsMonitor<DemoOptions>>();
        Assert.That(monitor.CurrentValue.KeepOnServer, Is.EqualTo(7));
        _store.GetAllAsync(Arg.Any<CancellationToken>())
            .Returns(StoredAppSettingsFactory.Of(new BackupSettingsDocument { Version = 1, KeepOnServer = 12 }));

        await _provider.LoadAsync();

        Assert.That(monitor.CurrentValue.KeepOnServer, Is.EqualTo(12));
    }

    [Test]
    public async Task LoadAsync_WhenTheStoreCannotBeRead_KeepsTheDefaultsLogsTheExceptionAndFiresNothing()
    {
        var failure = new PersistenceException("The store is down.");
        _store.GetAllAsync(Arg.Any<CancellationToken>()).ThrowsAsync(failure);
        var fired = 0;
        _provider.GetChangeToken(AppSettingsGroup.Backups).RegisterChangeCallback(_ => fired++, null);

        var loaded = await _provider.LoadAsync();

        var warning = _logs.GetSnapshot().Single(entry => entry.Level == LogLevel.Warning);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(loaded, Is.False);
            Assert.That(_provider.IsLoaded, Is.False);
            Assert.That(_provider.GetSettings(AppSettingsGroup.Backups), Is.EqualTo(new BackupSettingsDocument()));
            Assert.That(fired, Is.Zero);
            Assert.That(warning.Exception, Is.SameAs(failure));
        }
    }

    [Test]
    public async Task LoadAsync_WhenAReloadFails_KeepsTheSettingsLoadedBefore()
    {
        _store.GetAllAsync(Arg.Any<CancellationToken>())
            .Returns(StoredAppSettingsFactory.Of(new BackupSettingsDocument { Version = 1, KeepOnServer = 12 }));
        await _provider.LoadAsync();
        _store.GetAllAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new PersistenceException("The store is down."));

        var loaded = await _provider.LoadAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(loaded, Is.False);
            Assert.That(_provider.IsLoaded, Is.True);
            Assert.That(((BackupSettingsDocument)_provider.GetSettings(AppSettingsGroup.Backups)).KeepOnServer, Is.EqualTo(12));
        }
    }

    [Test]
    public async Task LoadAsync_WhenCancelled_ThrowsInsteadOfReportingAFailedLoad()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        _store.GetAllAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new OperationCanceledException(cancellation.Token));

        await Assert.ThrowsAsync<OperationCanceledException>(() => _provider.LoadAsync(cancellation.Token));
        Assert.That(_logs.GetSnapshot(), Is.Empty);
    }

    [Test]
    public async Task Apply_SwapsInTheGroupAndFiresOnlyTheTokensThatReadIt()
    {
        await _provider.LoadAsync();
        var backupsFired = 0;
        var appFired = 0;
        var jobsFired = 0;
        _provider.GetChangeToken(AppSettingsGroup.Backups).RegisterChangeCallback(_ => backupsFired++, null);
        _provider.GetChangeToken(AppSettingsGroup.App).RegisterChangeCallback(_ => appFired++, null);
        _provider.GetChangeToken(AppSettingsGroup.Backups, AppSettingsGroup.App)
            .RegisterChangeCallback(_ => jobsFired++, null);
        var saved = new AppGroupSettingsDocument { Version = 1, UpdatedAtUtc = SavedAt, UpdatedBy = "alice", RestartEveryHours = 24 };

        _provider.Apply(saved, SftpSecrets.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_provider.GetSettings(AppSettingsGroup.App), Is.EqualTo(saved));
            Assert.That(backupsFired, Is.Zero);
            Assert.That(appFired, Is.EqualTo(1));
            Assert.That(jobsFired, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Apply_AnInvalidGroupWithAValidDocument_RecoversIt()
    {
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(
            [new StoredAppSettings(new LoggingSettingsDocument { Version = 3 }, new FormatException("Unreadable."))]);
        await _provider.LoadAsync();

        _provider.Apply(new LoggingSettingsDocument { Version = 4, MinimumLevel = "Debug" }, SftpSecrets.None);

        Assert.That(_provider.Get(AppSettingsGroup.Logging).IsInvalid, Is.False);
    }

    [Test]
    public async Task GetChangeToken_AfterItFired_ReturnsAFreshTokenThatFiresOnTheNextChange()
    {
        await _provider.LoadAsync();
        var first = _provider.GetChangeToken(AppSettingsGroup.App);
        _provider.Apply(AppSettingsDocument.Empty(AppSettingsGroup.App), SftpSecrets.None);

        var second = _provider.GetChangeToken(AppSettingsGroup.App);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first.HasChanged, Is.True);
            Assert.That(second.HasChanged, Is.False);
        }

        _provider.Apply(AppSettingsDocument.Empty(AppSettingsGroup.App), SftpSecrets.None);
        Assert.That(second.HasChanged, Is.True);
    }

    private void RegisterAll(List<AppSettingsGroup> fired)
    {
        foreach (var group in Enum.GetValues<AppSettingsGroup>())
        {
            var captured = group;
            _provider.GetChangeToken(group).RegisterChangeCallback(_ => fired.Add(captured), null);
        }
    }

    private sealed class DemoOptions
    {
        public int KeepOnServer { get; set; }
    }
}
