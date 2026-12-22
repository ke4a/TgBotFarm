using BotFarm.Core.Models;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;

namespace BotFarm.Core.UnitTests.Services;

/// <summary>
/// Pins the stored document of each core model, so documents written before and after a mapping change stay
/// readable by both.
/// </summary>
[TestFixture]
public class MongoClassMapsTests
{
    private static readonly DateTime UpdatedAt = new(2026, 11, 26, 10, 30, 0, DateTimeKind.Utc);

    [Test]
    public void BotSettings_IsStoredUnderTheBotName()
    {
        var settings = new BotSettings
        {
            BotName = "TestBot",
            ProtectedToken = "protected-token",
            TelegramBotId = 123456,
            AdminChatId = -100200,
            ProtectedWebhookSecret = "protected-secret",
            Emoji = "🤖",
            UpdatedAtUtc = UpdatedAt,
            UpdatedBy = "admin"
        };

        var expected = new BsonDocument
        {
            { "_id", "TestBot" },
            { "ProtectedToken", "protected-token" },
            { "TelegramBotId", 123456L },
            { "AdminChatId", -100200L },
            { "ProtectedWebhookSecret", "protected-secret" },
            { "Emoji", "🤖" },
            { "UpdatedAtUtc", new BsonDateTime(UpdatedAt) },
            { "UpdatedBy", "admin" }
        };
        Assert.That(settings.ToBsonDocument(), Is.EqualTo(expected));
    }

    [Test]
    public void BotSettings_WithoutTelegramBotId_LeavesItOutButKeepsOtherEmptyValues()
    {
        var settings = new BotSettings { BotName = "TestBot", UpdatedAtUtc = UpdatedAt };

        var expected = new BsonDocument
        {
            { "_id", "TestBot" },
            { "ProtectedToken", BsonNull.Value },
            { "AdminChatId", BsonNull.Value },
            { "ProtectedWebhookSecret", BsonNull.Value },
            { "Emoji", BsonNull.Value },
            { "UpdatedAtUtc", new BsonDateTime(UpdatedAt) },
            { "UpdatedBy", string.Empty }
        };
        Assert.That(settings.ToBsonDocument(), Is.EqualTo(expected));
    }

    [Test]
    public void BotSettings_DeserializesDocumentsWithUnknownFields()
    {
        var document = new BsonDocument
        {
            { "_id", "TestBot" },
            { "TelegramBotId", 123456L },
            { "UpdatedAtUtc", new BsonDateTime(UpdatedAt) },
            { "UpdatedBy", "admin" },
            { "RemovedField", true }
        };

        var settings = BsonSerializer.Deserialize<BotSettings>(document);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(settings.BotName, Is.EqualTo("TestBot"));
            Assert.That(settings.TelegramBotId, Is.EqualTo(123456));
            Assert.That(settings.ProtectedToken, Is.Null);
            Assert.That(settings.UpdatedBy, Is.EqualTo("admin"));
        }
    }

    [Test]
    public void BotControlState_IsStoredUnderTheBotName()
    {
        var state = new BotControlState
        {
            BotName = "TestBot",
            DesiredEnabled = true,
            UpdatedAtUtc = UpdatedAt
        };

        var expected = new BsonDocument
        {
            { "_id", "TestBot" },
            { "DesiredEnabled", true },
            { "UpdatedAtUtc", new BsonDateTime(UpdatedAt) }
        };
        Assert.That(state.ToBsonDocument(), Is.EqualTo(expected));
    }

    [Test]
    public void PaymentSettings_IsStoredUnderTheBotName()
    {
        var settings = new PaymentSettings
        {
            BotName = "TestBot",
            DonationsEnabled = true,
            DonationAmounts = [10, 50],
            PaymentSupportEnabled = true,
            SupportContact = "support@example.com",
            Terms = new Dictionary<string, string> { [string.Empty] = "Default terms", ["ru-RU"] = "Условия" },
            UpdatedAtUtc = UpdatedAt,
            UpdatedBy = "admin"
        };

        var expected = new BsonDocument
        {
            { "_id", "TestBot" },
            { "DonationsEnabled", true },
            { "DonationAmounts", new BsonArray { 10, 50 } },
            { "PaymentSupportEnabled", true },
            { "SupportContact", "support@example.com" },
            { "Terms", new BsonDocument { { string.Empty, "Default terms" }, { "ru-RU", "Условия" } } },
            { "UpdatedAtUtc", new BsonDateTime(UpdatedAt) },
            { "UpdatedBy", "admin" }
        };
        Assert.That(settings.ToBsonDocument(), Is.EqualTo(expected));
    }

    [Test]
    public void PaymentSettings_DeserializesDocumentsWithUnknownFields()
    {
        var document = new BsonDocument
        {
            { "_id", "TestBot" },
            { "DonationsEnabled", true },
            { "DonationAmounts", new BsonArray { 5 } },
            { "RemovedField", true }
        };

        var settings = BsonSerializer.Deserialize<PaymentSettings>(document);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(settings.BotName, Is.EqualTo("TestBot"));
            Assert.That(settings.DonationsEnabled, Is.True);
            Assert.That(settings.DonationAmounts, Is.EqualTo(new[] { 5 }));
        }
    }

    [Test]
    public void ChatSettings_IsStoredUnderTheChatId()
    {
        var settings = new ChatSettings { ChatId = -100123, Language = "en" };

        var expected = new BsonDocument { { "_id", -100123L }, { "Language", "en" } };
        Assert.That(settings.ToBsonDocument(), Is.EqualTo(expected));
    }

    [Test]
    public void DerivedChatSettings_AreStoredUnderTheChatIdWithTheirOwnFields()
    {
        var settings = new ExtendedChatSettings { ChatId = 42, Language = null, Theme = "dark" };

        var document = settings.ToBsonDocument();
        var restored = BsonSerializer.Deserialize<ExtendedChatSettings>(document);

        var expected = new BsonDocument { { "_id", 42L }, { "Language", BsonNull.Value }, { "Theme", "dark" } };
        using (Assert.EnterMultipleScope())
        {
            Assert.That(document, Is.EqualTo(expected));
            Assert.That(restored.ChatId, Is.EqualTo(42));
            Assert.That(restored.Theme, Is.EqualTo("dark"));
        }
    }

    [Test]
    public void RemoteCopyStatus_IsStoredWithoutAKeyWithReasonsAsNames()
    {
        var status = new RemoteCopyStatus
        {
            LastSuccessAt = UpdatedAt,
            FailedCopies = new Dictionary<string, IReadOnlyList<BackupCopyFailure>>
            {
                ["TestBot"] =
                [
                    new BackupCopyFailure
                    {
                        BackupName = "20261128050000.zip",
                        Reason = BackupOperationFailure.HostKeyMismatch,
                        At = UpdatedAt
                    }
                ]
            },
            AlertedBots = ["TestBot"]
        };

        var expected = new BsonDocument
        {
            { "LastSuccessAt", new BsonDateTime(UpdatedAt) },
            {
                "FailedCopies", new BsonDocument
                {
                    {
                        "TestBot", new BsonArray
                        {
                            new BsonDocument
                            {
                                { "BackupName", "20261128050000.zip" },
                                { "Reason", "HostKeyMismatch" },
                                { "At", new BsonDateTime(UpdatedAt) }
                            }
                        }
                    }
                }
            },
            { "AlertedBots", new BsonArray { "TestBot" } }
        };
        Assert.That(status.ToBsonDocument(), Is.EqualTo(expected));
    }

    [Test]
    public void RemoteCopyStatus_WithoutALastSuccess_LeavesItOut()
    {
        var document = new RemoteCopyStatus().ToBsonDocument();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(document.Contains("LastSuccessAt"), Is.False);
            Assert.That(document["FailedCopies"], Is.EqualTo(new BsonDocument()));
            Assert.That(document["AlertedBots"], Is.EqualTo(new BsonArray()));
        }
    }

    [Test]
    public void RemoteCopyStatus_DeserializesTheStoredDocumentIgnoringItsKeyAndUnknownFields()
    {
        var document = new BsonDocument
        {
            { "_id", "copy-status" },
            {
                "FailedCopies", new BsonDocument
                {
                    {
                        "TestBot", new BsonArray
                        {
                            new BsonDocument
                            {
                                { "BackupName", "20261128050000.zip" },
                                { "Reason", "Network" },
                                { "At", new BsonDateTime(UpdatedAt) }
                            }
                        }
                    }
                }
            },
            { "AlertedBots", new BsonArray { "TestBot", "OtherBot" } },
            { "RemovedField", true }
        };

        var status = BsonSerializer.Deserialize<RemoteCopyStatus>(document);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(status.LastSuccessAt, Is.Null);
            Assert.That(status.FailedCopies.Keys, Is.EqualTo(new[] { "TestBot" }));
            Assert.That(status.FailedCopies["TestBot"], Is.EqualTo(new[]
            {
                new BackupCopyFailure
                {
                    BackupName = "20261128050000.zip",
                    Reason = BackupOperationFailure.Network,
                    At = UpdatedAt
                }
            }));
            Assert.That(status.AlertedBots, Is.EqualTo(new[] { "TestBot", "OtherBot" }));
        }
    }

    [Test]
    public void BackupSettingsDocument_IsStoredUnderTheGroupKeyWithCamelCaseFieldsAndNoDiscriminator()
    {
        var document = new BackupSettingsDocument
        {
            Version = 3,
            UpdatedAtUtc = UpdatedAt,
            UpdatedBy = "admin",
            NightlyBackupEnabled = false,
            BackupTime = "03:30",
            TimeZone = "Europe/Berlin",
            KeepOnServer = 5,
            KeepRemote = 60
        };

        var expected = new BsonDocument
        {
            { "_id", "backups" },
            { "version", 3L },
            { "updatedAtUtc", new BsonDateTime(UpdatedAt) },
            { "updatedBy", "admin" },
            { "nightlyBackupEnabled", false },
            { "backupTime", "03:30" },
            { "timeZone", "Europe/Berlin" },
            { "keepOnServer", 5 },
            { "keepRemote", 60 }
        };
        Assert.That(document.ToBsonDocument(document.GetType()), Is.EqualTo(expected));
    }

    [Test]
    public void SftpSettingsDocument_IsStoredWithItsProtectedSecrets()
    {
        var document = new SftpSettingsDocument
        {
            Version = 1,
            UpdatedAtUtc = UpdatedAt,
            UpdatedBy = "admin",
            Host = "sftp.example.test",
            Port = 2222,
            UserName = "backup",
            RemoteFolder = "copies",
            HostKeyFingerprint = "SHA256:test",
            ProtectedPassword = "protected-password",
            ProtectedPrivateKey = "protected-key",
            ProtectedPrivateKeyPassphrase = "protected-passphrase"
        };

        var expected = new BsonDocument
        {
            { "_id", "sftp" },
            { "version", 1L },
            { "updatedAtUtc", new BsonDateTime(UpdatedAt) },
            { "updatedBy", "admin" },
            { "host", "sftp.example.test" },
            { "port", 2222 },
            { "userName", "backup" },
            { "remoteFolder", "copies" },
            { "hostKeyFingerprint", "SHA256:test" },
            { "protectedPassword", "protected-password" },
            { "protectedPrivateKey", "protected-key" },
            { "protectedPrivateKeyPassphrase", "protected-passphrase" }
        };
        Assert.That(document.ToBsonDocument(document.GetType()), Is.EqualTo(expected));
    }

    [Test]
    public void AppGroupSettingsDocument_IsStoredUnderTheAppKey()
    {
        var document = new AppGroupSettingsDocument
        {
            Version = 2,
            UpdatedAtUtc = UpdatedAt,
            UpdatedBy = "admin",
            MemoryThresholdMb = 2048,
            RestartEveryHours = 24
        };

        var expected = new BsonDocument
        {
            { "_id", "app" },
            { "version", 2L },
            { "updatedAtUtc", new BsonDateTime(UpdatedAt) },
            { "updatedBy", "admin" },
            { "memoryThresholdMb", 2048L },
            { "restartEveryHours", 24 }
        };
        Assert.That(document.ToBsonDocument(document.GetType()), Is.EqualTo(expected));
    }

    [Test]
    public void LoggingSettingsDocument_IsStoredUnderTheLoggingKey()
    {
        var document = new LoggingSettingsDocument { Version = 1, UpdatedAtUtc = UpdatedAt, UpdatedBy = "admin", MinimumLevel = "Debug" };

        var expected = new BsonDocument
        {
            { "_id", "logging" },
            { "version", 1L },
            { "updatedAtUtc", new BsonDateTime(UpdatedAt) },
            { "updatedBy", "admin" },
            { "minimumLevel", "Debug" }
        };
        Assert.That(document.ToBsonDocument(document.GetType()), Is.EqualTo(expected));
    }

    [Test]
    public void AppSettingsDocument_WithoutSavedSettings_LeavesEverySettingOut()
    {
        var document = new BackupSettingsDocument { Version = 1, UpdatedAtUtc = UpdatedAt, UpdatedBy = "admin" };

        var stored = document.ToBsonDocument(document.GetType());

        Assert.That(stored.Names, Is.EquivalentTo(new[] { "_id", "version", "updatedAtUtc", "updatedBy" }));
    }

    [Test]
    public void AppSettingsDocument_DeserializesTheStoredDocumentIgnoringItsKeyAndUnknownFields()
    {
        var stored = new BsonDocument
        {
            { "_id", "backups" },
            { "version", 4L },
            { "updatedAtUtc", new BsonDateTime(UpdatedAt) },
            { "updatedBy", "admin" },
            { "keepRemote", 12 },
            { "removedField", true }
        };

        var document = BsonSerializer.Deserialize<BackupSettingsDocument>(stored);

        Assert.That(
            document,
            Is.EqualTo(new BackupSettingsDocument
            {
                Version = 4,
                UpdatedAtUtc = UpdatedAt,
                UpdatedBy = "admin",
                KeepRemote = 12
            }));
    }

    [Test]
    public void AdminHistoryEntry_RoundTripsWithTheResultAsText()
    {
        var entry = new AdminHistoryEntry
        {
            AtUtc = UpdatedAt,
            Administrator = "Jane Doe",
            TelegramUserId = 123456,
            BotName = "TestBot",
            Action = AdminActions.ChatDelete,
            Target = "-100200",
            TargetName = "Group",
            Result = AdminHistoryResult.Partial,
            Reason = AdminActions.Reasons.SomeChatsFailed,
            Details =
            [
                new AdminHistoryDetail(AdminActions.Details.Sent, "2"),
                new AdminHistoryDetail(AdminActions.Details.Failed, "1")
            ]
        };

        var document = entry.ToBsonDocument();
        var restored = BsonSerializer.Deserialize<AdminHistoryEntry>(document);

        var expected = new BsonDocument
        {
            { "AtUtc", new BsonDateTime(UpdatedAt) },
            { "Administrator", "Jane Doe" },
            { "TelegramUserId", 123456L },
            { "BotName", "TestBot" },
            { "Action", "chat.delete" },
            { "Target", "-100200" },
            { "TargetName", "Group" },
            { "Result", "Partial" },
            { "Reason", "SomeChatsFailed" },
            {
                "Details", new BsonArray
                {
                    new BsonDocument { { "Code", "sent" }, { "Value", "2" } },
                    new BsonDocument { { "Code", "failed" }, { "Value", "1" } }
                }
            }
        };
        using (Assert.EnterMultipleScope())
        {
            Assert.That(document, Is.EqualTo(expected));
            Assert.That(restored.Details, Is.EqualTo(entry.Details));
            Assert.That(restored with { Details = entry.Details }, Is.EqualTo(entry));
        }
    }

    [Test]
    public void AdminHistoryEntry_WithoutOptionalValues_LeavesThemOut()
    {
        var entry = new AdminHistoryEntry
        {
            AtUtc = UpdatedAt,
            Action = AdminActions.AppShutdown,
            Result = AdminHistoryResult.Requested
        };

        var document = entry.ToBsonDocument();
        var restored = BsonSerializer.Deserialize<AdminHistoryEntry>(document);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(document.Names, Is.EquivalentTo(new[] { "AtUtc", "Action", "Result" }));
            Assert.That(restored.Details, Is.Empty);
            Assert.That(restored with { Details = entry.Details }, Is.EqualTo(entry));
        }
    }

    [Test]
    public void AdminHistoryEntry_DeserializesUnknownFieldsAndActionCodes()
    {
        var document = new BsonDocument
        {
            { "_id", ObjectId.GenerateNewId() },
            { "AtUtc", new BsonDateTime(UpdatedAt) },
            { "Action", "future.action" },
            { "Result", "Done" },
            { "Details", new BsonArray { new BsonDocument { { "Code", "new" }, { "Value", "1" }, { "Extra", true } } } },
            { "RemovedField", true }
        };

        var entry = BsonSerializer.Deserialize<AdminHistoryEntry>(document);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Action, Is.EqualTo("future.action"));
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Done));
            Assert.That(entry.Details, Is.EqualTo(new[] { new AdminHistoryDetail("new", "1") }));
        }
    }

    private sealed class ExtendedChatSettings : ChatSettings
    {
        public string? Theme { get; set; }
    }
}
