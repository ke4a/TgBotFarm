using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.TestKit;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using MudBlazor.Services;
using NSubstitute;

namespace BotFarm.Shared.UnitTests.Components;

/// <summary>
/// Renders <see cref="MainLayout"/> with its cookie values as cascading parameters and checks the theme, dark mode
/// and time zone it applies and what its app bar shows.
/// </summary>
[TestFixture]
public class MainLayoutTests : AdminUiTestFixture
{
    private const string BrowserTimeZone = "getBrowserTimeZone";
    private const string SystemDarkMode = "mudThemeProvider.isDarkMode";
    private const string SetDarkModeCookie = "setDarkModePreferenceCookie";
    private const string DarkBackground = "rgba(15,17,21,1)";
    private const string LightBackground = "rgba(245,246,248,1)";

    private BunitContext _context = default!;

    /// <summary>
    /// Renders the display time zone the layout cascades to its body.
    /// </summary>
    private sealed class TimeZoneProbe : ComponentBase
    {
        [CascadingParameter] public DisplayTimeZone? TimeZone { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "span");
            builder.AddAttribute(1, "class", "time-zone-probe");
            builder.AddContent(2, TimeZone?.Zone.Id);
            builder.CloseElement();
        }
    }

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();
        _context.Services.AddSingleton(Substitute.For<AntiforgeryStateProvider>());
        var botOptions = Substitute.For<IOptionsMonitor<BotConfig>>();
        botOptions.Get(Arg.Any<string>()).Returns(new BotConfig());
        _context.Services.AddSingleton(botOptions);
        var botModule = Substitute.For<IBotModule>();
        botModule.Name.Returns("TestBot");
        _context.Services.AddSingleton(botModule);
        _context.Renderer.SetRendererInfo(new RendererInfo("Server", true));
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public void Render_BeforeThePageIsLive_ShowsTheLayoutWithoutThePageBody()
    {
        _context.Renderer.SetRendererInfo(new RendererInfo("Static", false));

        var cut = RenderLayout(body: builder => builder.AddMarkupContent(0, "<p class=\"page-body\">Body</p>"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.FindAll(".page-body"), Is.Empty);
            Assert.That(cut.FindAll(".app-nav a"), Is.Not.Empty);
            Assert.That(cut.FindAll("form[action='Account/Logout']"), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public void Render_OnALivePage_ShowsThePageBody()
    {
        var cut = RenderLayout(body: builder => builder.AddMarkupContent(0, "<p class=\"page-body\">Body</p>"));

        Assert.That(cut.FindAll(".page-body"), Has.Count.EqualTo(1));
    }

    [TestCase(true, "dark-theme", "Switch to light mode")]
    [TestCase(false, "light-theme", "Switch to dark mode")]
    public void Render_WithDarkModeCookie_AppliesStoredTheme(bool preference, string expectedTheme, string toggleLabel)
    {
        var cut = RenderLayout(darkModePreference: preference);

        AssertPalette(cut, preference);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".mud-layout").ClassList, Does.Contain(expectedTheme));
            Assert.That(cut.FindAll($"[aria-label='{toggleLabel}']"), Is.Not.Empty);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void FirstRender_WithDarkModeCookie_OnlyReadsTheBrowserTimeZone(bool preference)
    {
        RenderLayout(darkModePreference: preference);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(InvocationCount(BrowserTimeZone), Is.EqualTo(1));
            Assert.That(InvocationCount(SystemDarkMode), Is.Zero);
            Assert.That(InvocationCount(SetDarkModeCookie), Is.Zero);
        }
    }

    [Test]
    public void Render_WithTimeZoneCookie_ShowsTimesInThatZone()
    {
        _context.JSInterop.Setup<string?>(BrowserTimeZone);

        var cut = RenderLayout(darkModePreference: true, timeZoneId: "Asia/Tokyo");

        Assert.That(ShownTimeZone(cut).Zone.BaseUtcOffset, Is.EqualTo(TimeSpan.FromHours(9)));
    }

    [Test]
    public void Render_WithoutTimeZoneCookie_ShowsTimesInTheServerZone()
    {
        _context.JSInterop.Setup<string?>(BrowserTimeZone);

        var cut = RenderLayout(darkModePreference: true);

        Assert.That(ShownTimeZone(cut), Is.SameAs(DisplayTimeZone.ServerLocal));
    }

    [Test]
    public void FirstRender_SwitchesToTheBrowserTimeZone()
    {
        _context.JSInterop.Setup<string?>(BrowserTimeZone).SetResult("Asia/Tokyo");

        var cut = RenderLayout(darkModePreference: true);

        cut.WaitForNUnitAssertion(() =>
            Assert.That(ShownTimeZone(cut).Zone.BaseUtcOffset, Is.EqualTo(TimeSpan.FromHours(9))));
        Assert.That(cut.Find(".time-zone-probe").TextContent, Is.EqualTo(ShownTimeZone(cut).Zone.Id));
    }

    [Test]
    public void FirstRender_WithTheZoneAlreadyShown_KeepsTheShownZone()
    {
        _context.JSInterop.Setup<string?>(BrowserTimeZone).SetResult("Asia/Tokyo");

        var cut = RenderLayout(darkModePreference: true, timeZoneId: "Asia/Tokyo");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(InvocationCount(BrowserTimeZone), Is.EqualTo(1));
            Assert.That(ShownTimeZone(cut).Zone.BaseUtcOffset, Is.EqualTo(TimeSpan.FromHours(9)));
        }
    }

    [Test]
    public void FirstRender_WhenTheBrowserTimeZoneCannotBeRead_KeepsTheShownZone()
    {
        _context.JSInterop.Setup<string?>(BrowserTimeZone).SetException(new JSException("Simulated failure."));

        var cut = RenderLayout(darkModePreference: true, timeZoneId: "Asia/Tokyo");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(InvocationCount(BrowserTimeZone), Is.EqualTo(1));
            Assert.That(ShownTimeZone(cut).Zone.BaseUtcOffset, Is.EqualTo(TimeSpan.FromHours(9)));
        }
    }

    [Test]
    public void LaterRender_DoesNotReadTheBrowserAgain()
    {
        _context.JSInterop.Setup<bool>(SystemDarkMode).SetResult(true);
        var cut = RenderLayout();
        cut.WaitForNUnitAssertion(() => Assert.That(InvocationCount(SetDarkModeCookie), Is.EqualTo(1)));

        cut.Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(InvocationCount(BrowserTimeZone), Is.EqualTo(1));
            Assert.That(InvocationCount(SystemDarkMode), Is.EqualTo(1));
            Assert.That(InvocationCount(SetDarkModeCookie), Is.EqualTo(1));
        }
    }

    [TestCase(true, "dark-theme", "true")]
    [TestCase(false, "light-theme", "false")]
    public void FirstRender_WithoutDarkModeCookie_AppliesAndPersistsTheSystemPreference(
        bool systemDarkMode,
        string expectedTheme,
        string expectedValue)
    {
        _context.JSInterop.Setup<bool>(SystemDarkMode).SetResult(systemDarkMode);

        var cut = RenderLayout();

        cut.WaitForNUnitAssertion(() =>
            Assert.That(cut.Find(".mud-layout").ClassList, Does.Contain(expectedTheme)));
        AssertPalette(cut, systemDarkMode);
        AssertPreferencePersisted(expectedValue);
    }

    [TestCase(true, "Switch to light mode", "light-theme", "false")]
    [TestCase(false, "Switch to dark mode", "dark-theme", "true")]
    public void ToggleDarkMode_AppliesAndPersistsTheUpdatedPreference(
        bool preference,
        string toggleLabel,
        string expectedTheme,
        string expectedValue)
    {
        var cut = RenderLayout(darkModePreference: preference);

        cut.Find($"button[aria-label='{toggleLabel}']").Click();

        cut.WaitForNUnitAssertion(() =>
            Assert.That(cut.Find(".mud-layout").ClassList, Does.Contain(expectedTheme)));
        AssertPalette(cut, !preference);
        AssertPreferencePersisted(expectedValue);
    }

    [Test]
    public void Render_ShowsThePageTitleAndActionsInTheAppBarWithoutAnImage()
    {
        // Act
        var cut = RenderLayout(body: builder =>
        {
            builder.AddContent(0, PageSection("TitleSection", "A page title"));
            builder.AddContent(1, PageSection("ActionsSection", "<a id=\"page-action\" href=\"metrics\"></a>"));
        });

        // Assert
        var appBar = cut.Find(".app-bar");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(appBar.QuerySelector(".app-title")?.TextContent.Trim(), Is.EqualTo("A page title"));
            Assert.That(appBar.QuerySelectorAll("#page-action"), Has.Length.EqualTo(1));
            Assert.That(appBar.QuerySelectorAll("[aria-label='Toggle navigation menu']"), Is.Not.Empty);
            Assert.That(appBar.QuerySelectorAll("[aria-label='Interface language']"), Is.Not.Empty);
            Assert.That(appBar.QuerySelectorAll("[aria-label='Switch to light mode'], [aria-label='Switch to dark mode']"),
                Is.Not.Empty);
            Assert.That(appBar.QuerySelectorAll("button[type=submit][aria-label='Sign out']"), Is.Not.Empty);
            Assert.That(appBar.QuerySelectorAll("img, svg image, .mud-avatar, .mud-image"), Is.Empty);
        }
    }

    [Test]
    public void Render_InRussian_ShowsRussianNavigationAndAppBarLabels()
    {
        // Arrange
        using var _ = new CultureScope("ru-RU");

        // Act
        var cut = RenderLayout();

        // Assert
        var navLabels = cut.FindAll(".mud-nav-link-text").Select(link => link.TextContent.Trim()).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(navLabels, Is.SupersetOf(new[] { "Главная", "Панель управления", "Состояние" }));
            Assert.That(cut.Find(".app-nav-label").TextContent.Trim(), Is.EqualTo("Боты"));
            Assert.That(cut.FindAll("[aria-label='Показать или скрыть меню навигации']"), Is.Not.Empty);
            Assert.That(cut.FindAll("[aria-label='Включить тёмную тему']"), Is.Not.Empty);
            Assert.That(cut.Find("button[type=submit]").GetAttribute("aria-label"), Is.EqualTo("Выйти"));
            Assert.That(cut.Find("button[type=submit]").GetAttribute("title"), Is.EqualTo("Выйти"));
            Assert.That(cut.FindAll("[aria-label='Язык интерфейса']"), Is.Not.Empty);
        }
    }

    /// <summary>
    /// Renders the layout with the dark-mode and time-zone cookie values it receives as cascading parameters, or
    /// without them when <see langword="null"/>, and a body that shows the cascaded display time zone followed by
    /// <paramref name="body"/>.
    /// </summary>
    private IRenderedComponent<MainLayout> RenderLayout(
        bool? darkModePreference = null,
        string? timeZoneId = null,
        RenderFragment? body = null)
    {
        return _context.Render<MainLayout>(parameters =>
        {
            if (darkModePreference.HasValue)
            {
                parameters.AddCascadingValue(darkModePreference.Value);
            }

            if (timeZoneId is not null)
            {
                parameters.AddCascadingValue("TimeZoneId", timeZoneId);
            }

            parameters.Add(layout => layout.Body, (RenderFragment)(builder =>
            {
                builder.OpenComponent<TimeZoneProbe>(0);
                builder.CloseComponent();
                builder.AddContent(1, body);
            }));
        });
    }

    /// <summary>
    /// What a page writes into the layout's section named <paramref name="sectionName"/>.
    /// </summary>
    private static RenderFragment PageSection(string sectionName, string markup) => builder =>
    {
        builder.OpenComponent<SectionContent>(0);
        builder.AddAttribute(1, nameof(SectionContent.SectionName), sectionName);
        builder.AddAttribute(2, nameof(SectionContent.ChildContent), (RenderFragment)(content =>
            content.AddMarkupContent(0, markup)));
        builder.CloseComponent();
    };

    private static DisplayTimeZone ShownTimeZone(IRenderedComponent<MainLayout> cut) =>
        cut.FindComponent<TimeZoneProbe>().Instance.TimeZone!;

    private int InvocationCount(string identifier) =>
        _context.JSInterop.Invocations.Count(invocation => invocation.Identifier == identifier);

    /// <summary>
    /// Checks that the page is styled with the dashboard's dark palette when <paramref name="darkMode"/> is set, and
    /// with its light palette otherwise, by the background colour in the theme's CSS variables.
    /// </summary>
    private static void AssertPalette(IRenderedComponent<MainLayout> cut, bool darkMode)
    {
        var themeStyle = cut.FindAll("style")
            .Select(style => style.TextContent)
            .Single(text => text.Contains("--mud-palette-background:"));
        var (expected, other) = darkMode
            ? (DarkBackground, LightBackground)
            : (LightBackground, DarkBackground);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(themeStyle, Does.Contain($"--mud-palette-background: {expected};"));
            Assert.That(themeStyle, Does.Not.Contain($"--mud-palette-background: {other};"));
        }
    }

    private void AssertPreferencePersisted(string expectedValue)
    {
        var calls = _context.JSInterop.Invocations.Where(invocation => invocation.Identifier == SetDarkModeCookie)
            .ToList();

        Assert.That(calls, Has.Count.EqualTo(1));
        Assert.That(calls.Single().Arguments, Is.EqualTo(new object?[] { expectedValue }));
    }
}
