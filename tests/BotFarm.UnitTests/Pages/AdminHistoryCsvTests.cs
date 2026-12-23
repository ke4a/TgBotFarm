using System.Text;
using BotFarm.Core.Models;
using BotFarm.Pages;
using BotFarm.TestKit;

namespace BotFarm.UnitTests.Pages;

/// <summary>
/// Checks the bytes of the history's CSV file.
/// </summary>
[TestFixture]
public class AdminHistoryCsvTests
{
    private static readonly DateTime At = new(2026, 12, 22, 14, 32, 5, DateTimeKind.Utc);

    [Test]
    public void Write_WithoutEntries_IsTheHeaderInUtf8WithAByteOrderMarkAndCrlf()
    {
        var bytes = AdminHistoryCsv.Write([], ',');

        Assert.That(
            bytes,
            Is.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF }
                .Concat("time,admin,bot,action,target,result,details\r\n"u8.ToArray())));
    }

    [Test]
    public void Write_TheExampleOfTheContract_MatchesIt()
    {
        AdminHistoryEntry[] entries =
        [
            new()
            {
                AtUtc = At,
                Administrator = "admin",
                BotName = "TestBot",
                Action = AdminActions.MessageBroadcast,
                Result = AdminHistoryResult.Partial,
                Reason = AdminActions.Reasons.SomeChatsFailed,
                Details =
                [
                    new(AdminActions.Details.Sent, "118"),
                    new(AdminActions.Details.Unreachable, "1"),
                    new(AdminActions.Details.Failed, "1")
                ]
            },
            Entry(AdminActions.ChatDelete) with
            {
                AtUtc = new(2026, 12, 22, 14, 10, 41, DateTimeKind.Utc),
                Target = "-1001234567890",
                TargetName = "=Name"
            },
            Entry(AdminActions.ChatDelete) with
            {
                AtUtc = new(2026, 12, 22, 14, 2, 17, DateTimeKind.Utc),
                Target = "-1009876543210"
            }
        ];

        var text = Text(entries);

        Assert.That(text, Is.EqualTo(
            "time,admin,bot,action,target,result,details\r\n" +
            "2026-12-22T14:32:05Z,admin,TestBot,message.broadcast,,Partial," +
            "\"sent=118, unreachable=1, failed=1, reason=SomeChatsFailed\"\r\n" +
            "2026-12-22T14:10:41Z,admin,TestBot,chat.delete,'=Name (-1001234567890),Done,\r\n" +
            "2026-12-22T14:02:17Z,admin,TestBot,chat.delete,-1009876543210,Done,\r\n"));
    }

    [Test]
    public void Write_WithSemicolons_SeparatesEveryColumnWithThem()
    {
        var text = Text([Entry(AdminActions.BotEnable)], ';');

        Assert.That(text, Is.EqualTo(
            "time;admin;bot;action;target;result;details\r\n" +
            "2026-12-22T14:32:05Z;admin;TestBot;bot.enable;;Done;\r\n"));
    }

    [TestCase("ru-RU")]
    [TestCase("uk-UA")]
    [TestCase("de-DE")]
    [TestCase("ar-SA")]
    [TestCase("fa-IR")]
    public void Write_UnderAnotherCulture_IsTheSame(string culture)
    {
        AdminHistoryEntry[] entries =
        [
            Entry(AdminActions.RefundDonation) with
            {
                Administrator = "Ann",
                TelegramUserId = -42,
                Target = "-7",
                Details = [new(AdminActions.Details.Stars, "50")]
            }
        ];
        string invariant;
        using (new CultureScope("en-US"))
        {
            invariant = Text(entries);
        }

        using var _ = new CultureScope(culture);

        Assert.That(Text(entries), Is.EqualTo(invariant));
        Assert.That(invariant, Does.Contain("2026-12-22T14:32:05Z,Ann (Telegram -42),TestBot,refund.donation,-7,Done,stars=50"));
    }

    [Test]
    public void Write_WithoutAnAdministratorOrABot_WritesUnknownAndAnEmptyColumn()
    {
        var row = Row(Entry(AdminActions.AccessSignIn) with
        {
            Administrator = null,
            BotName = null,
            Result = AdminHistoryResult.Failed,
            Reason = AdminActions.Reasons.UnknownUser
        });

        Assert.That(row, Is.EqualTo("2026-12-22T14:32:05Z,Unknown,,access.sign-in,,Failed,reason=UnknownUser"));
    }

    [TestCase(AdminActions.SettingsSave, "Sftp", null, "Sftp")]
    [TestCase(AdminActions.MessageSend, "-100", "", "-100")]
    [TestCase(AdminActions.MessageSend, "-100", "Друзья", "Друзья (-100)")]
    public void Write_TheTarget_IsWrittenWithCodesAndTheKnownChatName(
        string action, string target, string? targetName, string expected)
    {
        var row = Row(Entry(action) with { Target = target, TargetName = targetName });

        Assert.That(row, Is.EqualTo($"2026-12-22T14:32:05Z,admin,TestBot,{action},{expected},Done,"));
    }

    [Test]
    public void Write_RepeatedDetailCodes_AreWrittenAsSeparatePairs()
    {
        var row = Row(Entry(AdminActions.SettingsSave) with
        {
            Target = "Sftp",
            Details =
            [
                new(AdminActions.Details.Changed, "Host"),
                new(AdminActions.Details.Changed, "UserName"),
                new(AdminActions.Details.Replaced, "Password")
            ]
        });

        Assert.That(row, Does.EndWith(",Done,\"changed=Host, changed=UserName, replaced=Password\""));
    }

    [TestCase("Ann, Bob", "\"Ann, Bob (1)\"")]
    [TestCase("Ann; Bob", "\"Ann; Bob (1)\"")]
    [TestCase("The \"best\" chat", "\"The \"\"best\"\" chat (1)\"")]
    [TestCase("two\nlines", "\"two\nlines (1)\"")]
    [TestCase("two\rlines", "\"two\rlines (1)\"")]
    [TestCase("Друзі та сім'я", "Друзі та сім'я (1)")]
    public void Write_ANameWithSpecialCharacters_StaysInItsColumn(string name, string expected)
    {
        var entry = Entry(AdminActions.ChatDelete) with { Target = "1", TargetName = name };

        using (Assert.EnterMultipleScope())
        {
            foreach (var separator in new[] { ',', ';' })
            {
                Assert.That(
                    Text([entry], separator),
                    Does.EndWith(string.Join(
                        separator,
                        "2026-12-22T14:32:05Z", "admin", "TestBot", "chat.delete", expected, "Done", "") + "\r\n"));
            }
        }
    }

    [TestCase("=1+1", "'=1+1")]
    [TestCase("+cmd", "'+cmd")]
    [TestCase("-cmd", "'-cmd")]
    [TestCase("@SUM(A1)", "'@SUM(A1)")]
    [TestCase("\tname", "'\tname")]
    [TestCase("\rname", "\"'\rname\"")]
    [TestCase("=a,b", "\"'=a,b\"")]
    [TestCase("-", "'-")]
    [TestCase("-1+1", "'-1+1")]
    [TestCase("-Infinity", "'-Infinity")]
    [TestCase("-1001234567890", "-1001234567890")]
    [TestCase("+5", "+5")]
    [TestCase("-1.5", "-1.5")]
    [TestCase("a=b", "a=b")]
    public void Write_AValueThatWouldRunAsAFormula_GetsAnApostrophe(string value, string expected)
    {
        var row = Row(Entry(AdminActions.BackupCreate) with { Administrator = value });

        Assert.That(row, Is.EqualTo($"2026-12-22T14:32:05Z,{expected},TestBot,backup.create,,Done,"));
    }

    [Test]
    public void Write_EveryTextColumn_IsGuardedAgainstFormulas()
    {
        var row = Row(Entry("=action") with
        {
            Administrator = "=admin",
            BotName = "=bot",
            Target = "=target",
            Details = [new("=code", "value")]
        });

        Assert.That(row, Is.EqualTo("2026-12-22T14:32:05Z,'=admin,'=bot,'=action,'=target,Done,'=code=value"));
    }

    private static AdminHistoryEntry Entry(string action) => new()
    {
        AtUtc = At,
        Administrator = "admin",
        BotName = "TestBot",
        Action = action,
        Result = AdminHistoryResult.Done
    };

    private static string Text(IEnumerable<AdminHistoryEntry> entries, char separator = ',') =>
        Encoding.UTF8.GetString(AdminHistoryCsv.Write(entries, separator).AsSpan(Encoding.UTF8.Preamble.Length));

    // The single entry's line, without the header and the line end.
    private static string Row(AdminHistoryEntry entry)
    {
        var text = Text([entry]);
        var header = "time,admin,bot,action,target,result,details\r\n";
        return text[header.Length..^2];
    }
}
