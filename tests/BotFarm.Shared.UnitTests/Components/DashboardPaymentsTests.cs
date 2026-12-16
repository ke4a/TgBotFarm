using System.Globalization;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Shared.Components;
using BotFarm.TestKit;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;

namespace BotFarm.Shared.UnitTests.Components;

/// <summary>
/// Renders <see cref="DashboardPayments"/> and checks what it shows, that it offers no Edit button for settings it
/// could not read, that it opens the dialog and reloads after a save, and that it shows the Star balance without
/// waiting for it.
/// </summary>
[TestFixture]
public class DashboardPaymentsTests : AdminUiTestFixture
{
    private const string TestBotName = "TestBot";
    private const string EditButton = "button[aria-label='Edit payment settings']";

    private BunitContext _context = default!;
    private IPaymentsService _payments = default!;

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
        _payments.GetStarBalanceAsync(TestBotName, Arg.Any<CancellationToken>())
            .Returns(new StarBalanceResult.Loaded(120));
        _context.Services.AddSingleton(_payments);
        _context.Services.AddSingleton(Substitute.For<IBotControlService>());
        _context.Services.AddSingleton(Substitute.For<IBotRegistry>());
        _context.Services.AddSingleton(Substitute.For<IBotWebhookInitializer>());
        var localization = Substitute.For<ILocalizationService>();
        localization.GetAvailableLanguages(TestBotName).Returns(["en-US", "ru-RU"]);
        _context.Services.AddSingleton(localization);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public void ForABotWithoutStoredSettings_ShowsDonationsOffWithTheDefaultAmounts()
    {
        GivenSettings(new PaymentSettings { BotName = TestBotName });

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".payments-donations").TextContent.Trim(), Is.EqualTo("Off"));
            Assert.That(cut.Find(".payments-amounts").TextContent.Trim(), Is.EqualTo("10, 50, 100"));
            Assert.That(cut.FindAll(EditButton), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll(".payments-unavailable, .payments-retry"), Is.Empty);
        }
    }

    [Test]
    public void ForSavedSettings_ShowsDonationsOnWithTheSavedAmounts()
    {
        GivenSettings(new PaymentSettings
        {
            BotName = TestBotName,
            DonationsEnabled = true,
            DonationAmounts = [5, 25, 1000],
            PaymentSupportEnabled = true,
            SupportContact = "@support"
        });

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".payments-donations").TextContent.Trim(), Is.EqualTo("On"));
            Assert.That(cut.Find(".payments-amounts").TextContent.Trim(), Is.EqualTo("5, 25, 1000"));
        }
    }

    [Test]
    public void ForABotWithoutStoredSettings_ShowsPaymentSupportOffWithNoContactAndTheSharedDefaultTerms()
    {
        GivenSettings(new PaymentSettings { BotName = TestBotName });

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".payments-support").TextContent.Trim(), Is.EqualTo("Off"));
            Assert.That(cut.Find(".payments-contact").TextContent.Trim(), Is.EqualTo("Not set"));
            Assert.That(cut.Find(".payments-terms").TextContent.Trim(), Is.EqualTo("None"));
            Assert.That(cut.Find(".payments-terms-note").TextContent.Trim(),
                Is.EqualTo("Where the bot has no terms of its own, the shared default terms are used."));
        }
    }

    [Test]
    public void ForPaymentSupportWithContactAndTerms_ShowsThemAndWhichTermsAreSet()
    {
        GivenSettings(new PaymentSettings
        {
            BotName = TestBotName,
            PaymentSupportEnabled = true,
            SupportContact = "support@example.com",
            Terms = new Dictionary<string, string> { ["ru-RU"] = "Условия", [string.Empty] = "Terms" }
        });

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".payments-support").TextContent.Trim(), Is.EqualTo("On"));
            Assert.That(cut.Find(".payments-contact").TextContent.Trim(), Is.EqualTo("support@example.com"));
            Assert.That(cut.Find(".payments-terms").TextContent.Trim(), Is.EqualTo($"Default, {NameOf("ru-RU")}"));
            Assert.That(cut.FindAll(".payments-terms-note"), Is.Empty);
        }
    }

    [Test]
    public void ForTermsOfLanguagesOnly_ShowsThemAndTheSharedDefaultNote()
    {
        GivenSettings(new PaymentSettings
        {
            BotName = TestBotName,
            PaymentSupportEnabled = true,
            SupportContact = "@support",
            Terms = new Dictionary<string, string> { ["ru-RU"] = "Условия" }
        });

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".payments-terms").TextContent.Trim(), Is.EqualTo(NameOf("ru-RU")));
            Assert.That(cut.FindAll(".payments-terms-note"), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public void WhenTheSettingsCannotBeRead_ShowsTheMessageAndRetryWithoutAnEditButton()
    {
        _payments.GetSettingsAsync(TestBotName, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PaymentSettings>(new PersistenceException("The database is down.")));

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".payments-unavailable").TextContent.Trim(), Is.EqualTo("Could not load the payment settings"));
            Assert.That(cut.Find(".payments-retry").TextContent.Trim(), Is.EqualTo("Retry"));
            Assert.That(cut.FindAll(EditButton), Is.Empty);
            Assert.That(cut.FindAll(".payments-donations, .payments-amounts, .payments-support, .payments-contact, .payments-terms"), Is.Empty);
        }
    }

    [Test]
    public void Retry_ReadsTheSettingsAgainAndShowsThemWhenTheReadSucceeds()
    {
        var calls = 0;
        _payments.GetSettingsAsync(TestBotName, Arg.Any<CancellationToken>())
            .Returns(_ => ++calls == 1
                ? Task.FromException<PaymentSettings>(new PersistenceException("The database is down."))
                : Task.FromResult(new PaymentSettings { BotName = TestBotName }));
        var cut = Render();

        cut.Find(".payments-retry").Click();

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(cut.Find(".payments-donations").TextContent.Trim(), Is.EqualTo("Off"));
            Assert.That(cut.FindAll(EditButton), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll(".payments-unavailable, .payments-retry"), Is.Empty);
        });
    }

    [Test]
    public void Edit_OpensTheDialogWithTheCurrentSettings()
    {
        GivenSettings(new PaymentSettings { BotName = TestBotName, DonationAmounts = [7, 70] });
        var provider = _context.Render<MudDialogProvider>();
        var cut = Render();

        cut.Find(EditButton).Click();

        provider.WaitForNUnitAssertion(() =>
        {
            Assert.That(provider.Markup, Does.Contain("Payments of TestBot"));
            Assert.That(provider.FindAll(".amount-input input").Select(input => input.GetAttribute("value")),
                Is.EqualTo(new[] { "7", "70" }));
        });
    }

    [Test]
    public void Edit_OpensTheDialogWithTheSettingsReadAtThatMoment_NotTheOnesTheCardLoaded()
    {
        var current = new PaymentSettings { BotName = TestBotName, DonationAmounts = [7, 70] };
        _payments.GetSettingsAsync(TestBotName, Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(current));
        var provider = _context.Render<MudDialogProvider>();
        var cut = Render();
        current = current with { DonationsEnabled = true, DonationAmounts = [8, 80, 800] };

        cut.Find(EditButton).Click();

        provider.WaitForNUnitAssertion(() =>
        {
            Assert.That(provider.Find(".donations-switch input").HasAttribute("checked"), Is.True);
            Assert.That(provider.FindAll(".amount-input input").Select(input => input.GetAttribute("value")),
                Is.EqualTo(new[] { "8", "80", "800" }));
        });
    }

    [Test]
    public void Edit_WhenTheSettingsCannotBeReadAtThatMoment_ShowsTheLoadErrorInsteadOfTheDialog()
    {
        var calls = 0;
        _payments.GetSettingsAsync(TestBotName, Arg.Any<CancellationToken>())
            .Returns(_ => ++calls == 1
                ? Task.FromResult(new PaymentSettings { BotName = TestBotName })
                : Task.FromException<PaymentSettings>(new PersistenceException("The database is down.")));
        var provider = _context.Render<MudDialogProvider>();
        var cut = Render();

        cut.Find(EditButton).Click();

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(cut.Find(".payments-unavailable").TextContent.Trim(), Is.EqualTo("Could not load the payment settings"));
            Assert.That(cut.FindAll(EditButton), Is.Empty);
        });
        Assert.That(provider.FindAll(".donations-switch"), Is.Empty);
    }

    [Test]
    public void AfterTheDialogSaves_ReloadsTheSettings()
    {
        var saved = new PaymentSettings
        {
            BotName = TestBotName,
            DonationsEnabled = true,
            DonationAmounts = [10, 50, 100],
            PaymentSupportEnabled = true,
            SupportContact = "@support"
        };
        var current = new PaymentSettings { BotName = TestBotName, PaymentSupportEnabled = true, SupportContact = "@support" };
        _payments.GetSettingsAsync(TestBotName, Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(current));
        _payments.SaveAsync(TestBotName, Arg.Any<PaymentSettingsChange>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                current = saved;
                return Task.FromResult<PaymentSettingsSaveResult>(new PaymentSettingsSaveResult.Saved(saved));
            });
        var provider = _context.Render<MudDialogProvider>();
        var cut = Render();
        Assert.That(cut.Find(".payments-donations").TextContent.Trim(), Is.EqualTo("Off"));

        cut.Find(EditButton).Click();
        provider.WaitForNUnitAssertion(() => Assert.That(provider.FindAll(".donations-switch"), Has.Count.EqualTo(1)));
        provider.Find(".donations-switch input").Change(true);
        provider.FindAll("button").Single(button => button.TextContent.Trim() == "Save").Click();

        cut.WaitForNUnitAssertion(() =>
            Assert.That(cut.Find(".payments-donations").TextContent.Trim(), Is.EqualTo("On")));
    }

    [Test]
    public void ShowsTheBalanceTelegramReports()
    {
        GivenSettings(new PaymentSettings { BotName = TestBotName });
        _payments.GetStarBalanceAsync(TestBotName, Arg.Any<CancellationToken>())
            .Returns(new StarBalanceResult.Loaded(1250));

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".payments-balance").TextContent.Trim(), Is.EqualTo("1250"));
            Assert.That(cut.FindAll(".payments-balance-error, .payments-balance-retry, .payments-balance-unavailable"),
                Is.Empty);
        }
    }

    [Test]
    public void Reload_ReadsTheBalanceAgainAndShowsTheNewAmount()
    {
        GivenSettings(new PaymentSettings { BotName = TestBotName });
        var calls = 0;
        _payments.GetStarBalanceAsync(TestBotName, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<StarBalanceResult>(new StarBalanceResult.Loaded(++calls == 1 ? 10 : 35)));
        var cut = Render();
        Assert.That(cut.Find(".payments-balance").TextContent.Trim(), Is.EqualTo("10"));

        cut.Find(".payments-balance-reload").Click();

        cut.WaitForNUnitAssertion(() =>
            Assert.That(cut.Find(".payments-balance").TextContent.Trim(), Is.EqualTo("35")));
    }

    [Test]
    public void Reload_IsOfferedWithTheTooltipLabelAndItsAccessibleName()
    {
        GivenSettings(new PaymentSettings { BotName = TestBotName });

        var cut = Render();

        Assert.That(cut.Find(".payments-balance-reload").GetAttribute("aria-label"), Is.EqualTo("Reload the balance"));
    }

    [Test]
    public void WhenTelegramFails_ShowsTheBalanceErrorAndRetryInsteadOfANumber()
    {
        GivenSettings(new PaymentSettings { BotName = TestBotName });
        _payments.GetStarBalanceAsync(TestBotName, Arg.Any<CancellationToken>())
            .Returns(new StarBalanceResult.Failed());

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".payments-balance-error").TextContent.Trim(), Is.EqualTo("Could not load the balance"));
            Assert.That(cut.Find(".payments-balance-retry").TextContent.Trim(), Is.EqualTo("Retry"));
            Assert.That(cut.FindAll(".payments-balance, .payments-balance-reload"), Is.Empty);
            Assert.That(cut.Find(".payments-donations").TextContent.Trim(), Is.EqualTo("Off"));
        }
    }

    [Test]
    public void BalanceRetry_ReadsTheBalanceAgainAndShowsItWhenTelegramAnswers()
    {
        GivenSettings(new PaymentSettings { BotName = TestBotName });
        var calls = 0;
        _payments.GetStarBalanceAsync(TestBotName, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<StarBalanceResult>(
                ++calls == 1 ? new StarBalanceResult.Failed() : new StarBalanceResult.Loaded(42)));
        var cut = Render();

        cut.Find(".payments-balance-retry").Click();

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(cut.Find(".payments-balance").TextContent.Trim(), Is.EqualTo("42"));
            Assert.That(cut.FindAll(".payments-balance-error, .payments-balance-retry"), Is.Empty);
        });
    }

    [Test]
    public void ForABotThatIsNotConfigured_ShowsTheBalanceAsUnavailableWithoutAReload()
    {
        GivenSettings(new PaymentSettings { BotName = TestBotName });
        _payments.GetStarBalanceAsync(TestBotName, Arg.Any<CancellationToken>())
            .Returns(new StarBalanceResult.NotConfigured());

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".payments-balance-unavailable").TextContent.Trim(),
                Is.EqualTo("Unavailable until the bot is configured"));
            Assert.That(cut.FindAll(".payments-balance, .payments-balance-reload, .payments-balance-retry"), Is.Empty);
        }
    }

    [Test]
    public void WhileTheBalanceLoads_ShowsTheSettingsWithoutWaitingForIt()
    {
        GivenSettings(new PaymentSettings { BotName = TestBotName });
        var balance = new TaskCompletionSource<StarBalanceResult>();
        _payments.GetStarBalanceAsync(TestBotName, Arg.Any<CancellationToken>()).Returns(balance.Task);

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".payments-donations").TextContent.Trim(), Is.EqualTo("Off"));
            Assert.That(cut.FindAll(".payments-balance, .payments-balance-error, .payments-balance-unavailable"),
                Is.Empty);
        }

        balance.SetResult(new StarBalanceResult.Loaded(5));
        cut.WaitForNUnitAssertion(() =>
            Assert.That(cut.Find(".payments-balance").TextContent.Trim(), Is.EqualTo("5")));
    }

    [Test]
    public void WhenTheSettingsCannotBeRead_StillShowsTheBalance()
    {
        _payments.GetSettingsAsync(TestBotName, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PaymentSettings>(new PersistenceException("The database is down.")));

        var cut = Render();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".payments-balance").TextContent.Trim(), Is.EqualTo("120"));
            Assert.That(cut.Find(".payments-unavailable").TextContent.Trim(), Is.EqualTo("Could not load the payment settings"));
        }
    }

    private static string NameOf(string code)
    {
        var name = CultureInfo.GetCultureInfo(code).DisplayName;
        return char.ToUpper(name[0], CultureInfo.CurrentUICulture) + name[1..];
    }

    private void GivenSettings(PaymentSettings settings) =>
        _payments.GetSettingsAsync(TestBotName, Arg.Any<CancellationToken>()).Returns(settings);

    private IRenderedComponent<DashboardPayments> Render() =>
        _context.Render<DashboardPayments>(parameters => parameters.Add(card => card.BotName, TestBotName));
}
