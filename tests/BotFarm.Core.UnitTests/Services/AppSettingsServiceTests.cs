using System.Globalization;
using System.Reflection;
using System.Text.Json;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class AppSettingsServiceTests
{
    private static readonly DateTime EarlierSave = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    private IAppSettingsStore _store = null!;
    private IAppSettingsValidator _validator = null!;
    private ManualTimeProvider _clock = null!;
    private FakeLogCollector _logs = null!;
    private AppSettingsProtector _protector = null!;
    private AppSettingsProvider _provider = null!;
    private AppSettingsService _sut = null!;
    private List<AppSettingsDocument> _written = null!;
    private IAdminHistory _history = null!;
    private List<AdminHistoryEntry> _entries = null!;

    [SetUp]
    public void SetUp()
    {
        _store = Substitute.For<IAppSettingsStore>();
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        _written = [];
        _store.ReplaceAsync(Arg.Do<AppSettingsDocument>(_written.Add), Arg.Any<CancellationToken>());
        _validator = Substitute.For<IAppSettingsValidator>();
        _validator.Validate(Arg.Any<AppSettingsDocument>(), Arg.Any<SftpSecrets>()).Returns([]);
        _clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 3, 10, 20, 30, 123, TimeSpan.Zero).AddTicks(4567));
        _logs = new FakeLogCollector();
        _protector = TestAppSettingsProtector.Create();
        _provider = new AppSettingsProvider(_store, _validator, _protector, new FakeLogger<AppSettingsProvider>(_logs));
        _history = Substitute.For<IAdminHistory>();
        _entries = [];
        _history.RecordAsync(Arg.Do<AdminHistoryEntry>(_entries.Add));
        _sut = new AppSettingsService(_provider, _store, _validator, _protector, _clock, _history, new FakeLogger<AppSettingsService>(_logs));
    }

    [Test]
    public async Task IsLoaded_FollowsTheProvider()
    {
        Assert.That(_sut.IsLoaded, Is.False);

        await _provider.LoadAsync();

        Assert.That(_sut.IsLoaded, Is.True);
    }

    [Test]
    public async Task SaveAsync_StampsAndStoresTheWholeDocumentAndReturnsIt()
    {
        await LoadAsync();

        var result = await _sut.SaveAsync(new BackupSettingsDocument { KeepOnServer = 10 }, "alice");

        var expected = new BackupSettingsDocument
        {
            Version = 1,
            UpdatedAtUtc = new DateTime(2026, 12, 3, 10, 20, 30, 123, DateTimeKind.Utc),
            UpdatedBy = "alice",
            KeepOnServer = 10
        };
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Saved(expected)));
            Assert.That(_sut.GetSettings(AppSettingsGroup.Backups), Is.EqualTo(expected));
            Assert.That(_written.Single(), Is.EqualTo(expected));
        }
    }

    [Test]
    public async Task SaveAsync_KeepsEveryNullFieldNotSavedAndEveryOtherFieldAsSent()
    {
        await LoadAsync(new BackupSettingsDocument { Version = 2, UpdatedBy = "bob", KeepOnServer = 3, KeepRemote = 40, TimeZone = "Europe/Berlin" });

        var result = await _sut.SaveAsync(
            new BackupSettingsDocument { Version = 2, KeepOnServer = 3, KeepRemote = 50, BackupTime = "03:30" },
            "alice");

        var saved = (BackupSettingsDocument)((AppSettingsSaveResult.Saved)result).Settings;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.Version, Is.EqualTo(3));
            Assert.That(saved.KeepOnServer, Is.EqualTo(3));
            Assert.That(saved.KeepRemote, Is.EqualTo(50));
            Assert.That(saved.BackupTime, Is.EqualTo("03:30"));
            Assert.That(saved.TimeZone, Is.Null);
            Assert.That(saved.NightlyBackupEnabled, Is.Null);
        }
    }

    [Test]
    public async Task SaveAsync_SavesTheDocumentOfEveryGroup()
    {
        await LoadAsync();

        var sftp = await _sut.SaveAsync(new SftpSettingsDocument { Host = "sftp.example.test", Port = 2222 }, "alice");
        var app = await _sut.SaveAsync(new AppGroupSettingsDocument { MemoryThresholdMb = 2048, RestartEveryHours = 24 }, "alice");
        var logging = await _sut.SaveAsync(new LoggingSettingsDocument { MinimumLevel = "Debug" }, "alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(((SftpSettingsDocument)((AppSettingsSaveResult.Saved)sftp).Settings).Port, Is.EqualTo(2222));
            Assert.That(((AppGroupSettingsDocument)((AppSettingsSaveResult.Saved)app).Settings).MemoryThresholdMb, Is.EqualTo(2048));
            Assert.That(((LoggingSettingsDocument)((AppSettingsSaveResult.Saved)logging).Settings).MinimumLevel, Is.EqualTo("Debug"));
            Assert.That(_written.Select(document => document.Group), Is.EqualTo(Enum.GetValues<AppSettingsGroup>().Where(group => group != AppSettingsGroup.Backups)));
        }
    }

    [Test]
    public async Task SaveAsync_FiresTheChangeTokenOfTheGroup()
    {
        await LoadAsync();
        var fired = new List<AppSettingsGroup>();
        _provider.GetChangeToken(AppSettingsGroup.Backups).RegisterChangeCallback(_ => fired.Add(AppSettingsGroup.Backups), null);
        _provider.GetChangeToken(AppSettingsGroup.App).RegisterChangeCallback(_ => fired.Add(AppSettingsGroup.App), null);

        await _sut.SaveAsync(new BackupSettingsDocument { KeepRemote = 90 }, "alice");

        Assert.That(fired, Is.EqualTo(new[] { AppSettingsGroup.Backups }));
    }

    [Test]
    public async Task SaveAsync_WhenASettingIsInvalid_NamesEachFieldAndChangesNothing()
    {
        await LoadAsync();
        var failures = new[]
        {
            new AppSettingsFieldFailure("KeepOnServer", "Use a whole number from 1 to 365."),
            new AppSettingsFieldFailure("BackupTime", "Use 24-hour HH:mm.")
        };
        _validator.Validate(Arg.Any<AppSettingsDocument>(), Arg.Any<SftpSecrets>()).Returns(failures);
        var fired = 0;
        _provider.GetChangeToken(AppSettingsGroup.Backups).RegisterChangeCallback(_ => fired++, null);

        var result = await _sut.SaveAsync(new BackupSettingsDocument { KeepOnServer = 0 }, "alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Invalid(failures)));
            Assert.That(_sut.GetSettings(AppSettingsGroup.Backups), Is.EqualTo(new BackupSettingsDocument()));
            Assert.That(fired, Is.Zero);
        }

        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default);
    }

    [Test]
    public async Task SaveAsync_ForAnOutdatedVersion_ReturnsTheCurrentSettingsAsAConflictAndChangesNothing()
    {
        var stored = new BackupSettingsDocument { Version = 2, UpdatedBy = "bob", KeepOnServer = 3 };
        await LoadAsync(stored);

        var result = await _sut.SaveAsync(new BackupSettingsDocument { Version = 1, KeepOnServer = 9 }, "alice");

        Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Conflict(stored)));
        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default);
    }

    [Test]
    public async Task SaveAsync_BeforeTheFirstLoad_ReturnsNotLoadedAndWritesNothing()
    {
        var result = await _sut.SaveAsync(new BackupSettingsDocument { KeepOnServer = 9 }, "alice");

        Assert.That(result, Is.TypeOf<AppSettingsSaveResult.NotLoaded>());
        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default);
    }

    [TestCase(typeof(TimeoutException))]
    [TestCase(typeof(IOException))]
    [TestCase(typeof(InvalidOperationException))]
    public async Task SaveAsync_WhenTheStoreFails_ReturnsFailedLogsTheExceptionAndChangesNothing(Type errorType)
    {
        await LoadAsync();
        var failure = (Exception)Activator.CreateInstance(errorType, "The store is down.")!;
        _store.ReplaceAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<CancellationToken>()).ThrowsAsync(failure);
        var fired = 0;
        _provider.GetChangeToken(AppSettingsGroup.Backups).RegisterChangeCallback(_ => fired++, null);

        var result = await _sut.SaveAsync(new BackupSettingsDocument { KeepOnServer = 9 }, "alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.TypeOf<AppSettingsSaveResult.Failed>());
            Assert.That(_logs.GetSnapshot().Single(entry => entry.Level == LogLevel.Warning).Exception, Is.SameAs(failure));
            Assert.That(_sut.GetSettings(AppSettingsGroup.Backups).Version, Is.Zero);
            Assert.That(fired, Is.Zero);
            Assert.That(AuditEntries(), Is.Empty);
        }
    }

    [Test]
    public async Task SaveAsync_LogsOneInformationEntryWithTheAdministratorTheGroupAndTheSavedSettings()
    {
        await LoadAsync(new BackupSettingsDocument { Version = 1, UpdatedBy = "bob", KeepRemote = 40 });

        await _sut.SaveAsync(new BackupSettingsDocument { Version = 1, KeepOnServer = 10, KeepRemote = 40, BackupTime = "03:30" }, "alice");

        var entry = AuditEntries().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(State(entry, "Administrator"), Is.EqualTo("alice"));
            Assert.That(State(entry, "Group"), Is.EqualTo("Backups"));
            Assert.That(entry.Message, Does.Contain("KeepOnServer = 10").And.Contain("KeepRemote = 40").And.Contain("BackupTime = 03:30"));
        }
    }

    [Test]
    public async Task SaveAsync_WhenEverySettingIsAsSaved_ReturnsTheCurrentSettingsWithoutWritingLoggingOrFiringTokens()
    {
        var stored = new BackupSettingsDocument { Version = 2, UpdatedAtUtc = EarlierSave, UpdatedBy = "bob", KeepOnServer = 3 };
        await LoadAsync(stored);
        var fired = 0;
        _provider.GetChangeToken(AppSettingsGroup.Backups).RegisterChangeCallback(_ => fired++, null);

        var result = await _sut.SaveAsync(new BackupSettingsDocument { Version = 2, KeepOnServer = 3 }, "alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Saved(stored)));
            Assert.That(AuditEntries(), Is.Empty);
            Assert.That(fired, Is.Zero);
        }

        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default);
    }

    [Test]
    public async Task SaveAsync_OfAGroupWithNothingSavedAndNothingSet_WritesNothing()
    {
        await LoadAsync();

        var result = await _sut.SaveAsync(new BackupSettingsDocument(), "alice");

        Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Saved(new BackupSettingsDocument())));
        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default);
    }

    [Test]
    public async Task SaveAsync_WhenAStaleVersionCarriesTheSavedSettings_ReturnsAConflict()
    {
        await LoadAsync(new BackupSettingsDocument { Version = 2, KeepOnServer = 3 });

        var result = await _sut.SaveAsync(new BackupSettingsDocument { Version = 1, KeepOnServer = 3 }, "alice");

        Assert.That(result, Is.TypeOf<AppSettingsSaveResult.Conflict>());
    }

    [Test]
    public async Task SaveAsync_OverSettingsThatWereInvalid_StoresAtTheirVersionEvenWhenNothingIsSet()
    {
        await LoadInvalidAsync(new BackupSettingsDocument { Version = 3, KeepOnServer = 400 });
        Assert.That(_sut.IsInvalid(AppSettingsGroup.Backups), Is.True);

        var result = await _sut.SaveAsync(new BackupSettingsDocument { Version = 3 }, "alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(((AppSettingsSaveResult.Saved)result).Settings.Version, Is.EqualTo(4));
            Assert.That(_written.Single().Version, Is.EqualTo(4));
            Assert.That(_sut.IsInvalid(AppSettingsGroup.Backups), Is.False);
        }
    }

    [Test]
    public async Task ResetAsync_RemovesTheSavedSettingsAndReturnsTheEmptyDocument()
    {
        await LoadAsync(new BackupSettingsDocument { Version = 2, UpdatedBy = "bob", KeepOnServer = 3, KeepRemote = 40 });
        var fired = 0;
        _provider.GetChangeToken(AppSettingsGroup.Backups).RegisterChangeCallback(_ => fired++, null);

        var result = await _sut.ResetAsync(AppSettingsGroup.Backups, 2, "alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Saved(new BackupSettingsDocument { Version = 3 })));
            Assert.That(_sut.GetSettings(AppSettingsGroup.Backups), Is.EqualTo(new BackupSettingsDocument { Version = 3 }));
            Assert.That(fired, Is.EqualTo(1));
        }

        await _store.Received(1).DeleteAsync(AppSettingsGroup.Backups, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ResetAsync_ForSettingsThatWereInvalid_DeletesThemAndTheGroupIsNoLongerInvalid()
    {
        await LoadInvalidAsync(new BackupSettingsDocument { Version = 3, KeepOnServer = 400 });

        var result = await _sut.ResetAsync(AppSettingsGroup.Backups, 3, "alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.TypeOf<AppSettingsSaveResult.Saved>());
            Assert.That(_sut.IsInvalid(AppSettingsGroup.Backups), Is.False);
        }

        await _store.Received(1).DeleteAsync(AppSettingsGroup.Backups, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ResetAsync_LogsOneInformationEntryWithTheAdministratorAndTheGroup()
    {
        await LoadAsync(new BackupSettingsDocument { Version = 2, KeepOnServer = 3 });

        await _sut.ResetAsync(AppSettingsGroup.Backups, 2, "alice");

        var entry = AuditEntries().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(State(entry, "Administrator"), Is.EqualTo("alice"));
            Assert.That(State(entry, "Group"), Is.EqualTo("Backups"));
            Assert.That(entry.Message, Does.Contain("were reset to the defaults by alice"));
        }
    }

    [Test]
    public async Task ResetAsync_ForAnOutdatedVersion_ReturnsTheCurrentSettingsAsAConflictAndDeletesNothing()
    {
        var stored = new BackupSettingsDocument { Version = 2, KeepOnServer = 3 };
        await LoadAsync(stored);

        var result = await _sut.ResetAsync(AppSettingsGroup.Backups, 1, "alice");

        Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Conflict(stored)));
        await _store.DidNotReceiveWithAnyArgs().DeleteAsync(default, default);
    }

    [Test]
    public async Task SaveAsync_WithTheVersionReadBeforeAResetAndASave_ReturnsAConflictAndKeepsTheLaterSave()
    {
        await LoadAsync(new BackupSettingsDocument { Version = 1, UpdatedBy = "bob", KeepOnServer = 3 });
        await _sut.ResetAsync(AppSettingsGroup.Backups, 1, "bob");
        var afterReset = (BackupSettingsDocument)_sut.GetSettings(AppSettingsGroup.Backups);
        var later = (AppSettingsSaveResult.Saved)await _sut.SaveAsync(afterReset with { KeepOnServer = 5 }, "bob");

        var result = await _sut.SaveAsync(new BackupSettingsDocument { Version = 1, KeepOnServer = 9 }, "alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Conflict(later.Settings)));
            Assert.That(_written.Select(document => document.Version), Is.EqualTo(new[] { later.Settings.Version }));
        }
    }

    [Test]
    public async Task ResetAsync_WithTheVersionReadBeforeAResetAndASave_ReturnsAConflictAndDeletesOnlyOnce()
    {
        await LoadAsync(new BackupSettingsDocument { Version = 1, UpdatedBy = "bob", KeepOnServer = 3 });
        await _sut.ResetAsync(AppSettingsGroup.Backups, 1, "bob");
        var afterReset = (BackupSettingsDocument)_sut.GetSettings(AppSettingsGroup.Backups);
        await _sut.SaveAsync(afterReset with { KeepOnServer = 5 }, "bob");

        var result = await _sut.ResetAsync(AppSettingsGroup.Backups, 1, "alice");

        Assert.That(result, Is.TypeOf<AppSettingsSaveResult.Conflict>());
        await _store.Received(1).DeleteAsync(AppSettingsGroup.Backups, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ResetAsync_BeforeTheFirstLoad_ReturnsNotLoadedAndDeletesNothing()
    {
        var result = await _sut.ResetAsync(AppSettingsGroup.Backups, 0, "alice");

        Assert.That(result, Is.TypeOf<AppSettingsSaveResult.NotLoaded>());
        await _store.DidNotReceiveWithAnyArgs().DeleteAsync(default, default);
    }

    [Test]
    public async Task ResetAsync_WhenTheStoreFails_ReturnsFailedLogsTheExceptionAndKeepsTheSavedSettings()
    {
        var stored = new BackupSettingsDocument { Version = 2, KeepOnServer = 3 };
        await LoadAsync(stored);
        var failure = new PersistenceException("The store is down.");
        _store.DeleteAsync(Arg.Any<AppSettingsGroup>(), Arg.Any<CancellationToken>()).ThrowsAsync(failure);

        var result = await _sut.ResetAsync(AppSettingsGroup.Backups, 2, "alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.TypeOf<AppSettingsSaveResult.Failed>());
            Assert.That(_logs.GetSnapshot().Single(entry => entry.Level == LogLevel.Warning).Exception, Is.SameAs(failure));
            Assert.That(_sut.GetSettings(AppSettingsGroup.Backups), Is.EqualTo(stored));
        }
    }

    [Test]
    public async Task GetSettings_OfTheSftpGroup_HasNoProtectedValueAndTellsWhichSecretsAreStored()
    {
        await LoadAsync(new SftpSettingsDocument
        {
            Version = 2,
            Host = "sftp.example.com",
            ProtectedPassword = _protector.ProtectSftpSecret("the-password"),
            ProtectedPrivateKeyPassphrase = _protector.ProtectSftpSecret("the-passphrase")
        });

        var settings = (SftpSettingsDocument)_sut.GetSettings(AppSettingsGroup.Sftp);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(settings.Host, Is.EqualTo("sftp.example.com"));
            Assert.That(settings.HasPassword, Is.True);
            Assert.That(settings.HasPrivateKey, Is.False);
            Assert.That(settings.HasPrivateKeyPassphrase, Is.True);
            Assert.That(new[] { settings.ProtectedPassword, settings.ProtectedPrivateKey, settings.ProtectedPrivateKeyPassphrase }, Is.All.Null.Or.Empty);
        }
    }

    [Test]
    public async Task SaveAsync_ReplacingASecret_StoresItProtectedAndPutsThePlainValueInEffect()
    {
        await LoadAsync();

        var result = await _sut.SaveAsync(
            new SftpSettingsDocument { Host = "sftp.example.com" },
            "alice",
            new SftpSecretChanges(Password: SecretChange.Replace("new-password")));

        var stored = (SftpSettingsDocument)_written.Single();
        var saved = (SftpSettingsDocument)((AppSettingsSaveResult.Saved)result).Settings;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored.ProtectedPassword, Is.Not.Null.And.Not.EqualTo("new-password"));
            Assert.That(_protector.UnprotectSftpSecret(stored.ProtectedPassword!), Is.EqualTo("new-password"));
            Assert.That(stored.ProtectedPrivateKey, Is.Null);
            Assert.That(saved.HasPassword, Is.True);
            Assert.That(saved.ProtectedPassword, Is.Empty);
            Assert.That(saved.HasPrivateKey, Is.False);
            Assert.That(_provider.Get(AppSettingsGroup.Sftp).Secrets, Is.EqualTo(new SftpSecrets("new-password", null, null)));
        }
    }

    [Test]
    public async Task SaveAsync_OnlyReplacingASecret_IsStored()
    {
        var oldPassword = _protector.ProtectSftpSecret("old-password");
        await LoadAsync(new SftpSettingsDocument { Version = 2, Host = "sftp.example.com", ProtectedPassword = oldPassword });

        var result = await _sut.SaveAsync(
            new SftpSettingsDocument { Version = 2, Host = "sftp.example.com" },
            "alice",
            new SftpSecretChanges(Password: SecretChange.Replace("new-password")));

        var stored = (SftpSettingsDocument)_written.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(((AppSettingsSaveResult.Saved)result).Settings.Version, Is.EqualTo(3));
            Assert.That(stored.ProtectedPassword, Is.Not.EqualTo(oldPassword));
            Assert.That(_protector.UnprotectSftpSecret(stored.ProtectedPassword!), Is.EqualTo("new-password"));
        }
    }

    [Test]
    public async Task SaveAsync_OnlyClearingASecret_IsStoredAndRemovesItFromEffect()
    {
        await LoadAsync(new SftpSettingsDocument
        {
            Version = 2,
            Host = "sftp.example.com",
            ProtectedPassword = _protector.ProtectSftpSecret("the-password"),
            ProtectedPrivateKey = _protector.ProtectSftpSecret("the-key")
        });

        var result = await _sut.SaveAsync(
            new SftpSettingsDocument { Version = 2, Host = "sftp.example.com" },
            "alice",
            new SftpSecretChanges(PrivateKey: SecretChange.Clear));

        var stored = (SftpSettingsDocument)_written.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored.ProtectedPrivateKey, Is.Null);
            Assert.That(stored.ProtectedPassword, Is.Not.Null);
            Assert.That(((SftpSettingsDocument)((AppSettingsSaveResult.Saved)result).Settings).HasPrivateKey, Is.False);
            Assert.That(_provider.Get(AppSettingsGroup.Sftp).Secrets, Is.EqualTo(new SftpSecrets("the-password", null, null)));
        }
    }

    [Test]
    public async Task SaveAsync_KeepingEverySecret_KeepsTheStoredValuesWhateverTheDocumentCarries()
    {
        var password = _protector.ProtectSftpSecret("the-password");
        var key = _protector.ProtectSftpSecret("the-key");
        await LoadAsync(new SftpSettingsDocument { Version = 2, Host = "sftp.example.com", ProtectedPassword = password, ProtectedPrivateKey = key });
        var fromDashboard = ((SftpSettingsDocument)_sut.GetSettings(AppSettingsGroup.Sftp)) with { Host = "other.example.com" };

        await _sut.SaveAsync(fromDashboard, "alice");

        var stored = (SftpSettingsDocument)_written.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored.Host, Is.EqualTo("other.example.com"));
            Assert.That(stored.ProtectedPassword, Is.EqualTo(password));
            Assert.That(stored.ProtectedPrivateKey, Is.EqualTo(key));
            Assert.That(stored.ProtectedPrivateKeyPassphrase, Is.Null);
            Assert.That(_provider.Get(AppSettingsGroup.Sftp).Secrets, Is.EqualTo(new SftpSecrets("the-password", "the-key", null)));
        }
    }

    [Test]
    public async Task SaveAsync_WhenNoSettingChangesAndNoSecretDoes_OrAnAbsentSecretIsCleared_WritesNothing()
    {
        await LoadAsync(new SftpSettingsDocument { Version = 2, Host = "sftp.example.com", ProtectedPassword = _protector.ProtectSftpSecret("the-password") });
        var unchanged = _sut.GetSettings(AppSettingsGroup.Sftp);

        var kept = await _sut.SaveAsync(unchanged, "alice");
        var cleared = await _sut.SaveAsync(unchanged, "alice", new SftpSecretChanges(PrivateKey: SecretChange.Clear));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(kept, Is.TypeOf<AppSettingsSaveResult.Saved>());
            Assert.That(cleared, Is.TypeOf<AppSettingsSaveResult.Saved>());
            Assert.That(AuditEntries(), Is.Empty);
        }

        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task SaveAsync_ReplacingASecretWithNothing_KeepsTheStoredSecret(string? value)
    {
        await LoadAsync(new SftpSettingsDocument { Version = 2, Host = "sftp.example.com", ProtectedPassword = _protector.ProtectSftpSecret("the-password") });

        await _sut.SaveAsync(
            _sut.GetSettings(AppSettingsGroup.Sftp),
            "alice",
            new SftpSecretChanges(Password: new SecretChange(SecretChangeKind.Replace, value)));

        Assert.That(_provider.Get(AppSettingsGroup.Sftp).Secrets.Password, Is.EqualTo("the-password"));
        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default);
    }

    [Test]
    public async Task SaveAsync_ChecksTheDocumentWithTheNewAndTheStoredPlainSecrets()
    {
        await LoadAsync(new SftpSettingsDocument
        {
            Version = 2,
            Host = "sftp.example.com",
            ProtectedPassword = _protector.ProtectSftpSecret("the-password"),
            ProtectedPrivateKeyPassphrase = _protector.ProtectSftpSecret("stored-passphrase")
        });

        await _sut.SaveAsync(
            _sut.GetSettings(AppSettingsGroup.Sftp),
            "alice",
            new SftpSecretChanges(Password: SecretChange.Clear, PrivateKey: SecretChange.Replace("new-key")));

        _validator.Received(1).Validate(
            Arg.Is<AppSettingsDocument>(document => document.Group == AppSettingsGroup.Sftp),
            new SftpSecrets(null, "new-key", "stored-passphrase"));
    }

    [Test]
    public async Task SaveAsync_WhenTheSecretsAreInvalid_ChangesNothingAndTheSecretsStayAsTheyWere()
    {
        await LoadAsync(new SftpSettingsDocument { Version = 2, Host = "sftp.example.com", ProtectedPassword = _protector.ProtectSftpSecret("the-password") });
        _validator.Validate(Arg.Any<AppSettingsDocument>(), Arg.Any<SftpSecrets>())
            .Returns([new AppSettingsFieldFailure("PrivateKey", "The private key could not be read.")]);

        var result = await _sut.SaveAsync(
            _sut.GetSettings(AppSettingsGroup.Sftp),
            "alice",
            new SftpSecretChanges(PrivateKey: SecretChange.Replace("bad-key")));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.TypeOf<AppSettingsSaveResult.Invalid>());
            Assert.That(_provider.Get(AppSettingsGroup.Sftp).Secrets, Is.EqualTo(new SftpSecrets("the-password", null, null)));
            Assert.That(((SftpSettingsDocument)_sut.GetSettings(AppSettingsGroup.Sftp)).HasPrivateKey, Is.False);
        }

        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default);
    }

    [Test]
    public async Task ResetAsync_RemovesTheStoredSecrets()
    {
        await LoadAsync(new SftpSettingsDocument
        {
            Version = 3,
            Host = "sftp.example.com",
            ProtectedPassword = _protector.ProtectSftpSecret("the-password"),
            ProtectedPrivateKey = _protector.ProtectSftpSecret("the-key"),
            ProtectedPrivateKeyPassphrase = _protector.ProtectSftpSecret("the-passphrase")
        });

        var result = await _sut.ResetAsync(AppSettingsGroup.Sftp, 3, "alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Saved(new SftpSettingsDocument { Version = 4 })));
            Assert.That(_provider.Get(AppSettingsGroup.Sftp).Secrets, Is.EqualTo(SftpSecrets.None));
        }
    }

    [Test]
    public async Task SaveAsync_LogsAReplacedAndAClearedSecretByNameAndNeverTheirValues()
    {
        await LoadAsync(new SftpSettingsDocument
        {
            Version = 2,
            Host = "sftp.example.com",
            ProtectedPassword = _protector.ProtectSftpSecret("old-password-value"),
            ProtectedPrivateKey = _protector.ProtectSftpSecret("old-key-value")
        });

        await _sut.SaveAsync(
            _sut.GetSettings(AppSettingsGroup.Sftp),
            "alice",
            new SftpSecretChanges(SecretChange.Replace("new-password-value"), SecretChange.Clear, SecretChange.Clear));

        var text = string.Join('\n', _logs.GetSnapshot().Select(entry => entry.Message));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                SecretEntries().Select(entry => (State(entry, "Secret"), State(entry, "Action"), State(entry, "Administrator"))),
                Is.EquivalentTo(new[] { ("Password", "replaced", "alice"), ("PrivateKey", "cleared", "alice") }));
            Assert.That(text, Does.Not.Contain("password-value").And.Not.Contain("key-value"));
        }
    }

    [Test]
    public async Task ResetAsync_LogsEachStoredSecretAsClearedAndNeverItsValue()
    {
        await LoadAsync(new SftpSettingsDocument
        {
            Version = 3,
            Host = "sftp.example.com",
            ProtectedPassword = _protector.ProtectSftpSecret("old-password-value"),
            ProtectedPrivateKeyPassphrase = _protector.ProtectSftpSecret("old-passphrase-value")
        });

        await _sut.ResetAsync(AppSettingsGroup.Sftp, 3, "alice");

        var text = string.Join('\n', _logs.GetSnapshot().Select(entry => entry.Message));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                SecretEntries().Select(entry => (State(entry, "Secret"), State(entry, "Action"))),
                Is.EquivalentTo(new[] { ("Password", "cleared"), ("PrivateKeyPassphrase", "cleared") }));
            Assert.That(text, Does.Not.Contain("password-value").And.Not.Contain("passphrase-value"));
        }
    }

    [TestCase(AppSettingsGroup.Backups)]
    [TestCase(AppSettingsGroup.Sftp)]
    [TestCase(AppSettingsGroup.App)]
    [TestCase(AppSettingsGroup.Logging)]
    public async Task SaveAsync_WhenEverySettingOfAGroupChanges_RecordsEachSettableNameButNoProtectedSecret(
        AppSettingsGroup group)
    {
        await LoadAsync();
        var document = AppSettingsDocument.Empty(group);
        // Read from the type, so a setting added later is expected here as well.
        var settings = document.GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(property => property.CanWrite && !property.Name.StartsWith("Protected", StringComparison.Ordinal))
            .ToList();
        foreach (var property in settings)
        {
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            property.SetValue(
                document,
                type == typeof(string) ? "value" : Convert.ChangeType(1, type, CultureInfo.InvariantCulture));
        }

        await _sut.SaveAsync(document, "alice");

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Administrator, Is.EqualTo("alice"));
            Assert.That(entry.BotName, Is.Null);
            Assert.That(entry.Action, Is.EqualTo(AdminActions.SettingsSave));
            Assert.That(entry.Target, Is.EqualTo(group.ToString()));
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Done));
            Assert.That(entry.Reason, Is.Null);
            Assert.That(
                entry.Details,
                Is.EqualTo(settings.Select(property => new AdminHistoryDetail("changed", property.Name))));
        }
    }

    [Test]
    public async Task SaveAsync_RecordsOnlyTheSettingsThatDiffer()
    {
        await LoadAsync(new BackupSettingsDocument { Version = 1, KeepOnServer = 3, KeepRemote = 40 });

        await _sut.SaveAsync(new BackupSettingsDocument { Version = 1, KeepOnServer = 3, KeepRemote = 50 }, "alice");

        Assert.That(_entries.Single().Details, Is.EqualTo(new[] { new AdminHistoryDetail("changed", "KeepRemote") }));
    }

    [Test]
    public async Task SaveAsync_RecordsReplacedAndClearedSecretsByName()
    {
        await LoadAsync(new SftpSettingsDocument
        {
            Version = 2,
            Host = "sftp.example.com",
            ProtectedPassword = _protector.ProtectSftpSecret("the-password"),
            ProtectedPrivateKey = _protector.ProtectSftpSecret("the-key")
        });

        await _sut.SaveAsync(
            _sut.GetSettings(AppSettingsGroup.Sftp),
            "alice",
            new SftpSecretChanges(
                SecretChange.Replace("new-password"),
                SecretChange.Clear,
                SecretChange.Replace("new-passphrase")));

        Assert.That(_entries.Single().Details, Is.EqualTo(new[]
        {
            new AdminHistoryDetail("replaced", "Password"),
            new AdminHistoryDetail("cleared", "PrivateKey"),
            new AdminHistoryDetail("replaced", "PrivateKeyPassphrase")
        }));
    }

    [TestCase(AppSettingsGroup.Backups)]
    [TestCase(AppSettingsGroup.App)]
    [TestCase(AppSettingsGroup.Logging)]
    public async Task ResetAsync_RecordsTheResetOfTheGroup(AppSettingsGroup group)
    {
        AppSettingsDocument stored = group switch
        {
            AppSettingsGroup.Backups => new BackupSettingsDocument { Version = 2, KeepOnServer = 3 },
            AppSettingsGroup.App => new AppGroupSettingsDocument { Version = 2, RestartEveryHours = 24 },
            _ => new LoggingSettingsDocument { Version = 2, MinimumLevel = "Debug" }
        };
        await LoadAsync(stored);

        await _sut.ResetAsync(group, 2, "alice");

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Administrator, Is.EqualTo("alice"));
            Assert.That(entry.Action, Is.EqualTo(AdminActions.SettingsReset));
            Assert.That(entry.Target, Is.EqualTo(group.ToString()));
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Done));
            Assert.That(entry.Details.Select(detail => detail.Code), Is.EqualTo(new[] { "changed" }));
        }
    }

    [Test]
    public async Task ResetAsync_OfTheSftpGroup_RecordsTheChangedSettingsAndTheClearedSecrets()
    {
        await LoadAsync(new SftpSettingsDocument
        {
            Version = 3,
            Host = "sftp.example.com",
            ProtectedPassword = _protector.ProtectSftpSecret("the-password")
        });

        await _sut.ResetAsync(AppSettingsGroup.Sftp, 3, "alice");

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Target, Is.EqualTo("Sftp"));
            Assert.That(entry.Details, Is.EqualTo(new[]
            {
                new AdminHistoryDetail("changed", "Host"),
                new AdminHistoryDetail("cleared", "Password")
            }));
        }
    }

    [Test]
    public async Task ResetAsync_OfInvalidSettings_IsRecorded()
    {
        await LoadInvalidAsync(new BackupSettingsDocument { Version = 3, KeepOnServer = 400 });

        await _sut.ResetAsync(AppSettingsGroup.Backups, 3, "alice");

        Assert.That(_entries.Single().Result, Is.EqualTo(AdminHistoryResult.Done));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SaveOrReset_WhenTheStoreFails_RecordsItAsFailed(bool reset)
    {
        await LoadAsync(new BackupSettingsDocument { Version = 2, KeepOnServer = 3 });
        _store.ReplaceAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new PersistenceException("The store is down."));
        _store.DeleteAsync(Arg.Any<AppSettingsGroup>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new PersistenceException("The store is down."));

        await (reset
            ? _sut.ResetAsync(AppSettingsGroup.Backups, 2, "alice")
            : _sut.SaveAsync(new BackupSettingsDocument { Version = 2, KeepOnServer = 9 }, "alice"));

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Action, Is.EqualTo(reset ? AdminActions.SettingsReset : AdminActions.SettingsSave));
            Assert.That(entry.Target, Is.EqualTo("Backups"));
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Failed));
            Assert.That(entry.Reason, Is.EqualTo("StoreUnavailable"));
        }
    }

    [Test]
    public async Task SaveAndReset_BeforeTheFirstLoad_RecordNothing()
    {
        await _sut.SaveAsync(new BackupSettingsDocument { KeepOnServer = 9 }, "alice");
        await _sut.ResetAsync(AppSettingsGroup.Backups, 0, "alice");

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task SaveAndReset_WithAConflictAnInvalidValueOrNothingToChange_RecordNothing()
    {
        await LoadAsync(new BackupSettingsDocument { Version = 2, KeepOnServer = 3 });

        await _sut.SaveAsync(new BackupSettingsDocument { Version = 1, KeepOnServer = 9 }, "alice");
        await _sut.ResetAsync(AppSettingsGroup.Backups, 1, "alice");
        await _sut.SaveAsync(new BackupSettingsDocument { Version = 2, KeepOnServer = 3 }, "alice");
        await _sut.ResetAsync(AppSettingsGroup.App, 0, "alice");
        _validator.Validate(Arg.Any<AppSettingsDocument>(), Arg.Any<SftpSecrets>())
            .Returns([new AppSettingsFieldFailure("KeepOnServer", "Use a whole number from 1 to 365.")]);
        await _sut.SaveAsync(new BackupSettingsDocument { Version = 2, KeepOnServer = 0 }, "alice");

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task SaveAndReset_RecordNoSettingValueAndNoSecret()
    {
        await LoadAsync();
        await _sut.SaveAsync(
            new SftpSettingsDocument
            {
                Host = "host-value.example.test",
                Port = 2222,
                UserName = "user-value",
                RemoteFolder = "folder-value",
                HostKeyFingerprint = "fingerprint-value"
            },
            "alice",
            new SftpSecretChanges(
                SecretChange.Replace("password-value"),
                SecretChange.Replace("key-value"),
                SecretChange.Replace("passphrase-value")));
        var stored = (SftpSettingsDocument)_written.Single();

        await _sut.ResetAsync(AppSettingsGroup.Sftp, 1, "alice");

        Assert.That(_entries, Has.Count.EqualTo(2));
        Assert.That(
            JsonSerializer.Serialize(_entries),
            Does.Not.Contain("-value")
                .And.Not.Contain("2222")
                .And.Not.Contain(stored.ProtectedPassword!)
                .And.Not.Contain(stored.ProtectedPrivateKey!)
                .And.Not.Contain(stored.ProtectedPrivateKeyPassphrase!));
    }

    private async Task LoadAsync(params AppSettingsDocument[] documents)
    {
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(documents);
        await _provider.LoadAsync();
    }

    private async Task LoadInvalidAsync(AppSettingsDocument document)
    {
        _validator.Validate(document, Arg.Any<SftpSecrets>())
            .Returns([new AppSettingsFieldFailure("KeepOnServer", "Use a whole number from 1 to 365.")]);
        await LoadAsync(document);
    }

    private List<FakeLogRecord> AuditEntries() =>
        _logs.GetSnapshot().Where(entry => entry.Category == typeof(AppSettingsService).FullName
                                           && entry.Level == LogLevel.Information).ToList();

    private List<FakeLogRecord> SecretEntries() =>
        AuditEntries().Where(entry => entry.StructuredState!.Any(pair => pair.Key == "Secret")).ToList();

    private static string? State(FakeLogRecord record, string key) =>
        record.StructuredState!.Single(pair => pair.Key == key).Value;
}
