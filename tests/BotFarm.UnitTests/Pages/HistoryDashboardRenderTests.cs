using System.Reflection;
using System.Text;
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
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;

namespace BotFarm.UnitTests.Pages;

/// <summary>
/// Renders the history page and checks how it lists, translates, filters, pages and downloads the entries.
/// </summary>
[TestFixture]
public class HistoryDashboardRenderTests : AdminUiTestFixture
{
    private const string DownloadModulePath = "./_content/BotFarm.Shared/js/browserFile.js";
    private const string CsvHeader = "time,admin,bot,action,target,result,details";

    private static readonly DateTime At = new(2026, 12, 22, 14, 32, 5, DateTimeKind.Utc);

    private BunitContext _context = default!;
    private IAdminHistory _history = default!;
    private IRenderedComponent<MudPopoverProvider> _popover = default!;
    private BunitJSModuleInterop _downloads = default!;

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _downloads = _context.JSInterop.SetupModule(DownloadModulePath);
        _downloads.SetupVoid("download", _ => true).SetVoidResult();
        // Late on the day in UTC, so another time zone would name the file differently.
        _context.Services.AddSingleton<TimeProvider>(
            new ManualTimeProvider(new DateTimeOffset(2026, 12, 23, 23, 30, 0, TimeSpan.Zero)));
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();

        _history = Substitute.For<IAdminHistory>();
        _context.Services.AddSingleton(_history);
        _context.Services.AddSingleton(Module("TestBot"));
        _context.Services.AddSingleton(Module("OtherBot"));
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
            Assert.That(Cell(rows[0], "Bot / App"), Is.EqualTo("TestBot"));
            Assert.That(Cell(rows[0], "Action"), Is.EqualTo("Turn bot on"));
            Assert.That(Cell(rows[1], "Time"), Is.EqualTo("22 Dec 2026 22:32:05"));
            Assert.That(Cell(rows[1], "Bot / App"), Is.EqualTo("App"));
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
            Assert.That(headers, Is.EqualTo(new[] { "Время", "Администратор", "Бот / Приложение", "Действие", "Результат" }));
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

    [Test]
    public void Filters_ByDefaultSelectAll()
    {
        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Selected(cut, "bot"), Is.EqualTo("All"));
            Assert.That(Selected(cut, "type"), Is.EqualTo("All"));
            Assert.That(cut.Find(".history-filter-problems input").HasAttribute("checked"), Is.False);
        }
    }

    [Test]
    public void BotFilter_OffersAllAppAndEveryInstalledBot()
    {
        var cut = Render();

        Assert.That(Choices(cut, "bot"), Is.EqualTo(new[] { "All", "App", "TestBot", "OtherBot" }));
    }

    [Test]
    public void ActionTypeFilter_OffersAllAndTheNineTypes()
    {
        var cut = Render();

        Assert.That(Choices(cut, "type"), Is.EqualTo(new[]
        {
            "All", "Settings", "Bot control", "Messages", "Chats", "Bot profile", "Backups", "Access", "Refunds",
            "Application"
        }));
    }

    [TestCase("TestBot", "TestBot")]
    [TestCase("App", "")]
    public void BotFilter_ListsTheEntriesOfTheChoice(string choice, string botName)
    {
        var cut = Render();
        _history.ClearReceivedCalls();

        Choose(cut, "bot", choice);

        Assert.That(Selected(cut, "bot"), Is.EqualTo(choice));
        AssertLoadedOnce(new AdminHistoryFilter { BotName = botName });
    }

    [Test]
    public void BotFilter_BackToAll_ListsEveryEntry()
    {
        var cut = Render();
        Choose(cut, "bot", "TestBot");
        _history.ClearReceivedCalls();

        Choose(cut, "bot", "All");

        AssertLoadedOnce(new AdminHistoryFilter());
    }

    [Test]
    public void ActionTypeFilter_ListsTheEntriesOfTheType()
    {
        var cut = Render();
        _history.ClearReceivedCalls();

        Choose(cut, "type", "Backups");

        Assert.That(Selected(cut, "type"), Is.EqualTo("Backups"));
        AssertLoadedOnce(new AdminHistoryFilter { ActionType = AdminActions.Types.Backup });
    }

    [Test]
    public void ProblemsOnly_ListsTheProblemsUntilSwitchedOff()
    {
        var cut = Render();
        _history.ClearReceivedCalls();

        SwitchProblemsOnly(cut, true);

        AssertLoadedOnce(new AdminHistoryFilter { ProblemsOnly = true });
        _history.ClearReceivedCalls();

        SwitchProblemsOnly(cut, false);

        AssertLoadedOnce(new AdminHistoryFilter());
    }

    [Test]
    public void Filters_Together_AllApply()
    {
        var cut = Render();

        Choose(cut, "bot", "OtherBot");
        Choose(cut, "type", "Chats");
        _history.ClearReceivedCalls();
        SwitchProblemsOnly(cut, true);

        AssertLoadedOnce(new AdminHistoryFilter
        {
            BotName = "OtherBot",
            ActionType = AdminActions.Types.Chat,
            ProblemsOnly = true
        });
    }

    [TestCase("bot")]
    [TestCase("type")]
    [TestCase("problems")]
    public void Filter_ChangedOnALaterPage_LoadsTheFirstPageOnce(string filter)
    {
        ReturnsPagesOf(25);
        var cut = Render();
        cut.Find("button[aria-label='Next page']").Click();
        cut.WaitForNUnitAssertion(() => Assert.That(Cell(Rows(cut)[0], "Admin"), Is.EqualTo("skipped 10")));
        _history.ClearReceivedCalls();

        switch (filter)
        {
            case "bot":
                Choose(cut, "bot", "TestBot");
                break;
            case "type":
                Choose(cut, "type", "Chats");
                break;
            default:
                SwitchProblemsOnly(cut, true);
                break;
        }

        cut.WaitForNUnitAssertion(() => Assert.That(Cell(Rows(cut)[0], "Admin"), Is.EqualTo("skipped 0")));
        _history.ReceivedWithAnyArgs(1).FindAsync(default!);
        _history.Received(1).FindAsync(Arg.Any<AdminHistoryFilter>(), 0, 10, Arg.Any<CancellationToken>());
    }

    [Test]
    public void Filter_Changed_LeavesTheAddressAsItIs()
    {
        NavigateTo("/dashboard/history?bot=TestBot");
        var cut = Render();

        Choose(cut, "bot", "OtherBot");

        Assert.That(Navigation.Uri, Does.EndWith("/dashboard/history?bot=TestBot"));
    }

    [Test]
    public void Address_WithABot_OpensFilteredToIt()
    {
        NavigateTo("/dashboard/history?bot=TestBot");

        var cut = Render();

        Assert.That(Selected(cut, "bot"), Is.EqualTo("TestBot"));
        AssertLoadedOnce(new AdminHistoryFilter { BotName = "TestBot" });
    }

    [Test]
    public void Address_WithABotThatIsNotInstalled_AddsItToTheChoices()
    {
        NavigateTo("/dashboard/history?bot=OldBot");

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Selected(cut, "bot"), Is.EqualTo("OldBot"));
            Assert.That(Choices(cut, "bot"), Is.EqualTo(new[] { "All", "App", "TestBot", "OtherBot", "OldBot" }));
        }

        AssertLoadedOnce(new AdminHistoryFilter { BotName = "OldBot" });
    }

    [Test]
    public async Task Address_ChangedToOneWithoutABot_ClearsOnlyTheBotFilter()
    {
        ReturnsPagesOf(25);
        NavigateTo("/dashboard/history?bot=TestBot");
        var cut = Render();
        SwitchProblemsOnly(cut, true);
        cut.Find("button[aria-label='Next page']").Click();
        cut.WaitForNUnitAssertion(() => Assert.That(Cell(Rows(cut)[0], "Admin"), Is.EqualTo("skipped 10")));
        _history.ClearReceivedCalls();

        await cut.InvokeAsync(() => NavigateTo("/dashboard/history"));

        cut.WaitForNUnitAssertion(() => Assert.That(Cell(Rows(cut)[0], "Admin"), Is.EqualTo("skipped 0")));
        Assert.That(Selected(cut, "bot"), Is.EqualTo("All"));
        _ = _history.ReceivedWithAnyArgs(1).FindAsync(default!);
        _ = _history.Received(1).FindAsync(
            new AdminHistoryFilter { ProblemsOnly = true }, 0, 10, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Parameters_SetAgainAtTheSameAddress_KeepTheChosenBot()
    {
        NavigateTo("/dashboard/history?bot=TestBot");
        var cut = Render();
        Choose(cut, "bot", "OtherBot");
        _history.ClearReceivedCalls();

        // The layout does this when it learns the browser's time zone.
        await cut.InvokeAsync(() => cut.Instance.SetParametersAsync(ParameterView.Empty));

        Assert.That(Selected(cut, "bot"), Is.EqualTo("OtherBot"));
        _ = _history.DidNotReceiveWithAnyArgs().FindAsync(default!);
    }

    [Test]
    public void Render_WithAFilterThatMatchesNothing_SaysSo()
    {
        var cut = Render();

        SwitchProblemsOnly(cut, true);

        var table = cut.Find(".history-table").TextContent;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(table, Does.Contain("Nothing matches the filters"));
            Assert.That(table, Does.Not.Contain("No actions recorded yet"));
        }

        SwitchProblemsOnly(cut, false);

        Assert.That(cut.Find(".history-table").TextContent, Does.Contain("No actions recorded yet"));
    }

    [Test]
    public void Filter_WhoseLoadFails_ShowsOnlyTheError()
    {
        _history.FindAsync(Arg.Any<AdminHistoryFilter>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<AdminHistoryFilter>(0).ProblemsOnly
                ? Task.FromException<AdminHistoryPage>(new PersistenceException("driver internals"))
                : Task.FromResult(new AdminHistoryPage([Entry(AdminActions.BotEnable)], 25)));
        var cut = Render();

        SwitchProblemsOnly(cut, true);

        var table = cut.Find(".history-table").TextContent;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(table, Does.Contain("Failed to load the history."));
            Assert.That(table, Does.Not.Contain("Nothing matches the filters"));
            Assert.That(table, Does.Not.Contain("No actions recorded yet"));
            // The count read without the filter says nothing about the filtered entries.
            Assert.That(table, Does.Not.Contain("of 25"));
        }
    }

    [Test]
    public async Task Filter_ChangedWhileLoading_DropsWhatTheSupersededLoadReads()
    {
        // The load finishes although it was cancelled, as a read that was already answered does.
        var superseded = new TaskCompletionSource<AdminHistoryPage>();
        _history.FindAsync(Arg.Any<AdminHistoryFilter>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => superseded.Task,
                _ => Task.FromException<AdminHistoryPage>(new PersistenceException("driver internals")));
        var cut = Render();
        SwitchProblemsOnly(cut, true);

        await cut.InvokeAsync(() => superseded.SetResult(new AdminHistoryPage(
            [Entry(AdminActions.BotEnable) with { Administrator = "stale" }], 25)));
        cut.Render();

        var table = cut.Find(".history-table").TextContent;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(table, Does.Contain("Failed to load the history."));
            Assert.That(table, Does.Not.Contain("stale"));
        }
    }

    [Test]
    public async Task Filter_ChangedWhileLoading_ShowsNoErrorWhenTheSupersededLoadFails()
    {
        var superseded = new TaskCompletionSource<AdminHistoryPage>();
        _history.FindAsync(Arg.Any<AdminHistoryFilter>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => superseded.Task,
                _ => Task.FromResult(new AdminHistoryPage(
                    [Entry(AdminActions.BotEnable) with { Administrator = "alice" }], 1)));
        var cut = Render();
        SwitchProblemsOnly(cut, true);

        await cut.InvokeAsync(() => superseded.SetException(new PersistenceException("driver internals")));
        cut.Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Cell(Rows(cut)[0], "Admin"), Is.EqualTo("alice"));
            Assert.That(_context.Services.GetRequiredService<ISnackbar>().ShownSnackbars, Is.Empty);
        }
    }

    [Test]
    public void DownloadButton_WithoutMatches_IsDisabled()
    {
        var cut = Render();

        Assert.That(DownloadButton(cut).HasAttribute("disabled"), Is.True);
    }

    [Test]
    public void DownloadButton_WithEntries_IsAvailable()
    {
        Returns(Entry(AdminActions.BotEnable));

        var cut = Render();

        Assert.That(DownloadButton(cut).HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void DownloadButton_AfterAFilterThatMatchesNothing_IsDisabled()
    {
        _history.FindAsync(Arg.Any<AdminHistoryFilter>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<AdminHistoryFilter>(0).ProblemsOnly
                ? new AdminHistoryPage([], 0)
                : new AdminHistoryPage([Entry(AdminActions.BotEnable)], 1));
        var cut = Render();

        SwitchProblemsOnly(cut, true);

        cut.WaitForNUnitAssertion(() => Assert.That(DownloadButton(cut).HasAttribute("disabled"), Is.True));
    }

    [Test]
    public async Task DownloadButton_WhileLoading_IsDisabledUntilTheNewestLoadFinishes()
    {
        var first = new TaskCompletionSource<AdminHistoryPage>();
        var second = new TaskCompletionSource<AdminHistoryPage>();
        _history.FindAsync(Arg.Any<AdminHistoryFilter>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromResult(new AdminHistoryPage([Entry(AdminActions.BotEnable)], 1)),
                call =>
                {
                    var token = call.ArgAt<CancellationToken>(3);
                    token.Register(() => first.TrySetCanceled(token));
                    return first.Task;
                },
                _ => second.Task);
        var cut = Render();

        cut.Find("button[aria-label='Refresh the history']").Click();

        cut.WaitForNUnitAssertion(() => Assert.That(DownloadButton(cut).HasAttribute("disabled"), Is.True));

        cut.Find("button[aria-label='Refresh the history']").Click();

        cut.WaitForNUnitAssertion(() => Assert.That(first.Task.IsCanceled, Is.True));
        Assert.That(DownloadButton(cut).HasAttribute("disabled"), Is.True);

        await cut.InvokeAsync(() => second.SetResult(new AdminHistoryPage([Entry(AdminActions.BotEnable)], 1)));

        cut.WaitForNUnitAssertion(() => Assert.That(DownloadButton(cut).HasAttribute("disabled"), Is.False));
    }

    [Test]
    public void DownloadButton_AfterAFailedLoadOfALaterPage_IsAvailableAgain()
    {
        _history.FindAsync(Arg.Any<AdminHistoryFilter>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromResult(new AdminHistoryPage([Entry(AdminActions.BotEnable)], 25)),
                _ => Task.FromException<AdminHistoryPage>(new PersistenceException("driver internals")));
        var cut = Render();

        cut.Find("button[aria-label='Next page']").Click();

        cut.WaitForNUnitAssertion(() =>
            Assert.That(cut.Find(".history-table").TextContent, Does.Contain("Failed to load the history.")));
        Assert.That(DownloadButton(cut).HasAttribute("disabled"), Is.False);
    }

    [Test]
    public async Task RowsPerPage_Chosen_IsKeptAcrossLoads()
    {
        ReturnsPagesOf(100);
        var cut = Render();
        var table = cut.FindComponent<MudTable<AdminHistoryEntry>>();
        await cut.InvokeAsync(() => table.Instance.SetRowsPerPage(25));
        _history.ClearReceivedCalls();

        cut.Find("button[aria-label='Refresh the history']").Click();

        cut.WaitForNUnitAssertion(() =>
            _history.Received(1).FindAsync(new AdminHistoryFilter(), 0, 25, Arg.Any<CancellationToken>()));
        _ = _history.ReceivedWithAnyArgs(1).FindAsync(default!);
    }

    [Test]
    public void Download_HoldsEveryEntryOfTheFiltersNotOnlyThePage()
    {
        var all = Enumerable.Range(1, 12)
            .Select(number => Entry(AdminActions.BotEnable) with { Administrator = $"admin{number}" })
            .ToArray();
        _history.FindAsync(Arg.Any<AdminHistoryFilter>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<int?>(2) is { } limit
                ? new AdminHistoryPage([.. all.Take(limit)], all.Length)
                : new AdminHistoryPage(all, all.Length));
        NavigateTo("/dashboard/history?bot=TestBot");
        var cut = Render();
        SwitchProblemsOnly(cut, true);
        _history.ClearReceivedCalls();

        Download(cut);

        var lines = DownloadedText().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(lines, Has.Length.EqualTo(13));
            Assert.That(lines[0], Is.EqualTo(CsvHeader));
            Assert.That(lines[1], Does.Contain(",admin1,"));
            Assert.That(lines[12], Does.Contain(",admin12,"));
        }

        _ = _history.ReceivedWithAnyArgs(1).FindAsync(default!);
        _ = _history.Received(1).FindAsync(
            new AdminHistoryFilter { BotName = "TestBot", ProblemsOnly = true },
            0, null, Arg.Any<CancellationToken>());
    }

    [TestCase(true, "time;admin;bot;action;target;result;details")]
    [TestCase(false, CsvHeader)]
    public void Download_SeparatesTheColumnsAsTheBrowsersLocaleNeeds(bool decimalComma, string header)
    {
        using var _ = new CultureScope(decimalComma ? "en-US" : "ru-RU");
        _context.JSInterop.Setup<bool>("usesDecimalComma").SetResult(decimalComma);
        Returns(Entry(AdminActions.BotEnable));
        var cut = Render();

        Download(cut);

        Assert.That(DownloadedText(), Does.StartWith(header + "\r\n"));
    }

    [Test]
    public void Download_WhenTheBrowserCannotTellItsLocale_UsesCommas()
    {
        _context.JSInterop.Setup<bool>("usesDecimalComma").SetException(new JSException("not a function"));
        Returns(Entry(AdminActions.BotEnable));
        var cut = Render();

        Download(cut);

        Assert.That(DownloadedText(), Does.StartWith(CsvHeader + "\r\n"));
        Assert.That(_context.Services.GetRequiredService<ISnackbar>().ShownSnackbars, Is.Empty);
    }

    [Test]
    public void Download_NamesTheFileWithTheUtcDate()
    {
        Returns(Entry(AdminActions.BotEnable));
        var cut = Render(new DisplayTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo")));

        Download(cut);

        Assert.That(
            _downloads.VerifyInvoke("download").Arguments[0],
            Is.EqualTo("botfarm-history-2026-12-23.csv"));
    }

    [Test]
    public void Download_WhenTheEntriesCannotBeRead_ShowsAnError()
    {
        _history.FindAsync(Arg.Any<AdminHistoryFilter>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<int?>(2) is null
                ? Task.FromException<AdminHistoryPage>(new PersistenceException("driver internals"))
                : Task.FromResult(new AdminHistoryPage([Entry(AdminActions.BotEnable)], 1)));
        var cut = Render();

        Download(cut);

        AssertDownloadError(cut);
        _downloads.VerifyNotInvoke("download");
    }

    [Test]
    public void Download_WhenTheBrowserRefusesTheFile_ShowsAnError()
    {
        _downloads.SetupVoid("download", _ => true).SetException(new JSException("blocked"));
        Returns(Entry(AdminActions.BotEnable));
        var cut = Render();

        Download(cut);

        AssertDownloadError(cut);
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

    private static IBotModule Module(string name)
    {
        var module = Substitute.For<IBotModule>();
        module.Name.Returns(name);
        return module;
    }

    // Each page names the entries it skipped, so the rows show which page was read.
    private void ReturnsPagesOf(int total) =>
        _history.FindAsync(Arg.Any<AdminHistoryFilter>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(call => new AdminHistoryPage(
                [Entry(AdminActions.BotEnable) with { Administrator = $"skipped {call.ArgAt<int>(1)}" }],
                total));

    private void AssertLoadedOnce(AdminHistoryFilter filter)
    {
        _history.ReceivedWithAnyArgs(1).FindAsync(default!);
        _history.Received(1).FindAsync(filter, 0, 10, Arg.Any<CancellationToken>());
    }

    private static IElement DownloadButton(IRenderedComponent<HistoryDashboard> cut) =>
        cut.Find(".history-download");

    private static void Download(IRenderedComponent<HistoryDashboard> cut) => DownloadButton(cut).Click();

    // The stream is closed once it is sent, which still lets a memory stream hand out its bytes.
    private string DownloadedText()
    {
        var reference = (DotNetStreamReference)_downloads.VerifyInvoke("download").Arguments[1]!;
        var bytes = ((MemoryStream)reference.Stream).ToArray();
        return Encoding.UTF8.GetString(bytes.AsSpan(Encoding.UTF8.Preamble.Length));
    }

    private void AssertDownloadError(IRenderedComponent<HistoryDashboard> cut) =>
        cut.WaitForNUnitAssertion(() => Assert.That(
            _context.Services.GetRequiredService<ISnackbar>().ShownSnackbars.Select(snackbar => snackbar.Message),
            Is.EqualTo(new[] { "Failed to download the history." })));

    private NavigationManager Navigation => _context.Services.GetRequiredService<NavigationManager>();

    private void NavigateTo(string address) => Navigation.NavigateTo(address);

    private IReadOnlyList<IElement> Items(IRenderedComponent<HistoryDashboard> cut, string filter)
    {
        cut.Find($".history-filter-{filter}").MouseDown();
        _popover.WaitForNUnitAssertion(() => Assert.That(_popover.FindAll(".mud-list-item"), Is.Not.Empty));
        return _popover.FindAll(".mud-list-item");
    }

    // Picking the selected choice again closes the list without changing the filter.
    private string[] Choices(IRenderedComponent<HistoryDashboard> cut, string filter)
    {
        var selected = Selected(cut, filter);
        var choices = Items(cut, filter).Select(item => item.TextContent.Trim()).ToArray();
        _popover.FindAll(".mud-list-item").Single(item => item.TextContent.Trim() == selected).Click();
        return choices;
    }

    private void Choose(IRenderedComponent<HistoryDashboard> cut, string filter, string choice) =>
        Items(cut, filter).Single(item => item.TextContent.Trim() == choice).Click();

    private static void SwitchProblemsOnly(IRenderedComponent<HistoryDashboard> cut, bool on) =>
        cut.Find(".history-filter-problems input").Change(on);

    private static string? Selected(IRenderedComponent<HistoryDashboard> cut, string filter) =>
        cut.Find($".history-filter-{filter} input").GetAttribute("value");

    private IRenderedComponent<HistoryDashboard> Render(DisplayTimeZone? timeZone = null)
    {
        _popover = _context.Render<MudPopoverProvider>();
        return _context.Render<HistoryDashboard>(parameters => parameters
            .AddCascadingValue(timeZone ?? new DisplayTimeZone(TimeZoneInfo.Utc)));
    }

    private static IReadOnlyList<IElement> Rows(IRenderedComponent<HistoryDashboard> cut) =>
        cut.FindAll(".history-table tbody tr");

    private static string Cell(IElement row, string label) =>
        row.QuerySelector($"td[data-label='{label}']")!.TextContent.Trim();
}
