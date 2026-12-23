using BotFarm.Core.Abstractions;
using BotFarm.Shared.Components;
using BotFarm.TestKit;
using Bunit;
using Bunit.Rendering;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;

namespace BotFarm.Shared.UnitTests.Components;

/// <summary>
/// Renders <see cref="BotDashboard"/> inside a host with the layout's outlets and checks where it places the
/// standard cards, the bot's extra content, the title and the footer.
/// </summary>
[TestFixture]
public class BotDashboardRenderTests : AdminUiTestFixture
{
    private const string TestBotName = "TestBot";
    private const string MetricsUrl = "http://localhost:3000/d/botfarm/botfarm?var-bot=TestBot";

    private BunitContext _context = default!;
    private IMetricsLinks _metricsLinks = default!;

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        // The cards need MongoDB and Telegram services; the dashboard only places them.
        StubCard<DashboardBackups>("backups", p => p.Get(x => x.BotName));
        StubCard<DashboardChats>("chats", p => p.Get(x => x.BotName));
        StubCard<DashboardBotProfile>("profile", p => p.Get(x => x.BotName));
        StubCard<DashboardBotSettings>("settings", p => p.Get(x => x.BotName));
        StubCard<DashboardPayments>("payments", p => p.Get(x => x.BotName));
        StubCard<DashboardWebhook>("webhook", p => p.Get(x => x.BotName));
        StubCard<DashboardStats>("stats", p => p.Get(x => x.BotName));
        _context.ComponentFactories.AddStub<MetricsLink>(p => builder =>
            builder.AddMarkupContent(0, $"<a data-link=\"metrics\" href=\"{p.Get(x => x.Href)}\"></a>"));
        _metricsLinks = Substitute.For<IMetricsLinks>();
        _metricsLinks.ForBot(Arg.Any<string>()).Returns((string?)null);
        _context.Services.AddSingleton(_metricsLinks);
        _context.Services.AddSingleton(Substitute.For<IAdminHistory>());
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public void Render_PlacesStandardCardsForTheBotInBothColumns()
    {
        // Act
        var cut = RenderInHost();

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(CardsInColumn(cut, 0), Is.EqualTo(new[] { "backups", "chats" }));
            Assert.That(CardsInColumn(cut, 1), Is.EqualTo(new[] { "profile", "settings", "payments", "webhook", "stats" }));
            Assert.That(cut.FindAll("[data-card]").Select(c => c.GetAttribute("data-bot")),
                Is.All.EqualTo(TestBotName));
        }
    }

    [Test]
    public void Render_PlacesExtraContentAfterStandardCards()
    {
        // Act
        var cut = RenderInHost(
            (nameof(BotDashboard.MainExtra), Card("main-extra")),
            (nameof(BotDashboard.SideExtra), Card("side-extra")),
            (nameof(BotDashboard.ChildContent), Card("full-width")));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(CardsInColumn(cut, 0), Is.EqualTo(new[] { "backups", "chats", "main-extra" }));
            Assert.That(CardsInColumn(cut, 1), Is.EqualTo(new[] { "profile", "settings", "payments", "webhook", "stats", "side-extra" }));
            Assert.That(cut.Find("#body > [data-card='full-width']"), Is.Not.Null);
        }
    }

    [Test]
    public void Render_WithDashboardAddress_ShowsTheBotsMetricsLinkInTheAppBarActions()
    {
        // Arrange
        _metricsLinks.ForBot(TestBotName).Returns(MetricsUrl);

        // Act
        var cut = RenderInHost();

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.FindAll("[data-link='metrics']"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("#actions [data-link='metrics']").GetAttribute("href"), Is.EqualTo(MetricsUrl));
            Assert.That(cut.Find("#body").QuerySelectorAll("[data-link='metrics']"), Is.Empty);
            Assert.That(cut.FindAll(".mud-grid-item"), Has.Count.EqualTo(2));
        }
    }

    [Test]
    public void Render_WithoutDashboardAddress_ShowsNoMetricsLink()
    {
        // Act
        var cut = RenderInHost();

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.FindAll("[data-link='metrics']"), Is.Empty);
            Assert.That(cut.FindAll("#actions a").Select(link => link.ClassName), Has.One.Contains("history-link"));
            Assert.That(cut.FindAll(".mud-grid-item"), Has.Count.EqualTo(2));
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Render_ShowsTheBotsHistoryLinkInTheAppBarActions(bool withMetrics)
    {
        // Arrange
        _metricsLinks.ForBot(TestBotName).Returns(withMetrics ? MetricsUrl : null);

        // Act
        var cut = RenderInHost();

        // Assert
        var link = cut.Find("#actions a.history-link");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(link.GetAttribute("href"), Is.EqualTo("/dashboard/history?bot=TestBot"));
            Assert.That(link.GetAttribute("aria-label"), Is.EqualTo("History"));
            Assert.That(link.HasAttribute("target"), Is.False);
            Assert.That(cut.FindAll("a.history-link"), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public void Render_WithDashboardAddress_PutsTheHistoryLinkBeforeTheMetricsLink()
    {
        // Arrange
        _metricsLinks.ForBot(TestBotName).Returns(MetricsUrl);

        // Act
        var cut = RenderInHost();

        // Assert
        Assert.That(
            cut.FindAll("#actions a").Select(link => link.GetAttribute("href")),
            Is.EqualTo(new[] { "/dashboard/history?bot=TestBot", MetricsUrl }));
    }

    [Test]
    public void Render_WithStats_ReplacesStandardStatsCard()
    {
        // Act
        var cut = RenderInHost((nameof(BotDashboard.Stats), Card("custom-stats")));

        // Assert
        Assert.That(CardsInColumn(cut, 1), Is.EqualTo(new[] { "profile", "settings", "payments", "webhook", "custom-stats" }));
    }

    [Test]
    public void Render_ShowsBotNameAsTitleWithFooter()
    {
        // Act
        var cut = RenderInHost(
            (nameof(BotDashboard.Footer), (RenderFragment)(b => b.AddContent(0, "A test footer"))));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find("#title").TextContent.Trim(), Is.EqualTo(TestBotName));
            Assert.That(cut.Find("#footer").TextContent.Trim(), Is.EqualTo("A test footer"));
        }
    }

    [Test]
    public void Render_WithoutFooter_LeavesTheFooterOutletEmpty()
    {
        // Act
        var cut = RenderInHost();

        // Assert
        Assert.That(cut.Find("#footer").TextContent.Trim(), Is.Empty);
    }

    [Test]
    public void Render_ShowsNoImageOfItsOwn()
    {
        // Act
        var cut = RenderInHost(
            (nameof(BotDashboard.Footer), (RenderFragment)(b => b.AddContent(0, "A test footer"))));

        // Assert
        Assert.That(cut.FindAll("img"), Is.Empty);
    }

    [Test]
    public void Render_PlacesThePaymentsCardAfterTheSettingsCardForTheBot()
    {
        // Act
        var cut = RenderInHost();

        // Assert
        var column = CardsInColumn(cut, 1);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Array.IndexOf(column, "payments"), Is.EqualTo(Array.IndexOf(column, "settings") + 1));
            Assert.That(cut.FindAll("[data-card='payments']"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("[data-card='payments']").GetAttribute("data-bot"), Is.EqualTo(TestBotName));
        }
    }

    [Test]
    public void Render_PlacesTheProfileCardFirstInTheNarrowColumn()
    {
        // Act
        var cut = RenderInHost();

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(CardsInColumn(cut, 1).First(), Is.EqualTo("profile"));
            Assert.That(CardsInColumn(cut, 0), Does.Not.Contain("profile"));
            Assert.That(cut.FindAll("[data-card='profile']"), Has.Count.EqualTo(1));
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task SettingsSaved_FromEitherCard_RecreatesTheProfileCard(bool fromSettingsCard)
    {
        // Arrange
        var cut = RenderInHost();
        var profile = cut.FindComponent<Stub<DashboardBotProfile>>().Instance;
        var saved = fromSettingsCard
            ? cut.FindComponent<Stub<DashboardBotSettings>>().Instance.Parameters.Get(x => x.OnSaved)
            : cut.FindComponent<Stub<DashboardWebhook>>().Instance.Parameters.Get(x => x.OnSettingsSaved);

        // Act
        await cut.InvokeAsync(() => saved.InvokeAsync());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.FindComponent<Stub<DashboardBotProfile>>().Instance, Is.Not.SameAs(profile));
            Assert.That(cut.FindAll("[data-card='profile']"), Has.Count.EqualTo(1));
            Assert.That(CardsInColumn(cut, 1), Is.EqualTo(new[] { "profile", "settings", "payments", "webhook", "stats" }));
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task SettingsSaved_FromEitherCard_RecreatesThePaymentsCard(bool fromSettingsCard)
    {
        // Arrange
        var cut = RenderInHost();
        var payments = cut.FindComponent<Stub<DashboardPayments>>().Instance;
        var saved = fromSettingsCard
            ? cut.FindComponent<Stub<DashboardBotSettings>>().Instance.Parameters.Get(x => x.OnSaved)
            : cut.FindComponent<Stub<DashboardWebhook>>().Instance.Parameters.Get(x => x.OnSettingsSaved);

        // Act
        await cut.InvokeAsync(() => saved.InvokeAsync());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.FindComponent<Stub<DashboardPayments>>().Instance, Is.Not.SameAs(payments));
            Assert.That(CardsInColumn(cut, 1), Is.EqualTo(new[] { "profile", "settings", "payments", "webhook", "stats" }));
        }
    }

    [Test]
    public async Task SettingsSaved_FromEitherCard_RecreatesBothCardsWithoutRenderError()
    {
        // Arrange
        var cut = RenderInHost();
        var settings = cut.FindComponent<Stub<DashboardBotSettings>>().Instance;
        var webhook = cut.FindComponent<Stub<DashboardWebhook>>().Instance;

        // Act
        await cut.InvokeAsync(() => settings.Parameters.Get(x => x.OnSaved).InvokeAsync());
        await cut.InvokeAsync(() => webhook.Parameters.Get(x => x.OnSettingsSaved).InvokeAsync());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.FindComponent<Stub<DashboardBotSettings>>().Instance, Is.Not.SameAs(settings));
            Assert.That(cut.FindComponent<Stub<DashboardWebhook>>().Instance, Is.Not.SameAs(webhook));
            Assert.That(CardsInColumn(cut, 1), Is.EqualTo(new[] { "profile", "settings", "payments", "webhook", "stats" }));
        }
    }

    private void StubCard<TCard>(string name, Func<CapturedParameterView<TCard>, string> botName)
        where TCard : IComponent =>
        _context.ComponentFactories.AddStub<TCard>(p => builder =>
            builder.AddMarkupContent(0, $"<div data-card=\"{name}\" data-bot=\"{botName(p)}\"></div>"));

    private static RenderFragment Card(string name) => builder =>
        builder.AddMarkupContent(0, $"<div data-card=\"{name}\"></div>");

    private static string?[] CardsInColumn(IRenderedComponent<ContainerFragment> cut, int column) =>
        cut.FindAll(".mud-grid-item")[column]
            .QuerySelectorAll("[data-card]")
            .Select(c => c.GetAttribute("data-card"))
            .ToArray();

    // The dashboard writes its title, app bar actions and footer through <SectionContent>, which renders only where
    // SectionOutlets exist, as they do in MainLayout.
    private IRenderedComponent<ContainerFragment> RenderInHost(params (string Name, object Value)[] parameters)
    {
        _context.Render<MudPopoverProvider>();
        return _context.Render(builder =>
        {
            builder.AddContent(1, Outlet("title", "TitleSection"));
            builder.AddContent(8, Outlet("actions", "ActionsSection"));
            builder.OpenElement(2, "div");
            builder.AddAttribute(3, "id", "body");
            builder.OpenComponent<BotDashboard>(4);
            builder.AddAttribute(5, nameof(BotDashboard.BotName), TestBotName);
            foreach (var (name, value) in parameters)
            {
                builder.AddAttribute(6, name, value);
            }
            builder.CloseComponent();
            builder.CloseElement();
            builder.AddContent(7, Outlet("footer", "FooterSection"));
        });
    }

    private static RenderFragment Outlet(string id, string sectionName) => builder =>
    {
        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "id", id);
        builder.OpenComponent<SectionOutlet>(2);
        builder.AddAttribute(3, nameof(SectionOutlet.SectionName), sectionName);
        builder.CloseComponent();
        builder.CloseElement();
    };
}
