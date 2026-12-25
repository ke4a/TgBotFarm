using System.Net;
using BotFarm.IntegrationTests.Support;

namespace BotFarm.IntegrationTests.Host;

/// <summary>
/// Requests the dashboard pages as a signed-in admin's browser does before its live connection starts, and checks
/// that the server answers with the layout alone, without the page's cards and without asking Telegram for anything.
/// </summary>
[TestFixture]
public class DashboardFirstRenderTests
{
    private const string AdminUserName = "admin";
    private const string AdminPassword = "Integration#Pass1";

    private BotFarmAppFactory _app = null!;
    private HttpClient _browser = null!;

    [OneTimeSetUp]
    public async Task StartApp()
    {
        _app = await BotFarmAppFactory.CreateAsync();
        await _app.CreateAdminAsync(AdminUserName, AdminPassword);
        _browser = _app.CreateBrowser();
        var page = await _browser.GetStringAsync("/Account/Login");
        using var signedIn = await _browser.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = BotFarmAppFactory.GetAntiforgeryToken(page),
            ["UserName"] = AdminUserName,
            ["Password"] = AdminPassword,
            ["ReturnUrl"] = string.Empty
        }));
        Assert.That(signedIn.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
    }

    [OneTimeTearDown]
    public async Task StopApp()
    {
        _browser.Dispose();
        await _app.DisposeAsync();
    }

    [Test]
    public async Task BotPage_IsServedAsTheLayoutWithoutItsCardsAndAsksTelegramNothing()
    {
        var callsBefore = _app.Telegram.Calls.Count;

        var html = await _browser.GetStringAsync("/testbot/dashboard");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_app.Telegram.Calls.Skip(callsBefore).Select(call => call.Method), Is.Empty);
            Assert.That(html, Does.Contain("app-nav"));
            Assert.That(html, Does.Contain("Account/Logout"));
            Assert.That(html, Does.Not.Contain("card-header"));
            Assert.That(html, Does.Not.Contain(FakeTelegramApi.UsernameOf("TestBot")));
        }
    }

    [TestCase("/dashboard")]
    [TestCase("/dashboard/history")]
    public async Task AppPage_IsServedWithoutAskingTelegramAnything(string path)
    {
        var callsBefore = _app.Telegram.Calls.Count;

        using var response = await _browser.GetAsync(path);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(_app.Telegram.Calls.Skip(callsBefore).Select(call => call.Method), Is.Empty);
        }
    }
}
