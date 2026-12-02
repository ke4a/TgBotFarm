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
            LastCommandId = "command-1",
            UpdatedAtUtc = UpdatedAt
        };

        var expected = new BsonDocument
        {
            { "_id", "TestBot" },
            { "DesiredEnabled", true },
            { "LastCommandId", "command-1" },
            { "UpdatedAtUtc", new BsonDateTime(UpdatedAt) }
        };
        Assert.That(state.ToBsonDocument(), Is.EqualTo(expected));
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

    private sealed class ExtendedChatSettings : ChatSettings
    {
        public string? Theme { get; set; }
    }
}
