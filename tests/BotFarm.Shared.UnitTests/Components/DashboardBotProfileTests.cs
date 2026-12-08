using System.Globalization;
using AngleSharp.Dom;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Shared.Components;
using BotFarm.TestKit;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;

namespace BotFarm.Shared.UnitTests.Components;

/// <summary>
/// Renders <see cref="DashboardBotProfile"/> over a substitute profile service and checks what it shows in each
/// load state, for which entry it reads the profile, when it reads the texts and the photo again and that it opens
/// the edit dialog.
/// </summary>
[TestFixture]
public class DashboardBotProfileTests : AdminUiTestFixture
{
    private const string TestBotName = "TestBot";
    private const long BotId = 987654321;
    private const string ShortDescription = "Short text of the bot";
    private const string Description = "Long text of the bot";

    private static readonly BotProfileView Profile = new(
        TestBotName,
        BotId,
        "my_test_bot",
        new BotProfileLanguage(string.Empty),
        new BotProfileText("My bot", false),
        new BotProfileText(ShortDescription, false),
        new BotProfileText(Description, false),
        new BotProfileSettings(true, true, true));

    private static readonly BotProfileLanguage DefaultEntry = new(string.Empty);

    private static readonly BotProfileView RussianProfile = Profile with
    {
        Language = new BotProfileLanguage("ru"),
        Name = new BotProfileText("Russian name", false)
    };

    private static readonly BotProfileView UkrainianProfile = Profile with
    {
        Language = new BotProfileLanguage("uk"),
        Name = new BotProfileText("Ukrainian name", false),
        ShortDescription = new BotProfileText(ShortDescription, true),
        Description = new BotProfileText("Ukrainian long text", false)
    };

    private static readonly BotProfilePhoto Photo = new([0xFF, 0xD8, 0xFF, 0xDB, 0x01, 0x02, 0x03]);
    private static readonly BotProfilePhoto NewPhoto = new([0xFF, 0xD8, 0xFF, 0xDB, 0x0A, 0x0B, 0x0C, 0x0D]);

    private BunitContext _context = default!;
    private IBotProfileService _profileService = default!;

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();
        _context.AddAuthorization().SetAuthorized("admin");
        _profileService = Substitute.For<IBotProfileService>();
        _context.Services.AddSingleton(_profileService);
        _profileService.GetLanguages(TestBotName).Returns([DefaultEntry]);
        GivenLoads(new BotProfileLoadResult.Loaded(Profile));
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public void Loaded_ShowsTheIdUsernameAndTheThreeTextsWithoutNotes()
    {
        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".profile-id").TextContent.Trim(), Is.EqualTo("987654321"));
            Assert.That(cut.Find(".profile-username").TextContent.Trim(), Is.EqualTo("@my_test_bot"));
            Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("My bot"));
            Assert.That(cut.Find(".profile-short-description").TextContent.Trim(), Is.EqualTo(ShortDescription));
            Assert.That(cut.Find(".profile-description").TextContent.Trim(), Is.EqualTo(Description));
            Assert.That(cut.FindAll(".profile-note"), Is.Empty);
            Assert.That(cut.Markup, Does.Not.Contain("Shown in"));
            Assert.That(cut.FindAll(".profile-unavailable, .profile-not-configured, .profile-loading"), Is.Empty);
        }
    }

    [Test]
    public void Loaded_ShowsNoneOfTheBehaviourSettings()
    {
        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("My bot"));
            Assert.That(cut.Markup, Does.Not.Contain("Can be added to groups"));
            Assert.That(cut.Markup, Does.Not.Contain("Group privacy mode"));
            Assert.That(cut.Markup, Does.Not.Contain("Inline mode"));
            Assert.That(cut.Markup, Does.Not.Contain("Behaviour settings"));
            Assert.That(cut.FindAll("input[type='checkbox'], .profile-settings, .profile-setting"), Is.Empty);
        }
    }

    [Test]
    public void Loaded_ReadsTheDefaultEntryOfTheBot()
    {
        Render();

        Assert.That(LoadCalls(), Is.EqualTo(new[] { (TestBotName, string.Empty) }));
    }

    [TestCase("My bot", "M")]
    [TestCase("  éclair", "É")]
    [TestCase("🤖 Robot", "🤖")]
    [TestCase("", "?")]
    public void Loaded_ShowsAPlaceholderAvatarWithTheFirstLetterOfTheName(string name, string initial)
    {
        GivenLoads(new BotProfileLoadResult.Loaded(Profile with { Name = new BotProfileText(name, false) }));

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".profile-avatar").TextContent.Trim(), Is.EqualTo(initial));
            Assert.That(cut.FindAll(".profile-avatar img"), Is.Empty);
        }
    }

    [Test]
    public void Loaded_TextsTelegramDoesNotHave_AreShownAsNotSet()
    {
        GivenLoads(new BotProfileLoadResult.Loaded(Profile with
        {
            ShortDescription = new BotProfileText(string.Empty, false),
            Description = new BotProfileText(string.Empty, false)
        }));

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".profile-short-description").TextContent.Trim(), Is.EqualTo("Not set"));
            Assert.That(cut.Find(".profile-description").TextContent.Trim(), Is.EqualTo("Not set"));
            Assert.That(cut.FindAll(".profile-toggle"), Is.Empty);
        }
    }

    [Test]
    public void Loaded_ShortDescription_IsNotShortenedAndHasNoToggle()
    {
        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".profile-description").ClassList, Does.Not.Contain("profile-description--clamped"));
            Assert.That(cut.FindAll(".profile-toggle"), Is.Empty);
        }
    }

    [TestCase(DashboardBotProfile.DescriptionPreviewLength + 1, 0)]
    [TestCase(20, 3)]
    public async Task Loaded_LongDescription_IsShortenedUntilShowMoreAndAgainAfterShowLess(int length, int lineBreaks)
    {
        var description = new string('d', length) + new string('\n', lineBreaks) + "end";
        GivenLoads(new BotProfileLoadResult.Loaded(Profile with { Description = new BotProfileText(description, false) }));
        var cut = Render();

        var shortened = cut.Find(".profile-description").ClassList.Contains("profile-description--clamped");
        var showMore = cut.Find(".profile-toggle").TextContent.Trim();
        await cut.Find(".profile-toggle").ClickAsync(new MouseEventArgs());
        var expanded = !cut.Find(".profile-description").ClassList.Contains("profile-description--clamped");
        var showLess = cut.Find(".profile-toggle").TextContent.Trim();
        await cut.Find(".profile-toggle").ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(shortened, Is.True, "The description is not shortened at first.");
            Assert.That(showMore, Is.EqualTo("Show more"));
            Assert.That(expanded, Is.True, "Show more does not show the whole description.");
            Assert.That(showLess, Is.EqualTo("Show less"));
            Assert.That(cut.Find(".profile-description").ClassList, Does.Contain("profile-description--clamped"));
            Assert.That(cut.Find(".profile-description").TextContent, Is.EqualTo(description));
        }
    }

    [Test]
    public async Task CopyButtons_CopyTheIdAndTheUsername()
    {
        var cut = Render();

        await cut.Find("button[aria-label='Copy bot ID']").ClickAsync(new MouseEventArgs());
        await cut.Find("button[aria-label='Copy username']").ClickAsync(new MouseEventArgs());

        var copied = _context.JSInterop.Invocations
            .Where(invocation => invocation.Identifier == "navigator.clipboard.writeText")
            .Select(invocation => invocation.Arguments[0])
            .ToList();
        Assert.That(copied, Is.EqualTo(new object[] { "987654321", "@my_test_bot" }));
    }

    [Test]
    public void NotConfigured_ShowsTheMessageAndNoActionsOrTexts()
    {
        GivenLoads(new BotProfileLoadResult.NotConfigured());

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                cut.Find(".profile-not-configured").TextContent.Trim(),
                Is.EqualTo("The profile is unavailable until the bot is configured."));
            Assert.That(cut.FindAll("button"), Is.Empty);
            Assert.That(cut.FindAll(".profile-header, .profile-text, .profile-id, .profile-unavailable"), Is.Empty);
        }
    }

    [Test]
    public void Unavailable_ShowsTheReasonTheBotIdAndARetryAndNoTexts()
    {
        GivenLoads(new BotProfileLoadResult.Unavailable(
            123456,
            new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 401, null)));

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                cut.Find(".profile-unavailable").TextContent.Trim(),
                Is.EqualTo("The profile could not be loaded. Refused by Telegram (error 401)."));
            Assert.That(cut.Find(".profile-id").TextContent.Trim(), Is.EqualTo("123456"));
            Assert.That(cut.Find(".profile-retry").TextContent.Trim(), Is.EqualTo("Retry"));
            Assert.That(cut.FindAll(".profile-header, .profile-text, .profile-name, .profile-username"), Is.Empty);
            Assert.That(cut.FindAll("button[aria-label='Edit profile']"), Is.Empty);
            Assert.That(cut.FindAll("button[aria-label='Refresh profile']"), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public void Unavailable_RateLimited_NamesTheWait()
    {
        GivenLoads(new BotProfileLoadResult.Unavailable(
            123456,
            new BotProfileFailure(BotProfileFailureKind.RateLimited, 429, TimeSpan.FromMinutes(90))));

        var cut = Render();

        Assert.That(
            cut.Find(".profile-unavailable").TextContent.Trim(),
            Is.EqualTo("The profile could not be loaded. Changed too often. Try again in 1 h 30 min."));
    }

    [Test]
    public void Unavailable_WithoutAStoredBotId_ShowsNoBotIdRow()
    {
        GivenLoads(new BotProfileLoadResult.Unavailable(
            null,
            new BotProfileFailure(BotProfileFailureKind.Unreachable, null, null)));

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".profile-unavailable").TextContent, Does.Contain("Telegram could not be reached."));
            Assert.That(cut.FindAll(".profile-id"), Is.Empty);
        }
    }

    [Test]
    public void LoadThatThrows_ShowsThatTheProfileCouldNotBeLoadedWithoutTheExceptionTextAndLogsIt()
    {
        var failure = new InvalidOperationException("Simulated secret failure text.");
        _profileService.LoadAsync(TestBotName, string.Empty, Arg.Any<CancellationToken>())
            .Returns<BotProfileLoadResult>(_ => throw failure);
        var logger = Substitute.For<ILogger<DashboardBotProfile>>();
        _context.Services.AddSingleton(logger);

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".profile-unavailable").TextContent.Trim(), Is.EqualTo("The profile could not be loaded."));
            Assert.That(cut.Markup, Does.Not.Contain("Simulated secret failure text."));
            Assert.That(cut.FindAll(".profile-retry"), Has.Count.EqualTo(1));
            Assert.That(
                logger.LoggedEntries().Select(entry => (entry.Level, entry.Exception)),
                Is.EqualTo(new[] { (LogLevel.Error, (Exception?)failure) }));
        }
    }

    [Test]
    public async Task Retry_LoadsAgainAndShowsTheProfile()
    {
        GivenLoads(
            new BotProfileLoadResult.Unavailable(123456, new BotProfileFailure(BotProfileFailureKind.Unreachable, null, null)),
            new BotProfileLoadResult.Loaded(Profile));
        var cut = Render();

        await cut.Find(".profile-retry").ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LoadCalls(), Has.Count.EqualTo(2));
            Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("My bot"));
            Assert.That(cut.FindAll(".profile-unavailable, .profile-retry"), Is.Empty);
        }
    }

    [Test]
    public async Task Refresh_LoadsAgainAndShowsWhatTelegramReportsNow()
    {
        GivenLoads(
            new BotProfileLoadResult.Loaded(Profile),
            new BotProfileLoadResult.Loaded(Profile with { Name = new BotProfileText("Renamed bot", false) }));
        var cut = Render();

        await RefreshButton(cut).ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LoadCalls(), Has.Count.EqualTo(2));
            Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("Renamed bot"));
        }
    }

    [Test]
    public void WhileLoading_ShowsPlaceholdersForThePhotoTheHeadingAndBothDescriptions()
    {
        _profileService.LoadAsync(TestBotName, string.Empty, Arg.Any<CancellationToken>())
            .Returns(_ => new TaskCompletionSource<BotProfileLoadResult>().Task);

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.FindAll(".profile-loading .profile-header .mud-skeleton-circle"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll(".profile-loading .profile-heading .mud-skeleton"), Has.Count.EqualTo(3));
            Assert.That(
                cut.FindAll(".profile-loading-text .stat-label").Select(label => label.TextContent.Trim()),
                Is.EqualTo(new[] { "Short description", "Description" }));
            Assert.That(cut.FindAll(".profile-loading-text .mud-skeleton"), Has.Count.EqualTo(4));
        }
    }

    [Test]
    public async Task WhileLoading_ShowsNoTextsAndRefreshIsDisabled()
    {
        var second = new TaskCompletionSource<BotProfileLoadResult>();
        _profileService.LoadAsync(TestBotName, string.Empty, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<BotProfileLoadResult>(new BotProfileLoadResult.Loaded(Profile)), _ => second.Task);
        var cut = Render();

        var refresh = RefreshButton(cut).ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".profile-loading").GetAttribute("aria-label"), Is.EqualTo("Loading..."));
            Assert.That(cut.FindAll(".profile-name, .profile-text"), Is.Empty);
            Assert.That(RefreshButton(cut).HasAttribute("disabled"), Is.True);
        }

        second.SetResult(new BotProfileLoadResult.Loaded(Profile));
        await refresh;
        Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("My bot"));
    }

    [Test]
    public async Task StartingALoad_CancelsTheOneInProgressAndIgnoresItsAnswer()
    {
        var first = new TaskCompletionSource<BotProfileLoadResult>();
        var tokens = new List<CancellationToken>();
        _profileService.LoadAsync(TestBotName, string.Empty, Arg.Do<CancellationToken>(tokens.Add))
            .Returns(
                _ => Task.FromResult<BotProfileLoadResult>(new BotProfileLoadResult.Unavailable(
                    123456,
                    new BotProfileFailure(BotProfileFailureKind.Unreachable, null, null))),
                _ => first.Task,
                _ => Task.FromResult<BotProfileLoadResult>(new BotProfileLoadResult.Loaded(Profile)));
        var cut = Render();

        var slowRetry = cut.Find(".profile-retry").ClickAsync(new MouseEventArgs());
        var cancelledBeforeTheNextLoad = tokens[1].IsCancellationRequested;
        await cut.InvokeAsync(() => cut.Instance.LoadForTestAsync());
        var cancelledByTheNextLoad = tokens[1].IsCancellationRequested;
        first.SetResult(new BotProfileLoadResult.Loaded(Profile with { Name = new BotProfileText("Late answer", false) }));
        await slowRetry;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cancelledBeforeTheNextLoad, Is.False);
            Assert.That(cancelledByTheNextLoad, Is.True);
            Assert.That(tokens[2].IsCancellationRequested, Is.False);
            Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("My bot"));
        }
    }

    [Test]
    public async Task Dispose_CancelsTheLoadInProgress()
    {
        var pending = new TaskCompletionSource<BotProfileLoadResult>();
        var tokens = new List<CancellationToken>();
        _profileService.LoadAsync(TestBotName, string.Empty, Arg.Do<CancellationToken>(tokens.Add))
            .Returns(_ => pending.Task);
        var cut = Render();
        var cancelledBeforeDisposal = tokens.Single().IsCancellationRequested;

        await _context.DisposeComponentsAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cancelledBeforeDisposal, Is.False);
            Assert.That(tokens.Single().IsCancellationRequested, Is.True);
        }

        pending.SetCanceled();
    }

    [Test]
    public async Task Edit_OpensTheDialogWithTheLoadedProfile()
    {
        var provider = _context.Render<MudDialogProvider>();
        var cut = Render();

        var edit = EditButton(cut).ClickAsync(new MouseEventArgs());

        provider.WaitForNUnitAssertion(() =>
        {
            Assert.That(provider.Markup, Does.Contain("Profile of TestBot"));
            Assert.That(provider.Find(".profile-field-name input").GetAttribute("value"), Is.EqualTo("My bot"));
            Assert.That(provider.Find(".profile-field-short-description textarea").TextContent, Is.EqualTo(ShortDescription));
            Assert.That(provider.Find(".profile-field-description textarea").TextContent, Is.EqualTo(Description));
        });

        await ClickDialogButton(provider, "Cancel");
        await edit;
    }

    [Test]
    public async Task AfterTheDialogCloses_LoadsAgainAndShowsWhatTelegramReportsNow()
    {
        GivenLoads(
            new BotProfileLoadResult.Loaded(Profile),
            new BotProfileLoadResult.Loaded(Profile with { Name = new BotProfileText("Renamed bot", false) }));
        var provider = _context.Render<MudDialogProvider>();
        var cut = Render();

        var edit = EditButton(cut).ClickAsync(new MouseEventArgs());
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".profile-field-name input"), Has.Count.EqualTo(1)));
        var loadsWhileTheDialogIsOpen = LoadCalls().Count;
        await ClickDialogButton(provider, "Cancel");
        await edit;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(loadsWhileTheDialogIsOpen, Is.EqualTo(1));
            Assert.That(LoadCalls(), Has.Count.EqualTo(2));
            Assert.That(provider.FindAll(".profile-field-name"), Is.Empty);
            Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("Renamed bot"));
        }
    }

    [Test]
    public async Task AfterTheDialogSaves_LoadsAgain()
    {
        var renamed = Profile with { Name = new BotProfileText("Renamed bot", false) };
        GivenLoads(new BotProfileLoadResult.Loaded(Profile), new BotProfileLoadResult.Loaded(renamed));
        _profileService.SaveTextsAsync(TestBotName, Arg.Any<BotProfileTextChange>(), Arg.Any<CancellationToken>())
            .Returns(new BotProfileSaveResult.Completed(
                [new BotProfileFieldOutcome(BotProfileField.Name, true, null)],
                new BotProfileLoadResult.Loaded(renamed)));
        var provider = _context.Render<MudDialogProvider>();
        var cut = Render();

        var edit = EditButton(cut).ClickAsync(new MouseEventArgs());
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".profile-field-name input"), Has.Count.EqualTo(1)));
        await provider.Find(".profile-field-name input").InputAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "Renamed bot" });
        await ClickDialogButton(provider, "Save");
        await edit;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LoadCalls(), Has.Count.EqualTo(2));
            Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("Renamed bot"));
        }
    }

    [Test]
    public async Task LanguageMenu_ListsTheDefaultEntryThenTheBotsLanguagesAndMarksTheSelectedOne()
    {
        GivenLanguages();
        var popover = _context.Render<MudPopoverProvider>();
        var cut = Render();

        await LanguageButton(cut).ClickAsync(new MouseEventArgs());

        popover.WaitForNUnitAssertion(() =>
        {
            var items = popover.FindAll(".mud-menu-item");
            using (Assert.EnterMultipleScope())
            {
                Assert.That(items.Select(item => item.TextContent.Trim()), Is.EqualTo(new[]
                {
                    "Default", NameOf("en"), NameOf("ru"), NameOf("uk")
                }));
                Assert.That(
                    items.Where(item => item.GetAttribute("aria-current") == "true").Select(item => item.TextContent.Trim()),
                    Is.EqualTo(new[] { "Default" }));
            }
        });
        using (Assert.EnterMultipleScope())
        {
            Assert.That(LanguageButton(cut).TextContent.Trim(), Is.EqualTo("Default"));
            Assert.That(LanguageButton(cut).GetAttribute("aria-label"), Is.EqualTo("Profile language: Default"));
        }
    }

    [Test]
    public async Task LanguageMenu_NamesTheEntriesInTheAdministratorsLanguage()
    {
        using var _ = new CultureScope("uk-UA");
        GivenLanguages();
        var popover = _context.Render<MudPopoverProvider>();
        var cut = Render();

        await LanguageButton(cut).ClickAsync(new MouseEventArgs());

        popover.WaitForNUnitAssertion(() => Assert.That(
            popover.FindAll(".mud-menu-item").Select(item => item.TextContent.Trim()),
            Is.EqualTo(new[] { "За замовчуванням", NameOf("en"), NameOf("ru"), NameOf("uk") })));
    }

    [Test]
    public async Task LanguageMenu_NamesALanguageWithACapitalLetterAndWithoutARegion()
    {
        GivenLanguages();
        var popover = _context.Render<MudPopoverProvider>();
        var cut = Render();

        await LanguageButton(cut).ClickAsync(new MouseEventArgs());

        popover.WaitForNUnitAssertion(() =>
        {
            var names = popover.FindAll(".mud-menu-item").Select(item => item.TextContent.Trim()).Skip(1).ToList();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(names, Has.Count.EqualTo(3));
                Assert.That(names, Has.None.Contains("("));
                Assert.That(names.Select(name => char.IsUpper(name[0])), Has.All.True);
                Assert.That(names, Has.None.EqualTo(CultureInfo.GetCultureInfo("uk-UA").DisplayName));
            }
        });
    }

    [Test]
    public async Task ChoosingALanguage_LoadsThatEntryAndShowsItsTexts()
    {
        GivenLanguages();
        GivenLoads("uk", new BotProfileLoadResult.Loaded(UkrainianProfile));
        var popover = _context.Render<MudPopoverProvider>();
        var cut = Render();

        await ChooseLanguage(cut, popover, NameOf("uk"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LoadCalls(), Is.EqualTo(new[] { (TestBotName, string.Empty), (TestBotName, "uk") }));
            Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("Ukrainian name"));
            Assert.That(cut.Find(".profile-description").TextContent.Trim(), Is.EqualTo("Ukrainian long text"));
            Assert.That(LanguageButton(cut).TextContent.Trim(), Is.EqualTo(NameOf("uk")));
        }
    }

    [Test]
    public async Task ChoosingASecondLanguageBeforeTheFirstHasLoaded_ShowsOnlyTheSecondLanguagesTexts()
    {
        GivenLanguages();
        var russian = new TaskCompletionSource<BotProfileLoadResult>();
        var russianTokens = new List<CancellationToken>();
        _profileService.LoadAsync(TestBotName, "ru", Arg.Do<CancellationToken>(russianTokens.Add)).Returns(_ => russian.Task);
        GivenLoads("uk", new BotProfileLoadResult.Loaded(UkrainianProfile));
        var popover = _context.Render<MudPopoverProvider>();
        var cut = Render();

        var first = ChooseLanguage(cut, popover, NameOf("ru"));
        var cancelledBeforeTheSecondChoice = russianTokens.Single().IsCancellationRequested;
        await ChooseLanguage(cut, popover, NameOf("uk"));
        var shownBeforeTheLateAnswer = cut.Find(".profile-name").TextContent.Trim();
        russian.SetResult(new BotProfileLoadResult.Loaded(RussianProfile));
        await first;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cancelledBeforeTheSecondChoice, Is.False);
            Assert.That(russianTokens.Single().IsCancellationRequested, Is.True);
            Assert.That(shownBeforeTheLateAnswer, Is.EqualTo("Ukrainian name"));
            Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("Ukrainian name"));
            Assert.That(cut.Markup, Does.Not.Contain("Russian name"));
            Assert.That(LanguageButton(cut).TextContent.Trim(), Is.EqualTo(NameOf("uk")));
        }
    }

    [Test]
    public async Task Language_FallbackTextsAreMarkedAsUsingTheDefaultTextAndOwnTextsAreNot()
    {
        GivenLanguages();
        GivenLoads("uk", new BotProfileLoadResult.Loaded(UkrainianProfile));
        var popover = _context.Render<MudPopoverProvider>();
        var cut = Render();

        await ChooseLanguage(cut, popover, NameOf("uk"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                cut.Find(".profile-short-description-fallback").TextContent.Trim(),
                Is.EqualTo("Uses the default text"));
            Assert.That(cut.Find(".profile-short-description").TextContent.Trim(), Is.EqualTo(ShortDescription));
            Assert.That(cut.FindAll(".profile-name-fallback, .profile-description-fallback"), Is.Empty);
        }
    }

    [Test]
    public async Task Language_EveryTextFallsBack_MarksAllThree()
    {
        GivenLanguages();
        GivenLoads("ru", new BotProfileLoadResult.Loaded(Profile with
        {
            Language = new BotProfileLanguage("ru"),
            Name = new BotProfileText("My bot", true),
            ShortDescription = new BotProfileText(ShortDescription, true),
            Description = new BotProfileText(Description, true)
        }));
        var popover = _context.Render<MudPopoverProvider>();
        var cut = Render();

        await ChooseLanguage(cut, popover, NameOf("ru"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.FindAll(".profile-fallback"), Has.Count.EqualTo(3));
            Assert.That(cut.FindAll(".profile-name-fallback"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll(".profile-description-fallback"), Has.Count.EqualTo(1));
            Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("My bot"));
        }
    }

    [Test]
    public void DefaultEntry_MarksNoTextAsUsingTheDefaultText()
    {
        GivenLanguages();

        var cut = Render();

        Assert.That(cut.FindAll(".profile-fallback"), Is.Empty);
    }

    [Test]
    public void NotConfigured_ShowsNoLanguageMenu()
    {
        GivenLanguages();
        GivenLoads(new BotProfileLoadResult.NotConfigured());

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.FindAll(".profile-language"), Is.Empty);
            Assert.That(cut.FindAll("button"), Is.Empty);
        }
    }

    [Test]
    public void BotWithOnlyTheDefaultEntry_ShowsNoLanguageMenu()
    {
        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.FindAll(".profile-language"), Is.Empty);
            Assert.That(cut.FindAll("button[aria-label='Edit profile']"), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task Refresh_AfterALanguageIsChosen_LoadsThatEntryAgain()
    {
        GivenLanguages();
        GivenLoads("uk", new BotProfileLoadResult.Loaded(UkrainianProfile));
        var popover = _context.Render<MudPopoverProvider>();
        var cut = Render();
        await ChooseLanguage(cut, popover, NameOf("uk"));

        await RefreshButton(cut).ClickAsync(new MouseEventArgs());

        Assert.That(LoadCalls(), Is.EqualTo(new[]
        {
            (TestBotName, string.Empty), (TestBotName, "uk"), (TestBotName, "uk")
        }));
    }

    [Test]
    public async Task Edit_AfterALanguageIsChosen_OpensTheDialogForThatEntryAndReloadsItWhenTheDialogCloses()
    {
        GivenLanguages();
        GivenLoads("uk", new BotProfileLoadResult.Loaded(UkrainianProfile));
        var popover = _context.Render<MudPopoverProvider>();
        var provider = _context.Render<MudDialogProvider>();
        var cut = Render();
        await ChooseLanguage(cut, popover, NameOf("uk"));

        var edit = EditButton(cut).ClickAsync(new MouseEventArgs());

        provider.WaitForNUnitAssertion(() =>
        {
            Assert.That(provider.Find(".profile-field-name input").GetAttribute("value"), Is.EqualTo("Ukrainian name"));
            Assert.That(provider.Find(".profile-language button").TextContent.Trim(), Is.EqualTo(NameOf("uk")));
        });
        await ClickDialogButton(provider, "Cancel");
        await edit;
        Assert.That(LoadCalls(), Is.EqualTo(new[]
        {
            (TestBotName, string.Empty), (TestBotName, "uk"), (TestBotName, "uk")
        }));
    }

    [Test]
    public void BotWithAPhoto_ShowsItInTheAvatarInPlaceOfTheFirstLetter()
    {
        GivenPhotos(Photo);

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".profile-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(Photo)));
            Assert.That(cut.Find(".profile-avatar").TextContent.Trim(), Is.Empty);
            Assert.That(PhotoLoads(), Is.EqualTo(new[] { TestBotName }));
        }
    }

    [Test]
    public void BotWithoutAPhoto_ShowsThePlaceholderAndTheTexts()
    {
        GivenPhotos([null]);

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.FindAll(".profile-avatar img"), Is.Empty);
            Assert.That(cut.Find(".profile-avatar").TextContent.Trim(), Is.EqualTo("M"));
            Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("My bot"));
            Assert.That(PhotoLoads(), Is.EqualTo(new[] { TestBotName }));
        }
    }

    [Test]
    public async Task SlowPhoto_ShowsTheTextsWithThePlaceholderUntilThePhotoArrives()
    {
        var pending = new TaskCompletionSource<BotProfilePhoto?>();
        _profileService.LoadPhotoAsync(TestBotName, Arg.Any<CancellationToken>()).Returns(_ => pending.Task);
        var texts = new TaskCompletionSource<BotProfileLoadResult>();
        _profileService.LoadAsync(TestBotName, string.Empty, Arg.Any<CancellationToken>()).Returns(_ => texts.Task);

        var cut = Render();
        await cut.InvokeAsync(() => texts.SetResult(new BotProfileLoadResult.Loaded(Profile)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("My bot"));
            Assert.That(cut.Find(".profile-short-description").TextContent.Trim(), Is.EqualTo(ShortDescription));
            Assert.That(cut.Find(".profile-description").TextContent.Trim(), Is.EqualTo(Description));
            Assert.That(cut.Find(".profile-avatar").TextContent.Trim(), Is.EqualTo("M"));
            Assert.That(cut.FindAll(".profile-avatar img"), Is.Empty);
        }

        await cut.InvokeAsync(() => pending.SetResult(Photo));

        Assert.That(cut.Find(".profile-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(Photo)));
    }

    [Test]
    public async Task KnownPhoto_IsShownWhileThePhotoIsReadAndReplacedByWhatTelegramReports()
    {
        _profileService.GetKnownPhoto(TestBotName).Returns(Photo);
        var pending = new TaskCompletionSource<BotProfilePhoto?>();
        _profileService.LoadPhotoAsync(TestBotName, Arg.Any<CancellationToken>()).Returns(_ => pending.Task);

        var cut = Render();
        var shownWhileThePhotoIsRead = cut.Find(".profile-avatar img").GetAttribute("src");
        await cut.InvokeAsync(() => pending.SetResult(NewPhoto));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(shownWhileThePhotoIsRead, Is.EqualTo(DataUrl(Photo)));
            Assert.That(cut.Find(".profile-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(NewPhoto)));
        }
    }

    [Test]
    public async Task KnownPhoto_ThatTheBotNoLongerHas_IsReplacedByThePlaceholder()
    {
        _profileService.GetKnownPhoto(TestBotName).Returns(Photo);
        var pending = new TaskCompletionSource<BotProfilePhoto?>();
        _profileService.LoadPhotoAsync(TestBotName, Arg.Any<CancellationToken>()).Returns(_ => pending.Task);

        var cut = Render();
        await cut.InvokeAsync(() => pending.SetResult(null));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".profile-avatar").TextContent.Trim(), Is.EqualTo("M"));
            Assert.That(cut.FindAll(".profile-avatar img"), Is.Empty);
        }
    }

    [Test]
    public async Task SlowTexts_AreShownWithThePhotoThatArrivedBeforeThem()
    {
        GivenPhotos(Photo);
        var pending = new TaskCompletionSource<BotProfileLoadResult>();
        _profileService.LoadAsync(TestBotName, string.Empty, Arg.Any<CancellationToken>()).Returns(_ => pending.Task);

        var cut = Render();
        var avatarsWhileTheTextsLoad = cut.FindAll(".profile-avatar").Count;
        await cut.InvokeAsync(() => pending.SetResult(new BotProfileLoadResult.Loaded(Profile)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(avatarsWhileTheTextsLoad, Is.Zero);
            Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("My bot"));
            Assert.That(cut.Find(".profile-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(Photo)));
        }
    }

    [Test]
    public void PhotoLoadThatThrows_ShowsThePlaceholderAndTheTextsWithoutTheExceptionTextAndLogsIt()
    {
        var failure = new InvalidOperationException("Simulated secret failure text.");
        _profileService.LoadPhotoAsync(TestBotName, Arg.Any<CancellationToken>())
            .Returns<BotProfilePhoto?>(_ => throw failure);
        var logger = Substitute.For<ILogger<DashboardBotProfile>>();
        _context.Services.AddSingleton(logger);

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("My bot"));
            Assert.That(cut.Find(".profile-avatar").TextContent.Trim(), Is.EqualTo("M"));
            Assert.That(cut.FindAll(".profile-avatar img, .profile-unavailable"), Is.Empty);
            Assert.That(cut.Markup, Does.Not.Contain("Simulated secret failure text."));
            Assert.That(
                logger.LoggedEntries().Select(entry => (entry.Level, entry.Exception)),
                Is.EqualTo(new[] { (LogLevel.Warning, (Exception?)failure) }));
        }
    }

    [Test]
    public async Task Refresh_LoadsThePhotoAgainAndShowsWhatTelegramReportsNow()
    {
        GivenPhotos(Photo, NewPhoto);
        var cut = Render();

        await RefreshButton(cut).ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(PhotoLoads(), Has.Count.EqualTo(2));
            Assert.That(cut.Find(".profile-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(NewPhoto)));
        }
    }

    [Test]
    public async Task Refresh_AfterThePhotoWasRemoved_ShowsThePlaceholder()
    {
        GivenPhotos(Photo, null);
        var cut = Render();

        await RefreshButton(cut).ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.FindAll(".profile-avatar img"), Is.Empty);
            Assert.That(cut.Find(".profile-avatar").TextContent.Trim(), Is.EqualTo("M"));
        }
    }

    [Test]
    public async Task Retry_LoadsThePhotoAgain()
    {
        GivenLoads(
            new BotProfileLoadResult.Unavailable(123456, new BotProfileFailure(BotProfileFailureKind.Unreachable, null, null)),
            new BotProfileLoadResult.Loaded(Profile));
        GivenPhotos(null, Photo);
        var cut = Render();

        await cut.Find(".profile-retry").ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(PhotoLoads(), Has.Count.EqualTo(2));
            Assert.That(cut.Find(".profile-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(Photo)));
        }
    }

    [Test]
    public async Task ChoosingALanguage_KeepsThePhotoWithoutLoadingItAgain()
    {
        GivenLanguages();
        GivenLoads("uk", new BotProfileLoadResult.Loaded(UkrainianProfile));
        GivenPhotos(Photo, NewPhoto);
        var popover = _context.Render<MudPopoverProvider>();
        var cut = Render();

        await ChooseLanguage(cut, popover, NameOf("uk"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".profile-name").TextContent.Trim(), Is.EqualTo("Ukrainian name"));
            Assert.That(PhotoLoads(), Has.Count.EqualTo(1));
            Assert.That(cut.Find(".profile-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(Photo)));
        }
    }

    [Test]
    public async Task AfterTheDialogCloses_LoadsThePhotoAgainAndShowsWhatTelegramReportsNow()
    {
        // The card reads the photo, then the dialog reads it when it opens, then the card reads it again.
        GivenPhotos(Photo, Photo, NewPhoto);
        var provider = _context.Render<MudDialogProvider>();
        var cut = Render();

        var edit = EditButton(cut).ClickAsync(new MouseEventArgs());
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".profile-field-name input"), Has.Count.EqualTo(1)));
        var photoLoadsWhileTheDialogIsOpen = PhotoLoads().Count;
        await ClickDialogButton(provider, "Cancel");
        await edit;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(photoLoadsWhileTheDialogIsOpen, Is.EqualTo(2));
            Assert.That(PhotoLoads(), Has.Count.EqualTo(3));
            Assert.That(cut.Find(".profile-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(NewPhoto)));
        }
    }

    [Test]
    public async Task StartingAPhotoLoad_CancelsTheOneInProgressAndIgnoresItsAnswer()
    {
        var first = new TaskCompletionSource<BotProfilePhoto?>();
        var tokens = new List<CancellationToken>();
        _profileService.LoadPhotoAsync(TestBotName, Arg.Do<CancellationToken>(tokens.Add))
            .Returns(_ => first.Task, _ => Task.FromResult<BotProfilePhoto?>(NewPhoto));
        var cut = Render();
        var cancelledBeforeTheNextLoad = tokens[0].IsCancellationRequested;

        await RefreshButton(cut).ClickAsync(new MouseEventArgs());
        await cut.InvokeAsync(() => first.SetResult(Photo));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cancelledBeforeTheNextLoad, Is.False);
            Assert.That(tokens[0].IsCancellationRequested, Is.True);
            Assert.That(tokens[1].IsCancellationRequested, Is.False);
            Assert.That(cut.Find(".profile-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(NewPhoto)));
        }
    }

    [Test]
    public async Task Dispose_CancelsThePhotoLoadInProgress()
    {
        var pending = new TaskCompletionSource<BotProfilePhoto?>();
        var tokens = new List<CancellationToken>();
        _profileService.LoadPhotoAsync(TestBotName, Arg.Do<CancellationToken>(tokens.Add)).Returns(_ => pending.Task);
        Render();
        var cancelledBeforeDisposal = tokens.Single().IsCancellationRequested;

        await _context.DisposeComponentsAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cancelledBeforeDisposal, Is.False);
            Assert.That(tokens.Single().IsCancellationRequested, Is.True);
        }

        pending.SetCanceled();
    }

    /// <summary>
    /// Answers the loads of the photo with <paramref name="photos"/> in order, repeating the last one.
    /// </summary>
    private void GivenPhotos(params BotProfilePhoto?[] photos) =>
        _profileService.LoadPhotoAsync(TestBotName, Arg.Any<CancellationToken>())
            .Returns(photos[0], photos.Skip(1).ToArray());

    /// <summary>
    /// The bots whose photo was read so far, one entry per read.
    /// </summary>
    private List<string> PhotoLoads() => _profileService.ReceivedCalls()
        .Where(call => call.GetMethodInfo().Name == nameof(IBotProfileService.LoadPhotoAsync))
        .Select(call => (string)call.GetArguments()[0]!)
        .ToList();

    private static string DataUrl(BotProfilePhoto photo) =>
        "data:image/jpeg;base64," + Convert.ToBase64String(photo.Jpeg);

    private IRenderedComponent<TestableProfile> Render() =>
        _context.Render<TestableProfile>(parameters => parameters.Add(p => p.BotName, TestBotName));

    /// <summary>
    /// Answers the loads of the default entry with <paramref name="results"/> in order, repeating the last one.
    /// </summary>
    private void GivenLoads(params BotProfileLoadResult[] results) =>
        _profileService.LoadAsync(TestBotName, string.Empty, Arg.Any<CancellationToken>())
            .Returns(results[0], results.Skip(1).ToArray());

    /// <summary>
    /// Answers the loads of the entry <paramref name="languageCode"/> with <paramref name="result"/>.
    /// </summary>
    private void GivenLoads(string languageCode, BotProfileLoadResult result) =>
        _profileService.LoadAsync(TestBotName, languageCode, Arg.Any<CancellationToken>()).Returns(result);

    /// <summary>
    /// Gives the bot English, Russian and Ukrainian besides the default entry.
    /// </summary>
    private void GivenLanguages() =>
        _profileService.GetLanguages(TestBotName).Returns(
        [
            DefaultEntry,
            new BotProfileLanguage("en"),
            new BotProfileLanguage("ru"),
            new BotProfileLanguage("uk")
        ]);

    /// <summary>
    /// The name the language menu gives a language code in the current UI language.
    /// </summary>
    private static string NameOf(string code)
    {
        var name = CultureInfo.GetCultureInfo(code).DisplayName;
        return char.ToUpper(name[0], CultureInfo.CurrentUICulture) + name[1..];
    }

    private static IElement LanguageButton(IRenderedComponent<TestableProfile> cut) =>
        cut.Find(".profile-language button");

    /// <summary>
    /// Opens the language menu and chooses the entry called <paramref name="name"/>. The returned task completes
    /// when the load the choice starts has finished.
    /// </summary>
    private static Task ChooseLanguage(
        IRenderedComponent<TestableProfile> cut,
        IRenderedComponent<MudPopoverProvider> popover,
        string name)
    {
        if (popover.FindAll(".mud-popover-open .mud-menu-item").Count == 0)
        {
            LanguageButton(cut).Click();
        }

        popover.WaitForNUnitAssertion(() =>
            Assert.That(popover.FindAll(".mud-popover-open .mud-menu-item"), Is.Not.Empty));
        return popover.FindAll(".mud-popover-open .mud-menu-item").Single(item => item.TextContent.Trim() == name)
            .ClickAsync(new MouseEventArgs());
    }

    private List<(string BotName, string LanguageCode)> LoadCalls() => _profileService.ReceivedCalls()
        .Where(call => call.GetMethodInfo().Name == nameof(IBotProfileService.LoadAsync))
        .Select(call => ((string)call.GetArguments()[0]!, (string)call.GetArguments()[1]!))
        .ToList();

    private static IElement RefreshButton(IRenderedComponent<TestableProfile> cut) =>
        cut.Find("button[aria-label='Refresh profile']");

    private static IElement EditButton(IRenderedComponent<TestableProfile> cut) =>
        cut.Find("button[aria-label='Edit profile']");

    private static Task ClickDialogButton(IRenderedComponent<MudDialogProvider> provider, string text) =>
        provider.FindAll("button").Single(button => button.TextContent.Trim() == text).ClickAsync(new MouseEventArgs());

    /// <summary>
    /// The card with its load exposed, to start one while the card's buttons are disabled by a load in progress.
    /// </summary>
    private sealed class TestableProfile : DashboardBotProfile
    {
        public Task LoadForTestAsync() => LoadAsync();
    }
}
