using System.Globalization;
using AngleSharp.Dom;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Shared.Components;
using BotFarm.TestKit;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;

namespace BotFarm.Shared.UnitTests.Components;

/// <summary>
/// Opens <see cref="PaymentSettingsDialog"/> in a dialog provider and saves through a substitute payments service.
/// </summary>
[TestFixture]
public class PaymentSettingsDialogTests : AdminUiTestFixture
{
    private const string TestBotName = "TestBot";
    private const string DiscardMessage = "Discard the changes you have not saved?";

    private static readonly PaymentSettings StoredSettings = new()
    {
        BotName = TestBotName,
        DonationsEnabled = false,
        DonationAmounts = [10, 50, 100],
        PaymentSupportEnabled = true,
        SupportContact = "@support",
        Terms = new Dictionary<string, string> { [string.Empty] = "Default terms", ["ru-RU"] = "Условия" }
    };

    private BunitContext _context = default!;
    private IPaymentsService _payments = default!;
    private IBotControlService _botControl = default!;
    private IBotWebhookInitializer _initializer = default!;
    private IBotService _botService = default!;
    private IRenderedComponent<MudPopoverProvider> _popover = default!;

    private List<PaymentSettingsChange> SavedChanges => _payments.ReceivedCalls()
        .Where(call => call.GetMethodInfo().Name == nameof(IPaymentsService.SaveAsync))
        .Select(call => (PaymentSettingsChange)call.GetArguments()[1]!)
        .ToList();

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();
        _context.AddAuthorization().SetAuthorized("admin");

        _payments = Substitute.For<IPaymentsService>();
        GivenResult(new PaymentSettingsSaveResult.Saved(StoredSettings));
        _context.Services.AddSingleton(_payments);

        _botControl = Substitute.For<IBotControlService>();
        _botControl.CanProcessUpdates(TestBotName).Returns(true);
        _context.Services.AddSingleton(_botControl);

        _botService = Substitute.For<IBotService>();
        var registry = Substitute.For<IBotRegistry>();
        registry.GetService<IBotService>(TestBotName).Returns(_botService);
        _context.Services.AddSingleton(registry);

        _initializer = Substitute.For<IBotWebhookInitializer>();
        _context.Services.AddSingleton(_initializer);

        var localization = Substitute.For<ILocalizationService>();
        localization.GetAvailableLanguages(TestBotName).Returns(["en-US", "ru-RU", "uk-UA"]);
        _context.Services.AddSingleton(localization);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public async Task Opens_WithTheStoredDonationSwitchAndAmounts()
    {
        var provider = await OpenAsync(StoredSettings with { DonationsEnabled = true, DonationAmounts = [5, 25] });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".donations-switch input").HasAttribute("checked"), Is.True);
            Assert.That(AmountValues(provider), Is.EqualTo(new[] { "5", "25" }));
        }
    }

    [Test]
    public async Task AddAmount_AddsAnEmptyEntry_UpToSixAndNoMore()
    {
        var provider = await OpenAsync(StoredSettings);

        for (var count = 4; count <= 6; count++)
        {
            provider.Find(".amount-add").Click();
            Assert.That(provider.FindAll(".amount-input input"), Has.Count.EqualTo(count));
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".amount-add").HasAttribute("disabled"), Is.True);
            Assert.That(AmountValues(provider), Is.EqualTo(new[] { "10", "50", "100", "", "", "" }));
        }
    }

    [Test]
    public async Task RemoveAmount_RemovesThatEntry_DownToOneAndNoFewer()
    {
        var provider = await OpenAsync(StoredSettings);

        provider.FindAll(".amount-remove")[1].Click();
        Assert.That(AmountValues(provider), Is.EqualTo(new[] { "10", "100" }));

        provider.FindAll(".amount-remove")[0].Click();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(AmountValues(provider), Is.EqualTo(new[] { "100" }));
            Assert.That(provider.Find(".amount-remove").HasAttribute("disabled"), Is.True);
        }
    }

    [Test]
    public async Task AddAmount_AfterRemovingOne_OffersTheFreedPlace()
    {
        var provider = await OpenAsync(StoredSettings with { DonationAmounts = [1, 2, 3, 4, 5, 6] });
        Assert.That(provider.Find(".amount-add").HasAttribute("disabled"), Is.True);

        provider.FindAll(".amount-remove")[0].Click();

        Assert.That(provider.Find(".amount-add").HasAttribute("disabled"), Is.False);
    }

    [Test]
    public async Task Save_SendsTheEditedDonationSettingsAndKeepsTheOthersAsStored()
    {
        var provider = await OpenAsync(StoredSettings);
        provider.Find(".donations-switch input").Change(true);
        provider.FindAll(".amount-input input")[1].Input("75");
        provider.Find(".amount-add").Click();
        provider.FindAll(".amount-input input")[3].Input("200");

        await ClickAsync(provider, "Save");

        await _payments.Received(1).SaveAsync(TestBotName, Arg.Any<PaymentSettingsChange>(), "admin", Arg.Any<CancellationToken>());
        var change = SavedChanges.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(change.DonationsEnabled, Is.True);
            Assert.That(change.DonationAmounts, Is.EqualTo(new[] { 10, 75, 100, 200 }));
            Assert.That(change.PaymentSupportEnabled, Is.True);
            Assert.That(change.SupportContact, Is.EqualTo("@support"));
            Assert.That(change.Terms, Is.EqualTo(StoredSettings.Terms));
        }
    }

    [Test]
    public async Task Save_WithAnEmptyAmount_SendsZeroSoTheServiceRejectsIt()
    {
        var provider = await OpenAsync(StoredSettings);
        provider.Find(".amount-add").Click();

        await ClickAsync(provider, "Save");

        Assert.That(SavedChanges.Single().DonationAmounts, Is.EqualTo(new[] { 10, 50, 100, 0 }));
    }

    [Test]
    public async Task Save_WhenSaved_ClosesTheDialogAndConfirms()
    {
        var provider = await OpenAsync(StoredSettings);

        await ClickAsync(provider, "Save");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".donations-switch"), Is.Empty));
        Assert.That(_context.Services.GetRequiredService<ISnackbar>().ShownSnackbars.Select(s => s.Message),
            Has.One.Contain("Payment settings of TestBot saved."));
    }

    [TestCase(PaymentSettingsProblemKind.AmountOutOfRange, "Each amount must be from 1 to 10000 Stars.")]
    [TestCase(PaymentSettingsProblemKind.DuplicateAmount, "Each amount can be listed only once.")]
    [TestCase(PaymentSettingsProblemKind.NoAmounts, "List at least one amount.")]
    [TestCase(PaymentSettingsProblemKind.TooManyAmounts, "List no more than 6 amounts.")]
    public async Task Save_WhenAnAmountIsRejected_ShowsTheProblemNextToTheAmountsAndKeepsTheDialogOpen(
        PaymentSettingsProblemKind kind, string message)
    {
        GivenResult(new PaymentSettingsSaveResult.Rejected([new PaymentSettingsProblem(kind)]));
        var provider = await OpenAsync(StoredSettings);

        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".amounts-field .amount-problem").TextContent.Trim(), Is.EqualTo(message));
            Assert.That(provider.FindAll(".contact-problem, .terms-problem, .settings-problems"), Is.Empty);
            Assert.That(provider.FindAll(".donations-switch"), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task Save_WhenContactIsRequired_ShowsTheProblemNextToTheContact()
    {
        GivenResult(new PaymentSettingsSaveResult.Rejected(
            [new PaymentSettingsProblem(PaymentSettingsProblemKind.ContactRequired)]));
        var provider = await OpenAsync(StoredSettings with { PaymentSupportEnabled = false, SupportContact = null });

        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".contact-field .contact-problem").TextContent.Trim(),
                Is.EqualTo("Payment support needs a support contact."));
            Assert.That(provider.FindAll(".amount-problem, .terms-problem, .settings-problems"), Is.Empty);
        }
    }

    [Test]
    public async Task Save_WhenTheContactIsTooLong_ShowsTheProblemNextToTheContact()
    {
        GivenResult(new PaymentSettingsSaveResult.Rejected(
            [new PaymentSettingsProblem(PaymentSettingsProblemKind.ContactTooLong)]));
        var provider = await OpenAsync(StoredSettings);

        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".contact-field .contact-problem").TextContent.Trim(),
                Is.EqualTo("The support contact must not be longer than 256 characters."));
            Assert.That(provider.FindAll(".settings-problems"), Is.Empty);
        }
    }

    [TestCase("", "The default terms must not be longer than 4096 characters.")]
    [TestCase("ru-RU", "The terms for Russian must not be longer than 4096 characters.")]
    public async Task Save_WhenTermsAreTooLong_ShowsTheProblemNextToTheTermsNamingTheEntry(string language, string message)
    {
        GivenResult(new PaymentSettingsSaveResult.Rejected(
            [new PaymentSettingsProblem(PaymentSettingsProblemKind.TermsTooLong, language)]));
        var provider = await OpenAsync(StoredSettings);

        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".terms-field .terms-problem").TextContent.Trim(), Is.EqualTo(message));
            Assert.That(provider.FindAll(".settings-problems"), Is.Empty);
        }
    }

    [Test]
    public async Task Save_WithSeveralProblems_ShowsEachNextToItsField()
    {
        GivenResult(new PaymentSettingsSaveResult.Rejected(
        [
            new PaymentSettingsProblem(PaymentSettingsProblemKind.AmountOutOfRange),
            new PaymentSettingsProblem(PaymentSettingsProblemKind.DuplicateAmount),
            new PaymentSettingsProblem(PaymentSettingsProblemKind.ContactRequired),
            new PaymentSettingsProblem(PaymentSettingsProblemKind.TermsTooLong, "ru-RU")
        ]));
        var provider = await OpenAsync(StoredSettings);

        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.FindAll(".amounts-field .amount-problem"), Has.Count.EqualTo(2));
            Assert.That(provider.FindAll(".contact-field .contact-problem"), Has.Count.EqualTo(1));
            Assert.That(provider.FindAll(".terms-field .terms-problem"), Has.Count.EqualTo(1));
            Assert.That(provider.FindAll(".settings-problems"), Is.Empty);
        }
    }

    [Test]
    public async Task Save_WhenTheStoreIsUnavailable_ShowsItInTheProblemAlert()
    {
        GivenResult(new PaymentSettingsSaveResult.Rejected(
            [new PaymentSettingsProblem(PaymentSettingsProblemKind.StoreUnavailable)]));
        var provider = await OpenAsync(StoredSettings);

        await ClickAsync(provider, "Save");

        Assert.That(provider.Find(".settings-problems").TextContent.Trim(),
            Is.EqualTo("The payment settings could not be saved because the database did not confirm the change. Check them and try again."));
    }

    [Test]
    public async Task Save_WhenRejected_RegistersNoCommandMenu()
    {
        GivenResult(new PaymentSettingsSaveResult.Rejected(
            [new PaymentSettingsProblem(PaymentSettingsProblemKind.NoAmounts)]));
        var provider = await OpenAsync(StoredSettings);

        await ClickAsync(provider, "Save");

        await _initializer.DidNotReceiveWithAnyArgs().RegisterCommandMenusAsync(default!, default);
    }

    [Test]
    public async Task Save_WhenTheServiceThrows_ShowsTheErrorAndKeepsTheDialogOpen()
    {
        _payments.SaveAsync(TestBotName, Arg.Any<PaymentSettingsChange>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PaymentSettingsSaveResult>(new InvalidOperationException("boom")));
        var provider = await OpenAsync(StoredSettings);

        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".settings-problems").TextContent.Trim(), Is.EqualTo("The payment settings could not be saved."));
            Assert.That(provider.FindAll(".donations-switch"), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task Save_ForAnEnabledBot_RegistersTheCommandMenuOfThatBot()
    {
        var provider = await OpenAsync(StoredSettings);

        await ClickAsync(provider, "Save");

        await _initializer.Received(1).RegisterCommandMenusAsync(_botService, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Save_ForADisabledBot_DoesNotRegisterTheCommandMenu()
    {
        _botControl.CanProcessUpdates(TestBotName).Returns(false);
        var provider = await OpenAsync(StoredSettings);

        await ClickAsync(provider, "Save");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SavedChanges, Has.Count.EqualTo(1));
            await _initializer.DidNotReceiveWithAnyArgs().RegisterCommandMenusAsync(default!, default);
        }
    }

    [Test]
    public async Task Opens_WithThePaymentSupportSwitchContactAndDefaultTerms()
    {
        var provider = await OpenAsync(StoredSettings);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".support-switch input").HasAttribute("checked"), Is.True);
            Assert.That(provider.Find(".support-switch input").HasAttribute("disabled"), Is.False);
            Assert.That(provider.Find(".contact-input input").GetAttribute("value"), Is.EqualTo("@support"));
            Assert.That(TermsValue(provider), Is.EqualTo("Default terms"));
            Assert.That(provider.Find(".terms-counter").TextContent.Trim(), Is.EqualTo("13 / 4096"));
        }
    }

    [Test]
    public async Task Opens_ForABotWithoutPaymentSupport_ShowsTheSwitchOffAndTheContactEmpty()
    {
        var provider = await OpenAsync(new PaymentSettings { BotName = TestBotName });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".support-switch input").HasAttribute("checked"), Is.False);
            Assert.That(provider.Find(".contact-input input").GetAttribute("value") ?? string.Empty, Is.Empty);
            Assert.That(TermsValue(provider), Is.Empty);
            Assert.That(provider.Find(".terms-counter").TextContent.Trim(), Is.EqualTo("0 / 4096"));
        }
    }

    [Test]
    public async Task DonationsOn_SwitchesPaymentSupportOnAndLocksIt()
    {
        var provider = await OpenAsync(new PaymentSettings { BotName = TestBotName });

        provider.Find(".donations-switch input").Change(true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".support-switch input").HasAttribute("checked"), Is.True);
            Assert.That(provider.Find(".support-switch input").HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find(".support-field .settings-row-hint").TextContent.Trim(),
                Is.EqualTo("Payment support stays on while donations are on."));
        }
    }

    [Test]
    public async Task DonationsOff_AgainUnlocksPaymentSupportAsItWas()
    {
        var provider = await OpenAsync(new PaymentSettings { BotName = TestBotName });
        provider.Find(".donations-switch input").Change(true);

        provider.Find(".donations-switch input").Change(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".support-switch input").HasAttribute("checked"), Is.False);
            Assert.That(provider.Find(".support-switch input").HasAttribute("disabled"), Is.False);
        }
    }

    [Test]
    public async Task Save_WithDonationsOnForABotWithoutPaymentSupport_SendsPaymentSupportOn()
    {
        var provider = await OpenAsync(new PaymentSettings { BotName = TestBotName });
        provider.Find(".donations-switch input").Change(true);
        provider.Find(".contact-input input").Input("help@example.com");

        await ClickAsync(provider, "Save");

        var change = SavedChanges.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(change.DonationsEnabled, Is.True);
            Assert.That(change.PaymentSupportEnabled, Is.True);
            Assert.That(change.SupportContact, Is.EqualTo("help@example.com"));
        }
    }

    [Test]
    public async Task Save_SendsTheEditedPaymentSupportContactAndTerms()
    {
        var provider = await OpenAsync(StoredSettings);
        provider.Find(".support-switch input").Change(false);
        provider.Find(".contact-input input").Input("help@example.com");
        provider.Find(".terms-input textarea").Input("New default terms");
        await ChooseTermsLanguage(provider, "uk-UA");
        provider.Find(".terms-input textarea").Input("Умови");

        await ClickAsync(provider, "Save");

        var change = SavedChanges.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(change.PaymentSupportEnabled, Is.False);
            Assert.That(change.SupportContact, Is.EqualTo("help@example.com"));
            Assert.That(change.Terms, Is.EqualTo(new Dictionary<string, string>
            {
                [string.Empty] = "New default terms",
                ["ru-RU"] = "Условия",
                ["uk-UA"] = "Умови"
            }));
        }
    }

    [Test]
    public async Task TermsPicker_ListsTheDefaultEntryAndEachLanguageOfTheBot()
    {
        var provider = await OpenAsync(StoredSettings);

        provider.Find(".terms-field .profile-language button").Click();

        _popover.WaitForNUnitAssertion(() => Assert.That(
            _popover.FindAll(".mud-menu-item").Select(ItemName),
            Is.EqualTo(new[] { "Default", "English", "Russian", "Ukrainian" })));
    }

    [Test]
    public async Task TermsPicker_MarksTheEntriesThatHaveTerms()
    {
        var provider = await OpenAsync(StoredSettings);
        await ChooseTermsLanguage(provider, "uk-UA");
        provider.Find(".terms-input textarea").Input("Умови");

        provider.Find(".terms-field .profile-language button").Click();

        _popover.WaitForNUnitAssertion(() =>
        {
            var marked = _popover.FindAll(".mud-menu-item").Where(item => item.QuerySelector(".language-mark") is not null);
            Assert.That(marked.Select(ItemName), Is.EqualTo(new[] { "Default", "Russian", "Ukrainian" }));
            Assert.That(marked.Select(item => item.QuerySelector(".language-mark")!.InnerHtml),
                Has.All.Contains("<title>Has terms</title>"));
        });
    }

    [Test]
    public async Task TermsPicker_ShowsTheTermsAndCountOfTheChosenLanguage()
    {
        var provider = await OpenAsync(StoredSettings);

        await ChooseTermsLanguage(provider, "ru-RU");
        Assert.That(TermsValue(provider), Is.EqualTo("Условия"));
        Assert.That(provider.Find(".terms-counter").TextContent.Trim(), Is.EqualTo("7 / 4096"));

        await ChooseTermsLanguage(provider, "uk-UA");
        Assert.That(TermsValue(provider), Is.Empty);
        Assert.That(provider.Find(".terms-counter").TextContent.Trim(), Is.EqualTo("0 / 4096"));
    }

    [Test]
    public async Task TermsCounter_ForATextOverTheLimit_IsMarkedOver()
    {
        var provider = await OpenAsync(StoredSettings);

        provider.Find(".terms-input textarea").Input(new string('a', 4097));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".terms-counter").TextContent.Trim(), Is.EqualTo("4097 / 4096"));
            Assert.That(provider.Find(".terms-counter").ClassList, Does.Contain("profile-counter--over"));
        }
    }

    [Test]
    public async Task TermsCounter_ForATextWithinTheLimit_IsNotMarkedOver()
    {
        var provider = await OpenAsync(StoredSettings);

        provider.Find(".terms-input textarea").Input(new string('a', 4096));

        Assert.That(provider.Find(".terms-counter").ClassList, Does.Not.Contain("profile-counter--over"));
    }

    [Test]
    public async Task Cancel_AfterChangingTheContact_AsksBeforeClosing()
    {
        var provider = await OpenAsync(StoredSettings);
        provider.Find(".contact-input input").Input("other@example.com");

        var cancel = ClickAsync(provider, "Cancel");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain(DiscardMessage)));
        await ClickAsync(provider, "Keep editing");
        await cancel;
    }

    [Test]
    public async Task Cancel_AfterChangingTheTerms_AsksBeforeClosing()
    {
        var provider = await OpenAsync(StoredSettings);
        provider.Find(".terms-input textarea").Input("Changed terms");

        var cancel = ClickAsync(provider, "Cancel");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain(DiscardMessage)));
        await ClickAsync(provider, "Keep editing");
        await cancel;
    }

    [Test]
    public async Task Cancel_AfterTogglingPaymentSupportBack_ClosesWithoutAsking()
    {
        var provider = await OpenAsync(StoredSettings);
        provider.Find(".support-switch input").Change(false);
        provider.Find(".support-switch input").Change(true);

        await ClickAsync(provider, "Cancel");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".donations-switch"), Is.Empty));
        Assert.That(provider.Markup, Does.Not.Contain(DiscardMessage));
    }

    [Test]
    public async Task Cancel_WithoutChanges_ClosesWithoutAsking()
    {
        var provider = await OpenAsync(StoredSettings);

        await ClickAsync(provider, "Cancel");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".donations-switch"), Is.Empty));
        Assert.That(provider.Markup, Does.Not.Contain(DiscardMessage));
    }

    [Test]
    public async Task Cancel_AfterChangingTheSwitch_AsksBeforeClosing()
    {
        var provider = await OpenAsync(StoredSettings);
        provider.Find(".donations-switch input").Change(true);

        var cancel = ClickAsync(provider, "Cancel");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain(DiscardMessage)));
        await ClickAsync(provider, "Keep editing");
        await cancel;
        Assert.That(SavedChanges, Is.Empty);
    }

    [Test]
    public async Task Cancel_AfterChangingAnAmount_AsksAndKeepsTheDialogWhenEditingContinues()
    {
        var provider = await OpenAsync(StoredSettings);
        provider.FindAll(".amount-input input")[0].Input("11");
        var cancel = ClickAsync(provider, "Cancel");
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain(DiscardMessage)));

        await ClickAsync(provider, "Keep editing");
        await cancel;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Markup, Does.Not.Contain(DiscardMessage));
            Assert.That(provider.FindAll(".donations-switch"), Has.Count.EqualTo(1));
            Assert.That(AmountValues(provider), Is.EqualTo(new[] { "11", "50", "100" }));
        }
    }

    [Test]
    public async Task Cancel_AfterAddingAnAmount_ClosesWithoutSavingWhenDiscardIsConfirmed()
    {
        var provider = await OpenAsync(StoredSettings);
        provider.Find(".amount-add").Click();
        var cancel = ClickAsync(provider, "Cancel");
        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain(DiscardMessage)));

        await ClickAsync(provider, "Discard");
        await cancel;

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".donations-switch"), Is.Empty));
        Assert.That(SavedChanges, Is.Empty);
    }

    [Test]
    public async Task CloseButton_AfterChangingTheSwitch_AsksBeforeClosing()
    {
        var provider = await OpenAsync(StoredSettings);
        provider.Find(".donations-switch input").Change(true);

        var close = provider.Find("button.mud-button-close").ClickAsync(new MouseEventArgs());

        provider.WaitForNUnitAssertion(() => Assert.That(provider.Markup, Does.Contain(DiscardMessage)));
        await ClickAsync(provider, "Keep editing");
        await close;
        Assert.That(provider.FindAll(".donations-switch"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Cancel_AfterRestoringTheStoredValues_ClosesWithoutAsking()
    {
        var provider = await OpenAsync(StoredSettings);
        provider.Find(".donations-switch input").Change(true);
        provider.Find(".donations-switch input").Change(false);

        await ClickAsync(provider, "Cancel");

        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".donations-switch"), Is.Empty));
        Assert.That(provider.Markup, Does.Not.Contain(DiscardMessage));
    }

    private void GivenResult(PaymentSettingsSaveResult result) =>
        _payments.SaveAsync(TestBotName, Arg.Any<PaymentSettingsChange>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(result);

    private async Task<IRenderedComponent<MudDialogProvider>> OpenAsync(PaymentSettings settings)
    {
        _popover = _context.Render<MudPopoverProvider>();
        var provider = _context.Render<MudDialogProvider>();
        var dialogService = _context.Services.GetRequiredService<IDialogService>();
        var parameters = new DialogParameters<PaymentSettingsDialog>
        {
            { x => x.BotName, TestBotName },
            { x => x.Settings, settings },
        };
        await provider.InvokeAsync(() => dialogService.ShowAsync<PaymentSettingsDialog>("Payments of TestBot", parameters));
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".donations-switch"), Has.Count.EqualTo(1)));

        return provider;
    }

    private static string?[] AmountValues(IRenderedComponent<MudDialogProvider> provider) =>
        provider.FindAll(".amount-input input").Select(input => input.GetAttribute("value") ?? string.Empty).ToArray();

    private static string TermsValue(IRenderedComponent<MudDialogProvider> provider) =>
        provider.Find(".terms-input textarea").GetAttribute("value") ?? provider.Find(".terms-input textarea").TextContent;

    private static string NameOf(string code)
    {
        var name = CultureInfo.GetCultureInfo(code).Parent.DisplayName;
        return char.ToUpper(name[0], CultureInfo.CurrentUICulture) + name[1..];
    }

    // The entry's name, without its mark.
    private static string ItemName(IElement item) =>
        string.Concat(item.QuerySelector(".mud-menu-item-text")!.ChildNodes.OfType<IText>().Select(text => text.Data)).Trim();

    // The returned task completes when the dialog has finished handling the choice.
    private Task ChooseTermsLanguage(IRenderedComponent<MudDialogProvider> provider, string code)
    {
        provider.Find(".terms-field .profile-language button").Click();
        _popover.WaitForNUnitAssertion(() => Assert.That(_popover.FindAll(".mud-menu-item"), Is.Not.Empty));
        return _popover.FindAll(".mud-menu-item").Single(item => ItemName(item) == NameOf(code))
            .ClickAsync(new MouseEventArgs());
    }

    private static Task ClickAsync(IRenderedComponent<MudDialogProvider> provider, string text) =>
        provider.FindAll("button").Single(button => button.TextContent.Trim() == text).ClickAsync(new MouseEventArgs());
}
