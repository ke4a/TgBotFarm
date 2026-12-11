using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class AppSettingsValidatorTests
{
    private readonly AppSettingsValidator _validator = new();

    [Test]
    public void Backups_WithoutSavedSettings_HasNothingToCheck()
    {
        var failures = Validate(new BackupSettingsDocument());

        Assert.That(failures, Is.Empty);
    }

    [Test]
    public void Backups_WithValidSettings_Passes()
    {
        var failures = Validate(new BackupSettingsDocument
        {
            NightlyBackupEnabled = false,
            BackupTime = "23:59",
            TimeZone = "Europe/Berlin",
            KeepOnServer = 1,
            KeepRemote = 365
        });

        Assert.That(failures, Is.Empty);
    }

    [TestCase(0)]
    [TestCase(366)]
    [TestCase(-1)]
    public void Backups_WithRetentionOutsideTheRange_NamesTheFieldAndTheAllowedValues(int keep)
    {
        var failures = Validate(new BackupSettingsDocument { KeepOnServer = keep, KeepRemote = keep });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(failures.Select(failure => failure.Field), Is.EqualTo(new[]
            {
                nameof(BackupSettingsDocument.KeepOnServer), nameof(BackupSettingsDocument.KeepRemote)
            }));
            Assert.That(failures[0].Message, Is.EqualTo("Archives kept on the server must be a whole number from 1 to 365."));
            Assert.That(failures[1].Message, Is.EqualTo("Copies kept on the SFTP server must be a whole number from 1 to 365."));
        }
    }

    [TestCase("25:00")]
    [TestCase("5:00")]
    [TestCase("05:00:00")]
    [TestCase("24:00")]
    [TestCase("05:60")]
    [TestCase("")]
    [TestCase("five")]
    public void Backups_WithABackupTimeNotInHhMmForm_NamesTheFieldAndTheAllowedForm(string backupTime)
    {
        var failures = Validate(new BackupSettingsDocument { BackupTime = backupTime });

        var failure = failures.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure.Field, Is.EqualTo(nameof(BackupSettingsDocument.BackupTime)));
            Assert.That(failure.Message, Is.EqualTo("Backup time must be a 24-hour time in HH:mm form, for example 05:00."));
        }
    }

    [TestCase("00:00")]
    [TestCase("05:00")]
    [TestCase("23:59")]
    public void Backups_WithABackupTimeInHhMmForm_Passes(string backupTime)
    {
        var failures = Validate(new BackupSettingsDocument { BackupTime = backupTime });

        Assert.That(failures, Is.Empty);
    }

    [TestCase("Mars/Olympus_Mons")]
    [TestCase("")]
    [TestCase("   ")]
    public void Backups_WithAnUnknownTimeZone_NamesTheFieldAndAnExample(string timeZone)
    {
        var failures = Validate(new BackupSettingsDocument { TimeZone = timeZone });

        var failure = failures.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure.Field, Is.EqualTo(nameof(BackupSettingsDocument.TimeZone)));
            Assert.That(
                failure.Message,
                Is.EqualTo("Time zone must be an IANA time zone ID known to this system, for example Europe/Berlin or UTC."));
        }
    }

    [TestCase("UTC")]
    [TestCase("Europe/Berlin")]
    [TestCase("America/New_York")]
    public void Backups_WithAKnownTimeZone_Passes(string timeZone)
    {
        var failures = Validate(new BackupSettingsDocument { TimeZone = timeZone });

        Assert.That(failures, Is.Empty);
    }

    [Test]
    public void Backups_WithSeveralInvalidSettings_ReportsEachOnce()
    {
        var failures = Validate(new BackupSettingsDocument
        {
            BackupTime = "five",
            TimeZone = "Nowhere",
            KeepOnServer = 0,
            KeepRemote = 400
        });

        Assert.That(failures.Select(failure => failure.Field), Is.EquivalentTo(new[]
        {
            nameof(BackupSettingsDocument.BackupTime),
            nameof(BackupSettingsDocument.TimeZone),
            nameof(BackupSettingsDocument.KeepOnServer),
            nameof(BackupSettingsDocument.KeepRemote)
        }));
    }

    private static SftpSettingsDocument CompleteSftp() => new()
    {
        Host = "sftp.example.com",
        UserName = "botfarm",
        HostKeyFingerprint = TestHostKeyFingerprints.Prefixed
    };

    [Test]
    public void Sftp_WithoutSavedSettings_HasNothingToCheck()
    {
        var failures = Validate(new SftpSettingsDocument());

        Assert.That(failures, Is.Empty);
    }

    [Test]
    public void Sftp_WithACompleteConnectionAndAPassword_Passes()
    {
        var failures = Validate(
            CompleteSftp() with { Port = 2222, RemoteFolder = "upload/botfarm" },
            new SftpSecrets("secret", null, null));

        Assert.That(failures, Is.Empty);
    }

    [TestCase(1)]
    [TestCase(22)]
    [TestCase(65535)]
    public void Sftp_WithAPortInTheRange_Passes(int port)
    {
        var failures = Validate(new SftpSettingsDocument { Port = port });

        Assert.That(failures, Is.Empty);
    }

    [TestCase(0)]
    [TestCase(65536)]
    [TestCase(-1)]
    public void Sftp_WithAPortOutsideTheRange_NamesTheFieldAndTheAllowedValues(int port)
    {
        var failures = Validate(new SftpSettingsDocument { Port = port });

        var failure = failures.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure.Field, Is.EqualTo(nameof(SftpSettingsDocument.Port)));
            Assert.That(failure.Message, Is.EqualTo("SFTP port must be a whole number from 1 to 65535."));
        }
    }

    [Test]
    public void Sftp_WithAHostOnly_NamesTheUserNameTheFingerprintAndTheSignIn()
    {
        var failures = Validate(new SftpSettingsDocument { Host = "sftp.example.com" });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(failures.Select(failure => failure.Field), Is.EquivalentTo(new[]
            {
                nameof(SftpSettingsDocument.UserName),
                nameof(SftpSettingsDocument.HostKeyFingerprint),
                nameof(SftpSecretChanges.Password)
            }));
            Assert.That(
                failures.Single(failure => failure.Field == nameof(SftpSettingsDocument.UserName)).Message,
                Is.EqualTo("The SFTP user name is required when a host is set."));
            Assert.That(
                failures.Single(failure => failure.Field == nameof(SftpSettingsDocument.HostKeyFingerprint)).Message,
                Is.EqualTo("The SFTP host key fingerprint is required when a host is set."));
            Assert.That(
                failures.Single(failure => failure.Field == nameof(SftpSecretChanges.Password)).Message,
                Is.EqualTo("A password or a private key is required when a host is set."));
        }
    }

    [Test]
    public void Sftp_WithoutAHost_NeedsNoOtherSetting()
    {
        var failures = Validate(new SftpSettingsDocument { UserName = "botfarm", RemoteFolder = "copies" });

        Assert.That(failures, Is.Empty);
    }

    [TestCase("", "botfarm")]
    [TestCase("   ", "botfarm")]
    [TestCase("sftp.example.com", "")]
    [TestCase("sftp.example.com", "   ")]
    public void Sftp_WithABlankHostOrUserName_TreatsItAsMissing(string host, string userName)
    {
        var document = CompleteSftp() with { Host = host, UserName = userName };

        var failures = Validate(document, new SftpSecrets("secret", null, null));

        string[] expected = string.IsNullOrWhiteSpace(host) ? [] : [nameof(SftpSettingsDocument.UserName)];
        Assert.That(failures.Select(failure => failure.Field), Is.EqualTo(expected));
    }

    [Test]
    public void Sftp_WithAHostAndAPrivateKeyAndNoPassword_Passes()
    {
        var failures = Validate(CompleteSftp(), new SftpSecrets(null, TestPrivateKeys.Unencrypted(), null));

        Assert.That(failures, Is.Empty);
    }

    [Test]
    public void Sftp_WithAHostAndBlankSecrets_NamesTheSignIn()
    {
        var failures = Validate(CompleteSftp(), new SftpSecrets("  ", "", null));

        Assert.That(failures.Select(failure => failure.Field), Is.EqualTo(new[] { nameof(SftpSecretChanges.Password) }));
    }

    [Test]
    public void Sftp_WithAnUnparsablePrivateKey_NamesTheKeyAndNeverEchoesIt()
    {
        var failures = Validate(
            new SftpSettingsDocument(),
            new SftpSecrets(null, "-----BEGIN OPENSSH PRIVATE KEY-----\nkey-text-marker\n-----END OPENSSH PRIVATE KEY-----", null));

        var failure = failures.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure.Field, Is.EqualTo(nameof(SftpSecretChanges.PrivateKey)));
            Assert.That(
                failure.Message,
                Is.EqualTo("The private key could not be read. Check the key text and, when it is encrypted, its passphrase."));
            Assert.That(failure.Message, Does.Not.Contain("key-text-marker"));
        }
    }

    [Test]
    public void Sftp_WithAReadablePrivateKey_Passes()
    {
        var failures = Validate(new SftpSettingsDocument(), new SftpSecrets(null, TestPrivateKeys.Unencrypted(), null));

        Assert.That(failures, Is.Empty);
    }

    [Test]
    public void Sftp_WithAnEncryptedPrivateKeyAndItsPassphrase_Passes()
    {
        var key = TestPrivateKeys.Encrypted("key-passphrase");

        var failures = Validate(new SftpSettingsDocument(), new SftpSecrets(null, key, "key-passphrase"));

        Assert.That(failures, Is.Empty);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("wrong-passphrase")]
    public void Sftp_WithAnEncryptedPrivateKeyAndNoOrAWrongPassphrase_NamesTheKey(string? passphrase)
    {
        var key = TestPrivateKeys.Encrypted("key-passphrase");

        var failures = Validate(new SftpSettingsDocument(), new SftpSecrets(null, key, passphrase));

        var failure = failures.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure.Field, Is.EqualTo(nameof(SftpSecretChanges.PrivateKey)));
            Assert.That(failure.Message, Does.Not.Contain("key-passphrase"));
        }
    }

    [Test]
    public void Sftp_WithAnUnencryptedPrivateKeyAndAnUnneededPassphrase_Passes()
    {
        var failures = Validate(
            new SftpSettingsDocument(),
            new SftpSecrets(null, TestPrivateKeys.Unencrypted(), "not-needed"));

        Assert.That(failures, Is.Empty);
    }

    [Test]
    public void Sftp_WithAFingerprintWithThePrefix_Passes() =>
        Assert.That(ValidateFingerprint(TestHostKeyFingerprints.Prefixed), Is.Empty);

    [Test]
    public void Sftp_WithAFingerprintWithoutThePrefix_Passes() =>
        Assert.That(ValidateFingerprint(TestHostKeyFingerprints.Unprefixed), Is.Empty);

    [Test]
    public void Sftp_WithAPaddedLowerCasePrefixedFingerprintWithSpaces_Passes() =>
        Assert.That(ValidateFingerprint("  sha256:" + TestHostKeyFingerprints.Padded + " "), Is.Empty);

    [TestCase("MD5:16:27:ac:a5:76:28:2d:36:63:1b:56:4d:eb:df:a6:48", TestName = "AnMd5ColonForm")]
    [TestCase("16:27:ac:a5:76:28:2d:36:63:1b:56:4d:eb:df:a6:48", TestName = "AnMd5ColonFormWithoutPrefix")]
    [TestCase("256 SHA256:uNiVztksCsDhcc0u9e8BujQXVUpKZIDTMczCvj3tD2s root@example.com (ED25519)", TestName = "AFullSshKeygenLine")]
    [TestCase("SHA256:", TestName = "OnlyThePrefix")]
    [TestCase("SHA256:abc", TestName = "ABase64ValueThatIsTooShort")]
    [TestCase("SHA256:not base64 !", TestName = "TextThatIsNotBase64")]
    [TestCase("SHA512:/9rBVUplEzXm0NSmjgO7RrDBSN4BtINnQEUoWd+SYjYv0uNVKhxcUBNMm4oSQ0PTB1Y0KAhsYk3OFpGPsSN9oQ", TestName = "ASha512Fingerprint")]
    public void Sftp_WithAFingerprintThatIsNotSha256_NamesTheFingerprint(string fingerprint)
    {
        var failures = ValidateFingerprint(fingerprint);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(failures.Select(failure => failure.Field), Is.EqualTo(new[] { nameof(SftpSettingsDocument.HostKeyFingerprint) }));
            Assert.That(
                failures.Single().Message,
                Is.EqualTo("The SFTP host key fingerprint must be the SHA256 fingerprint of the server's host key."));
        }
    }

    [Test]
    public void Sftp_WithAMalformedFingerprintAndNoHost_NamesTheFingerprint()
    {
        var failures = Validate(new SftpSettingsDocument { HostKeyFingerprint = "MD5:16:27:ac" });

        var failure = failures.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure.Field, Is.EqualTo(nameof(SftpSettingsDocument.HostKeyFingerprint)));
            Assert.That(
                failure.Message,
                Is.EqualTo("The SFTP host key fingerprint must be the SHA256 fingerprint of the server's host key."));
        }
    }

    [Test]
    public void Sftp_WithAWellFormedFingerprintAndNoHost_Passes() =>
        Assert.That(
            Validate(new SftpSettingsDocument { HostKeyFingerprint = TestHostKeyFingerprints.Prefixed }),
            Is.Empty);

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void Sftp_WithABlankFingerprintAndNoHost_Passes(string? fingerprint) =>
        Assert.That(
            Validate(new SftpSettingsDocument { HostKeyFingerprint = fingerprint }),
            Is.Empty);

    private IReadOnlyList<AppSettingsFieldFailure> ValidateFingerprint(string fingerprint) =>
        Validate(
            new SftpSettingsDocument { Host = "sftp.example.com", UserName = "botfarm", HostKeyFingerprint = fingerprint },
            new SftpSecrets("secret", null, null));

    [Test]
    public void Sftp_WithSeveralInvalidSettings_ReportsEachOnce()
    {
        var failures = Validate(
            new SftpSettingsDocument { Host = "sftp.example.com", Port = 0 },
            new SftpSecrets(null, "not a key", null));

        Assert.That(failures.Select(failure => failure.Field), Is.EquivalentTo(new[]
        {
            nameof(SftpSettingsDocument.Port),
            nameof(SftpSettingsDocument.UserName),
            nameof(SftpSettingsDocument.HostKeyFingerprint),
            nameof(SftpSecretChanges.PrivateKey)
        }));
    }

    [Test]
    public void App_WithoutSavedSettings_HasNothingToCheck() =>
        Assert.That(Validate(new AppGroupSettingsDocument()), Is.Empty);

    [TestCase(1L)]
    [TestCase(400L)]
    [TestCase(1_048_576L)]
    public void App_WithAMemoryThresholdInTheRange_Passes(long thresholdMb) =>
        Assert.That(Validate(new AppGroupSettingsDocument { MemoryThresholdMb = thresholdMb }), Is.Empty);

    [TestCase(0L)]
    [TestCase(-1L)]
    [TestCase(1_048_577L)]
    public void App_WithAMemoryThresholdOutsideTheRange_NamesTheFieldAndTheAllowedValues(long thresholdMb)
    {
        var failure = Validate(new AppGroupSettingsDocument { MemoryThresholdMb = thresholdMb }).Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure.Field, Is.EqualTo(nameof(AppGroupSettingsDocument.MemoryThresholdMb)));
            Assert.That(failure.Message, Is.EqualTo("Memory threshold must be a whole number of megabytes from 1 to 1048576."));
        }
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(720)]
    public void App_WithARestartIntervalInTheRange_Passes(int hours) =>
        Assert.That(Validate(new AppGroupSettingsDocument { RestartEveryHours = hours }), Is.Empty);

    [TestCase(721)]
    [TestCase(-1)]
    public void App_WithARestartIntervalOutsideTheRange_NamesTheFieldAndTheAllowedValues(int hours)
    {
        var failure = Validate(new AppGroupSettingsDocument { RestartEveryHours = hours }).Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure.Field, Is.EqualTo(nameof(AppGroupSettingsDocument.RestartEveryHours)));
            Assert.That(failure.Message, Is.EqualTo("Restart interval must be 0 (off) or a whole number of hours from 1 to 720."));
        }
    }

    [Test]
    public void App_WithBothValuesInvalid_ReportsEachOnce()
    {
        var failures = Validate(new AppGroupSettingsDocument { MemoryThresholdMb = 0, RestartEveryHours = 721 });

        Assert.That(failures.Select(failure => failure.Field), Is.EqualTo(new[]
        {
            nameof(AppGroupSettingsDocument.MemoryThresholdMb), nameof(AppGroupSettingsDocument.RestartEveryHours)
        }));
    }

    [Test]
    public void Logging_WithoutASavedLevel_HasNothingToCheck() =>
        Assert.That(Validate(new LoggingSettingsDocument()), Is.Empty);

    [TestCase("Trace")]
    [TestCase("Debug")]
    [TestCase("Information")]
    [TestCase("Warning")]
    [TestCase("Error")]
    [TestCase("Critical")]
    public void Logging_WithOneOfTheSixLevels_Passes(string level) =>
        Assert.That(Validate(new LoggingSettingsDocument { MinimumLevel = level }), Is.Empty);

    [TestCase("None")]
    [TestCase("Verbose")]
    [TestCase("2")]
    [TestCase("")]
    public void Logging_WithAnyOtherLevel_NamesTheFieldAndTheAllowedLevels(string level)
    {
        var failure = Validate(new LoggingSettingsDocument { MinimumLevel = level }).Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure.Field, Is.EqualTo(nameof(LoggingSettingsDocument.MinimumLevel)));
            Assert.That(
                failure.Message,
                Is.EqualTo("Minimum level must be one of Trace, Debug, Information, Warning, Error or Critical."));
        }
    }

    private IReadOnlyList<AppSettingsFieldFailure> Validate(AppSettingsDocument document, SftpSecrets? secrets = null) =>
        _validator.Validate(document, secrets ?? SftpSecrets.None);
}
