using System.Globalization;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.Shared.Components;
using BotFarm.TestKit;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;

namespace BotFarm.Shared.UnitTests.Components;

/// <summary>
/// Opens <see cref="BotProfileDialog"/> in a dialog provider and saves texts and behaviour settings and changes the
/// photo through a substitute profile service.
/// </summary>
[TestFixture]
public class BotProfileDialogTests : AdminUiTestFixture
{
    private const string TestBotName = "TestBot";
    private const string NameInput = ".profile-field-name input";
    private const string ShortDescriptionInput = ".profile-field-short-description textarea";
    private const string DescriptionInput = ".profile-field-description textarea";
    private const string GroupsBox = ".profile-setting-groups input";
    private const string PrivacyBox = ".profile-setting-privacy input";
    private const string InlineBox = ".profile-setting-inline input";

    private static readonly BotProfileView Profile = new(
        TestBotName,
        987654321,
        "my_test_bot",
        new BotProfileLanguage(string.Empty),
        new BotProfileText("My bot", false),
        new BotProfileText("Short text", false),
        new BotProfileText("Long text of the bot", false),
        new BotProfileSettings(CanJoinGroups: true, CanReadAllGroupMessages: false, SupportsInlineQueries: false));

    private static readonly BotProfileLanguage DefaultEntry = new(string.Empty);

    /// <summary>
    /// The Ukrainian entry: its own name and description, and a short description that falls back.
    /// </summary>
    private static readonly BotProfileView UkrainianProfile = Profile with
    {
        Language = new BotProfileLanguage("uk"),
        Name = new BotProfileText("Ukrainian name", false),
        ShortDescription = new BotProfileText("Short text", true),
        Description = new BotProfileText("Ukrainian long text", false)
    };

    private const string FormatsMessage = "The file was not accepted. Choose a JPEG or PNG image of up to 10 MB.";
    private const string RemovalQuestion = "Remove the profile photo of TestBot? The dashboard cannot bring it back.";

    private static readonly byte[] JpegFile = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46];
    private static readonly byte[] PngFile = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01, 0x02];
    private static readonly BotProfilePhoto Photo = new([0xFF, 0xD8, 0xFF, 0xDB, 0x01, 0x02, 0x03]);
    private static readonly BotProfilePhoto NewPhoto = new([0xFF, 0xD8, 0xFF, 0xDB, 0x0A, 0x0B, 0x0C, 0x0D]);
    private static readonly BotProfilePhotoResult PhotoSaved =
        new BotProfilePhotoResult.Completed(new BotProfileFieldOutcome(BotProfileField.Photo, true, null));

    private BunitContext _context = default!;
    private IRenderedComponent<MudPopoverProvider> _popover = default!;
    private BunitAuthorizationContext _authorization = default!;
    private IBotProfileService _profileService = default!;
    private Task<bool> _shown = default!;

    /// <summary>
    /// The changes passed to <see cref="IBotProfileService.SaveTextsAsync"/> so far, in order.
    /// </summary>
    private List<BotProfileTextChange> SavedChanges => _profileService.ReceivedCalls()
        .Where(call => call.GetMethodInfo().Name == nameof(IBotProfileService.SaveTextsAsync))
        .Select(call => (BotProfileTextChange)call.GetArguments()[1]!)
        .ToList();

    /// <summary>
    /// The changes passed to <see cref="IBotProfileService.SaveSettingsAsync"/> so far, in order.
    /// </summary>
    private List<BotProfileSettingsChange> SavedSettings => _profileService.ReceivedCalls()
        .Where(call => call.GetMethodInfo().Name == nameof(IBotProfileService.SaveSettingsAsync))
        .Select(call => (BotProfileSettingsChange)call.GetArguments()[1]!)
        .ToList();

    private IEnumerable<string?> Snackbars =>
        _context.Services.GetRequiredService<ISnackbar>().ShownSnackbars.Select(snackbar => snackbar.Message);

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();
        _authorization = _context.AddAuthorization();
        _authorization.SetAuthorized("admin");
        _profileService = Substitute.For<IBotProfileService>();
        _context.Services.AddSingleton(_profileService);
        _profileService.GetLanguages(TestBotName).Returns([DefaultEntry]);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public async Task Fields_StartWithTheLoadedTextsAndTheirCountsAgainstTheLimits()
    {
        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Markup, Does.Contain("Profile of TestBot"));
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("My bot"));
            Assert.That(provider.Find(ShortDescriptionInput).TextContent, Is.EqualTo("Short text"));
            Assert.That(provider.Find(DescriptionInput).TextContent, Is.EqualTo("Long text of the bot"));
            Assert.That(Counter(provider, "name"), Is.EqualTo("6 / 64"));
            Assert.That(Counter(provider, "short-description"), Is.EqualTo("10 / 120"));
            Assert.That(Counter(provider, "description"), Is.EqualTo("20 / 512"));
            Assert.That(provider.FindAll(".profile-counter--over"), Is.Empty);
        }
    }

    [Test]
    public async Task Fields_SayWhereUsersSeeEachText()
    {
        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                provider.Find(".profile-field-name").TextContent,
                Does.Contain("Shown in the chat list and at the top of the chat."));
            Assert.That(
                provider.Find(".profile-field-short-description").TextContent,
                Does.Contain("Shown on the bot's profile page and in shared links."));
            Assert.That(
                provider.Find(".profile-field-description").TextContent,
                Does.Contain("Shown in an empty chat, before the user starts the bot."));
        }
    }

    [Test]
    public async Task NothingChanged_SaveIsDisabled()
    {
        var provider = await OpenAsync();

        Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.True);
    }

    [Test]
    public async Task OnlyWhiteSpaceAroundATextChanged_SaveIsDisabled()
    {
        var provider = await OpenAsync();

        await TypeAsync(provider, NameInput, "  My bot ");

        Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.True);
    }

    [Test]
    public async Task ChangedText_EnablesSave()
    {
        var provider = await OpenAsync();

        await TypeAsync(provider, ShortDescriptionInput, "Another short text");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.False);
            Assert.That(Counter(provider, "short-description"), Is.EqualTo("18 / 120"));
        }
    }

    [TestCase(NameInput, "name", BotProfileRules.MaxNameLength)]
    [TestCase(ShortDescriptionInput, "short-description", BotProfileRules.MaxShortDescriptionLength)]
    [TestCase(DescriptionInput, "description", BotProfileRules.MaxDescriptionLength)]
    public async Task TextOverItsLimit_ShowsTheCountAndDisablesSave(string input, string field, int limit)
    {
        var provider = await OpenAsync();

        await TypeAsync(provider, input, new string('x', limit + 1));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Counter(provider, field), Is.EqualTo($"{limit + 1} / {limit}"));
            Assert.That(provider.Find($".profile-field-{field} .profile-counter").ClassList, Does.Contain("profile-counter--over"));
            Assert.That(
                provider.Find($".profile-field-{field}").TextContent,
                Does.Contain($"Too long: at most {limit} characters."));
            Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.True);
        }
    }

    [TestCase(NameInput, "name", BotProfileRules.MaxNameLength)]
    [TestCase(ShortDescriptionInput, "short-description", BotProfileRules.MaxShortDescriptionLength)]
    [TestCase(DescriptionInput, "description", BotProfileRules.MaxDescriptionLength)]
    public async Task TextAtItsLimitWithWhiteSpaceAroundIt_CountsWithoutTheWhiteSpaceAndCanBeSaved(
        string input,
        string field,
        int limit)
    {
        var provider = await OpenAsync();

        await TypeAsync(provider, input, "  " + new string('x', limit) + " ");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Counter(provider, field), Is.EqualTo($"{limit} / {limit}"));
            Assert.That(provider.FindAll(".profile-counter--over"), Is.Empty);
            Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.False);
        }
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task EmptyDefaultName_DisablesSaveAndSaysTheNameCannotBeEmpty(string name)
    {
        var provider = await OpenAsync();

        await TypeAsync(provider, ShortDescriptionInput, "Another short text");
        await TypeAsync(provider, NameInput, name);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find(".profile-field-name").TextContent, Does.Contain("The name cannot be empty."));
        }
    }

    [Test]
    public async Task ClearedDescriptions_CanBeSaved()
    {
        GivenSave(Saved(BotProfileField.ShortDescription), Saved(BotProfileField.Description));
        var provider = await OpenAsync();

        await TypeAsync(provider, ShortDescriptionInput, string.Empty);
        await TypeAsync(provider, DescriptionInput, string.Empty);
        await ClickAsync(provider, "Save");

        var change = SavedChanges.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(change.Name, Is.Null);
            Assert.That(change.ShortDescription, Is.Empty);
            Assert.That(change.Description, Is.Empty);
        }
    }

    [Test]
    public async Task Save_SubmitsOnlyTheChangedTextsForTheEntryWithTheAdministratorsName()
    {
        _authorization.SetAuthorized("alice");
        GivenSave(Saved(BotProfileField.Description));
        var provider = await OpenAsync();

        await TypeAsync(provider, DescriptionInput, "A new long text");
        await ClickAsync(provider, "Save");

        Assert.That(SavedChanges, Is.EqualTo(new[]
        {
            new BotProfileTextChange
            {
                LanguageCode = string.Empty,
                Name = null,
                ShortDescription = null,
                Description = "A new long text",
                ChangedBy = "alice"
            }
        }));
        await _profileService.Received(1)
            .SaveTextsAsync(TestBotName, Arg.Any<BotProfileTextChange>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Save_WithEveryTextChanged_SubmitsAllThree()
    {
        GivenSave(Saved(BotProfileField.Name), Saved(BotProfileField.ShortDescription), Saved(BotProfileField.Description));
        var provider = await OpenAsync();

        await TypeAsync(provider, NameInput, "Renamed bot");
        await TypeAsync(provider, ShortDescriptionInput, "Another short text");
        await TypeAsync(provider, DescriptionInput, "A new long text");
        await ClickAsync(provider, "Save");

        var change = SavedChanges.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(change.Name, Is.EqualTo("Renamed bot"));
            Assert.That(change.ShortDescription, Is.EqualTo("Another short text"));
            Assert.That(change.Description, Is.EqualTo("A new long text"));
        }
    }

    [Test]
    public async Task FullySavedChange_ClosesTheDialogAndASnackbarNamesTheSavedTexts()
    {
        GivenSave(Saved(BotProfileField.Name), Saved(BotProfileField.Description));
        var provider = await OpenAsync();

        await TypeAsync(provider, NameInput, "Renamed bot");
        await TypeAsync(provider, DescriptionInput, "A new long text");
        await ClickAsync(provider, "Save");
        var saved = await _shown;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved, Is.True);
            Assert.That(provider.FindAll(".profile-field"), Is.Empty);
            Assert.That(Snackbars, Is.EqualTo(new[] { "Profile of TestBot saved: Name, Description." }));
        }
    }

    [Test]
    public async Task PartlyRefusedSave_StaysOpenKeepsTheRefusedInputAndNamesSavedAndRefusedTexts()
    {
        GivenSave(
            Profile with { ShortDescription = new BotProfileText("Short text as Telegram has it", false) },
            Refused(BotProfileField.Name, new BotProfileFailure(BotProfileFailureKind.RateLimited, 429, TimeSpan.FromMinutes(125))),
            Saved(BotProfileField.ShortDescription));
        var provider = await OpenAsync();

        await TypeAsync(provider, NameInput, "Renamed bot");
        await TypeAsync(provider, ShortDescriptionInput, "Another short text");
        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("Renamed bot"));
            Assert.That(
                provider.Find(".profile-field-name").TextContent,
                Does.Contain("Not saved. Changed too often. Try again in 2 h 5 min."));
            Assert.That(provider.FindAll(".profile-field-name .profile-field-saved"), Is.Empty);
            Assert.That(provider.Find(ShortDescriptionInput).TextContent, Is.EqualTo("Short text as Telegram has it"));
            Assert.That(provider.Find(".profile-field-short-description .profile-field-saved").TextContent, Is.EqualTo("Saved."));
            Assert.That(provider.FindAll(".profile-field-description .profile-field-saved"), Is.Empty);
            Assert.That(provider.Find(".profile-result-saved").TextContent, Is.EqualTo("Saved: Short description."));
            Assert.That(provider.Find(".profile-result-not-saved").TextContent, Is.EqualTo("Not saved: Name."));
            Assert.That(Snackbars, Is.Empty);
        }
    }

    [Test]
    public async Task PartlyRefusedSave_SavingAgainSubmitsOnlyTheTextThatIsStillChanged()
    {
        GivenSave(
            Refused(BotProfileField.Name, new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null)),
            Saved(BotProfileField.ShortDescription));
        var provider = await OpenAsync();
        await TypeAsync(provider, NameInput, "Renamed bot");
        await TypeAsync(provider, ShortDescriptionInput, "Another short text");
        await ClickAsync(provider, "Save");

        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SavedChanges, Has.Count.EqualTo(2));
            Assert.That(SavedChanges[1].Name, Is.EqualTo("Renamed bot"));
            Assert.That(SavedChanges[1].ShortDescription, Is.Null);
            Assert.That(SavedChanges[1].Description, Is.Null);
        }
    }

    [Test]
    public async Task RefusedSave_StaysOpenWithTheReasonAndTheErrorCodeAndNamesNoSavedText()
    {
        GivenSave(Refused(BotProfileField.Description, new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null)));
        var provider = await OpenAsync();

        await TypeAsync(provider, DescriptionInput, "A new long text");
        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
            Assert.That(provider.Find(DescriptionInput).TextContent, Is.EqualTo("A new long text"));
            Assert.That(
                provider.Find(".profile-field-description").TextContent,
                Does.Contain("Not saved. Refused by Telegram (error 400)."));
            Assert.That(provider.FindAll(".profile-result-saved, .profile-field-saved"), Is.Empty);
            Assert.That(provider.Find(".profile-result-not-saved").TextContent, Is.EqualTo("Not saved: Description."));
            Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.False);
        }
    }

    [TestCase(BotProfileFailureKind.Unreachable)]
    [TestCase(BotProfileFailureKind.TimedOut)]
    public async Task UnsentText_SaysTelegramCouldNotBeReached(BotProfileFailureKind kind)
    {
        GivenSave(Refused(BotProfileField.Name, new BotProfileFailure(kind, null, null)));
        var provider = await OpenAsync();

        await TypeAsync(provider, NameInput, "Renamed bot");
        await ClickAsync(provider, "Save");

        Assert.That(
            provider.Find(".profile-field-name").TextContent,
            Does.Contain("Not saved. Telegram could not be reached."));
    }

    [Test]
    public async Task PartlyRefusedSave_WhenTheProfileCouldNotBeReadAfterwards_KeepsTheSavedInput()
    {
        _profileService.SaveTextsAsync(TestBotName, Arg.Any<BotProfileTextChange>(), Arg.Any<CancellationToken>())
            .Returns(new BotProfileSaveResult.Completed(
                [
                    Saved(BotProfileField.Name),
                    Refused(BotProfileField.Description, new BotProfileFailure(BotProfileFailureKind.Unreachable, null, null))
                ],
                new BotProfileLoadResult.Unavailable(123456, new BotProfileFailure(BotProfileFailureKind.Unreachable, null, null))));
        var provider = await OpenAsync();

        await TypeAsync(provider, NameInput, " Renamed bot ");
        await TypeAsync(provider, DescriptionInput, "A new long text");
        await ClickAsync(provider, "Save");
        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("Renamed bot"));
            Assert.That(provider.Find(DescriptionInput).TextContent, Is.EqualTo("A new long text"));
            Assert.That(SavedChanges[1].Name, Is.Null);
            Assert.That(SavedChanges[1].Description, Is.EqualTo("A new long text"));
        }
    }

    [Test]
    public async Task EditingARefusedText_RemovesItsReason()
    {
        GivenSave(Refused(BotProfileField.Name, new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null)));
        var provider = await OpenAsync();
        await TypeAsync(provider, NameInput, "Renamed bot");
        await ClickAsync(provider, "Save");

        await TypeAsync(provider, NameInput, "Another name");

        Assert.That(provider.Find(".profile-field-name").TextContent, Does.Not.Contain("Not saved."));
    }

    [Test]
    public async Task RejectedChange_ShowsTheProblemsAndStaysOpen()
    {
        _profileService.SaveTextsAsync(TestBotName, Arg.Any<BotProfileTextChange>(), Arg.Any<CancellationToken>())
            .Returns(new BotProfileSaveResult.Rejected(
            [
                new BotProfileProblem(BotProfileField.Name, BotProfileProblemKind.NameRequired),
                new BotProfileProblem(BotProfileField.Description, BotProfileProblemKind.TooLong),
                new BotProfileProblem(null, BotProfileProblemKind.UnknownLanguage)
            ]));
        var provider = await OpenAsync();

        await TypeAsync(provider, NameInput, "Renamed bot");
        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                provider.FindAll(".profile-problem").Select(problem => problem.TextContent.Trim()),
                Is.EqualTo(new[]
                {
                    "The name cannot be empty.",
                    "Description: Too long: at most 512 characters.",
                    "The bot has no such language."
                }));
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("Renamed bot"));
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
        }
    }

    [Test]
    public async Task BotThatIsNoLongerConfigured_SaysSoAndStaysOpen()
    {
        _profileService.SaveTextsAsync(TestBotName, Arg.Any<BotProfileTextChange>(), Arg.Any<CancellationToken>())
            .Returns(new BotProfileSaveResult.NotConfigured());
        var provider = await OpenAsync();

        await TypeAsync(provider, NameInput, "Renamed bot");
        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".profile-problems").TextContent, Does.Contain("This bot is not configured."));
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
        }
    }

    [Test]
    public async Task SaveThatThrows_ShowsTheErrorWithoutTheExceptionTextLogsItAndCanBeRetried()
    {
        var failure = new InvalidOperationException("Simulated secret failure text.");
        _profileService.SaveTextsAsync(TestBotName, Arg.Any<BotProfileTextChange>(), Arg.Any<CancellationToken>())
            .Returns<BotProfileSaveResult>(
                _ => throw failure,
                _ => new BotProfileSaveResult.Completed([Saved(BotProfileField.Name)], new BotProfileLoadResult.Loaded(Profile)));
        var logger = Substitute.For<ILogger<BotProfileDialog>>();
        _context.Services.AddSingleton(logger);
        var provider = await OpenAsync();

        await TypeAsync(provider, NameInput, "Renamed bot");
        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".profile-problems").TextContent.Trim(), Is.EqualTo("The profile could not be saved."));
            Assert.That(provider.Markup, Does.Not.Contain("Simulated secret failure text."));
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("Renamed bot"));
            Assert.That(
                logger.LoggedEntries().Select(entry => (entry.Level, entry.Exception)),
                Is.EqualTo(new[] { (LogLevel.Error, (Exception?)failure) }));
        }

        await ClickAsync(provider, "Save");

        Assert.That(await _shown, Is.True);
    }

    [Test]
    public async Task Cancel_WithoutChanges_ClosesWithoutAsking()
    {
        var provider = await OpenAsync();

        await ClickAsync(provider, "Cancel");
        var saved = await _shown;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved, Is.False);
            Assert.That(provider.FindAll(".mud-dialog"), Is.Empty);
        }
    }

    [Test]
    public async Task Cancel_WithUnsavedChanges_AsksFirstAndKeepsTheDialogAndTheInputWhenDeclined()
    {
        var provider = await OpenAsync();
        await TypeAsync(provider, NameInput, "Renamed bot");

        var cancel = ClickAsync(provider, "Cancel");
        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Markup, Does.Contain("Discard the changes you have not saved?")));
        await ClickAsync(provider, "Keep editing");
        await cancel;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("Renamed bot"));
            Assert.That(provider.Markup, Does.Not.Contain("Discard the changes you have not saved?"));
            Assert.That(SavedChanges, Is.Empty);
        }
    }

    [Test]
    public async Task Cancel_WithUnsavedChanges_ClosesWithoutSavingWhenDiscardIsConfirmed()
    {
        var provider = await OpenAsync();
        await TypeAsync(provider, NameInput, "Renamed bot");

        var cancel = ClickAsync(provider, "Cancel");
        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Markup, Does.Contain("Discard the changes you have not saved?")));
        await ClickAsync(provider, "Discard");
        await cancel;
        var saved = await _shown;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved, Is.False);
            Assert.That(provider.FindAll(".mud-dialog"), Is.Empty);
            Assert.That(SavedChanges, Is.Empty);
        }
    }

    [Test]
    public async Task Cancel_AfterAPartlyRefusedSave_AsksAboutTheRefusedText()
    {
        GivenSave(
            Refused(BotProfileField.Name, new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null)),
            Saved(BotProfileField.Description));
        var provider = await OpenAsync();
        await TypeAsync(provider, NameInput, "Renamed bot");
        await TypeAsync(provider, DescriptionInput, "A new long text");
        await ClickAsync(provider, "Save");

        var cancel = ClickAsync(provider, "Cancel");

        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Markup, Does.Contain("Discard the changes you have not saved?")));
        await ClickAsync(provider, "Discard");
        await cancel;
        Assert.That(await _shown, Is.False);
    }

    [Test]
    public async Task Title_ShowsTheDialogTitleAndOneCloseButton()
    {
        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".mud-dialog-title .mud-typography-h6").TextContent.Trim(), Is.EqualTo("Profile of TestBot"));
            Assert.That(provider.FindAll(".mud-dialog-title button"), Has.Count.EqualTo(1));
            Assert.That(CloseButton(provider).GetAttribute("aria-label"), Is.EqualTo("Close"));
        }
    }

    [Test]
    public async Task CloseButton_WithoutChanges_ClosesWithoutAsking()
    {
        var provider = await OpenAsync();

        await CloseButton(provider).ClickAsync(new MouseEventArgs());
        var saved = await _shown;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved, Is.False);
            Assert.That(provider.FindAll(".mud-dialog"), Is.Empty);
        }
    }

    [Test]
    public async Task CloseButton_WithUnsavedChanges_AsksFirstAndKeepsTheDialogAndTheInputWhenDeclined()
    {
        var provider = await OpenAsync();
        await TypeAsync(provider, NameInput, "Renamed bot");

        var close = CloseButton(provider).ClickAsync(new MouseEventArgs());
        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Markup, Does.Contain("Discard the changes you have not saved?")));
        await ClickAsync(provider, "Keep editing");
        await close;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("Renamed bot"));
            Assert.That(provider.Markup, Does.Not.Contain("Discard the changes you have not saved?"));
        }
    }

    [Test]
    public async Task CloseButton_WithUnsavedChanges_ClosesWithoutSavingWhenDiscardIsConfirmed()
    {
        var provider = await OpenAsync();
        await TypeAsync(provider, NameInput, "Renamed bot");

        var close = CloseButton(provider).ClickAsync(new MouseEventArgs());
        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Markup, Does.Contain("Discard the changes you have not saved?")));
        await ClickAsync(provider, "Discard");
        await close;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _shown, Is.False);
            Assert.That(SavedChanges, Is.Empty);
        }
    }

    [Test]
    public async Task BotWithOnlyTheDefaultEntry_ShowsNoLanguageMenu()
    {
        var provider = await OpenAsync();

        Assert.That(provider.FindAll(".profile-language"), Is.Empty);
    }

    [Test]
    public async Task OpenedForALanguage_SelectsThatEntryAndShowsItsOwnTexts()
    {
        GivenLanguages();

        var provider = await OpenAsync(UkrainianProfile);
        await LanguageButton(provider).ClickAsync(new MouseEventArgs());

        _popover.WaitForNUnitAssertion(() =>
        {
            var items = _popover.FindAll(".mud-menu-item");
            using (Assert.EnterMultipleScope())
            {
                Assert.That(items.Select(item => item.TextContent.Trim()), Is.EqualTo(new[]
                {
                    "Default", NameOf("en"), NameOf("ru"), NameOf("uk")
                }));
                Assert.That(
                    items.Where(item => item.GetAttribute("aria-current") == "true").Select(item => item.TextContent.Trim()),
                    Is.EqualTo(new[] { NameOf("uk") }));
            }
        });
        using (Assert.EnterMultipleScope())
        {
            Assert.That(LanguageButton(provider).TextContent.Trim(), Is.EqualTo(NameOf("uk")));
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("Ukrainian name"));
            Assert.That(provider.Find(DescriptionInput).TextContent, Is.EqualTo("Ukrainian long text"));
            Assert.That(_profileService.ReceivedCalls().Select(call => call.GetMethodInfo().Name),
                Has.None.EqualTo(nameof(IBotProfileService.LoadAsync)));
        }
    }

    [Test]
    public async Task FallbackField_IsEmptyWithTheDefaultTextAsPlaceholderAndOwnFieldsHaveNone()
    {
        GivenLanguages();

        var provider = await OpenAsync(UkrainianProfile);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(ShortDescriptionInput).TextContent, Is.Empty);
            Assert.That(provider.Find(ShortDescriptionInput).GetAttribute("placeholder"), Is.EqualTo("Short text"));
            Assert.That(Counter(provider, "short-description"), Is.EqualTo("0 / 120"));
            Assert.That(
                provider.Find(".profile-field-short-description .profile-field-fallback").TextContent,
                Is.EqualTo("Uses the default text"));
            Assert.That(provider.Find(NameInput).GetAttribute("placeholder"), Is.Null.Or.Empty);
            Assert.That(provider.Find(DescriptionInput).GetAttribute("placeholder"), Is.Null.Or.Empty);
            Assert.That(provider.FindAll(".profile-field-fallback"), Has.Count.EqualTo(1));
            Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.True);
        }
    }

    [Test]
    public async Task DefaultEntry_HasNoPlaceholdersAndMarksNoFieldAsUsingTheDefaultText()
    {
        GivenLanguages();

        var provider = await OpenAsync(Profile with { Description = new BotProfileText(string.Empty, false) });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.FindAll(".profile-field-fallback"), Is.Empty);
            Assert.That(provider.Find(DescriptionInput).GetAttribute("placeholder"), Is.Null.Or.Empty);
        }
    }

    [Test]
    public async Task UnchangedFallbackField_IsNotSubmittedAndTheChangeCarriesTheLanguageCode()
    {
        _authorization.SetAuthorized("alice");
        GivenLanguages();
        GivenSave(UkrainianProfile, Saved(BotProfileField.Description));
        var provider = await OpenAsync(UkrainianProfile);

        await TypeAsync(provider, DescriptionInput, "Another Ukrainian text");
        await ClickAsync(provider, "Save");

        Assert.That(SavedChanges, Is.EqualTo(new[]
        {
            new BotProfileTextChange
            {
                LanguageCode = "uk",
                Name = null,
                ShortDescription = null,
                Description = "Another Ukrainian text",
                ChangedBy = "alice"
            }
        }));
    }

    [Test]
    public async Task TextTypedIntoAFallbackField_IsSubmitted()
    {
        GivenLanguages();
        GivenSave(UkrainianProfile, Saved(BotProfileField.ShortDescription));
        var provider = await OpenAsync(UkrainianProfile);

        await TypeAsync(provider, ShortDescriptionInput, "Ukrainian short text");
        var marks = provider.FindAll(".profile-field-fallback").Count;
        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(marks, Is.Zero);
            Assert.That(SavedChanges.Single().ShortDescription, Is.EqualTo("Ukrainian short text"));
            Assert.That(SavedChanges.Single().Name, Is.Null);
        }
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task LanguageEntry_CanBeSavedWithAnEmptyName(string name)
    {
        GivenLanguages();
        GivenSave(UkrainianProfile with { Name = new BotProfileText("My bot", true) }, Saved(BotProfileField.Name));
        var provider = await OpenAsync(UkrainianProfile);

        await TypeAsync(provider, NameInput, name);
        var canSave = !SaveButton(provider).HasAttribute("disabled");
        var nameField = provider.Find(".profile-field-name").TextContent;
        await ClickAsync(provider, "Save");

        var change = SavedChanges.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(canSave, Is.True, "Save is disabled.");
            Assert.That(nameField, Does.Not.Contain("The name cannot be empty."));
            Assert.That(change.LanguageCode, Is.EqualTo("uk"));
            Assert.That(BotProfileRules.Normalize(change.Name!), Is.Empty);
            Assert.That(change.ShortDescription, Is.Null);
            Assert.That(change.Description, Is.Null);
            Assert.That(await _shown, Is.True);
        }
    }

    [Test]
    public async Task SavedLanguageTextThatNowFallsBack_ShowsAnEmptyInputWithTheDefaultTextAsPlaceholder()
    {
        GivenLanguages();
        GivenSave(
            UkrainianProfile with { Name = new BotProfileText("My bot", true) },
            Saved(BotProfileField.Name),
            Refused(BotProfileField.Description, new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null)));
        var provider = await OpenAsync(UkrainianProfile);

        await TypeAsync(provider, NameInput, "My bot");
        await TypeAsync(provider, DescriptionInput, "Another Ukrainian text");
        await ClickAsync(provider, "Save");
        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.Null.Or.Empty);
            Assert.That(provider.Find(NameInput).GetAttribute("placeholder"), Is.EqualTo("My bot"));
            Assert.That(provider.Find(DescriptionInput).TextContent, Is.EqualTo("Another Ukrainian text"));
            Assert.That(SavedChanges, Has.Count.EqualTo(2));
            Assert.That(SavedChanges[1].Name, Is.Null);
            Assert.That(SavedChanges[1].Description, Is.EqualTo("Another Ukrainian text"));
        }
    }

    [Test]
    public async Task SwitchingEntry_WithoutChanges_LoadsTheChosenEntryWithoutAsking()
    {
        GivenLanguages();
        GivenLoad("uk", new BotProfileLoadResult.Loaded(UkrainianProfile));
        var provider = await OpenAsync();

        await ChooseLanguage(provider, NameOf("uk"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LoadedLanguageCodes, Is.EqualTo(new[] { "uk" }));
            Assert.That(provider.Markup, Does.Not.Contain("Unsaved changes"));
            Assert.That(LanguageButton(provider).TextContent.Trim(), Is.EqualTo(NameOf("uk")));
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("Ukrainian name"));
            Assert.That(provider.Find(ShortDescriptionInput).TextContent, Is.Empty);
            Assert.That(provider.Find(ShortDescriptionInput).GetAttribute("placeholder"), Is.EqualTo("Short text"));
            Assert.That(provider.Find(DescriptionInput).TextContent, Is.EqualTo("Ukrainian long text"));
            Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.True);
        }
    }

    [Test]
    public async Task SwitchingEntry_ThenSaving_SubmitsTheChangeForTheChosenEntry()
    {
        GivenLanguages();
        GivenLoad("uk", new BotProfileLoadResult.Loaded(UkrainianProfile));
        GivenSave(UkrainianProfile, Saved(BotProfileField.Name));
        var provider = await OpenAsync();
        await ChooseLanguage(provider, NameOf("uk"));

        await TypeAsync(provider, NameInput, "Another Ukrainian name");
        await ClickAsync(provider, "Save");

        var change = SavedChanges.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(change.LanguageCode, Is.EqualTo("uk"));
            Assert.That(change.Name, Is.EqualTo("Another Ukrainian name"));
            Assert.That(change.ShortDescription, Is.Null);
            Assert.That(change.Description, Is.Null);
        }
    }

    [Test]
    public async Task SwitchingEntry_WithUnsavedChanges_AsksFirstAndKeepsTheEntryAndTheInputWhenDeclined()
    {
        GivenLanguages();
        GivenLoad("uk", new BotProfileLoadResult.Loaded(UkrainianProfile));
        var provider = await OpenAsync();
        await TypeAsync(provider, NameInput, "Renamed bot");

        var choice = ChooseLanguage(provider, NameOf("uk"));
        provider.WaitForNUnitAssertion(() => Assert.That(
            provider.Markup,
            Does.Contain("Discard the changes you have not saved and switch the language?")));
        await ClickAsync(provider, "Keep editing");
        await choice;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LoadedLanguageCodes, Is.Empty);
            Assert.That(LanguageButton(provider).TextContent.Trim(), Is.EqualTo("Default"));
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("Renamed bot"));
            Assert.That(provider.Markup, Does.Not.Contain("switch the language?"));
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
        }
    }

    [Test]
    public async Task SwitchingEntry_WithUnsavedChanges_LoadsTheChosenEntryWhenDiscardIsConfirmed()
    {
        GivenLanguages();
        GivenLoad("uk", new BotProfileLoadResult.Loaded(UkrainianProfile));
        var provider = await OpenAsync();
        await TypeAsync(provider, NameInput, "Renamed bot");

        var choice = ChooseLanguage(provider, NameOf("uk"));
        provider.WaitForNUnitAssertion(() => Assert.That(
            provider.Markup,
            Does.Contain("Discard the changes you have not saved and switch the language?")));
        await ClickAsync(provider, "Discard");
        await choice;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LoadedLanguageCodes, Is.EqualTo(new[] { "uk" }));
            Assert.That(LanguageButton(provider).TextContent.Trim(), Is.EqualTo(NameOf("uk")));
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("Ukrainian name"));
            Assert.That(SavedChanges, Is.Empty);
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
        }
    }

    [Test]
    public async Task SwitchingEntry_ThatCannotBeLoaded_KeepsTheEntryAndSaysWhy()
    {
        GivenLanguages();
        GivenLoad("uk", new BotProfileLoadResult.Unavailable(
            123456,
            new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 401, null)));
        var provider = await OpenAsync();

        await ChooseLanguage(provider, NameOf("uk"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                provider.Find(".profile-problems").TextContent.Trim(),
                Is.EqualTo("The profile could not be loaded. Refused by Telegram (error 401)."));
            Assert.That(LanguageButton(provider).TextContent.Trim(), Is.EqualTo("Default"));
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("My bot"));
            Assert.That(provider.Find(NameInput).HasAttribute("disabled"), Is.False);
        }
    }

    [Test]
    public async Task SwitchingEntry_WhenTheLoadThrows_KeepsTheEntryShowsNoExceptionTextAndLogsIt()
    {
        var failure = new InvalidOperationException("Simulated secret failure text.");
        GivenLanguages();
        _profileService.LoadAsync(TestBotName, "uk", Arg.Any<CancellationToken>())
            .Returns<BotProfileLoadResult>(_ => throw failure);
        var logger = Substitute.For<ILogger<BotProfileDialog>>();
        _context.Services.AddSingleton(logger);
        var provider = await OpenAsync();

        await ChooseLanguage(provider, NameOf("uk"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".profile-problems").TextContent.Trim(), Is.EqualTo("The profile could not be loaded."));
            Assert.That(provider.Markup, Does.Not.Contain("Simulated secret failure text."));
            Assert.That(LanguageButton(provider).TextContent.Trim(), Is.EqualTo("Default"));
            Assert.That(
                logger.LoggedEntries().Select(entry => (entry.Level, entry.Exception)),
                Is.EqualTo(new[] { (LogLevel.Error, (Exception?)failure) }));
        }
    }

    [Test]
    public async Task WhileAnEntryIsLoading_TheInputsAndActionsAreDisabled()
    {
        GivenLanguages();
        var pending = new TaskCompletionSource<BotProfileLoadResult>();
        _profileService.LoadAsync(TestBotName, "uk", Arg.Any<CancellationToken>()).Returns(_ => pending.Task);
        var provider = await OpenAsync();

        var choice = ChooseLanguage(provider, NameOf("uk"));
        provider.WaitForNUnitAssertion(() =>
        {
            Assert.That(provider.Find(NameInput).HasAttribute("disabled"), Is.True);
            Assert.That(DisabledBoxes(provider), Is.EqualTo(new[] { true, true, true }));
            Assert.That(LanguageButton(provider).HasAttribute("disabled"), Is.True);
            Assert.That(CloseButton(provider).HasAttribute("disabled"), Is.True);
            Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.True);
        });
        pending.SetResult(new BotProfileLoadResult.Loaded(UkrainianProfile));
        await choice;

        Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("Ukrainian name"));
    }

    [Test]
    public async Task BotWithAPhoto_ShowsItAndOffersToRemoveIt()
    {
        GivenPhotos(Photo);

        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".profile-photo-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(Photo)));
            Assert.That(provider.FindAll(".profile-photo-remove"), Has.Count.EqualTo(1));
            Assert.That(PhotoLoads, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task BotWithoutAPhoto_ShowsThePlaceholderAndDoesNotOfferToRemoveIt()
    {
        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.FindAll(".profile-photo-avatar img"), Is.Empty);
            Assert.That(provider.Find(".profile-photo-avatar").TextContent.Trim(), Is.EqualTo("M"));
            Assert.That(provider.FindAll(".profile-photo-remove"), Is.Empty);
        }
    }

    [Test]
    public async Task PhotoSection_NamesTheAcceptedFormatsAndSizeAndAcceptsJpegAndPngFiles()
    {
        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".profile-photo-formats").TextContent.Trim(), Is.EqualTo("JPEG or PNG, up to 10 MB."));
            Assert.That(provider.Find("input[type=file]").GetAttribute("accept"), Is.EqualTo("image/jpeg,image/png"));
            Assert.That(UploadButton(provider).HasAttribute("disabled"), Is.True);
            Assert.That(provider.FindAll(".profile-photo-file, .profile-photo-error"), Is.Empty);
        }
    }

    [TestCase("notes.pdf", "application/pdf")]
    [TestCase("animation.gif", "image/gif")]
    [TestCase("picture.webp", "image/webp")]
    [TestCase("unknown.jpg", "")]
    public async Task FileOfAnotherContentType_ShowsTheFormatsAndSizeMessageAndCallsNoService(string name, string contentType)
    {
        var provider = await OpenAsync();

        Choose(provider, JpegFile, name, contentType);
        await UploadButton(provider).ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".profile-photo-error").TextContent.Trim(), Is.EqualTo(FormatsMessage));
            Assert.That(provider.FindAll(".profile-photo-file"), Is.Empty);
            Assert.That(UploadButton(provider).HasAttribute("disabled"), Is.True);
            Assert.That(PhotoChanges, Is.Empty);
        }
    }

    [Test]
    public async Task FileOver10Mb_ShowsTheFormatsAndSizeMessageAndCallsNoService()
    {
        var provider = await OpenAsync();

        Choose(provider, new byte[BotProfileRules.MaxPhotoBytes + 1], "huge.jpg", "image/jpeg");
        await UploadButton(provider).ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".profile-photo-error").TextContent.Trim(), Is.EqualTo(FormatsMessage));
            Assert.That(provider.FindAll(".profile-photo-file"), Is.Empty);
            Assert.That(UploadButton(provider).HasAttribute("disabled"), Is.True);
            Assert.That(PhotoChanges, Is.Empty);
        }
    }

    [Test]
    public async Task FileOfExactly10Mb_CanBeUploaded()
    {
        GivenUpload(PhotoSaved);
        var file = new byte[BotProfileRules.MaxPhotoBytes];
        var provider = await OpenAsync();

        Choose(provider, file, "large.png", "image/png");
        await UploadButton(provider).ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.FindAll(".profile-photo-error"), Is.Empty);
            Assert.That(UploadedPhotos.Single().Photo, Has.Length.EqualTo(BotProfileRules.MaxPhotoBytes));
        }
    }

    [Test]
    public async Task ChosenFile_ShowsItsNameAndSizeAndUploadsNothingUntilUploadIsPressed()
    {
        var provider = await OpenAsync();

        Choose(provider, new byte[2048], "avatar.jpg", "image/jpeg");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".profile-photo-file").TextContent.Trim(), Is.EqualTo("avatar.jpg (2 KiB)"));
            Assert.That(UploadButton(provider).HasAttribute("disabled"), Is.False);
            Assert.That(provider.FindAll(".profile-photo-error"), Is.Empty);
            Assert.That(PhotoChanges, Is.Empty);
        }
    }

    [Test]
    public async Task ChoosingAnAcceptedFileAfterARejectedOne_RemovesTheMessage()
    {
        var provider = await OpenAsync();

        Choose(provider, JpegFile, "notes.pdf", "application/pdf");
        Choose(provider, JpegFile, "avatar.jpg", "image/jpeg");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.FindAll(".profile-photo-error"), Is.Empty);
            Assert.That(provider.Find(".profile-photo-file").TextContent, Does.Contain("avatar.jpg"));
        }
    }

    [Test]
    public async Task Upload_Jpeg_SendsTheFilesBytesWithTheAdministratorsName()
    {
        GivenUpload(PhotoSaved);
        var provider = await OpenAsync();

        Choose(provider, JpegFile, "avatar.jpg", "image/jpeg");
        await UploadButton(provider).ClickAsync(new MouseEventArgs());

        var upload = UploadedPhotos.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(upload.BotName, Is.EqualTo(TestBotName));
            Assert.That(upload.Photo, Is.EqualTo(JpegFile));
            Assert.That(upload.ChangedBy, Is.EqualTo("admin"));
        }
    }

    [Test]
    public async Task Upload_Png_SendsTheFilesBytesWithTheAdministratorsName()
    {
        GivenUpload(PhotoSaved);
        _authorization.SetAuthorized("bob");
        var provider = await OpenAsync();

        Choose(provider, PngFile, "avatar.png", "image/png");
        await UploadButton(provider).ClickAsync(new MouseEventArgs());

        var upload = UploadedPhotos.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(upload.Photo, Is.EqualTo(PngFile));
            Assert.That(upload.ChangedBy, Is.EqualTo("bob"));
        }
    }

    [Test]
    public async Task AcceptedUpload_ShowsTheReloadedPhotoConfirmsAndKeepsTheDialogOpenWithoutAChosenFile()
    {
        GivenPhotos(null, NewPhoto);
        GivenUpload(PhotoSaved);
        var provider = await OpenAsync();

        Choose(provider, JpegFile, "avatar.jpg", "image/jpeg");
        await UploadButton(provider).ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".profile-photo-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(NewPhoto)));
            Assert.That(provider.FindAll(".profile-photo-remove"), Has.Count.EqualTo(1));
            Assert.That(Snackbars, Is.EqualTo(new[] { "Profile photo of TestBot uploaded." }));
            Assert.That(provider.FindAll(".profile-photo-file, .profile-photo-error"), Is.Empty);
            Assert.That(UploadButton(provider).HasAttribute("disabled"), Is.True);
            Assert.That(PhotoLoads, Is.EqualTo(2));
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
        }
    }

    [Test]
    public async Task RefusedUpload_ShowsTheFailureMessageKeepsTheCurrentPhotoAndTheChosenFile()
    {
        GivenPhotos(Photo, NewPhoto);
        GivenUpload(new BotProfilePhotoResult.Completed(new BotProfileFieldOutcome(
            BotProfileField.Photo,
            false,
            new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null))));
        var provider = await OpenAsync();

        Choose(provider, JpegFile, "avatar.jpg", "image/jpeg");
        await UploadButton(provider).ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                provider.Find(".profile-photo-error").TextContent.Trim(),
                Is.EqualTo("The photo was not uploaded. Refused by Telegram (error 400)."));
            Assert.That(provider.Find(".profile-photo-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(Photo)));
            Assert.That(provider.Find(".profile-photo-file").TextContent, Does.Contain("avatar.jpg"));
            Assert.That(UploadButton(provider).HasAttribute("disabled"), Is.False);
            Assert.That(Snackbars, Is.Empty);
            Assert.That(PhotoLoads, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task RateLimitedUpload_NamesTheWait()
    {
        GivenUpload(new BotProfilePhotoResult.Completed(new BotProfileFieldOutcome(
            BotProfileField.Photo,
            false,
            new BotProfileFailure(BotProfileFailureKind.RateLimited, 429, TimeSpan.FromMinutes(125)))));
        var provider = await OpenAsync();

        Choose(provider, JpegFile, "avatar.jpg", "image/jpeg");
        await UploadButton(provider).ClickAsync(new MouseEventArgs());

        Assert.That(
            provider.Find(".profile-photo-error").TextContent.Trim(),
            Is.EqualTo("The photo was not uploaded. Changed too often. Try again in 2 h 5 min."));
    }

    [Test]
    public async Task UploadTheServiceRejects_ShowsTheFormatsAndSizeMessage()
    {
        GivenUpload(new BotProfilePhotoResult.Rejected(BotProfilePhotoProblem.UnsupportedFormat));
        var provider = await OpenAsync();

        Choose(provider, [0x47, 0x49, 0x46, 0x38], "renamed-gif.jpg", "image/jpeg");
        await UploadButton(provider).ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".profile-photo-error").TextContent.Trim(), Is.EqualTo(FormatsMessage));
            Assert.That(Snackbars, Is.Empty);
        }
    }

    [Test]
    public async Task Upload_BotThatIsNoLongerConfigured_SaysSo()
    {
        GivenUpload(new BotProfilePhotoResult.NotConfigured());
        var provider = await OpenAsync();

        Choose(provider, JpegFile, "avatar.jpg", "image/jpeg");
        await UploadButton(provider).ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".profile-photo-error").TextContent.Trim(), Is.Not.Empty.And.Not.EqualTo(FormatsMessage));
            Assert.That(Snackbars, Is.Empty);
        }
    }

    [Test]
    public async Task UploadThatThrows_ShowsTheErrorWithoutTheExceptionTextAndLogsIt()
    {
        var failure = new InvalidOperationException("Simulated secret failure text.");
        _profileService.SetPhotoAsync(TestBotName, Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<BotProfilePhotoResult>(_ => throw failure);
        var logger = Substitute.For<ILogger<BotProfileDialog>>();
        _context.Services.AddSingleton(logger);
        var provider = await OpenAsync();

        Choose(provider, JpegFile, "avatar.jpg", "image/jpeg");
        await UploadButton(provider).ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".profile-photo-error").TextContent.Trim(), Is.EqualTo("The photo could not be changed."));
            Assert.That(provider.Markup, Does.Not.Contain("Simulated secret failure text."));
            Assert.That(UploadButton(provider).HasAttribute("disabled"), Is.False);
            Assert.That(
                logger.LoggedEntries().Select(entry => (entry.Level, entry.Exception)),
                Is.EqualTo(new[] { (LogLevel.Error, (Exception?)failure) }));
        }
    }

    [Test]
    public async Task WhileThePhotoIsUploaded_TheInputsAndActionsAreDisabled()
    {
        GivenPhotos(Photo);
        var pending = new TaskCompletionSource<BotProfilePhotoResult>();
        _profileService.SetPhotoAsync(TestBotName, Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => pending.Task);
        var provider = await OpenAsync();
        Choose(provider, JpegFile, "avatar.jpg", "image/jpeg");

        var upload = UploadButton(provider).ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(UploadButton(provider).HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find(".profile-photo-remove").HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find("input[type=file]").HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find(NameInput).HasAttribute("disabled"), Is.True);
            Assert.That(DisabledBoxes(provider), Is.EqualTo(new[] { true, true, true }));
            Assert.That(CloseButton(provider).HasAttribute("disabled"), Is.True);
        }

        pending.SetResult(PhotoSaved);
        await upload;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(NameInput).HasAttribute("disabled"), Is.False);
            Assert.That(DisabledBoxes(provider), Is.EqualTo(new[] { false, false, false }));
        }
    }

    [Test]
    public async Task Remove_AsksFirstSayingThePhotoCannotBeBroughtBackAndDoesNothingWhenDeclined()
    {
        GivenPhotos(Photo);
        var provider = await OpenAsync();

        var remove = provider.Find(".profile-photo-remove").ClickAsync(new MouseEventArgs());
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain(RemovalQuestion)));
        var changesWhileAsking = PhotoChanges.Count;
        await ClickAsync(provider, "Keep photo");
        await remove;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(changesWhileAsking, Is.Zero);
            Assert.That(PhotoChanges, Is.Empty);
            Assert.That(provider.Markup, Does.Not.Contain(RemovalQuestion));
            Assert.That(provider.Find(".profile-photo-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(Photo)));
            Assert.That(provider.FindAll(".profile-photo-remove"), Has.Count.EqualTo(1));
            Assert.That(Snackbars, Is.Empty);
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
        }
    }

    [Test]
    public async Task Remove_Confirmed_RemovesThePhotoWithTheAdministratorsNameAndShowsThePlaceholder()
    {
        GivenPhotos(Photo, null);
        _profileService.RemovePhotoAsync(TestBotName, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(PhotoSaved);
        var provider = await OpenAsync();

        var remove = provider.Find(".profile-photo-remove").ClickAsync(new MouseEventArgs());
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain(RemovalQuestion)));
        await ClickAsync(provider, "Remove");
        await remove;

        using (Assert.EnterMultipleScope())
        {
            await _profileService.Received(1).RemovePhotoAsync(TestBotName, "admin", Arg.Any<CancellationToken>());
            Assert.That(provider.FindAll(".profile-photo-avatar img"), Is.Empty);
            Assert.That(provider.Find(".profile-photo-avatar").TextContent.Trim(), Is.EqualTo("M"));
            Assert.That(provider.FindAll(".profile-photo-remove"), Is.Empty);
            Assert.That(Snackbars, Is.EqualTo(new[] { "Profile photo of TestBot removed." }));
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
        }
    }

    [Test]
    public async Task RefusedRemoval_ShowsTheFailureMessageAndKeepsThePhoto()
    {
        GivenPhotos(Photo, null);
        _profileService.RemovePhotoAsync(TestBotName, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new BotProfilePhotoResult.Completed(new BotProfileFieldOutcome(
                BotProfileField.Photo,
                false,
                new BotProfileFailure(BotProfileFailureKind.Unreachable, null, null))));
        var provider = await OpenAsync();

        var remove = provider.Find(".profile-photo-remove").ClickAsync(new MouseEventArgs());
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain(RemovalQuestion)));
        await ClickAsync(provider, "Remove");
        await remove;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                provider.Find(".profile-photo-error").TextContent.Trim(),
                Is.EqualTo("The photo was not removed. Telegram could not be reached."));
            Assert.That(provider.Find(".profile-photo-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(Photo)));
            Assert.That(provider.FindAll(".profile-photo-remove"), Has.Count.EqualTo(1));
            Assert.That(Snackbars, Is.Empty);
        }
    }

    [Test]
    public async Task SwitchingEntry_KeepsThePhotoWithoutLoadingItAgain()
    {
        GivenLanguages();
        GivenLoad("uk", new BotProfileLoadResult.Loaded(UkrainianProfile));
        GivenPhotos(Photo, NewPhoto);
        var provider = await OpenAsync();

        await ChooseLanguage(provider, NameOf("uk"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("Ukrainian name"));
            Assert.That(PhotoLoads, Is.EqualTo(1));
            Assert.That(provider.Find(".profile-photo-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(Photo)));
        }
    }

    [Test]
    public async Task KnownPhoto_IsShownWhileThePhotoIsReadAndReplacedByWhatTelegramReports()
    {
        _profileService.GetKnownPhoto(TestBotName).Returns(Photo);
        var pending = new TaskCompletionSource<BotProfilePhoto?>();
        _profileService.LoadPhotoAsync(TestBotName, Arg.Any<CancellationToken>()).Returns(_ => pending.Task);

        var provider = await OpenAsync();
        var shownWhileThePhotoIsRead = provider.Find(".profile-photo-avatar img").GetAttribute("src");
        await provider.InvokeAsync(() => pending.SetResult(NewPhoto));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(shownWhileThePhotoIsRead, Is.EqualTo(DataUrl(Photo)));
            Assert.That(provider.Find(".profile-photo-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(NewPhoto)));
        }
    }

    [Test]
    public async Task SlowPhoto_DoesNotHoldBackTheTexts()
    {
        var pending = new TaskCompletionSource<BotProfilePhoto?>();
        _profileService.LoadPhotoAsync(TestBotName, Arg.Any<CancellationToken>()).Returns(_ => pending.Task);

        var provider = await OpenAsync();
        var nameWhileThePhotoLoads = provider.Find(NameInput).GetAttribute("value");
        var nameDisabledWhileThePhotoLoads = provider.Find(NameInput).HasAttribute("disabled");
        var placeholderWhileThePhotoLoads = provider.Find(".profile-photo-avatar").TextContent.Trim();
        await provider.InvokeAsync(() => pending.SetResult(Photo));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(nameWhileThePhotoLoads, Is.EqualTo("My bot"));
            Assert.That(nameDisabledWhileThePhotoLoads, Is.False);
            Assert.That(placeholderWhileThePhotoLoads, Is.EqualTo("M"));
            Assert.That(provider.Find(".profile-photo-avatar img").GetAttribute("src"), Is.EqualTo(DataUrl(Photo)));
        }
    }

    [TestCase(true, false, false, true, true, false)]
    [TestCase(false, true, true, false, false, true)]
    [TestCase(true, true, false, true, false, false)]
    public async Task Settings_StartFromTheLoadedValuesWithPrivacyModeAsTheOppositeOfReadingAllGroupMessages(
        bool canJoinGroups,
        bool canReadAllGroupMessages,
        bool supportsInlineQueries,
        bool groupsTicked,
        bool privacyTicked,
        bool inlineTicked)
    {
        var provider = await OpenAsync(Profile with
        {
            Settings = new BotProfileSettings(canJoinGroups, canReadAllGroupMessages, supportsInlineQueries)
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(IsTicked(provider, GroupsBox), Is.EqualTo(groupsTicked));
            Assert.That(IsTicked(provider, PrivacyBox), Is.EqualTo(privacyTicked));
            Assert.That(IsTicked(provider, InlineBox), Is.EqualTo(inlineTicked));
            Assert.That(DisabledBoxes(provider), Is.EqualTo(new[] { false, false, false }));
            Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.True);
        }
    }

    [Test]
    public async Task Settings_AreNamedAndSayWhatEachDoes()
    {
        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".profile-settings-section .settings-section-title").TextContent.Trim(), Is.EqualTo("Behaviour settings"));
            Assert.That(provider.Find(".profile-setting-groups").TextContent, Does.Contain("Can be added to groups"));
            Assert.That(
                provider.Find(".profile-setting-groups .profile-setting-note").TextContent.Trim(),
                Is.EqualTo("Lets users add the bot to groups."));
            Assert.That(provider.Find(".profile-setting-privacy").TextContent, Does.Contain("Group privacy mode"));
            Assert.That(
                provider.Find(".profile-setting-privacy .profile-setting-note").TextContent.Trim(),
                Is.EqualTo(
                    "When on, the bot sees only commands, replies to it and mentions in groups. For a group the bot "
                    + "is already in, a change applies after the bot is removed and added again."));
            Assert.That(provider.Find(".profile-setting-inline").TextContent, Does.Contain("Inline mode"));
            Assert.That(
                provider.Find(".profile-setting-inline .profile-setting-note").TextContent.Trim(),
                Is.EqualTo("Lets users call the bot from any chat by typing its username."));
        }
    }

    [Test]
    public async Task Settings_SayThatBotFatherMayShowEarlierValues()
    {
        var provider = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                provider.Find(".profile-settings-note").TextContent.Trim(),
                Is.EqualTo("After a change made here, @BotFather may keep showing the earlier values for some time."));
            Assert.That(provider.FindAll(".profile-settings-note .mud-icon-root"), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task TickedSetting_EnablesSaveAndTickingItBackDisablesSave()
    {
        var provider = await OpenAsync();

        await TickAsync(provider, InlineBox, true);
        var enabledAfterTheTick = !SaveButton(provider).HasAttribute("disabled");
        await TickAsync(provider, InlineBox, false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(enabledAfterTheTick, Is.True);
            Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.True);
        }
    }

    [Test]
    public async Task ChangedSetting_WithATextOverItsLimit_CannotBeSaved()
    {
        var provider = await OpenAsync();

        await TickAsync(provider, InlineBox, true);
        await TypeAsync(provider, NameInput, new string('a', 65));

        Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.True);
    }

    [Test]
    public async Task Save_SubmitsOnlyTheChangedSettingsWithTheAdministratorsNameAndNoTexts()
    {
        _authorization.SetAuthorized("alice");
        GivenSettingsSave(Saved(BotProfileField.Settings));
        var provider = await OpenAsync();

        await TickAsync(provider, InlineBox, true);
        await TickAsync(provider, GroupsBox, false);
        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SavedSettings, Is.EqualTo(new[]
            {
                new BotProfileSettingsChange
                {
                    CanJoinGroups = false,
                    CanReadAllGroupMessages = null,
                    SupportsInlineQueries = true,
                    ChangedBy = "alice"
                }
            }));
            Assert.That(SavedChanges, Is.Empty);
        }

        await _profileService.Received(1)
            .SaveSettingsAsync(TestBotName, Arg.Any<BotProfileSettingsChange>(), Arg.Any<CancellationToken>());
    }

    [TestCase(false, false, true)]
    [TestCase(true, true, false)]
    public async Task Save_SubmitsPrivacyModeAsTheOppositeForReadingAllGroupMessages(
        bool canReadAllGroupMessages,
        bool tick,
        bool submitted)
    {
        GivenSettingsSave(Saved(BotProfileField.Settings));
        var provider = await OpenAsync(Profile with
        {
            Settings = Profile.Settings with { CanReadAllGroupMessages = canReadAllGroupMessages }
        });

        await TickAsync(provider, PrivacyBox, tick);
        await ClickAsync(provider, "Save");

        var change = SavedSettings.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(change.CanReadAllGroupMessages, Is.EqualTo(submitted));
            Assert.That(change.CanJoinGroups, Is.Null);
            Assert.That(change.SupportsInlineQueries, Is.Null);
        }
    }

    [Test]
    public async Task SavedSettings_CloseTheDialogAndASnackbarNamesThemAsOneItem()
    {
        GivenSettingsSave(Saved(BotProfileField.Settings));
        var provider = await OpenAsync();

        await TickAsync(provider, InlineBox, true);
        await TickAsync(provider, PrivacyBox, false);
        await ClickAsync(provider, "Save");
        var saved = await _shown;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved, Is.True);
            Assert.That(provider.FindAll(".profile-field"), Is.Empty);
            Assert.That(Snackbars, Is.EqualTo(new[] { "Profile of TestBot saved: Behaviour settings." }));
        }
    }

    [Test]
    public async Task TextsAndSettingsChangedTogether_SavesTheTextsThenTheSettingsAndClosesNamingBoth()
    {
        _authorization.SetAuthorized("alice");
        GivenSave(Saved(BotProfileField.Name));
        GivenSettingsSave(Saved(BotProfileField.Settings));
        var provider = await OpenAsync();

        await TypeAsync(provider, NameInput, "Renamed bot");
        await TickAsync(provider, InlineBox, true);
        await ClickAsync(provider, "Save");
        var saved = await _shown;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved, Is.True);
            Assert.That(SavedChanges.Single().Name, Is.EqualTo("Renamed bot"));
            Assert.That(SavedSettings, Is.EqualTo(new[]
            {
                new BotProfileSettingsChange { SupportsInlineQueries = true, ChangedBy = "alice" }
            }));
            Assert.That(
                SaveCalls,
                Is.EqualTo(new[]
                {
                    nameof(IBotProfileService.SaveTextsAsync),
                    nameof(IBotProfileService.SaveSettingsAsync)
                }));
            Assert.That(Snackbars, Is.EqualTo(new[] { "Profile of TestBot saved: Name, Behaviour settings." }));
        }
    }

    [Test]
    public async Task RefusedSettings_StayOpenKeepTheTicksAndShowTheReasonWhileTheSavedTextIsReportedAsSaved()
    {
        GivenSave(Profile with { Name = new BotProfileText("Renamed bot", false) }, Saved(BotProfileField.Name));
        GivenSettingsSave(Refused(
            BotProfileField.Settings,
            new BotProfileFailure(BotProfileFailureKind.RateLimited, 429, TimeSpan.FromMinutes(125))));
        var provider = await OpenAsync();

        await TypeAsync(provider, NameInput, "Renamed bot");
        await TickAsync(provider, InlineBox, true);
        await TickAsync(provider, PrivacyBox, false);
        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
            Assert.That(IsTicked(provider, GroupsBox), Is.True);
            Assert.That(IsTicked(provider, PrivacyBox), Is.False);
            Assert.That(IsTicked(provider, InlineBox), Is.True);
            Assert.That(
                provider.Find(".profile-settings-error").TextContent.Trim(),
                Is.EqualTo("Not saved. Changed too often. Try again in 2 h 5 min."));
            Assert.That(provider.FindAll(".profile-settings-saved"), Is.Empty);
            Assert.That(provider.Find(".profile-field-name .profile-field-saved").TextContent, Is.EqualTo("Saved."));
            Assert.That(provider.Find(".profile-result-saved").TextContent, Is.EqualTo("Saved: Name."));
            Assert.That(provider.Find(".profile-result-not-saved").TextContent, Is.EqualTo("Not saved: Behaviour settings."));
            Assert.That(Snackbars, Is.Empty);
            Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.False);
        }
    }

    [Test]
    public async Task RefusedSettings_SavingAgainSubmitsTheSameSettingsAndNoText()
    {
        GivenSave(Profile with { Name = new BotProfileText("Renamed bot", false) }, Saved(BotProfileField.Name));
        GivenSettingsSave(
            Refused(BotProfileField.Settings, new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null)),
            Saved(BotProfileField.Settings));
        var provider = await OpenAsync();
        await TypeAsync(provider, NameInput, "Renamed bot");
        await TickAsync(provider, InlineBox, true);
        await ClickAsync(provider, "Save");

        await ClickAsync(provider, "Save");
        var saved = await _shown;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved, Is.True);
            Assert.That(SavedChanges, Has.Count.EqualTo(1));
            Assert.That(SavedSettings.Select(change => change.SupportsInlineQueries), Is.EqualTo(new bool?[] { true, true }));
            Assert.That(Snackbars, Is.EqualTo(new[] { "Profile of TestBot saved: Behaviour settings." }));
        }
    }

    [Test]
    public async Task RefusedText_WithSavedSettings_StaysOpenAndReportsTheSettingsAsSaved()
    {
        GivenSave(Refused(BotProfileField.Name, new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null)));
        GivenSettingsSave(Saved(BotProfileField.Settings));
        var provider = await OpenAsync();

        await TypeAsync(provider, NameInput, "Renamed bot");
        await TickAsync(provider, InlineBox, true);
        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
            Assert.That(IsTicked(provider, InlineBox), Is.True);
            Assert.That(provider.Find(".profile-settings-saved").TextContent.Trim(), Is.EqualTo("Saved."));
            Assert.That(provider.FindAll(".profile-settings-error"), Is.Empty);
            Assert.That(provider.Find(".profile-result-saved").TextContent, Is.EqualTo("Saved: Behaviour settings."));
            Assert.That(provider.Find(".profile-result-not-saved").TextContent, Is.EqualTo("Not saved: Name."));
        }

        // The saved settings are no longer a change, so only the text is sent again.
        await ClickAsync(provider, "Save");
        Assert.That(SavedSettings, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ChangingATickAfterRefusedSettings_RemovesTheReason()
    {
        GivenSettingsSave(Refused(
            BotProfileField.Settings,
            new BotProfileFailure(BotProfileFailureKind.RefusedByTelegram, 400, null)));
        var provider = await OpenAsync();
        await TickAsync(provider, InlineBox, true);
        await ClickAsync(provider, "Save");
        var reason = provider.Find(".profile-settings-error").TextContent.Trim();

        await TickAsync(provider, GroupsBox, false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(reason, Is.EqualTo("Not saved. Refused by Telegram (error 400)."));
            Assert.That(provider.FindAll(".profile-settings-error"), Is.Empty);
        }
    }

    [Test]
    public async Task Settings_BotThatIsNoLongerConfigured_SaysSoAndStaysOpen()
    {
        _profileService.SaveSettingsAsync(TestBotName, Arg.Any<BotProfileSettingsChange>(), Arg.Any<CancellationToken>())
            .Returns(new BotProfileSettingsResult.NotConfigured());
        var provider = await OpenAsync();

        await TickAsync(provider, InlineBox, true);
        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
            Assert.That(
                provider.Find(".profile-problems").TextContent.Trim(),
                Is.EqualTo("This bot is not configured. Enter its settings first."));
            Assert.That(IsTicked(provider, InlineBox), Is.True);
            Assert.That(Snackbars, Is.Empty);
        }
    }

    [Test]
    public async Task TextsThatWereNotHandled_SendNoSettings()
    {
        _profileService.SaveTextsAsync(TestBotName, Arg.Any<BotProfileTextChange>(), Arg.Any<CancellationToken>())
            .Returns(new BotProfileSaveResult.NotConfigured());
        var provider = await OpenAsync();

        await TypeAsync(provider, NameInput, "Renamed bot");
        await TickAsync(provider, InlineBox, true);
        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SavedSettings, Is.Empty);
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
            Assert.That(IsTicked(provider, InlineBox), Is.True);
        }
    }

    [Test]
    public async Task SettingsSaveThatThrows_ShowsTheErrorWithoutTheExceptionTextLogsItAndReportsTheSavedText()
    {
        var failure = new InvalidOperationException("Simulated secret failure text.");
        GivenSave(Profile with { Name = new BotProfileText("Renamed bot", false) }, Saved(BotProfileField.Name));
        _profileService.SaveSettingsAsync(TestBotName, Arg.Any<BotProfileSettingsChange>(), Arg.Any<CancellationToken>())
            .Returns<BotProfileSettingsResult>(_ => throw failure);
        var logger = Substitute.For<ILogger<BotProfileDialog>>();
        _context.Services.AddSingleton(logger);
        var provider = await OpenAsync();

        await TypeAsync(provider, NameInput, "Renamed bot");
        await TickAsync(provider, InlineBox, true);
        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
            Assert.That(provider.Find(".profile-problems").TextContent.Trim(), Is.EqualTo("The profile could not be saved."));
            Assert.That(provider.Markup, Does.Not.Contain("Simulated secret failure text."));
            Assert.That(provider.Find(".profile-result-saved").TextContent, Is.EqualTo("Saved: Name."));
            Assert.That(IsTicked(provider, InlineBox), Is.True);
            Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.False);
            Assert.That(
                logger.LoggedEntries().Select(entry => (entry.Level, entry.Exception)),
                Is.EqualTo(new[] { (LogLevel.Error, (Exception?)failure) }));
        }
    }

    [Test]
    public async Task Cancel_WithUnsavedSettings_AsksFirstAndKeepsTheDialogAndTheTickWhenDeclined()
    {
        var provider = await OpenAsync();
        await TickAsync(provider, InlineBox, true);

        var cancel = ClickAsync(provider, "Cancel");
        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Markup, Does.Contain("Discard the changes you have not saved?")));
        await ClickAsync(provider, "Keep editing");
        await cancel;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_shown.IsCompleted, Is.False, "The dialog closed.");
            Assert.That(IsTicked(provider, InlineBox), Is.True);
            Assert.That(provider.Markup, Does.Not.Contain("Discard the changes you have not saved?"));
            Assert.That(SavedSettings, Is.Empty);
        }
    }

    [Test]
    public async Task CloseButton_WithUnsavedSettings_ClosesWithoutSavingWhenDiscardIsConfirmed()
    {
        var provider = await OpenAsync();
        await TickAsync(provider, PrivacyBox, false);

        var close = CloseButton(provider).ClickAsync(new MouseEventArgs());
        provider.WaitForNUnitAssertion(() =>
            Assert.That(provider.Markup, Does.Contain("Discard the changes you have not saved?")));
        await ClickAsync(provider, "Discard");
        await close;
        var saved = await _shown;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved, Is.False);
            Assert.That(provider.FindAll(".mud-dialog"), Is.Empty);
            Assert.That(SavedSettings, Is.Empty);
        }
    }

    [Test]
    public async Task SwitchingEntry_WithUnsavedSettings_DoesNotAskKeepsTheTicksAndSavesThemForTheBot()
    {
        GivenLanguages();
        GivenLoad("uk", new BotProfileLoadResult.Loaded(UkrainianProfile with
        {
            Settings = new BotProfileSettings(true, false, false)
        }));
        GivenSettingsSave(Saved(BotProfileField.Settings));
        var provider = await OpenAsync();
        await TickAsync(provider, InlineBox, true);
        await TickAsync(provider, PrivacyBox, false);

        var choice = ChooseLanguage(provider, NameOf("uk"));
        provider.WaitForNUnitAssertion(() => Assert.That(
            LoadedLanguageCodes,
            Is.EqualTo(new[] { "uk" }),
            "The entry was not loaded: the dialog asked first."));
        await choice;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Markup, Does.Not.Contain("Unsaved changes"));
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("Ukrainian name"));
            Assert.That(IsTicked(provider, GroupsBox), Is.True);
            Assert.That(IsTicked(provider, PrivacyBox), Is.False);
            Assert.That(IsTicked(provider, InlineBox), Is.True);
            Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.False);
        }

        await ClickAsync(provider, "Save");
        Assert.That(SavedSettings, Is.EqualTo(new[]
        {
            new BotProfileSettingsChange
            {
                CanReadAllGroupMessages = true,
                SupportsInlineQueries = true,
                ChangedBy = "admin"
            }
        }));
    }

    [Test]
    public async Task SwitchingEntry_WithUnsavedTextsAndSettings_AsksOnlyAboutSwitchingAndKeepsTheTicksWhenConfirmed()
    {
        GivenLanguages();
        GivenLoad("uk", new BotProfileLoadResult.Loaded(UkrainianProfile));
        var provider = await OpenAsync();
        await TypeAsync(provider, NameInput, "Renamed bot");
        await TickAsync(provider, InlineBox, true);

        var choice = ChooseLanguage(provider, NameOf("uk"));
        provider.WaitForNUnitAssertion(() => Assert.That(
            provider.Markup,
            Does.Contain("Discard the changes you have not saved and switch the language?")));
        await ClickAsync(provider, "Discard");
        await choice;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(NameInput).GetAttribute("value"), Is.EqualTo("Ukrainian name"));
            Assert.That(IsTicked(provider, InlineBox), Is.True);
            Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.False);
        }
    }

    [Test]
    public async Task WhileSettingsAreSaved_TheCheckboxesInputsAndActionsAreDisabled()
    {
        var pending = new TaskCompletionSource<BotProfileSettingsResult>();
        _profileService.SaveSettingsAsync(TestBotName, Arg.Any<BotProfileSettingsChange>(), Arg.Any<CancellationToken>())
            .Returns(_ => pending.Task);
        var provider = await OpenAsync();
        await TickAsync(provider, InlineBox, true);

        var save = ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(DisabledBoxes(provider), Is.EqualTo(new[] { true, true, true }));
            Assert.That(provider.Find(NameInput).HasAttribute("disabled"), Is.True);
            Assert.That(CloseButton(provider).HasAttribute("disabled"), Is.True);
            Assert.That(SaveButton(provider).HasAttribute("disabled"), Is.True);
        }

        pending.SetResult(new BotProfileSettingsResult.Completed(Refused(
            BotProfileField.Settings,
            new BotProfileFailure(BotProfileFailureKind.Unreachable, null, null))));
        await save;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(DisabledBoxes(provider), Is.EqualTo(new[] { false, false, false }));
            Assert.That(
                provider.Find(".profile-settings-error").TextContent.Trim(),
                Is.EqualTo("Not saved. Telegram could not be reached."));
        }
    }

    /// <summary>
    /// Answers the loads of the photo with <paramref name="photos"/> in order, repeating the last one.
    /// </summary>
    private void GivenPhotos(params BotProfilePhoto?[] photos) =>
        _profileService.LoadPhotoAsync(TestBotName, Arg.Any<CancellationToken>())
            .Returns(photos[0], photos.Skip(1).ToArray());

    private void GivenUpload(BotProfilePhotoResult result) =>
        _profileService.SetPhotoAsync(TestBotName, Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(result);

    /// <summary>
    /// How many times the photo was read so far.
    /// </summary>
    private int PhotoLoads => _profileService.ReceivedCalls()
        .Count(call => call.GetMethodInfo().Name == nameof(IBotProfileService.LoadPhotoAsync));

    /// <summary>
    /// The photos passed to <see cref="IBotProfileService.SetPhotoAsync"/> so far, in order.
    /// </summary>
    private List<(string BotName, byte[] Photo, string ChangedBy)> UploadedPhotos => _profileService.ReceivedCalls()
        .Where(call => call.GetMethodInfo().Name == nameof(IBotProfileService.SetPhotoAsync))
        .Select(call => (
            (string)call.GetArguments()[0]!,
            (byte[])call.GetArguments()[1]!,
            (string)call.GetArguments()[2]!))
        .ToList();

    /// <summary>
    /// The names of the service calls that change the photo, made so far.
    /// </summary>
    private List<string> PhotoChanges => _profileService.ReceivedCalls()
        .Select(call => call.GetMethodInfo().Name)
        .Where(name => name is nameof(IBotProfileService.SetPhotoAsync) or nameof(IBotProfileService.RemovePhotoAsync))
        .ToList();

    private static string DataUrl(BotProfilePhoto photo) =>
        "data:image/jpeg;base64," + Convert.ToBase64String(photo.Jpeg);

    /// <summary>
    /// Chooses a file in the dialog's file input, as the browser reports it.
    /// </summary>
    private static void Choose(
        IRenderedComponent<MudDialogProvider> provider,
        byte[] content,
        string name,
        string contentType) =>
        provider.FindComponent<InputFile>().UploadFiles(
            InputFileContent.CreateFromBinary(content, name, contentType: contentType));

    private static IElement UploadButton(IRenderedComponent<MudDialogProvider> provider) =>
        provider.Find("button.profile-photo-upload");

    private static IElement CloseButton(IRenderedComponent<MudDialogProvider> provider) =>
        provider.Find(".profile-field").Closest(".mud-dialog")!.QuerySelector("button.mud-button-close")!;

    /// <summary>
    /// The language codes passed to <see cref="IBotProfileService.LoadAsync"/> so far, in order.
    /// </summary>
    private List<string> LoadedLanguageCodes => _profileService.ReceivedCalls()
        .Where(call => call.GetMethodInfo().Name == nameof(IBotProfileService.LoadAsync))
        .Select(call => (string)call.GetArguments()[1]!)
        .ToList();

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

    private void GivenLoad(string languageCode, BotProfileLoadResult result) =>
        _profileService.LoadAsync(TestBotName, languageCode, Arg.Any<CancellationToken>()).Returns(result);

    /// <summary>
    /// The name the language menu gives a language code in the current UI language.
    /// </summary>
    private static string NameOf(string code)
    {
        var name = CultureInfo.GetCultureInfo(code).DisplayName;
        return char.ToUpper(name[0], CultureInfo.CurrentUICulture) + name[1..];
    }

    private static IElement LanguageButton(IRenderedComponent<MudDialogProvider> provider) =>
        provider.Find(".profile-language button");

    /// <summary>
    /// Opens the dialog's language menu and chooses the entry called <paramref name="name"/>. The returned task
    /// completes when the dialog has finished handling the choice.
    /// </summary>
    private Task ChooseLanguage(IRenderedComponent<MudDialogProvider> provider, string name)
    {
        LanguageButton(provider).Click();
        _popover.WaitForNUnitAssertion(() => Assert.That(_popover.FindAll(".mud-menu-item"), Is.Not.Empty));
        return _popover.FindAll(".mud-menu-item").Single(item => item.TextContent.Trim() == name)
            .ClickAsync(new MouseEventArgs());
    }

    private Task<IRenderedComponent<MudDialogProvider>> OpenAsync() => OpenAsync(Profile);

    private async Task<IRenderedComponent<MudDialogProvider>> OpenAsync(BotProfileView profile)
    {
        _popover = _context.Render<MudPopoverProvider>();
        var provider = _context.Render<MudDialogProvider>();
        var dialogService = _context.Services.GetRequiredService<IDialogService>();
        var localizer = AdminLocalizationTestExtensions.CreateAdminLocalizer<BotProfileDialog>();
        await provider.InvokeAsync(() =>
        {
            _shown = BotProfileDialog.ShowAsync(dialogService, localizer, TestBotName, profile);
        });
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(NameInput), Has.Count.EqualTo(1)));

        return provider;
    }

    /// <summary>
    /// Answers saves with <paramref name="outcomes"/> and a profile in which every saved text is what the
    /// administrator could have typed.
    /// </summary>
    private void GivenSave(params BotProfileFieldOutcome[] outcomes) => GivenSave(Profile, outcomes);

    private void GivenSave(BotProfileView reported, params BotProfileFieldOutcome[] outcomes) =>
        _profileService.SaveTextsAsync(TestBotName, Arg.Any<BotProfileTextChange>(), Arg.Any<CancellationToken>())
            .Returns(new BotProfileSaveResult.Completed(outcomes, new BotProfileLoadResult.Loaded(reported)));

    /// <summary>
    /// Answers saves of the behaviour settings with <paramref name="outcomes"/> in order, repeating the last one.
    /// </summary>
    private void GivenSettingsSave(params BotProfileFieldOutcome[] outcomes) =>
        _profileService.SaveSettingsAsync(TestBotName, Arg.Any<BotProfileSettingsChange>(), Arg.Any<CancellationToken>())
            .Returns(
                new BotProfileSettingsResult.Completed(outcomes[0]),
                outcomes.Skip(1).Select(outcome => (BotProfileSettingsResult)new BotProfileSettingsResult.Completed(outcome)).ToArray());

    /// <summary>
    /// The names of the service calls that save texts or behaviour settings, made so far, in order.
    /// </summary>
    private List<string> SaveCalls => _profileService.ReceivedCalls()
        .Select(call => call.GetMethodInfo().Name)
        .Where(name => name is nameof(IBotProfileService.SaveTextsAsync) or nameof(IBotProfileService.SaveSettingsAsync))
        .ToList();

    private static bool IsTicked(IRenderedComponent<MudDialogProvider> provider, string box) =>
        ((IHtmlInputElement)provider.Find(box)).IsChecked;

    /// <summary>
    /// Whether each checkbox of the behaviour settings is disabled, in the order they are shown.
    /// </summary>
    private static bool[] DisabledBoxes(IRenderedComponent<MudDialogProvider> provider) =>
        new[] { GroupsBox, PrivacyBox, InlineBox }.Select(box => provider.Find(box).HasAttribute("disabled")).ToArray();

    private static Task TickAsync(IRenderedComponent<MudDialogProvider> provider, string box, bool ticked) =>
        provider.Find(box).ChangeAsync(new ChangeEventArgs { Value = ticked });

    private static BotProfileFieldOutcome Saved(BotProfileField field) => new(field, true, null);

    private static BotProfileFieldOutcome Refused(BotProfileField field, BotProfileFailure failure) =>
        new(field, false, failure);

    private static string Counter(IRenderedComponent<MudDialogProvider> provider, string field) =>
        provider.Find($".profile-field-{field} .profile-counter").TextContent.Trim();

    private static IElement SaveButton(IRenderedComponent<MudDialogProvider> provider) =>
        provider.FindAll("button").Single(button => button.TextContent.Trim() == "Save");

    private static Task TypeAsync(IRenderedComponent<MudDialogProvider> provider, string input, string text) =>
        provider.Find(input).InputAsync(new ChangeEventArgs { Value = text });

    private static Task ClickAsync(IRenderedComponent<MudDialogProvider> provider, string text) =>
        provider.FindAll("button").Single(button => button.TextContent.Trim() == text).ClickAsync(new MouseEventArgs());
}
