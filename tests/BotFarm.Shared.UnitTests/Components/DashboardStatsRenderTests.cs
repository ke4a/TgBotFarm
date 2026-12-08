using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Shared.Components;
using BotFarm.TestKit;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;

namespace BotFarm.Shared.UnitTests.Components;

/// <summary>
/// Renders <see cref="DashboardStats"/> over a substitute database service and checks the statistics it shows,
/// the chats-by-language breakdown and its refresh button.
/// </summary>
[TestFixture]
public class DashboardStatsRenderTests : AdminUiTestFixture
{
    private const string TestBotName = "TestBot";

    private BunitContext _context = default!;
    private IBotRegistry _botRegistry = default!;
    private IDatabaseService _databaseService = default!;

    /// <summary>
    /// A stats card that adds the stats passed in <see cref="ExtraStats"/>, as a bot's own card does.
    /// </summary>
    private sealed class StatsWithAdditional : DashboardStats
    {
        [Parameter] public Dictionary<string, string> ExtraStats { get; set; } = [];

        protected override Task<Dictionary<string, string>> LoadAdditionalStats() => Task.FromResult(ExtraStats);
    }

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();

        _databaseService = Substitute.For<IDatabaseService>();
        _databaseService.GetChatCount().Returns(0L);
        _databaseService.GetDatabaseStats(Arg.Any<bool>()).Returns(new DatabaseStats(0, 0, 0));
        _databaseService.GetChatCountsByLanguage(Arg.Any<bool>()).Returns([]);
        _botRegistry = Substitute.For<IBotRegistry>();
        _botRegistry.GetService<IDatabaseService>(TestBotName).Returns(_databaseService);
        _context.Services.AddSingleton(_botRegistry);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public async Task Render_LoadsChatCountAndDatabaseStatsOnce()
    {
        _databaseService.GetChatCount().Returns(3L);

        var cut = Render();

        Assert.That(StatValue(cut, "Chats count"), Is.EqualTo("3"));
        await _databaseService.Received(1).GetChatCount();
        await _databaseService.Received(1).GetDatabaseStats(Arg.Any<bool>());
    }

    [TestCase(5L)]
    [TestCase(0L)]
    public void Render_ShowsTheChatCount(long count)
    {
        _databaseService.GetChatCount().Returns(count);

        var cut = Render();

        Assert.That(StatValue(cut, "Chats count"), Is.EqualTo(count.ToString()));
    }

    [Test]
    public async Task Render_ReadsTheDatabaseServiceOfItsBot()
    {
        _databaseService.GetChatCount().Returns(1L);

        var cut = Render();

        Assert.That(StatValue(cut, "Chats count"), Is.EqualTo("1"));
        _botRegistry.Received(1).GetService<IDatabaseService>(TestBotName);
        await _databaseService.Received(1).GetChatCount();
    }

    [Test]
    public void Render_ShowsTheDatabaseSizes()
    {
        _databaseService.GetDatabaseStats(Arg.Any<bool>()).Returns(new DatabaseStats(1024, 256, 1280));

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(StatValue(cut, "Storage size"), Is.EqualTo("1 KiB"));
            Assert.That(StatValue(cut, "Index size"), Is.EqualTo("256 Bytes"));
            Assert.That(StatValue(cut, "Total size"), Is.EqualTo("1.25 KiB"));
        }
    }

    [Test]
    public void Render_ShowsTheAdditionalStats()
    {
        var extraStats = new Dictionary<string, string> { { "Key1", "Value1" }, { "Key2", "Value2" } };

        var cut = _context.Render<StatsWithAdditional>(parameters => parameters
            .Add(p => p.BotName, TestBotName)
            .Add(p => p.ExtraStats, extraStats));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(StatValue(cut, "Key1"), Is.EqualTo("Value1"));
            Assert.That(StatValue(cut, "Key2"), Is.EqualTo("Value2"));
        }
    }

    [Test]
    public void Render_ShowsTheLanguageCounts()
    {
        _databaseService.GetChatCount().Returns(8L);
        ReturnCounts(new ChatLanguageCount("en-US", 5), new ChatLanguageCount("uk-UA", 2), new ChatLanguageCount(null, 1));

        var rows = Rows(Render());

        Assert.That(rows, Is.EqualTo(new[]
        {
            "en-US 5 · 63%",
            "uk-UA 2 · 25%",
            "Not set 1 · 13%",
        }));
    }

    [Test]
    public async Task Render_ReadsCachedStats()
    {
        Render();

        await _databaseService.Received(1).GetDatabaseStats(false);
        await _databaseService.Received(1).GetChatCountsByLanguage(false);
    }

    [Test]
    public void Render_WhileLoading_ShowsAPlaceholderForEachValueAndDisablesRefreshUntilTheStatsArrive()
    {
        var chatCount = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        _databaseService.GetChatCount().Returns(chatCount.Task);

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(RefreshButton(cut).HasAttribute("disabled"), Is.True);
            Assert.That(cut.FindAll(".stat-row .stat-loading"), Has.Count.EqualTo(4));
            Assert.That(cut.FindAll(".stat-row .stat-value"), Is.Empty);
            Assert.That(cut.Markup, Does.Not.Contain("N/A"));
        }

        chatCount.SetResult(4L);

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(RefreshButton(cut).HasAttribute("disabled"), Is.False);
            Assert.That(cut.FindAll(".stat-loading"), Is.Empty);
            Assert.That(StatValue(cut, "Chats count"), Is.EqualTo("4"));
        });
    }

    [Test]
    public void Render_WhenLoadingFails_ShowsErrorAndEnablesRefresh()
    {
        _databaseService.GetChatCount().Returns(Task.FromException<long>(new Exception("Database error")));

        var cut = Render();

        cut.WaitForNUnitAssertion(() =>
            Assert.That(
                Snackbars().Select(s => (s.Message, s.Severity)),
                Does.Contain(("Failed to load stats.", Severity.Error))));
        Assert.That(RefreshButton(cut).HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void Render_WhenLoadingFails_ShowsTheChatCountAsNotAvailable()
    {
        _databaseService.GetChatCount().Returns(Task.FromException<long>(new Exception("Database error")));

        var cut = Render();

        cut.WaitForNUnitAssertion(() => Assert.That(Snackbars(), Is.Not.Empty));
        Assert.That(StatValue(cut, "Chats count"), Is.EqualTo("N/A"));
    }

    [Test]
    public void Refresh_ShowsTheNewChatCount()
    {
        _databaseService.GetChatCount().Returns(2L, 3L);
        var cut = Render();
        Assert.That(StatValue(cut, "Chats count"), Is.EqualTo("2"));

        RefreshButton(cut).Click();

        cut.WaitForNUnitAssertion(() => Assert.That(StatValue(cut, "Chats count"), Is.EqualTo("3")));
    }

    [Test]
    public async Task Refresh_RereadsCachedStatsFromTheDatabase()
    {
        var cut = Render();

        RefreshButton(cut).Click();

        await _databaseService.Received(1).GetDatabaseStats(true);
        await _databaseService.Received(1).GetChatCountsByLanguage(true);
    }

    [Test]
    public void LanguageBreakdown_ListsLanguagesInTheOrderGivenWithCountAndShare()
    {
        ReturnCounts(new ChatLanguageCount("en-US", 6), new ChatLanguageCount("uk-UA", 3), new ChatLanguageCount(null, 1));

        var rows = Rows(Render());

        Assert.That(rows, Is.EqualTo(new[]
        {
            "en-US 6 · 60%",
            "uk-UA 3 · 30%",
            "Not set 1 · 10%",
        }));
    }

    [Test]
    public void LanguageBreakdown_WithOneMoreLanguageThanTheLimit_NamesThemAll()
    {
        ReturnCounts(Languages(DashboardStats.MaxNamedLanguages + 1));

        var rows = Rows(Render());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rows, Has.Count.EqualTo(DashboardStats.MaxNamedLanguages + 1));
            Assert.That(rows, Has.None.StartsWith("Other ("));
        }
    }

    [Test]
    public void LanguageBreakdown_WithManyLanguages_FoldsTheSmallestIntoOneRow()
    {
        // 15 languages with 15, 14, ... 1 chats: 120 chats in all.
        ReturnCounts(Languages(15));

        var rows = Rows(Render());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rows, Has.Count.EqualTo(DashboardStats.MaxNamedLanguages + 1));
            Assert.That(rows[0], Is.EqualTo("l01 15 · 13%"));
            // The other ten languages have 10 + 9 + ... + 1 = 55 chats.
            Assert.That(rows[^1], Is.EqualTo("Other (10) 55 · 46%"));
        }
    }

    [Test]
    public void LanguageBreakdown_WithATinyShare_ShowsLessThanOnePercent()
    {
        ReturnCounts(new ChatLanguageCount("en-US", 999), new ChatLanguageCount("uk-UA", 1));

        var rows = Rows(Render());

        Assert.That(rows[1], Is.EqualTo("uk-UA 1 · <1%"));
    }

    [Test]
    public void LanguageBreakdown_WithNoChats_IsHidden()
    {
        ReturnCounts();

        var cut = Render();

        Assert.That(cut.FindAll(".stat-breakdown"), Is.Empty);
    }

    private IRenderedComponent<DashboardStats> Render()
    {
        return _context.Render<DashboardStats>(parameters => parameters.Add(p => p.BotName, TestBotName));
    }

    private void ReturnCounts(params ChatLanguageCount[] counts)
    {
        _databaseService.GetChatCountsByLanguage(Arg.Any<bool>()).Returns(counts);
    }

    /// <summary>
    /// Creates <paramref name="count"/> languages named <c>l01</c>, <c>l02</c>, ... with <paramref name="count"/>,
    /// <paramref name="count"/> - 1, ... 1 chats.
    /// </summary>
    private static ChatLanguageCount[] Languages(int count)
    {
        return Enumerable.Range(1, count)
            .Select(i => new ChatLanguageCount($"l{i:00}", count - i + 1))
            .ToArray();
    }

    /// <summary>
    /// Reads each breakdown row's text with whitespace collapsed, e.g. <c>en-US 6 · 60%</c>.
    /// </summary>
    private static List<string> Rows<TComponent>(IRenderedComponent<TComponent> cut)
        where TComponent : IComponent
    {
        return cut.FindAll(".stat-breakdown > div")
            .Select(row => string.Join(' ', row.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
            .ToList();
    }

    /// <summary>
    /// Reads the value of the stat row labelled <paramref name="label"/>.
    /// </summary>
    private static string StatValue<TComponent>(IRenderedComponent<TComponent> cut, string label)
        where TComponent : IComponent
    {
        return cut.FindAll(".stat-row")
            .Single(row => row.QuerySelector(".stat-label")!.TextContent.Trim() == label)
            .QuerySelector(".stat-value")!
            .TextContent
            .Trim();
    }

    private static AngleSharp.Dom.IElement RefreshButton<TComponent>(IRenderedComponent<TComponent> cut)
        where TComponent : IComponent
    {
        return cut.Find("button[aria-label='Refresh']");
    }

    private IEnumerable<Snackbar> Snackbars() =>
        _context.Services.GetRequiredService<ISnackbar>().ShownSnackbars;
}
