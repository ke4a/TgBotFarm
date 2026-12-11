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

/// <summary>
/// What the app settings provider and service write to the log about the SFTP secrets, with the real validator and a
/// real protector: a secret is named and logged as <c>replaced</c> or <c>cleared</c>, an unreadable one is logged as an
/// error that names it, and no secret value reaches a message, an argument or an exception.
/// </summary>
[TestFixture]
public class AppSettingsAuditLogTests
{
    private const string Password = "audit-password-marker";
    private const string Passphrase = "audit-passphrase-marker";
    private const string KeyMarker = "audit-key-text-marker";
    private const string BadKey = "-----BEGIN OPENSSH PRIVATE KEY-----\n" + KeyMarker + "\n-----END OPENSSH PRIVATE KEY-----";

    private IAppSettingsStore _store = null!;
    private AppSettingsProtector _protector = null!;
    private FakeLogCollector _logs = null!;
    private AppSettingsProvider _provider = null!;
    private AppSettingsService _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _store = Substitute.For<IAppSettingsStore>();
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        _store.ReplaceAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(true);
        _store.DeleteAsync(Arg.Any<AppSettingsGroup>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(true);
        _protector = TestAppSettingsProtector.Create();
        _logs = new FakeLogCollector();
        var validator = new AppSettingsValidator();
        _provider = new AppSettingsProvider(_store, validator, _protector, new FakeLogger<AppSettingsProvider>(_logs));
        _sut = new AppSettingsService(
            _provider,
            _store,
            validator,
            _protector,
            TimeProvider.System,
            new FakeLogger<AppSettingsService>(_logs));
    }

    [Test]
    public async Task ReplacingEverySecretOfAFirstSave_LogsEachAsReplacedByNameAndNeverItsValue()
    {
        await LoadAsync();
        var key = TestPrivateKeys.Encrypted(Passphrase);

        var result = await _sut.SaveAsync(
            Connection(),
            "alice",
            new SftpSecretChanges(SecretChange.Replace(Password), SecretChange.Replace(key), SecretChange.Replace(Passphrase)));

        Assert.That(result, Is.TypeOf<AppSettingsSaveResult.Saved>());
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                SecretEntries().Select(entry => (State(entry, "Secret"), State(entry, "Action"), State(entry, "Administrator"))),
                Is.EquivalentTo(new[]
                {
                    ("Password", "replaced", "alice"),
                    ("PrivateKey", "replaced", "alice"),
                    ("PrivateKeyPassphrase", "replaced", "alice")
                }));
            AssertNoSecretInLogs([Password, Passphrase, .. KeyLines(key)]);
        }
    }

    [Test]
    public async Task ClearingEveryStoredSecretAndReplacingOne_LogsClearedAndReplacedAndNothingForSecretsThatWereNotStored()
    {
        await LoadAsync(Connection(2) with
        {
            ProtectedPassword = _protector.ProtectSftpSecret(Password),
            ProtectedPrivateKeyPassphrase = _protector.ProtectSftpSecret(Passphrase)
        });
        var key = TestPrivateKeys.Unencrypted();

        var result = await _sut.SaveAsync(
            Connection(2),
            "alice",
            new SftpSecretChanges(SecretChange.Clear, SecretChange.Clear, SecretChange.Clear));

        Assert.That(result, Is.TypeOf<AppSettingsSaveResult.Invalid>(), "Clearing the password leaves no sign-in.");

        result = await _sut.SaveAsync(
            Connection(2),
            "alice",
            new SftpSecretChanges(SecretChange.Clear, SecretChange.Replace(key), SecretChange.Clear));

        Assert.That(result, Is.TypeOf<AppSettingsSaveResult.Saved>());
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                SecretEntries().Select(entry => (State(entry, "Secret"), State(entry, "Action"))),
                Is.EquivalentTo(new[]
                {
                    ("Password", "cleared"),
                    ("PrivateKey", "replaced"),
                    ("PrivateKeyPassphrase", "cleared")
                }));
            AssertNoSecretInLogs([Password, Passphrase, .. KeyLines(key)]);
        }
    }

    [Test]
    public async Task AResetOfAGroupWithEveryStoredSecret_LogsEachAsClearedByNameAndNeverItsValue()
    {
        var key = TestPrivateKeys.Encrypted(Passphrase);
        await LoadAsync(Connection(3) with
        {
            ProtectedPassword = _protector.ProtectSftpSecret(Password),
            ProtectedPrivateKey = _protector.ProtectSftpSecret(key),
            ProtectedPrivateKeyPassphrase = _protector.ProtectSftpSecret(Passphrase)
        });
        _logs.Clear();

        await _sut.ResetAsync(AppSettingsGroup.Sftp, 3, "alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                SecretEntries().Select(entry => (State(entry, "Secret"), State(entry, "Action"))),
                Is.EquivalentTo(new[]
                {
                    ("Password", "cleared"),
                    ("PrivateKey", "cleared"),
                    ("PrivateKeyPassphrase", "cleared")
                }));
            AssertNoSecretInLogs([Password, Passphrase, .. KeyLines(key)]);
        }
    }

    [Test]
    public async Task ASaveRejectedForItsSecrets_StoresAndLogsNoSecretValue()
    {
        await LoadAsync();

        var result = await _sut.SaveAsync(
            Connection(),
            "alice",
            new SftpSecretChanges(
                SecretChange.Replace(Password),
                SecretChange.Replace(BadKey),
                SecretChange.Replace(Passphrase)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                ((AppSettingsSaveResult.Invalid)result).Failures.Select(failure => failure.Field),
                Is.EqualTo(new[] { "PrivateKey" }));
            Assert.That(SecretEntries(), Is.Empty);
            AssertNoSecretInLogs(Password, Passphrase, KeyMarker);
        }

        await _store.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default, default);
    }

    [Test]
    public async Task ASaveThatTheStoreFails_IsLoggedWithTheStoresExceptionAndNoSecretValue()
    {
        await LoadAsync();
        var failure = new PersistenceException("Could not store the sftp app settings.");
        _store.ReplaceAsync(Arg.Any<AppSettingsDocument>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ThrowsAsync(failure);

        var result = await _sut.SaveAsync(Connection(), "alice", new SftpSecretChanges(Password: SecretChange.Replace(Password)));

        var warning = _logs.GetSnapshot().Single(entry => entry.Level == LogLevel.Warning);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.TypeOf<AppSettingsSaveResult.Failed>());
            Assert.That(warning.Exception, Is.SameAs(failure));
            Assert.That(SecretEntries(), Is.Empty);
            AssertNoSecretInLogs(Password);
        }
    }

    [Test]
    public async Task EverySecretThatCannotBeUnprotected_IsLoggedAsAnErrorNamingItAndNeverItsValue()
    {
        var otherKeyRing = TestAppSettingsProtector.Create();
        var lostPassword = otherKeyRing.ProtectSftpSecret(Password);
        var lostKey = otherKeyRing.ProtectSftpSecret(BadKey);
        var lostPassphrase = otherKeyRing.ProtectSftpSecret(Passphrase);
        await LoadAsync(new SftpSettingsDocument
        {
            Version = 2,
            ProtectedPassword = lostPassword,
            ProtectedPrivateKey = lostKey,
            ProtectedPrivateKeyPassphrase = lostPassphrase
        });

        var errors = _logs.GetSnapshot().Where(entry => entry.Level == LogLevel.Error).ToList();
        var settings = (SftpSettingsDocument)_sut.GetSettings(AppSettingsGroup.Sftp);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                errors.Select(entry => State(entry, "Secret")),
                Is.EquivalentTo(new[] { "Password", "PrivateKey", "PrivateKeyPassphrase" }));
            Assert.That(errors.Select(entry => State(entry, "Group")), Is.All.EqualTo("Sftp"));
            Assert.That(errors.Select(entry => entry.Category), Is.All.EqualTo(typeof(AppSettingsProvider).FullName));
            Assert.That(
                errors.Select(entry => entry.Exception),
                Is.All.InstanceOf<System.Security.Cryptography.CryptographicException>());
            Assert.That(settings.HasPassword || settings.HasPrivateKey || settings.HasPrivateKeyPassphrase, Is.False);
            AssertNoSecretInLogs(Password, Passphrase, KeyMarker, lostPassword, lostKey, lostPassphrase);
        }
    }

    [Test]
    public async Task ASavedPrivateKeyThatTheRulesRejectOnLoad_MakesTheGroupInvalidAndIsNeverLoggedAsText()
    {
        await LoadAsync(Connection(2) with
        {
            ProtectedPassword = _protector.ProtectSftpSecret(Password),
            ProtectedPrivateKey = _protector.ProtectSftpSecret(BadKey)
        });

        var error = _logs.GetSnapshot().Single(entry => entry.Level == LogLevel.Error);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(State(error, "Group"), Is.EqualTo("Sftp"));
            Assert.That(error.Message, Does.Contain("The private key could not be read"));
            Assert.That(_sut.IsInvalid(AppSettingsGroup.Sftp), Is.True);
            Assert.That(_sut.GetSettings(AppSettingsGroup.Sftp), Is.EqualTo(new SftpSettingsDocument { Version = 2 }));
            AssertNoSecretInLogs(Password, KeyMarker);
        }
    }

    private static SftpSettingsDocument Connection(long version = 0) => new()
    {
        Version = version,
        Host = "sftp.example.com",
        UserName = "botfarm",
        HostKeyFingerprint = TestHostKeyFingerprints.Prefixed
    };

    /// <summary>
    /// Three base64 lines from the body of a PEM key, none of which is part of its header or footer.
    /// </summary>
    private static string[] KeyLines(string key) =>
        key.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.Length > 40 && !line.StartsWith("-----") && !line.Contains(':'))
            .Take(3)
            .ToArray();

    private async Task LoadAsync(params AppSettingsDocument[] documents)
    {
        _store.GetAllAsync(Arg.Any<CancellationToken>()).Returns(StoredAppSettingsFactory.Of(documents));
        await _provider.LoadAsync();
    }

    /// <summary>
    /// Every text a log entry carries: its message, its arguments and the full text of its exception.
    /// </summary>
    private IEnumerable<string> LogTexts() =>
        _logs.GetSnapshot().SelectMany(entry => new[] { entry.Message, entry.Exception?.ToString() ?? string.Empty }
            .Concat(entry.StructuredState!.Select(pair => $"{pair.Key}={pair.Value}")));

    private void AssertNoSecretInLogs(params string[] secrets)
    {
        var texts = LogTexts().ToList();
        foreach (var secret in secrets)
        {
            Assert.That(texts, Has.None.Contain(secret), "A log entry contains a secret value.");
        }
    }

    private List<FakeLogRecord> SecretEntries() =>
        _logs.GetSnapshot()
            .Where(entry => entry.Category == typeof(AppSettingsService).FullName
                            && entry.Level == LogLevel.Information
                            && entry.StructuredState!.Any(pair => pair.Key == "Secret"))
            .ToList();

    private static string? State(FakeLogRecord record, string key) =>
        record.StructuredState!.Single(pair => pair.Key == key).Value;
}
