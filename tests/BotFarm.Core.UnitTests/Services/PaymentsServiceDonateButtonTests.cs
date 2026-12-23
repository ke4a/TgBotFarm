using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using BotFarm.TestKit;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class PaymentsServiceDonateButtonTests
{
    private const string BotName = "TestBot";

    private IPaymentSettingsStore _store = null!;
    private PaymentsService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _store = Substitute.For<IPaymentSettingsStore>();
        _service = new PaymentsService(
            _store,
            Substitute.For<IBotRegistry>(),
            new JsonLocalizationService(),
            new ManualTimeProvider(),
            Substitute.For<IAdminHistory>(),
            new FakeLogger<PaymentsService>());
    }

    [Test]
    public async Task CreateDonateButtonAsync_WhileDonationsAreOn_ReturnsTheCallbackButtonInTheLanguage()
    {
        _store.GetAsync(BotName, Arg.Any<CancellationToken>())
            .Returns(new PaymentSettings { BotName = BotName, DonationsEnabled = true });

        var button = await _service.CreateDonateButtonAsync(BotName, "en-US");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(button, Is.Not.Null);
            Assert.That(button!.CallbackData, Is.EqualTo("pay-donate"));
            Assert.That(button.Text, Is.EqualTo("⭐ Donate"));
        }
    }

    [Test]
    public async Task CreateDonateButtonAsync_InAnotherLanguage_LabelsTheButtonInIt()
    {
        _store.GetAsync(BotName, Arg.Any<CancellationToken>())
            .Returns(new PaymentSettings { BotName = BotName, DonationsEnabled = true });

        var button = await _service.CreateDonateButtonAsync(BotName, "uk-UA");

        Assert.That(button!.Text, Is.EqualTo("⭐ Підтримати"));
    }

    [Test]
    public async Task CreateDonateButtonAsync_WhileDonationsAreOff_ReturnsNull()
    {
        _store.GetAsync(BotName, Arg.Any<CancellationToken>())
            .Returns(new PaymentSettings { BotName = BotName, DonationsEnabled = false });

        Assert.That(await _service.CreateDonateButtonAsync(BotName, "en-US"), Is.Null);
    }

    [Test]
    public async Task CreateDonateButtonAsync_ForABotWithoutStoredSettings_ReturnsNull()
    {
        _store.GetAsync(BotName, Arg.Any<CancellationToken>()).Returns((PaymentSettings?)null);

        Assert.That(await _service.CreateDonateButtonAsync(BotName, "en-US"), Is.Null);
    }

    [Test]
    public async Task CreateDonateButtonAsync_WhenTheSettingsCannotBeRead_ReturnsNull()
    {
        _store.GetAsync(BotName, Arg.Any<CancellationToken>()).ThrowsAsync(new PersistenceException("Could not read."));

        Assert.That(await _service.CreateDonateButtonAsync(BotName, "en-US"), Is.Null);
    }
}
