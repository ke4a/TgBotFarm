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
    private List<(AppSettingsDocument Document, long ExpectedVersion)> _written = null!;

    [SetUp]
    public void SetUp()
    {
        _store = Substitute.For<IAppSettingsStore>();
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        _written = [];
        _store.ReplaceAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _written.Add((call.Arg<AppSettingsDocument>(), call.ArgAt<long>(1)));
                return true;
            });
        _store.DeleteAsync(Arg.Any<AppSettingsGroup>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(true);
        _validator = Substitute.For<IAppSettingsValidator>();
        _validator.Validate(Arg.Any<AppSettingsDocument>(), Arg.Any<SftpSecrets>()).Returns([]);
        _clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 3, 10, 20, 30, 123, TimeSpan.Zero).AddTicks(4567));
        _logs = new FakeLogCollector();
        _protector = TestAppSettingsProtector.Create();
        _provider = new AppSettingsProvider(_store, _validator, _protector, new FakeLogger<AppSettingsProvider>(_logs));
        _sut = new AppSettingsService(_provider, _store, _validator, _protector, _clock, new FakeLogger<AppSettingsService>(_logs));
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
            Assert.That(_written.Single(), Is.EqualTo(((AppSettingsDocument)expected, 0L)));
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
            Assert.That(_written.Single().ExpectedVersion, Is.EqualTo(2));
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
            Assert.That(_written.Select(write => write.Document.Group), Is.EqualTo(Enum.GetValues<AppSettingsGroup>().Where(group => group != AppSettingsGroup.Backups)));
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

        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default, default);
    }

    [Test]
    public async Task SaveAsync_ForAnOutdatedVersion_ReturnsTheCurrentSettingsAsAConflictAndChangesNothing()
    {
        var stored = new BackupSettingsDocument { Version = 2, UpdatedBy = "bob", KeepOnServer = 3 };
        await LoadAsync(stored);

        var result = await _sut.SaveAsync(new BackupSettingsDocument { Version = 1, KeepOnServer = 9 }, "alice");

        Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Conflict(stored)));
        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default, default);
    }

    [Test]
    public async Task SaveAsync_ForAFirstSaveAfterSomeoneElseSaved_ReturnsAConflict()
    {
        await LoadAsync();
        _store.ReplaceAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(false);
        var other = new BackupSettingsDocument { Version = 1, UpdatedBy = "bob", KeepOnServer = 11 };
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(other));

        var result = await _sut.SaveAsync(new BackupSettingsDocument { KeepOnServer = 9 }, "alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Conflict(other)));
            Assert.That(_sut.GetSettings(AppSettingsGroup.Backups), Is.EqualTo(other));
        }
    }

    [Test]
    public async Task SaveAsync_WhenTheStoreFindsAnotherVersionAndTheReloadFails_ReturnsFailed()
    {
        await LoadAsync();
        _store.ReplaceAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(false);
        _store.GetAllAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new PersistenceException("The store is down."));

        var result = await _sut.SaveAsync(new BackupSettingsDocument { KeepOnServer = 9 }, "alice");

        Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Failed("The settings could not be read.")));
    }

    [Test]
    public async Task SaveAsync_BeforeTheFirstLoad_ReturnsNotLoadedAndWritesNothing()
    {
        var result = await _sut.SaveAsync(new BackupSettingsDocument { KeepOnServer = 9 }, "alice");

        Assert.That(result, Is.TypeOf<AppSettingsSaveResult.NotLoaded>());
        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default, default);
    }

    [TestCase(typeof(TimeoutException))]
    [TestCase(typeof(IOException))]
    [TestCase(typeof(InvalidOperationException))]
    public async Task SaveAsync_WhenTheStoreFails_ReturnsFailedLogsTheExceptionAndChangesNothing(Type errorType)
    {
        await LoadAsync();
        var failure = (Exception)Activator.CreateInstance(errorType, "The store is down.")!;
        _store.ReplaceAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ThrowsAsync(failure);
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

        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default, default);
    }

    [Test]
    public async Task SaveAsync_OfAGroupWithNothingSavedAndNothingSet_WritesNothing()
    {
        await LoadAsync();

        var result = await _sut.SaveAsync(new BackupSettingsDocument(), "alice");

        Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Saved(new BackupSettingsDocument())));
        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default, default);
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
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(
            [new StoredAppSettings(new BackupSettingsDocument { Version = 3 }, new FormatException("Unreadable."))]);
        await _provider.LoadAsync();
        Assert.That(_sut.IsInvalid(AppSettingsGroup.Backups), Is.True);

        var result = await _sut.SaveAsync(new BackupSettingsDocument { Version = 3 }, "alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(((AppSettingsSaveResult.Saved)result).Settings.Version, Is.EqualTo(4));
            Assert.That(_written.Single().ExpectedVersion, Is.EqualTo(3));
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
            Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Saved(new BackupSettingsDocument())));
            Assert.That(_sut.GetSettings(AppSettingsGroup.Backups), Is.EqualTo(new BackupSettingsDocument()));
            Assert.That(fired, Is.EqualTo(1));
        }

        await _store.Received(1).DeleteAsync(AppSettingsGroup.Backups, 2, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ResetAsync_ForSettingsThatWereInvalid_DeletesThemAndTheGroupIsNoLongerInvalid()
    {
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(
            [new StoredAppSettings(new BackupSettingsDocument { Version = 3 }, new FormatException("Unreadable."))]);
        await _provider.LoadAsync();

        var result = await _sut.ResetAsync(AppSettingsGroup.Backups, 3, "alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.TypeOf<AppSettingsSaveResult.Saved>());
            Assert.That(_sut.IsInvalid(AppSettingsGroup.Backups), Is.False);
        }

        await _store.Received(1).DeleteAsync(AppSettingsGroup.Backups, 3, Arg.Any<CancellationToken>());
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
        await _store.DidNotReceiveWithAnyArgs().DeleteAsync(default, default, default);
    }

    [Test]
    public async Task ResetAsync_WhenTheStoreFindsAnotherVersion_ReloadsAndReturnsTheCurrentSettingsAsAConflict()
    {
        await LoadAsync(new BackupSettingsDocument { Version = 2, KeepOnServer = 3 });
        _store.DeleteAsync(Arg.Any<AppSettingsGroup>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(false);
        var other = new BackupSettingsDocument { Version = 3, KeepOnServer = 8 };
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(other));

        var result = await _sut.ResetAsync(AppSettingsGroup.Backups, 2, "alice");

        Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Conflict(other)));
    }

    [Test]
    public async Task ResetAsync_BeforeTheFirstLoad_ReturnsNotLoadedAndDeletesNothing()
    {
        var result = await _sut.ResetAsync(AppSettingsGroup.Backups, 0, "alice");

        Assert.That(result, Is.TypeOf<AppSettingsSaveResult.NotLoaded>());
        await _store.DidNotReceiveWithAnyArgs().DeleteAsync(default, default, default);
    }

    [Test]
    public async Task ResetAsync_WhenTheStoreFails_ReturnsFailedLogsTheExceptionAndKeepsTheSavedSettings()
    {
        var stored = new BackupSettingsDocument { Version = 2, KeepOnServer = 3 };
        await LoadAsync(stored);
        var failure = new PersistenceException("The store is down.");
        _store.DeleteAsync(Arg.Any<AppSettingsGroup>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ThrowsAsync(failure);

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

        var stored = (SftpSettingsDocument)_written.Single().Document;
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

        var stored = (SftpSettingsDocument)_written.Single().Document;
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

        var stored = (SftpSettingsDocument)_written.Single().Document;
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

        var stored = (SftpSettingsDocument)_written.Single().Document;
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

        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default, default);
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
        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default, default);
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

        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default, default);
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
            Assert.That(result, Is.EqualTo(new AppSettingsSaveResult.Saved(new SftpSettingsDocument())));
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

    private async Task LoadAsync(params AppSettingsDocument[] documents)
    {
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(documents));
        await _provider.LoadAsync();
    }

    private List<FakeLogRecord> AuditEntries() =>
        _logs.GetSnapshot().Where(entry => entry.Category == typeof(AppSettingsService).FullName
                                           && entry.Level == LogLevel.Information).ToList();

    private List<FakeLogRecord> SecretEntries() =>
        AuditEntries().Where(entry => entry.StructuredState!.Any(pair => pair.Key == "Secret")).ToList();

    private static string? State(FakeLogRecord record, string key) =>
        record.StructuredState!.Single(pair => pair.Key == key).Value;
}
