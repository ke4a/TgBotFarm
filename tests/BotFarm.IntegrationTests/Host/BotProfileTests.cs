using System.Net;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace BotFarm.IntegrationTests.Host;

/// <summary>
/// Reads and changes TestBot's Telegram profile through the profile service of the running app, as the dashboard
/// does, while the bot is configured and enabled.
/// </summary>
[TestFixture]
public class BotProfileTests
{
    private const string BotName = "TestBot";
    private const string Administrator = "integration-test";

    private BotFarmAppFactory _app = null!;
    private IBotProfileService _profiles = null!;

    [OneTimeSetUp]
    public async Task StartApp()
    {
        _app = await BotFarmAppFactory.CreateAsync();
        _profiles = _app.Services.GetRequiredService<IBotProfileService>();
    }

    [OneTimeTearDown]
    public async Task StopApp()
    {
        await _app.DisposeAsync();
    }

    [Test]
    public void GetLanguages_ListsTheDefaultEntryThenTestBotLanguages()
    {
        var languages = _profiles.GetLanguages(BotName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(languages[0], Is.EqualTo(new BotProfileLanguage(string.Empty)));
            Assert.That(
                languages.Skip(1),
                Is.EquivalentTo(new[]
                {
                    new BotProfileLanguage("en"),
                    new BotProfileLanguage("ru"),
                    new BotProfileLanguage("uk")
                }));
        }
    }

    [Test]
    public async Task SavedDefaultText_IsReadBack()
    {
        var result = await _profiles.SaveTextsAsync(BotName, new BotProfileTextChange
        {
            ShortDescription = "  Answers test commands  ",
            ChangedBy = Administrator
        });

        Assert.That(result, Is.TypeOf<BotProfileSaveResult.Completed>());
        var outcomes = ((BotProfileSaveResult.Completed)result).Outcomes;
        var profile = await LoadAsync(string.Empty);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(outcomes, Is.EqualTo(new[]
            {
                new BotProfileFieldOutcome(BotProfileField.ShortDescription, true, null)
            }));
            Assert.That(profile.TelegramBotId, Is.EqualTo(long.Parse(_app.TokenOf(BotName).Split(':')[0])));
            Assert.That(profile.Username, Is.EqualTo(FakeTelegramApi.UsernameOf(BotName)));
            Assert.That(profile.ShortDescription, Is.EqualTo(new BotProfileText("Answers test commands", false)));
        }
    }

    [Test]
    public async Task SavedLanguageText_IsReadBackForThatLanguageAndOthersFallBackToTheDefault()
    {
        await SaveAsync(new BotProfileTextChange { Description = "Default description", ChangedBy = Administrator });

        await SaveAsync(new BotProfileTextChange
        {
            LanguageCode = "uk",
            Description = "Ukrainian description",
            ChangedBy = Administrator
        });

        var ukrainian = await LoadAsync("uk");
        var russian = await LoadAsync("ru");
        var defaultEntry = await LoadAsync(string.Empty);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ukrainian.Description, Is.EqualTo(new BotProfileText("Ukrainian description", false)));
            Assert.That(russian.Description, Is.EqualTo(new BotProfileText("Default description", true)));
            Assert.That(defaultEntry.Description, Is.EqualTo(new BotProfileText("Default description", false)));
        }
    }

    [Test]
    public async Task LoadAndSave_ChangeNeitherTheEnabledStateNorTheWebhook()
    {
        var botControl = _app.Services.GetRequiredService<IBotControlService>();
        var statusBefore = botControl.GetStatuses().Single(status => status.BotName == BotName);
        var webhookCallsBefore = WebhookCalls();

        await LoadAsync("en");
        await SaveAsync(new BotProfileTextChange { Name = "Renamed test bot", ChangedBy = Administrator });

        var chatId = TelegramUpdates.NewChatId();
        var update = TelegramUpdates.Message(TelegramUpdates.PrivateChat(chatId)).WithCommand("/start").AsUpdate();
        using var processed = await _app.SendUpdateAsync(BotName, update);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((await LoadAsync(string.Empty)).Name.Value, Is.EqualTo("Renamed test bot"));
            Assert.That(statusBefore.AppliedEnabled, Is.True);
            Assert.That(botControl.GetStatuses().Single(status => status.BotName == BotName), Is.EqualTo(statusBefore));
            Assert.That(botControl.CanProcessUpdates(BotName), Is.True);
            Assert.That(WebhookCalls(), Is.EqualTo(webhookCallsBefore));
            Assert.That(processed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(_app.Telegram.CallsTo(BotName, "sendMessage", chatId), Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task Photo_IsReadBackAfterItIsSetAndGoneAfterItIsRemoved()
    {
        // The signature of a PNG file, followed by bytes that stand for the image.
        byte[] photo = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

        var photoBefore = await _profiles.LoadPhotoAsync(BotName);
        var set = await _profiles.SetPhotoAsync(BotName, photo, Administrator);
        var photoAfterSet = await _profiles.LoadPhotoAsync(BotName);
        var removed = await _profiles.RemovePhotoAsync(BotName, Administrator);
        var photoAfterRemoval = await _profiles.LoadPhotoAsync(BotName);

        var saved = new BotProfilePhotoResult.Completed(new BotProfileFieldOutcome(BotProfileField.Photo, true, null));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(photoBefore, Is.Null);
            Assert.That(set, Is.EqualTo(saved));
            Assert.That(photoAfterSet?.Jpeg, Is.EqualTo(photo));
            Assert.That(removed, Is.EqualTo(saved));
            Assert.That(photoAfterRemoval, Is.Null);
        }
    }

    [Test]
    public async Task SavedSetting_IsReadBackAndTheSettingsNotInTheChangeStayAsTheyAre()
    {
        var saved = new BotProfileSettingsResult.Completed(
            new BotProfileFieldOutcome(BotProfileField.Settings, true, null));
        var atStart = (await LoadAsync(string.Empty)).Settings;

        var inlineModeOn = await _profiles.SaveSettingsAsync(BotName, new BotProfileSettingsChange
        {
            SupportsInlineQueries = true,
            ChangedBy = Administrator
        });
        var afterInlineMode = (await LoadAsync(string.Empty)).Settings;
        var groupsOff = await _profiles.SaveSettingsAsync(BotName, new BotProfileSettingsChange
        {
            CanJoinGroups = false,
            ChangedBy = Administrator
        });
        var afterGroups = (await LoadAsync("uk")).Settings;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(atStart, Is.EqualTo(new BotProfileSettings(true, false, false)));
            Assert.That(inlineModeOn, Is.EqualTo(saved));
            Assert.That(afterInlineMode, Is.EqualTo(new BotProfileSettings(true, false, true)));
            Assert.That(groupsOff, Is.EqualTo(saved));
            Assert.That(afterGroups, Is.EqualTo(new BotProfileSettings(false, false, true)));
            Assert.That(
                _app.Telegram.CallsTo(BotName, "setMySettings").Select(call => call.Parameters.ToJsonString()),
                Is.EqualTo(new[] { """{"supports_inline_queries":true}""", """{"can_join_groups":false}""" }));
        }
    }

    /// <summary>
    /// The requests TestBot has made so far that set or delete its webhook, in the order they were made.
    /// </summary>
    private List<string> WebhookCalls()
    {
        return _app.Telegram.Calls
            .Where(call => call.BotName == BotName && call.Method is "setWebhook" or "deleteWebhook")
            .Select(call => call.Method)
            .ToList();
    }

    private async Task<BotProfileView> LoadAsync(string languageCode)
    {
        var result = await _profiles.LoadAsync(BotName, languageCode);

        Assert.That(result, Is.TypeOf<BotProfileLoadResult.Loaded>());
        return ((BotProfileLoadResult.Loaded)result).View;
    }

    /// <summary>
    /// Saves <paramref name="change"/> and fails the test unless Telegram accepted every text in it.
    /// </summary>
    private async Task SaveAsync(BotProfileTextChange change)
    {
        var result = await _profiles.SaveTextsAsync(BotName, change);

        Assert.That(result, Is.TypeOf<BotProfileSaveResult.Completed>());
        Assert.That(((BotProfileSaveResult.Completed)result).Outcomes.Select(outcome => outcome.Saved), Is.All.True);
    }
}

/// <summary>
/// Asks the profile service of an app started without any stored bot settings for TestBot's Telegram profile.
/// </summary>
[TestFixture]
public class BotProfileWithoutSettingsTests
{
    private const string BotName = "TestBot";

    private BotFarmAppFactory _app = null!;

    [OneTimeSetUp]
    public async Task StartApp()
    {
        _app = await BotFarmAppFactory.CreateAsync(seedBotSettings: false);
    }

    [OneTimeTearDown]
    public async Task StopApp()
    {
        await _app.DisposeAsync();
    }

    [Test]
    public async Task BotWithoutSettings_HasNoProfileToReadOrChange()
    {
        var profiles = _app.Services.GetRequiredService<IBotProfileService>();

        var loaded = await profiles.LoadAsync(BotName, string.Empty);
        var saved = await profiles.SaveTextsAsync(
            BotName,
            new BotProfileTextChange { Name = "Renamed test bot", ChangedBy = "integration-test" });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(loaded, Is.TypeOf<BotProfileLoadResult.NotConfigured>());
            Assert.That(saved, Is.TypeOf<BotProfileSaveResult.NotConfigured>());
            Assert.That(_app.Telegram.Calls.Where(call => call.BotName == BotName), Is.Empty);
        }
    }
}
