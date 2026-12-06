using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Shared.Components;
using BotFarm.TestKit;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace BotFarm.Shared.UnitTests.Components;

/// <summary>
/// Opens <see cref="ChatInfoDialog"/> in a dialog provider over a substitute bot client and database, and checks
/// what it shows for each kind of chat, how it copes with failed requests, and what its action buttons return.
/// </summary>
[TestFixture]
public class ChatInfoDialogTests : AdminUiTestFixture
{
    private const string TestBotName = "TestBot";
    private const long ChatId = -1001234567890;
    private const long BotId = 123456789;
    private const string TelegramExceptionText = "Forbidden: TELEGRAM-EXCEPTION-TEXT";

    private BunitContext _context = default!;
    private IDatabaseService _databaseService = default!;
    private IBotService _botService = default!;
    private TelegramBotClient _client = default!;
    private ILogger<ChatInfoDialog> _logger = default!;

    [SetUp]
    public void SetUp()
    {
        _databaseService = Substitute.For<IDatabaseService>();
        _databaseService.GetChatSettingValues(ChatId).Returns([new ChatSettingValue("Language", "uk-UA")]);

        _client = TelegramBotClientFactory.CreateSubstitute();
        _botService = Substitute.For<IBotService>();
        _botService.Client.Returns(_client);
        SetUpGroup();

        var botRegistry = Substitute.For<IBotRegistry>();
        botRegistry.GetService<IDatabaseService>(TestBotName).Returns(_databaseService);
        botRegistry.GetService<IBotService>(TestBotName).Returns(_botService);
        _logger = Substitute.For<ILogger<ChatInfoDialog>>();

        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();
        _context.Services.AddSingleton(botRegistry);
        _context.Services.AddSingleton(_logger);
        _context.Render<MudPopoverProvider>();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public async Task ForAGroup_ShowsNameTypeAndId()
    {
        var (provider, _) = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Text(provider, ".chat-info-name"), Is.EqualTo("Weekend Hikers"));
            Assert.That(Text(provider, ".chat-info-type"), Is.EqualTo("Supergroup"));
            Assert.That(Text(provider, ".chat-info-forum"), Is.EqualTo("Forum"));
            Assert.That(Text(provider, ".chat-info-id"), Is.EqualTo(ChatId.ToString()));
        }
    }

    [Test]
    public async Task ShowsTheTypeAfterTheNameAndTheIdBelow()
    {
        var (provider, _) = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                provider.Find(".chat-info-title-row").Children.Select(child => Normalize(child.TextContent)),
                Is.EqualTo(new[] { "Weekend Hikers", "Supergroup", "Forum" }));
            Assert.That(provider.FindAll(".chat-info-sub .mud-chip"), Is.Empty);
            Assert.That(provider.FindAll(".chat-info-title-row .mud-tooltip-root"), Is.Empty);
        }
    }

    [Test]
    public async Task LongName_IsCutAsInTheChatListAndShownInFullInATooltip()
    {
        const string longName = "The Very Long Name Of A Telegram Group Chat About Everything";
        var chat = Group();
        chat.Title = longName;
        _client.SendRequest(Arg.Any<GetChatRequest>(), Arg.Any<CancellationToken>()).Returns(chat);

        var (provider, dialog) = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.Find(".chat-info-name").TextContent, Is.EqualTo(longName[..45].TrimEnd() + "…"));
            Assert.That(provider.FindAll(".chat-info-title-row .mud-tooltip-root"), Has.Count.EqualTo(1));
        }

        provider.Find(".chat-info-send").Click();
        Assert.That((await dialog.Result)!.Data, Is.EqualTo(new ChatInfoResult(ChatInfoAction.SendMessage, longName)));
    }

    [Test]
    public async Task ForAGroup_ShowsTheChatDetails()
    {
        var (provider, _) = await OpenAsync();

        var details = Fields(provider, ".chat-info-details");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(details["Username"], Is.EqualTo("@weekend_hikers"));
            Assert.That(provider.Find(".chat-info-username").GetAttribute("href"), Is.EqualTo("https://t.me/weekend_hikers"));
            Assert.That(details["Other usernames"], Is.EqualTo("@hikers"));
            Assert.That(details["Members"], Is.EqualTo(1234.ToString("N0")));
            Assert.That(details["Description"], Is.EqualTo("Trips every weekend"));
            Assert.That(details["Linked chat ID"], Is.EqualTo("-1009876543210"));
            Assert.That(details["Slow mode"], Is.EqualTo("30 s between messages"));
            Assert.That(details["Protected content"], Is.EqualTo("Yes"));
            Assert.That(details, Does.Not.ContainKey("Pinned message"));
            Assert.That(provider.Markup, Does.Not.Contain("Rules: be kind"), "message content is not shown");
        }
    }

    [Test]
    public async Task WhenTheBotIsAnOrdinaryMember_ShowsTheChatsMemberPermissionsAsTheBots()
    {
        _client.SendRequest(Arg.Any<GetChatMemberRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ChatMemberMember { User = BotUser() });

        var (provider, _) = await OpenAsync();

        var flags = FlagStates(provider, ".chat-info-bot");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Text(provider, ".chat-info-status"), Is.EqualTo("Member"));
            Assert.That(flags["Send messages"], Is.True);
            Assert.That(flags["Send media"], Is.False, "one kind of media is not allowed");
            Assert.That(flags["Pin messages"], Is.False);
            Assert.That(flags, Does.ContainKey("Manage topics"));
            Assert.That(flags, Does.Not.ContainKey("Delete messages"), "an administrator permission");
        }
    }

    [Test]
    public async Task WhenTheBotIsRestricted_ShowsItsOwnRestrictions()
    {
        _client.SendRequest(Arg.Any<GetChatMemberRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ChatMemberRestricted { User = BotUser(), IsMember = true, CanSendPolls = true });

        var (provider, _) = await OpenAsync();

        var flags = FlagStates(provider, ".chat-info-bot");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Text(provider, ".chat-info-status"), Is.EqualTo("Restricted"));
            Assert.That(flags["Send messages"], Is.False, "allowed for members, but not for the bot");
            Assert.That(flags["Send polls"], Is.True);
        }
    }

    [Test]
    public async Task WhenTheBotIsNotInTheChat_ShowsOnlyItsStatus()
    {
        _client.SendRequest(Arg.Any<GetChatMemberRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ChatMemberLeft { User = BotUser() });

        var (provider, _) = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Text(provider, ".chat-info-status"), Is.EqualTo("Not in the chat"));
            Assert.That(provider.FindAll(".chat-info-bot .chat-info-flag"), Is.Empty);
        }
    }

    [Test]
    public async Task MemberPermissionsAreNotListedAmongTheChatDetails()
    {
        var (provider, _) = await OpenAsync();

        Assert.That(provider.FindAll(".chat-info-details .chat-info-flag"), Is.Empty);
    }

    [Test]
    public async Task AdministratorsWithAUsernameAreLinked()
    {
        var (provider, _) = await OpenAsync();

        var links = provider.FindAll(".chat-info-admin-list a.chat-info-admin-username");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(links.Select(link => link.GetAttribute("href")), Is.EqualTo(new[] { "https://t.me/olena", "https://t.me/helper_bot" }));
            Assert.That(links.Select(link => link.GetAttribute("target")), Is.All.EqualTo("_blank"));
            Assert.That(provider.FindAll(".chat-info-admin-list li")[1].QuerySelectorAll("a"), Is.Empty, "no username, no link");
        }
    }

    [Test]
    public async Task ForAGroup_ShowsTheBotStatusAndAdminRights()
    {
        var (provider, _) = await OpenAsync();

        var flags = FlagStates(provider, ".chat-info-bot");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Text(provider, ".chat-info-status"), Is.EqualTo("Administrator"));
            Assert.That(flags["Delete messages"], Is.True);
            Assert.That(flags["Ban users"], Is.False);
            Assert.That(flags, Does.Not.ContainKey("Post messages"), "a channel-only right");
        }
        Assert.That(
            _client.ReceivedCalls().SelectMany(call => call.GetArguments()).OfType<GetChatMemberRequest>().Single().UserId,
            Is.EqualTo(BotId));
    }

    [Test]
    public async Task ForAChannel_ShowsChannelPermissions()
    {
        _client.SendRequest(Arg.Any<GetChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ChatFullInfo { Id = ChatId, Type = ChatType.Channel, Title = "News", Permissions = new ChatPermissions() });

        var (provider, _) = await OpenAsync();

        var botFlags = FlagStates(provider, ".chat-info-bot");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(botFlags, Does.ContainKey("Post messages").And.ContainKey("Edit messages"));
            Assert.That(botFlags, Does.Not.ContainKey("Ban users"));
        }
    }

    [Test]
    public async Task ForAGroup_ListsAdministratorsOwnerFirstThenPeopleThenBots()
    {
        var (provider, _) = await OpenAsync();

        var admins = provider.FindAll(".chat-info-admin-list li")
            .Select(item => string.Join(' ', item.Children.Select(child => Normalize(child.TextContent))))
            .ToList();
        Assert.That(admins, Is.EqualTo(new[]
        {
            "Olena Kovalenko @olena Owner Founder",
            "Andrii Shevchenko",
            "Helper Bot @helper_bot bot",
        }));
    }

    [Test]
    public async Task ShowsTheStoredSettings()
    {
        _databaseService.GetChatSettingValues(ChatId).Returns(
        [
            new ChatSettingValue("Language", "uk-UA"),
            new ChatSettingValue("Muted", null),
        ]);

        var (provider, _) = await OpenAsync();

        Assert.That(Fields(provider, ".chat-info-settings"), Is.EqualTo(new Dictionary<string, string>
        {
            ["Language"] = "uk-UA",
            ["Muted"] = "—",
        }));
    }

    [Test]
    public async Task WithoutStoredSettings_SaysSo()
    {
        _databaseService.GetChatSettingValues(ChatId).Returns((IReadOnlyList<ChatSettingValue>?)null);

        var (provider, _) = await OpenAsync();

        Assert.That(Text(provider, ".chat-info-no-settings"), Is.EqualTo("No settings are stored for this chat."));
    }

    [Test]
    public async Task WhenSettingsFailToLoad_ShowsAnErrorAndStillShowsTheChat()
    {
        _databaseService.GetChatSettingValues(ChatId).ThrowsAsync(new InvalidOperationException("db down"));

        var (provider, _) = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Text(provider, ".chat-info-settings .chat-info-part-error"), Is.EqualTo("Failed to load stored settings."));
            Assert.That(Text(provider, ".chat-info-name"), Is.EqualTo("Weekend Hikers"));
            Assert.That(_logger.LoggedEntries().Single(entry => entry.Level == LogLevel.Error).Exception, Is.TypeOf<InvalidOperationException>());
        }
    }

    [Test]
    public async Task ForAPrivateChat_ShowsBioAndAsksTelegramOnlyForTheChat()
    {
        _client.SendRequest(Arg.Any<GetChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ChatFullInfo { Id = 42, Type = ChatType.Private, FirstName = "Taras", LastName = "Melnyk", Bio = "Mountains" });

        var (provider, _) = await OpenAsync(42);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Text(provider, ".chat-info-name"), Is.EqualTo("Taras Melnyk"));
            Assert.That(Text(provider, ".chat-info-type"), Is.EqualTo("Private chat"));
            Assert.That(Fields(provider, ".chat-info-details"), Is.EqualTo(new Dictionary<string, string> { ["Bio"] = "Mountains" }));
            Assert.That(provider.FindAll(".chat-info-bot"), Is.Empty);
            Assert.That(provider.FindAll(".chat-info-admins"), Is.Empty);
            Assert.That(_client.ReceivedCalls().Count(call => call.GetMethodInfo().Name == nameof(TelegramBotClient.SendRequest)), Is.EqualTo(1));
        }
    }

    [TestCase(403, "Forbidden: bot was kicked from the supergroup chat", "The bot was removed from this chat.")]
    [TestCase(403, "Forbidden: bot was blocked by the user", "The user blocked the bot.")]
    [TestCase(403, "Forbidden: user is deactivated", "The user's account was deleted.")]
    [TestCase(403, "Forbidden: bot is not a member of the channel chat", "The bot is not a member of this chat.")]
    [TestCase(400, "Bad Request: chat not found", "Telegram cannot find this chat. It may have been deleted.")]
    [TestCase(403, "Forbidden: something new", "The bot has no access to this chat (code 403).")]
    public async Task ForAnUnreachableChat_ShowsTheReasonTheKnownNameAndTheSettings(int code, string description, string reason)
    {
        _client.SendRequest(Arg.Any<GetChatRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiRequestException(description, code));

        var (provider, _) = await OpenAsync(chatName: "Old Name");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Text(provider, ".chat-info-error"), Is.EqualTo(reason));
            Assert.That(Text(provider, ".chat-info-name"), Is.EqualTo("Old Name"));
            Assert.That(Fields(provider, ".chat-info-settings")["Language"], Is.EqualTo("uk-UA"));
            Assert.That(provider.FindAll(".chat-info-details"), Is.Empty);
            Assert.That(provider.Find(".chat-info-send").HasAttribute("disabled"), Is.True);
            Assert.That(provider.Find(".chat-info-delete").HasAttribute("disabled"), Is.False);
        }
    }

    [Test]
    public async Task WhenTheChatRequestFails_ShowsTheErrorCodeWithoutTheExceptionText()
    {
        _client.SendRequest(Arg.Any<GetChatRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiRequestException(TelegramExceptionText, 429));

        var (provider, _) = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Text(provider, ".chat-info-error"), Is.EqualTo("Telegram rejected the request (code 429)."));
            Assert.That(Text(provider, ".chat-info-name"), Is.EqualTo(ChatId.ToString()), "no name is known");
            Assert.That(provider.Markup, Does.Not.Contain("TELEGRAM-EXCEPTION-TEXT"));
            var logged = _logger.LoggedEntries().Single(entry => entry.Level == LogLevel.Error);
            Assert.That(logged.Exception, Is.TypeOf<ApiRequestException>());
            Assert.That(logged["ChatId"], Is.EqualTo(ChatId));
        }
    }

    [Test]
    public async Task WhenTheBotIsNotConfigured_SaysSo()
    {
        _botService.Client.Throws(new BotNotConfiguredException(TestBotName));

        var (provider, _) = await OpenAsync();

        Assert.That(Text(provider, ".chat-info-error"), Is.EqualTo("This bot is not configured. Enter its settings first."));
    }

    [Test]
    public async Task WhenOnePartFails_TheOtherPartsAreStillShown()
    {
        _client.SendRequest(Arg.Any<GetChatMemberCountRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiRequestException(TelegramExceptionText, 400));
        _client.SendRequest(Arg.Any<GetChatAdministratorsRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("network"));

        var (provider, _) = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Fields(provider, ".chat-info-details")["Members"], Is.EqualTo("Telegram rejected the request (code 400)."));
            Assert.That(Text(provider, ".chat-info-admins .chat-info-part-error"), Is.EqualTo("Failed to load."));
            Assert.That(Text(provider, ".chat-info-status"), Is.EqualTo("Administrator"));
            Assert.That(provider.Markup, Does.Not.Contain("TELEGRAM-EXCEPTION-TEXT"));
        }
    }

    [Test]
    public async Task WhileTheChatLoads_ShowsTheKnownNameAndAPlaceholder()
    {
        var chat = new TaskCompletionSource<ChatFullInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.SendRequest(Arg.Any<GetChatRequest>(), Arg.Any<CancellationToken>()).Returns(chat.Task);

        var (provider, _) = await OpenAsync(chatName: "Known Name", waitForChat: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Text(provider, ".chat-info-name"), Is.EqualTo("Known Name"));
            Assert.That(provider.FindAll(".chat-info-loading"), Has.Count.EqualTo(1));
            Assert.That(Fields(provider, ".chat-info-settings")["Language"], Is.EqualTo("uk-UA"));
        }

        chat.SetResult(Group());

        provider.WaitForNUnitAssertion(() =>
        {
            Assert.That(provider.FindAll(".chat-info-loading"), Is.Empty);
            Assert.That(Text(provider, ".chat-info-name"), Is.EqualTo("Weekend Hikers"));
        });
    }

    [Test]
    public async Task SendMessage_ClosesWithTheSendActionAndTheLoadedName()
    {
        var (provider, dialog) = await OpenAsync(chatName: "Old Name");

        provider.Find(".chat-info-send").Click();

        var result = await dialog.Result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result!.Canceled, Is.False);
            Assert.That(result.Data, Is.EqualTo(new ChatInfoResult(ChatInfoAction.SendMessage, "Weekend Hikers")));
        }
    }

    [Test]
    public async Task Delete_ClosesWithTheDeleteAction()
    {
        var (provider, dialog) = await OpenAsync();

        provider.Find(".chat-info-delete").Click();

        var result = await dialog.Result;
        Assert.That(result!.Data, Is.EqualTo(new ChatInfoResult(ChatInfoAction.Delete, "Weekend Hikers")));
    }

    [Test]
    public async Task FooterOffersSendAndDeleteAsIconButtonsThenClose()
    {
        var (provider, _) = await OpenAsync();

        var buttons = provider.FindAll(".mud-dialog-actions button");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                buttons.Select(button => button.GetAttribute("aria-label") ?? button.TextContent.Trim()),
                Is.EqualTo(new[] { "Send message", "Delete chat data", "Close" }));
            Assert.That(buttons.Take(2).Select(button => button.TextContent.Trim()), Is.All.Empty, "icon buttons carry no text");
        }
    }

    [Test]
    public async Task Close_ClosesWithoutAnAction()
    {
        var (provider, dialog) = await OpenAsync();

        provider.FindAll(".mud-dialog-actions button").Single(button => button.TextContent.Trim() == "Close").Click();

        var result = await dialog.Result;
        Assert.That(result!.Canceled, Is.True);
    }

    [Test]
    public async Task CopyId_CopiesTheChatId()
    {
        var (provider, _) = await OpenAsync();

        await provider.Find(".chat-info-sub button[aria-label='Copy ID']").ClickAsync(new());

        var copied = _context.JSInterop.Invocations
            .Single(invocation => invocation.Identifier == "navigator.clipboard.writeText")
            .Arguments.Single();
        Assert.That(copied, Is.EqualTo(ChatId.ToString()));
    }

    [Test]
    public async Task InRussian_ShowsRussianTexts()
    {
        using var _ = new CultureScope("ru-RU");

        var (provider, _) = await OpenAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Text(provider, ".chat-info-type"), Is.EqualTo("Супергруппа"));
            Assert.That(Text(provider, ".chat-info-status"), Is.EqualTo("Администратор"));
            Assert.That(Fields(provider, ".chat-info-details"), Does.ContainKey("Участники"));
            Assert.That(provider.Find(".chat-info-send").GetAttribute("aria-label"), Is.EqualTo("Отправить сообщение"));
            Assert.That(provider.Find(".chat-info-delete").GetAttribute("aria-label"), Is.EqualTo("Удалить данные чата"));
        }
    }

    private async Task<(IRenderedComponent<MudDialogProvider> Provider, IDialogReference Dialog)> OpenAsync(
        long chatId = ChatId,
        string? chatName = null,
        bool waitForChat = true)
    {
        if (chatId != ChatId)
        {
            _databaseService.GetChatSettingValues(chatId).Returns((IReadOnlyList<ChatSettingValue>?)null);
        }

        var provider = _context.Render<MudDialogProvider>();
        var dialogService = _context.Services.GetRequiredService<IDialogService>();
        var parameters = new DialogParameters<ChatInfoDialog>
        {
            { x => x.BotName, TestBotName },
            { x => x.ChatId, chatId },
            { x => x.ChatName, chatName },
        };
        var dialog = await provider.InvokeAsync(() => dialogService.ShowAsync<ChatInfoDialog>(null, parameters));
        provider.WaitForNUnitAssertion(() =>
        {
            Assert.That(provider.FindAll(".mud-dialog-content"), Has.Count.EqualTo(1));
            if (waitForChat)
            {
                Assert.That(provider.FindAll(".mud-skeleton"), Is.Empty);
            }
        });

        return (provider, dialog);
    }

    private void SetUpGroup()
    {
        _client.SendRequest(Arg.Any<GetChatRequest>(), Arg.Any<CancellationToken>()).Returns(Group());
        _client.SendRequest(Arg.Any<GetChatMemberCountRequest>(), Arg.Any<CancellationToken>()).Returns(1234);
        _client.SendRequest(Arg.Any<GetChatMemberRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ChatMemberAdministrator
            {
                User = new User { Id = BotId, IsBot = true, FirstName = "Test Bot" },
                CanDeleteMessages = true,
                CanPostMessages = true,
            });
        _client.SendRequest(Arg.Any<GetChatAdministratorsRequest>(), Arg.Any<CancellationToken>())
            .Returns(
            [
                new ChatMemberAdministrator { User = new User { Id = 3, IsBot = true, FirstName = "Helper Bot", Username = "helper_bot" } },
                new ChatMemberAdministrator { User = new User { Id = 2, FirstName = "Andrii", LastName = "Shevchenko" } },
                new ChatMemberOwner { User = new User { Id = 1, FirstName = "Olena", LastName = "Kovalenko", Username = "olena" }, CustomTitle = "Founder" },
            ]);
    }

    private static User BotUser() => new() { Id = BotId, IsBot = true, FirstName = "Test Bot" };

    private static ChatFullInfo Group() => new()
    {
        Id = ChatId,
        Type = ChatType.Supergroup,
        Title = "Weekend Hikers",
        IsForum = true,
        Username = "weekend_hikers",
        ActiveUsernames = ["weekend_hikers", "hikers"],
        Description = "Trips every weekend",
        LinkedChatId = -1009876543210,
        SlowModeDelay = 30,
        HasProtectedContent = true,
        PinnedMessage = new Message { Text = "Rules: be kind" },
        Permissions = new ChatPermissions
        {
            CanSendMessages = true,
            CanSendAudios = true,
            CanSendDocuments = true,
            CanSendPhotos = true,
            CanSendVideos = true,
            CanSendVideoNotes = true,
            CanSendVoiceNotes = false,
        },
    };

    private static string Text(IRenderedComponent<MudDialogProvider> provider, string selector) =>
        Normalize(provider.Find(selector).TextContent);

    private static string Normalize(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// The label and value pairs of the first-level list in the section matching <paramref name="section"/>.
    /// </summary>
    private static Dictionary<string, string> Fields(IRenderedComponent<MudDialogProvider> provider, string section)
    {
        var list = provider.Find($"{section} .chat-info-list");
        var labels = list.Children.Where(child => child.TagName == "DT").ToList();
        var values = list.Children.Where(child => child.TagName == "DD").ToList();
        return labels.Zip(values).ToDictionary(pair => Normalize(pair.First.TextContent), pair => Normalize(pair.Second.TextContent));
    }

    /// <summary>
    /// The yes or no facts listed in the section matching <paramref name="section"/>, by label.
    /// </summary>
    private static Dictionary<string, bool> FlagStates(IRenderedComponent<MudDialogProvider> provider, string section) =>
        provider.FindAll($"{section} .chat-info-flag").ToDictionary(
            flag => Normalize(flag.QuerySelector("span")!.TextContent),
            flag => flag.ClassList.Contains("chat-info-flag-on"));
}
