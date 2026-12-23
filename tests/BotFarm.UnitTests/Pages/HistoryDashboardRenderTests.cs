using System.Reflection;
using AngleSharp.Dom;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Pages;
using BotFarm.Shared;
using BotFarm.TestKit;
using Bunit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;

namespace BotFarm.UnitTests.Pages;

/// <summary>
/// Renders the history page and checks how it lists, translates and pages the entries.
/// </summary>
[TestFixture]
public class HistoryDashboardRenderTests : AdminUiTestFixture
{
    private static readonly DateTime At = new(2026, 12, 22, 14, 32, 5, DateTimeKind.Utc);

    private BunitContext _context = default!;
    private IAdminHistory _history = default!;

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();

        _history = Substitute.For<IAdminHistory>();
        _context.Services.AddSingleton(_history);
        Returns();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public void Page_IsAtItsAddressAndRequiresASignedInAdministrator()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(typeof(HistoryDashboard).GetCustomAttribute<RouteAttribute>()?.Template,
                Is.EqualTo("/dashboard/history"));
            Assert.That(typeof(HistoryDashboard).GetCustomAttribute<AuthorizeAttribute>(), Is.Not.Null);
        }
    }

    [Test]
    public void Render_ListsTheEntriesInTheReturnedOrderInTheDisplayTimeZone()
    {
        Returns(
            Entry(AdminActions.BotEnable) with { AtUtc = At, Administrator = "alice", BotName = "TestBot" },
            Entry(AdminActions.AppShutdown) with { AtUtc = At.AddHours(-1), Administrator = "bob" });

        var cut = Render(new DisplayTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo")));

        var rows = Rows(cut);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(Cell(rows[0], "Time"), Is.EqualTo("22 Dec 2026 23:32:05"));
            Assert.That(Cell(rows[0], "Admin"), Is.EqualTo("alice"));
            Assert.That(Cell(rows[0], "Bot"), Is.EqualTo("TestBot"));
            Assert.That(Cell(rows[0], "Action"), Is.EqualTo("Turn bot on"));
            Assert.That(Cell(rows[1], "Time"), Is.EqualTo("22 Dec 2026 22:32:05"));
            Assert.That(Cell(rows[1], "Bot"), Is.EqualTo("—"));
            Assert.That(Cell(rows[1], "Action"), Is.EqualTo("Shut down application"));
        }
    }

    [TestCase("alice", null, "alice")]
    [TestCase("Ann Lee", 42L, "Ann Lee (Telegram 42)")]
    [TestCase(null, null, "Unknown")]
    public void Render_ShowsEveryAdministratorForm(string? name, long? telegramUserId, string expected)
    {
        Returns(Entry(AdminActions.AccessSignIn) with { Administrator = name, TelegramUserId = telegramUserId });

        var cut = Render();

        Assert.That(Cell(Rows(cut)[0], "Admin"), Is.EqualTo(expected));
    }

    [TestCase(AdminActions.ChatDelete, "-100", "Friends", "Delete chat data: Friends (-100)")]
    [TestCase(AdminActions.ChatDelete, "-100", null, "Delete chat data: -100")]
    [TestCase(AdminActions.MessageSend, "-100", "", "Send message: -100")]
    [TestCase(AdminActions.SettingsSave, "Sftp", null, "Save settings: SFTP connection")]
    [TestCase(AdminActions.SettingsReset, "Logging", null, "Reset settings to default: Logs")]
    [TestCase(AdminActions.BackupCreate, "TestBot.zip", null, "Create backup: TestBot.zip")]
    public void Render_ShowsTheActionWithItsTarget(string action, string target, string? targetName, string expected)
    {
        Returns(Entry(action) with { Target = target, TargetName = targetName });

        var cut = Render();

        Assert.That(Cell(Rows(cut)[0], "Action"), Is.EqualTo(expected));
    }

    [Test]
    public void Render_ShowsTheDetailsBelowTheActionWithOneLinePerCode()
    {
        Returns(Entry(AdminActions.SettingsSave) with
        {
            Target = "Sftp",
            Details =
            [
                new(AdminActions.Details.Changed, "Host"),
                new(AdminActions.Details.Changed, "UserName"),
                new(AdminActions.Details.Replaced, "Password"),
                new(AdminActions.Details.TelegramError, "400")
            ]
        });

        var cut = Render();

        Assert.That(
            cut.FindAll(".history-detail").Select(line => line.TextContent.Trim()),
            Is.EqualTo(new[] { "Changed: Host, User name", "Replaced: Password", "Telegram error: 400" }));
    }

    [TestCase(AdminHistoryResult.Done, "Done", Color.Success)]
    [TestCase(AdminHistoryResult.Partial, "Partial", Color.Warning)]
    [TestCase(AdminHistoryResult.Failed, "Failed", Color.Error)]
    [TestCase(AdminHistoryResult.Requested, "Requested", Color.Default)]
    public void Render_ShowsEachResultWithItsTextAndColor(AdminHistoryResult result, string text, Color color)
    {
        Returns(Entry(AdminActions.BackupCopy) with { Result = result });

        var cut = Render();

        var chip = cut.FindComponent<MudChip<string>>();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(chip.Find(".mud-chip").TextContent.Trim(), Is.EqualTo(text));
            Assert.That(chip.Instance.Color, Is.EqualTo(color));
        }
    }

    [Test]
    public void Render_WithAReason_ShowsItInTheResultColumn()
    {
        Returns(Entry(AdminActions.BackupRestore) with
        {
            Result = AdminHistoryResult.Failed,
            Reason = nameof(BackupOperationFailure.NotFound)
        });

        var cut = Render();

        Assert.That(cut.Find("td[data-label='Result'] .history-reason").TextContent.Trim(),
            Is.EqualTo("The backup was not found"));
    }

    [Test]
    public void Render_InRussian_ShowsTheEntryAndThePageInRussian()
    {
        using var _ = new CultureScope("ru-RU");
        Returns(Entry(AdminActions.SettingsSave) with
        {
            Target = "Bot",
            Result = AdminHistoryResult.Partial,
            Reason = AdminActions.Reasons.NotApplied,
            Details = [new(AdminActions.Details.Replaced, "Token")]
        });

        var cut = Render();

        var headers = cut.FindAll("th").Select(header => header.TextContent.Trim()).ToList();
        var row = Rows(cut)[0];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(headers, Is.EqualTo(new[] { "Время", "Администратор", "Бот", "Действие", "Результат" }));
            Assert.That(cut.Find(".card-header h6").TextContent.Trim(), Is.EqualTo("История действий"));
            Assert.That(Cell(row, "Администратор"), Is.EqualTo("Неизвестно"));
            Assert.That(row.TextContent, Does.Contain("Сохранение настроек: Бот").And.Contain("Заменено: Токен")
                .And.Contain("Частично").And.Contain("Не применено к боту"));
            Assert.That(cut.Markup, Does.Contain("Строк на странице:"));
        }
    }

    [Test]
    public void Render_CodesWithoutAText_AreShownAsTheyAre()
    {
        Returns(
            Entry("bot.teleport") with
            {
                Result = AdminHistoryResult.Failed,
                Reason = "SunSpots",
                Details = [new("warp", "Factor")]
            },
            Entry(AdminActions.SettingsSave) with { Target = "Themes" });

        var cut = Render();

        var rows = Rows(cut);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rows[0].TextContent, Does.Contain("bot.teleport").And.Contain("warp: Factor").And.Contain("SunSpots"));
            Assert.That(Cell(rows[1], "Action"), Is.EqualTo("Save settings: Themes"));
        }
    }

    [Test]
    public void Pager_NextPage_AsksForTheNextEntries()
    {
        _history.FindAsync(Arg.Any<AdminHistoryFilter>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(call => new AdminHistoryPage(
                [Entry(AdminActions.BotEnable) with { Administrator = $"skipped {call.ArgAt<int>(1)}" }],
                25));
        var cut = Render();

        cut.Find("button[aria-label='Next page']").Click();

        cut.WaitForNUnitAssertion(() => Assert.That(Cell(Rows(cut)[0], "Admin"), Is.EqualTo("skipped 10")));
        _history.Received(1).FindAsync(new AdminHistoryFilter(), 10, 10, Arg.Any<CancellationToken>());
    }

    [Test]
    public void Render_WithoutEntries_SaysThatNoActionsAreRecorded()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("No actions recorded yet"));
        _history.Received(1).FindAsync(new AdminHistoryFilter(), 0, 10, Arg.Any<CancellationToken>());
    }

    [Test]
    public void Refresh_AfterAFailedLoad_LoadsAgain()
    {
        _history.FindAsync(Arg.Any<AdminHistoryFilter>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromException<AdminHistoryPage>(new PersistenceException("driver internals")),
                _ => Task.FromResult(new AdminHistoryPage(
                    [Entry(AdminActions.BotEnable) with { Administrator = "alice" }], 1)));
        var cut = Render();
        var messages = _context.Services.GetRequiredService<ISnackbar>().ShownSnackbars
            .Select(snackbar => snackbar.Message)
            .ToList();
        Assert.That(messages, Is.EqualTo(new[] { "Failed to load the history." }));

        cut.Find("button[aria-label='Refresh the history']").Click();

        cut.WaitForNUnitAssertion(() => Assert.That(Cell(Rows(cut)[0], "Admin"), Is.EqualTo("alice")));
    }

    [Test]
    public void Table_AfterAFailedLoad_ShowsTheErrorUntilALoadSucceeds()
    {
        _history.FindAsync(Arg.Any<AdminHistoryFilter>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromException<AdminHistoryPage>(new PersistenceException("driver internals")),
                _ => Task.FromResult(new AdminHistoryPage([], 0)));
        var cut = Render();
        var table = cut.Find(".history-table").TextContent;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(table, Does.Contain("Failed to load the history."));
            Assert.That(table, Does.Not.Contain("No actions recorded yet"));
        }

        cut.Find("button[aria-label='Refresh the history']").Click();

        cut.WaitForNUnitAssertion(() =>
            Assert.That(cut.Find(".history-table").TextContent, Does.Contain("No actions recorded yet")));
        Assert.That(cut.Find(".history-table").TextContent, Does.Not.Contain("Failed to load the history."));
    }

    [Test]
    public void Refresh_AfterAFailedLoadOfALaterPage_LoadsThatPageAgain()
    {
        var databaseDown = false;
        _history.FindAsync(Arg.Any<AdminHistoryFilter>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(call => databaseDown
                ? Task.FromException<AdminHistoryPage>(new PersistenceException("driver internals"))
                : Task.FromResult(new AdminHistoryPage(
                    [Entry(AdminActions.BotEnable) with { Administrator = $"skipped {call.ArgAt<int>(1)}" }],
                    25)));
        var cut = Render();
        databaseDown = true;

        cut.Find("button[aria-label='Next page']").Click();

        cut.WaitForNUnitAssertion(() =>
            Assert.That(cut.Find(".history-table").TextContent, Does.Contain("Failed to load the history.")));
        _history.ReceivedWithAnyArgs(2).FindAsync(default!);
        databaseDown = false;
        _history.ClearReceivedCalls();

        cut.Find("button[aria-label='Refresh the history']").Click();

        cut.WaitForNUnitAssertion(() => Assert.That(Cell(Rows(cut)[0], "Admin"), Is.EqualTo("skipped 10")));
        _history.Received(1).FindAsync(new AdminHistoryFilter(), 10, 10, Arg.Any<CancellationToken>());
    }

    [Test]
    public void Refresh_WhileLoading_ShowsNoErrorForTheSupersededLoad()
    {
        var superseded = new TaskCompletionSource<AdminHistoryPage>();
        _history.FindAsync(Arg.Any<AdminHistoryFilter>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(
                call =>
                {
                    var token = call.ArgAt<CancellationToken>(3);
                    token.Register(() => superseded.TrySetCanceled(token));
                    return superseded.Task;
                },
                _ => Task.FromResult(new AdminHistoryPage(
                    [Entry(AdminActions.BotEnable) with { Administrator = "alice" }], 1)));
        var cut = Render();

        cut.Find("button[aria-label='Refresh the history']").Click();

        cut.WaitForNUnitAssertion(() => Assert.That(Cell(Rows(cut)[0], "Admin"), Is.EqualTo("alice")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(superseded.Task.IsCanceled, Is.True);
            Assert.That(_context.Services.GetRequiredService<ISnackbar>().ShownSnackbars, Is.Empty);
        }
    }

    private static AdminHistoryEntry Entry(string action) => new()
    {
        AtUtc = At,
        Action = action,
        Result = AdminHistoryResult.Done
    };

    private void Returns(params AdminHistoryEntry[] entries) =>
        _history.FindAsync(Arg.Any<AdminHistoryFilter>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(new AdminHistoryPage(entries, entries.Length));

    private IRenderedComponent<HistoryDashboard> Render(DisplayTimeZone? timeZone = null)
    {
        _context.Render<MudPopoverProvider>();
        return _context.Render<HistoryDashboard>(parameters => parameters
            .AddCascadingValue(timeZone ?? new DisplayTimeZone(TimeZoneInfo.Utc)));
    }

    private static IReadOnlyList<IElement> Rows(IRenderedComponent<HistoryDashboard> cut) =>
        cut.FindAll(".history-table tbody tr");

    private static string Cell(IElement row, string label) =>
        row.QuerySelector($"td[data-label='{label}']")!.TextContent.Trim();
}
