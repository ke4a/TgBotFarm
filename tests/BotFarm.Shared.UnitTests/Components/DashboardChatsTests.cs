using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Shared.Components;
using BotFarm.TestKit;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;

namespace BotFarm.Shared.UnitTests.Components;

/// <summary>
/// Renders <see cref="DashboardChats"/> over substitute services and drives the chat table, its row actions and the
/// card's buttons.
/// </summary>
[TestFixture]
public class DashboardChatsTests : AdminUiTestFixture
{
    private const string TestBotName = "TestBot";
    private const string TelegramExceptionText = "Bad Request: TELEGRAM-EXCEPTION-TEXT";
    private const string Unavailable = "⚠️ Unavailable";
    private const string NotConfigured = "This bot is not configured. Enter its settings first.";

    private BunitContext _context = default!;
    private IBotRegistry _botRegistry = default!;
    private IDatabaseService _databaseService = default!;
    private IBotService _botService = default!;
    private ILogger<DashboardChats> _logger = default!;
    private IDialogService _dialogService = default!;
    private IBroadcastService _broadcastService = default!;
    private IAdminHistory _history = default!;
    private List<AdminHistoryEntry> _entries = default!;

    private sealed record Row(int Number, long Id, string Name, bool Available);

    [SetUp]
    public void SetUp()
    {
        _databaseService = Substitute.For<IDatabaseService>();
        _databaseService.Name.Returns(TestBotName);
        _databaseService.GetAllChatIds().Returns([]);

        var client = TelegramBotClientFactory.CreateSubstitute();
        _botService = Substitute.For<IBotService>();
        _botService.Name.Returns(TestBotName);
        _botService.Client.Returns(client);
        SetUpChatTitles();

        _botRegistry = Substitute.For<IBotRegistry>();
        _botRegistry.GetService<IDatabaseService>(TestBotName).Returns(_databaseService);
        _botRegistry.GetService<IBotService>(TestBotName).Returns(_botService);
        _logger = Substitute.For<ILogger<DashboardChats>>();
        _dialogService = Substitute.For<IDialogService>();
        _broadcastService = Substitute.For<IBroadcastService>();

        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddSingleton(_botRegistry);
        _context.Services.AddSingleton(_logger);
        _context.Services.AddSingleton(_dialogService);
        _context.Services.AddSingleton(_broadcastService);
        _history = Substitute.For<IAdminHistory>();
        _entries = [];
        _history.RecordAsync(Arg.Do<AdminHistoryEntry>(_entries.Add));
        _context.Services.AddSingleton(_history);
        _context.AddAuthorization().SetAuthorized("admin");
        _context.Render<MudPopoverProvider>();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public async Task Render_ResolvesServicesFromRegistryByBotName()
    {
        Render();

        _botRegistry.Received(1).GetService<IDatabaseService>(TestBotName);
        _botRegistry.Received(1).GetService<IBotService>(TestBotName);
        await _databaseService.Received(1).GetAllChatIds();
    }

    [Test]
    public async Task Render_FetchesDetailsOnlyForTheChatsOnTheFirstPage()
    {
        _databaseService.GetAllChatIds().Returns(Enumerable.Range(1, 25).Select(i => (long)i));

        var cut = Render();

        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut), Has.Count.EqualTo(10)));
        await _databaseService.Received(1).GetAllChatIds();
        Assert.That(RequestedChatIds(), Is.EquivalentTo(Enumerable.Range(1, 10).Select(i => (long)i)));
    }

    [Test]
    public void Render_DoesNotShowAToast()
    {
        _databaseService.GetAllChatIds().Returns([1L]);

        var cut = Render();

        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut), Has.Count.EqualTo(1)));
        Assert.That(Snackbars(), Is.Empty);
    }

    [Test]
    public async Task Refresh_ShowsHowManyChatsWereFound()
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L]);
        var cut = RenderWithRows(2);

        await cut.InvokeAsync(() => HeaderButton(cut, "Refresh").ClickAsync(new MouseEventArgs()));

        cut.WaitForNUnitAssertion(() =>
            Assert.That(Snackbars().Select(s => (s.Message, s.Severity)), Is.EqualTo(new[] { ("Found 2 chats", Severity.Success) })));
    }

    [Test]
    public void Render_WhileChatIdsLoad_DisablesTheCardButtons()
    {
        var chatIds = new TaskCompletionSource<IEnumerable<long>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _databaseService.GetAllChatIds().Returns(chatIds.Task);

        var cut = Render();

        Assert.That(HeaderButtonsDisabled(cut), Is.EqualTo(new[] { true, true, true }));

        chatIds.SetResult([1L]);

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(HeaderButtonsDisabled(cut), Is.EqualTo(new[] { false, false, false }));
            Assert.That(Rows(cut), Is.EqualTo(new[] { new Row(1, 1, "Chat 1", true) }));
        });
    }

    [Test]
    public void Refresh_WhenLoadingFails_ShowsErrorEnablesButtonsAndEmptiesTable()
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        var cut = Render();
        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut), Has.Count.EqualTo(1)));
        _databaseService.GetAllChatIds().Throws(new Exception("Database error"));

        HeaderButton(cut, "Refresh").Click();

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(
                Snackbars().Select(s => (s.Message, s.Severity)),
                Is.EqualTo(new[] { ("Failed to load chats.", Severity.Error) }));
            Assert.That(Rows(cut), Is.Empty);
            Assert.That(cut.Markup, Does.Contain("No chats found."));
            Assert.That(PagerInfo(cut), Is.EqualTo("0-0 of 0"));
        });
        Assert.That(HeaderButtonsDisabled(cut), Is.EqualTo(new[] { false, false, false }));
    }

    [Test]
    public void NextPage_ShowsAndFetchesOnlyTheChatsOnThatPage()
    {
        _databaseService.GetAllChatIds().Returns(Enumerable.Range(1, 25).Select(i => (long)i));
        var cut = Render();
        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut), Has.Count.EqualTo(10)));

        PagerButton(cut, "Next page").Click();

        cut.WaitForNUnitAssertion(() =>
            Assert.That(Rows(cut).Select(r => r.Id), Is.EqualTo(Enumerable.Range(11, 10).Select(i => (long)i))));
        var rows = Rows(cut);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(PagerInfo(cut), Is.EqualTo("11-20 of 25"));
            Assert.That(rows[0].Number, Is.EqualTo(11));
            Assert.That(rows[0].Name, Is.EqualTo("Chat 11"));
            Assert.That(RequestedChatIds(), Is.EquivalentTo(Enumerable.Range(1, 20).Select(i => (long)i)));
        }
    }

    [Test]
    public void Render_WhenChatFetchFails_ShowsUnavailableRow()
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L]);
        _botService.Client.SendRequest(Arg.Is<GetChatRequest>(r => r.ChatId.Identifier == 1), Arg.Any<CancellationToken>())
            .Throws(new Exception("Chat not found"));
        _botService.Client.SendRequest(Arg.Is<GetChatRequest>(r => r.ChatId.Identifier == 2), Arg.Any<CancellationToken>())
            .Returns(new ChatFullInfo { Id = 2, Title = "Second" });

        var cut = Render();

        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut), Is.EqualTo(new[]
        {
            new Row(1, 1, Unavailable, false),
            new Row(2, 2, "Second", true),
        })));
    }

    [Test]
    public void PreviousPage_ShowsCachedNamesWithoutFetchingAgain()
    {
        _databaseService.GetAllChatIds().Returns(Enumerable.Range(1, 20).Select(i => (long)i));
        var cut = Render();
        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut), Has.Count.EqualTo(10)));
        PagerButton(cut, "Next page").Click();
        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut)[0].Id, Is.EqualTo(11)));

        PagerButton(cut, "Previous page").Click();

        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut)[0].Id, Is.EqualTo(1)));
        var rows = Rows(cut);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rows.Select(r => r.Name), Is.EqualTo(Enumerable.Range(1, 10).Select(i => $"Chat {i}")));
            Assert.That(rows.Select(r => r.Available), Is.All.True);
            Assert.That(RequestedChatIds(), Has.Count.EqualTo(20));
        }
    }

    [Test]
    public void Render_WhileNamesAreRead_ShowsEveryRowWithItsIdAndCompletesEachNameAsItArrives()
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L]);
        var pending = new[] { 1L, 2L }.ToDictionary(
            id => id,
            _ => new TaskCompletionSource<ChatFullInfo>(TaskCreationOptions.RunContinuationsAsynchronously));
        _botService.Client.SendRequest(Arg.Any<GetChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => pending[call.Arg<GetChatRequest>().ChatId.Identifier!.Value].Task);

        var cut = Render();

        cut.WaitForNUnitAssertion(() => Assert.That(ShownIds(cut), Is.EqualTo(new[] { 1L, 2L })));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(NamesLoading(cut), Is.EqualTo(new[] { true, true }));
            Assert.That(cut.FindAll(".chat-name"), Is.Empty);
            Assert.That(cut.FindAll("button[aria-label='Copy name']"), Is.Empty);
            Assert.That(RowButton(cut, 0, "Send message").HasAttribute("disabled"), Is.True);
            Assert.That(RowButton(cut, 0, "Delete chat data").HasAttribute("disabled"), Is.False);
            Assert.That(PagerInfo(cut), Is.EqualTo("1-2 of 2"));
        }

        pending[2].SetResult(new ChatFullInfo { Id = 2, Title = "Second" });

        cut.WaitForNUnitAssertion(() => Assert.That(NamesLoading(cut), Is.EqualTo(new[] { true, false })));
        Assert.That(ChatName(cut, 1).TextContent, Is.EqualTo("Second"));

        pending[1].SetException(new Exception("Chat not found"));

        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut), Is.EqualTo(new[]
        {
            new Row(1, 1, Unavailable, false),
            new Row(2, 2, "Second", true),
        })));
    }

    [Test]
    public void ReturningToAPage_ShowsTheNamesReadBeforeWithoutPlaceholders()
    {
        _databaseService.GetAllChatIds().Returns(Enumerable.Range(1, 11).Select(i => (long)i));
        var cut = Render();
        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut), Has.Count.EqualTo(10)));
        PagerButton(cut, "Next page").Click();
        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut)[0].Id, Is.EqualTo(11)));
        var held = new TaskCompletionSource<ChatFullInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        _botService.Client.SendRequest(Arg.Any<GetChatRequest>(), Arg.Any<CancellationToken>()).Returns(held.Task);

        PagerButton(cut, "Previous page").Click();

        cut.WaitForNUnitAssertion(() => Assert.That(ShownIds(cut), Has.Count.EqualTo(10)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(NamesLoading(cut), Is.All.False);
            Assert.That(Rows(cut).Select(row => row.Name), Is.EqualTo(Enumerable.Range(1, 10).Select(i => $"Chat {i}")));
            Assert.That(RequestedChatIds(), Has.Count.EqualTo(11));
        }
    }

    [Test]
    public void ReturningToAPage_RetriesAChatWhoseFetchFailed()
    {
        _databaseService.GetAllChatIds().Returns(Enumerable.Range(1, 11).Select(i => (long)i));
        var firstChatCalls = 0;
        _botService.Client.SendRequest(Arg.Is<GetChatRequest>(r => r.ChatId.Identifier == 1), Arg.Any<CancellationToken>())
            .Returns(_ => ++firstChatCalls == 1
                ? Task.FromException<ChatFullInfo>(new Exception("Chat not found"))
                : Task.FromResult(new ChatFullInfo { Id = 1, Title = "First" }));
        var cut = Render();
        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut), Has.Count.EqualTo(10)));
        var firstRow = Rows(cut)[0];
        PagerButton(cut, "Next page").Click();
        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut)[0].Id, Is.EqualTo(11)));

        PagerButton(cut, "Previous page").Click();

        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut)[0], Is.EqualTo(new Row(1, 1, "First", true))));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(firstRow, Is.EqualTo(new Row(1, 1, Unavailable, false)));
            Assert.That(firstChatCalls, Is.EqualTo(2));
            Assert.That(RequestedChatIds().Count(id => id == 2), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Refresh_FetchesTheChatNamesAgain()
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L]);
        var cut = Render();
        cut.WaitForNUnitAssertion(() => Assert.That(RequestedChatIds(), Has.Count.EqualTo(2)));

        await cut.InvokeAsync(() => HeaderButton(cut, "Refresh").ClickAsync(new MouseEventArgs()));

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(RequestedChatIds(), Has.Count.EqualTo(4));
            Assert.That(Rows(cut).Select(r => r.Name), Is.EqualTo(new[] { "Chat 1", "Chat 2" }));
        });
    }

    [Test]
    public void Render_KeepsOrderAndNumberingRegardlessOfCompletionOrder()
    {
        _databaseService.GetAllChatIds().Returns(Enumerable.Range(1, 20).Select(i => (long)i));
        var pending = Enumerable.Range(1, 20).ToDictionary(
            id => (long)id,
            _ => new TaskCompletionSource<ChatFullInfo>(TaskCreationOptions.RunContinuationsAsynchronously));
        _botService.Client.SendRequest(Arg.Any<GetChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => pending[call.Arg<GetChatRequest>().ChatId.Identifier!.Value].Task);
        var cut = Render();
        CompleteInReverse(1, 10);
        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut), Has.Count.EqualTo(10)));

        PagerButton(cut, "Next page").Click();
        CompleteInReverse(11, 20);

        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut)[0].Id, Is.EqualTo(11)));
        var rows = Rows(cut);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rows.Select(r => r.Id), Is.EqualTo(Enumerable.Range(11, 10).Select(i => (long)i)));
            Assert.That(rows.Select(r => r.Number), Is.EqualTo(Enumerable.Range(11, 10)));
            Assert.That(rows.Select(r => r.Name), Is.EqualTo(Enumerable.Range(11, 10).Select(i => $"Chat {i}")));
        }

        // Answers the requests for the chats first to last out of order: the latest of the waiting ones is
        // answered while at least two wait, so the first chat is answered last.
        void CompleteInReverse(int first, int last)
        {
            var unanswered = Enumerable.Range(first, last - first + 1).Select(id => (long)id).ToHashSet();
            while (unanswered.Count > 0)
            {
                var waiting = new List<long>();
                var enoughWaiting = SpinWait.SpinUntil(
                    () =>
                    {
                        waiting = RequestedChatIds().Where(unanswered.Contains).ToList();
                        return waiting.Count >= Math.Min(2, unanswered.Count);
                    },
                    TimeSpan.FromSeconds(5));
                Assert.That(enoughWaiting, Is.True, $"Only chats [{string.Join(", ", waiting)}] were requested.");
                var id = waiting.Max();
                unanswered.Remove(id);
                pending[id].SetResult(new ChatFullInfo { Id = id, Title = $"Chat {id}" });
            }
        }
    }

    [Test]
    public async Task CopyId_WritesTheIdAndShowsConfirmation()
    {
        _databaseService.GetAllChatIds().Returns([900000001L]);
        var cut = RenderWithRows(1);

        await RowButton(cut, 0, "Copy ID").ClickAsync(new MouseEventArgs());

        var copied = _context.JSInterop.Invocations
            .Single(i => i.Identifier == "navigator.clipboard.writeText")
            .Arguments.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(copied, Is.EqualTo("900000001"));
            Assert.That(Snackbars().Select(s => (s.Message, s.Severity)), Is.EqualTo(new[] { ("ID copied", Severity.Info) }));
        }
    }

    [Test]
    public async Task CopyName_WhenClipboardFails_ShowsErrorSnackbar()
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        _context.JSInterop.SetupVoid("navigator.clipboard.writeText", _ => true)
            .SetException(new JSException("Clipboard blocked"));
        var cut = RenderWithRows(1);

        await RowButton(cut, 0, "Copy name").ClickAsync(new MouseEventArgs());

        Assert.That(
            Snackbars().Select(s => (s.Message, s.Severity)),
            Is.EqualTo(new[] { ("Failed to copy Name", Severity.Error) }));
    }

    [Test]
    public async Task SendMessage_OpensSendMessageDialogForChat()
    {
        _databaseService.GetAllChatIds().Returns([123L]);
        _botService.Client.SendRequest(Arg.Any<GetChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ChatFullInfo { Id = 123, Title = "Test Chat" });
        var cut = RenderWithRows(1);

        await RowButton(cut, 0, "Send message").ClickAsync(new MouseEventArgs());

        await _dialogService.Received(1).ShowAsync<SendMessageDialog>(
            Arg.Any<string?>(),
            Arg.Is<DialogParameters>(p =>
                (string)p[nameof(SendMessageDialog.BotName)]! == TestBotName &&
                (long)p[nameof(SendMessageDialog.ChatId)]! == 123 &&
                (string)p[nameof(SendMessageDialog.ChatName)]! == "Test Chat"),
            Arg.Any<DialogOptions?>());
    }

    [Test]
    public async Task ChatName_WhenClicked_OpensChatInfoDialogForChat()
    {
        _databaseService.GetAllChatIds().Returns([123L]);
        var cut = RenderWithRows(1);

        await ChatName(cut, 0).ClickAsync(new MouseEventArgs());

        await _dialogService.Received(1).ShowAsync<ChatInfoDialog>(
            Arg.Any<string?>(),
            Arg.Is<DialogParameters>(p =>
                (string)p[nameof(ChatInfoDialog.BotName)]! == TestBotName &&
                (long)p[nameof(ChatInfoDialog.ChatId)]! == 123 &&
                (string)p[nameof(ChatInfoDialog.ChatName)]! == "Chat 123"),
            Arg.Any<DialogOptions?>());
    }

    [Test]
    public void Render_OffersOnlySendAndDeleteAsRowActions()
    {
        _databaseService.GetAllChatIds().Returns([123L]);
        var cut = RenderWithRows(1);

        var actions = cut.FindAll("tbody tr")[0].QuerySelectorAll("td[data-label='Actions'] button");
        Assert.That(
            actions.Select(button => button.GetAttribute("aria-label")),
            Is.EqualTo(new[] { "Send message", "Delete chat data" }));
    }

    [Test]
    public async Task ChatName_ForAnUnavailableChat_OpensTheDialogWithoutAName()
    {
        _databaseService.GetAllChatIds().Returns([123L]);
        SetupGetChat(new Dictionary<long, Exception> { [123] = new ApiRequestException("Forbidden: bot was kicked", 403) });
        var cut = RenderWithRows(1);

        await ChatName(cut, 0).ClickAsync(new MouseEventArgs());

        await _dialogService.Received(1).ShowAsync<ChatInfoDialog>(
            Arg.Any<string?>(),
            Arg.Is<DialogParameters>(p =>
                (long)p[nameof(ChatInfoDialog.ChatId)]! == 123 &&
                p[nameof(ChatInfoDialog.ChatName)] == null),
            Arg.Any<DialogOptions?>());
    }

    [Test]
    public async Task ChatName_WhenSendMessageIsChosen_OpensSendMessageDialogWithTheNameFromTheDialog()
    {
        _databaseService.GetAllChatIds().Returns([123L]);
        var cut = RenderWithRows(1);
        SetupInfoDialog(DialogResult.Ok(new ChatInfoResult(ChatInfoAction.SendMessage, "Fresh Name")));

        await ChatName(cut, 0).ClickAsync(new MouseEventArgs());

        await _dialogService.Received(1).ShowAsync<SendMessageDialog>(
            Arg.Any<string?>(),
            Arg.Is<DialogParameters>(p =>
                (long)p[nameof(SendMessageDialog.ChatId)]! == 123 &&
                (string)p[nameof(SendMessageDialog.ChatName)]! == "Fresh Name"),
            Arg.Any<DialogOptions?>());
    }

    [Test]
    public async Task ChatName_WhenDeleteIsChosen_AsksForConfirmationAndDeletesTheChat()
    {
        _databaseService.GetAllChatIds().Returns([123L], Array.Empty<long>());
        var cut = RenderWithRows(1);
        SetupInfoDialog(DialogResult.Ok(new ChatInfoResult(ChatInfoAction.Delete, "Chat 123")));
        SetupConfirmation(true);

        await ChatName(cut, 0).ClickAsync(new MouseEventArgs());

        await _dialogService.Received(1).ShowMessageBoxAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DialogOptions>());
        await _databaseService.Received(1).DeleteChat(123);
    }

    [Test]
    public async Task ChatName_WhenClosedWithoutAnAction_DoesNothingElse()
    {
        _databaseService.GetAllChatIds().Returns([123L]);
        var cut = RenderWithRows(1);
        SetupInfoDialog(DialogResult.Cancel());

        await ChatName(cut, 0).ClickAsync(new MouseEventArgs());

        await _dialogService.DidNotReceive().ShowAsync<SendMessageDialog>(
            Arg.Any<string?>(), Arg.Any<DialogParameters>(), Arg.Any<DialogOptions?>());
        await _databaseService.DidNotReceive().DeleteChat(Arg.Any<long>());
    }

    [Test]
    public async Task DeleteChat_WhenConfirmed_DeletesChatAndReloadsIds()
    {
        _databaseService.GetAllChatIds().Returns([123L], Array.Empty<long>());
        SetupConfirmation(true);
        var cut = RenderWithRows(1);

        await RowButton(cut, 0, "Delete chat data").ClickAsync(new MouseEventArgs());

        await _databaseService.Received(1).DeleteChat(123);
        await _databaseService.Received(2).GetAllChatIds();
        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut), Is.Empty));
        Assert.That(
            Snackbars().Select(s => (s.Message, s.Severity)),
            Is.EqualTo(new[] { ("Chat 123 deleted", Severity.Success) }));
    }

    [Test]
    public async Task DeleteChat_WhenCancelled_DeletesNothing()
    {
        _databaseService.GetAllChatIds().Returns([123L]);
        SetupConfirmation(null);
        var cut = RenderWithRows(1);

        await RowButton(cut, 0, "Delete chat data").ClickAsync(new MouseEventArgs());

        await _dialogService.Received(1).ShowMessageBoxAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DialogOptions>());
        await _databaseService.DidNotReceive().DeleteChat(Arg.Any<long>());
    }

    [Test]
    public async Task DeleteChat_WhenDeletionFails_ShowsError()
    {
        _databaseService.GetAllChatIds().Returns([123L]);
        _databaseService.DeleteChat(123).ThrowsAsync(new InvalidOperationException("db down"));
        SetupConfirmation(true);
        var cut = RenderWithRows(1);

        await RowButton(cut, 0, "Delete chat data").ClickAsync(new MouseEventArgs());

        Assert.That(
            Snackbars().Select(s => (s.Message, s.Severity)),
            Is.EqualTo(new[] { ("Failed to delete chat 123.", Severity.Error) }));
    }

    [Test]
    public async Task CleanUp_WhenConfirmed_DeletesOnlyUnreachableChats()
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L, 3L, 4L]);
        var cut = RenderWithRows(4);
        SetupGetChat(new Dictionary<long, Exception>
        {
            [2] = new ApiRequestException("Forbidden: bot was kicked from the group chat", 403),
            [3] = new ApiRequestException("Bad Request: chat not found", 400),
            [4] = new ApiRequestException("Too Many Requests", 429),
        });
        SetupConfirmation(true);

        await HeaderButton(cut, "Clean up unreachable chats").ClickAsync(new MouseEventArgs());

        await _databaseService.Received(1).DeleteChat(2);
        await _databaseService.Received(1).DeleteChat(3);
        await _databaseService.DidNotReceive().DeleteChat(1);
        await _databaseService.DidNotReceive().DeleteChat(4);
        await _dialogService.Received(1).ShowMessageBoxAsync(
            Arg.Any<string>(),
            Arg.Is<string>(m => m.StartsWith("2 of 4 chat(s) are unreachable") && m.Contains("1 chat(s) could not be checked")),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<DialogOptions>());
        Assert.That(
            Snackbars().Select(s => (s.Message, s.Severity)),
            Does.Contain(("Deleted 2 unreachable chat(s)", Severity.Success)));
    }

    [Test]
    public async Task CleanUp_WhenCancelled_DeletesNothing()
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        var cut = RenderWithRows(1);
        SetupGetChat(new Dictionary<long, Exception> { [1] = new ApiRequestException("Forbidden", 403) });
        SetupConfirmation(false);

        await HeaderButton(cut, "Clean up unreachable chats").ClickAsync(new MouseEventArgs());

        await _dialogService.Received(1).ShowMessageBoxAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DialogOptions>());
        await _databaseService.DidNotReceive().DeleteChat(Arg.Any<long>());
    }

    [Test]
    public async Task CleanUp_WhenAllReachable_SkipsConfirmation()
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L]);
        var cut = RenderWithRows(2);

        await HeaderButton(cut, "Clean up unreachable chats").ClickAsync(new MouseEventArgs());

        await _dialogService.DidNotReceiveWithAnyArgs().ShowMessageBoxAsync(default!, default(string)!, default!, default, default, default);
        await _databaseService.DidNotReceive().DeleteChat(Arg.Any<long>());
        Assert.That(
            Snackbars().Select(s => (s.Message, s.Severity)),
            Is.EqualTo(new[] { ("No unreachable chats found.", Severity.Info) }));
    }

    [Test]
    public async Task Broadcast_WhenComposedAndConfirmed_SendsMessageToAllChats()
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L, 3L]);
        SetupBroadcastDialog(DialogResult.Ok("<b>Hi</b>"));
        _broadcastService.Broadcast(TestBotName, Arg.Any<IReadOnlyCollection<long>>(), "<b>Hi</b>", Arg.Any<IProgress<int>?>(), Arg.Any<CancellationToken>())
            .Returns(new BroadcastResult(3, [], []));
        var cut = RenderWithRows(3);

        await HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());

        await _broadcastService.Received(1).Broadcast(
            TestBotName,
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.SequenceEqual(new long[] { 1, 2, 3 })),
            "<b>Hi</b>",
            Arg.Any<IProgress<int>?>(),
            Arg.Any<CancellationToken>());
        Assert.That(
            Snackbars().Select(s => (s.Message, s.Severity)),
            Is.EqualTo(new[] { ("Message sent to 3 of 3 chat(s)", Severity.Success) }));
    }

    [Test]
    public async Task Broadcast_WhileSending_ShowsProgressAndDisablesTheCardButtons()
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L]);
        SetupBroadcastDialog(DialogResult.Ok("Hi"));
        var pending = new TaskCompletionSource<BroadcastResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _broadcastService.Broadcast(TestBotName, Arg.Any<IReadOnlyCollection<long>>(), "Hi", Arg.Any<IProgress<int>?>(), Arg.Any<CancellationToken>())
            .Returns(pending.Task);
        var cut = RenderWithRows(2);

        var broadcast = HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Sending messages: 0 / 2"));
            Assert.That(HeaderButtonsDisabled(cut), Is.EqualTo(new[] { true, true, true }));
        });

        pending.SetResult(new BroadcastResult(2, [], []));
        await broadcast;

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Not.Contain("Sending messages"));
            Assert.That(HeaderButtonsDisabled(cut), Is.EqualTo(new[] { false, false, false }));
        });
    }

    [Test]
    public async Task Broadcast_OpensEditorWithConfirmingSubmitHandler()
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L]);
        DialogParameters? shown = null;
        var reference = Substitute.For<IDialogReference>();
        reference.Result.Returns(DialogResult.Cancel());
        _dialogService.ShowAsync<SendMessageDialog>(Arg.Any<string?>(), Arg.Do<DialogParameters>(p => shown = p), Arg.Any<DialogOptions?>())
            .Returns(reference);
        SetupConfirmation(false);
        var cut = RenderWithRows(2);

        await HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());
        var handler = (Func<string, Task<bool>>)shown![nameof(SendMessageDialog.SubmitHandler)]!;
        var accepted = await handler("Hi");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(accepted, Is.False);
            Assert.That(shown[nameof(SendMessageDialog.Title)], Is.EqualTo("Send message to all 2 chat(s)"));
            Assert.That(shown[nameof(SendMessageDialog.SendText)], Is.EqualTo("Send to all"));
        }

        await _dialogService.Received(1).ShowMessageBoxAsync(
            "Send message to all chats",
            Arg.Is<string>(m => m.Contains("all 2 chat(s)")),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<DialogOptions>());
    }

    [Test]
    public async Task Broadcast_WhenEditorCancelled_SendsNothing()
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        SetupBroadcastDialog(DialogResult.Cancel());
        var cut = RenderWithRows(1);

        await HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());

        await _dialogService.Received(1).ShowAsync<SendMessageDialog>(
            Arg.Any<string?>(), Arg.Any<DialogParameters>(), Arg.Any<DialogOptions?>());
        await _broadcastService.DidNotReceiveWithAnyArgs().Broadcast(default!, default!, default!, default, default);
    }

    [Test]
    public async Task Broadcast_WhenNoChats_DoesNotOpenEditor()
    {
        var cut = Render();
        cut.WaitForNUnitAssertion(() => Assert.That(cut.Markup, Does.Contain("No chats found.")));

        await HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());

        await _dialogService.DidNotReceiveWithAnyArgs().ShowAsync<SendMessageDialog>(default, default(DialogParameters)!, default);
        Assert.That(
            Snackbars().Select(s => (s.Message, s.Severity)),
            Is.EqualTo(new[] { ("No chats to send to", Severity.Info) }));
    }

    [Test]
    public async Task Broadcast_WhenSomeChatsFail_ShowsWarningWithCounts()
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L, 3L, 4L]);
        SetupBroadcastDialog(DialogResult.Ok("Hi"));
        _broadcastService.Broadcast(TestBotName, Arg.Any<IReadOnlyCollection<long>>(), "Hi", Arg.Any<IProgress<int>?>(), Arg.Any<CancellationToken>())
            .Returns(new BroadcastResult(1, [2L, 3L], [4L]));
        var cut = RenderWithRows(4);

        await HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());

        Assert.That(
            Snackbars().Select(s => (s.Message, s.Severity)),
            Is.EqualTo(new[]
            {
                ("Message sent to 1 of 4 chat(s); 2 unreachable (use clean-up to remove them), 1 failed (see logs)",
                    Severity.Warning),
            }));
    }

    [Test]
    public async Task Broadcast_WhenBroadcastThrows_ShowsError()
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        SetupBroadcastDialog(DialogResult.Ok("Hi"));
        _broadcastService.Broadcast(TestBotName, Arg.Any<IReadOnlyCollection<long>>(), "Hi", Arg.Any<IProgress<int>?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Bot not found"));
        var cut = RenderWithRows(1);

        await HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());

        Assert.That(
            Snackbars().Select(s => (s.Message, s.Severity)),
            Is.EqualTo(new[] { ("Failed to send message to all chats.", Severity.Error) }));
    }

    [Test]
    public void Render_WhenBotIsNotConfigured_ShowsNotConfiguredInsteadOfAnError()
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L]);
        _botService.Client.Returns(_ => throw new BotNotConfiguredException(TestBotName));

        var cut = Render();

        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut), Has.Count.EqualTo(2)));
        // The warning follows the last name without another render, so it is polled for.
        Assert.That(
            () => Snackbars().Select(s => (s.Message, s.Severity)),
            Is.EqualTo(new[] { (NotConfigured, Severity.Warning) }).After(5000, 20));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Rows(cut).Select(row => row.Available), Is.All.False);
            Assert.That(_logger.LoggedEntries().Where(entry => entry.Level == LogLevel.Error), Is.Empty);
        }
    }

    [Test]
    public async Task CleanUp_WhenBotIsNotConfigured_ShowsNotConfiguredAndDeletesNothing()
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L]);
        var cut = RenderWithRows(2);
        _botService.Client.Returns(_ => throw new BotNotConfiguredException(TestBotName));

        await HeaderButton(cut, "Clean up unreachable chats").ClickAsync(new MouseEventArgs());

        Assert.That(
            Snackbars().Select(s => (s.Message, s.Severity)),
            Is.EqualTo(new[] { (NotConfigured, Severity.Warning) }));
        await _dialogService.DidNotReceiveWithAnyArgs().ShowMessageBoxAsync(default!, default(string)!, default!, default, default, default);
        await _databaseService.DidNotReceiveWithAnyArgs().DeleteChat(default);
    }

    [Test]
    public async Task Broadcast_WhenBotIsNotConfigured_ShowsNotConfiguredInsteadOfAnError()
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        SetupBroadcastDialog(DialogResult.Ok("Hi"));
        _broadcastService.Broadcast(TestBotName, Arg.Any<IReadOnlyCollection<long>>(), "Hi", Arg.Any<IProgress<int>?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new BotNotConfiguredException(TestBotName));
        var cut = RenderWithRows(1);

        await HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());

        Assert.That(
            Snackbars().Select(s => (s.Message, s.Severity)),
            Is.EqualTo(new[] { (NotConfigured, Severity.Warning) }));
    }

    [Test]
    public async Task Broadcast_WhenPageClosedMidway_FinishesWithoutTouchingPage()
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L]);
        SetupBroadcastDialog(DialogResult.Ok("Hi"));
        var pending = new TaskCompletionSource<BroadcastResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _broadcastService.Broadcast(TestBotName, Arg.Any<IReadOnlyCollection<long>>(), "Hi", Arg.Any<IProgress<int>?>(), Arg.Any<CancellationToken>())
            .Returns(pending.Task);
        var cut = RenderWithRows(2);

        var broadcast = HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());
        cut.WaitForNUnitAssertion(() => Assert.That(cut.Markup, Does.Contain("Sending messages")));
        await _context.DisposeComponentsAsync();
        pending.SetResult(new BroadcastResult(2, [], []));
        await broadcast;

        await _broadcastService.Received(1).Broadcast(
            TestBotName,
            Arg.Any<IReadOnlyCollection<long>>(),
            "Hi",
            Arg.Any<IProgress<int>?>(),
            Arg.Is<CancellationToken>(t => !t.CanBeCanceled));
        Assert.That(Snackbars().Where(s => s.Message?.StartsWith("Message sent") == true), Is.Empty);
    }

    [Test]
    public void Render_WhenTelegramRejectsAChat_ShowsItUnavailableAndLogsTheException()
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        _botService.Client.SendRequest(Arg.Any<GetChatRequest>(), Arg.Any<CancellationToken>())
            .Throws(new ApiRequestException(TelegramExceptionText, 400));

        var cut = Render();

        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut), Is.EqualTo(new[] { new Row(1, 1, Unavailable, false) })));
        AssertTelegramFailureLogged(nameof(ApiRequestException), 400, chatId: 1L);
        AssertNoSnackbarContains(TelegramExceptionText);
    }

    [Test]
    public async Task CleanUp_WhenTelegramFailsForAChat_LogsTheException()
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        var cut = RenderWithRows(1);
        SetupGetChat(new Dictionary<long, Exception> { [1] = new ApiRequestException(TelegramExceptionText, 429) });

        await HeaderButton(cut, "Clean up unreachable chats").ClickAsync(new MouseEventArgs());

        AssertTelegramFailureLogged(nameof(ApiRequestException), 429, chatId: 1L);
        AssertNoSnackbarContains(TelegramExceptionText);
        await _databaseService.DidNotReceive().DeleteChat(Arg.Any<long>());
    }

    [Test]
    public async Task Broadcast_WhenTelegramRejectsTheRequest_ShowsTheErrorCodeWithoutTheExceptionText()
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        SetupBroadcastDialog(DialogResult.Ok("Hi"));
        _broadcastService.Broadcast(TestBotName, Arg.Any<IReadOnlyCollection<long>>(), "Hi", Arg.Any<IProgress<int>?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiRequestException(TelegramExceptionText, 403));
        var cut = RenderWithRows(1);

        await HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());

        Assert.That(
            Snackbars().Select(s => (s.Message, s.Severity)),
            Is.EqualTo(new[] { ("Telegram rejected the request (code 403).", Severity.Error) }));
        AssertTelegramFailureLogged(nameof(ApiRequestException), 403);
        AssertNoSnackbarContains(TelegramExceptionText);
    }

    [Test]
    public async Task Broadcast_WhenTelegramCannotBeReached_ShowsUnreachableWithoutTheExceptionText()
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        SetupBroadcastDialog(DialogResult.Ok("Hi"));
        _broadcastService.Broadcast(TestBotName, Arg.Any<IReadOnlyCollection<long>>(), "Hi", Arg.Any<IProgress<int>?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RequestException(TelegramExceptionText, new HttpRequestException(TelegramExceptionText)));
        var cut = RenderWithRows(1);

        await HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());

        Assert.That(
            Snackbars().Select(s => (s.Message, s.Severity)),
            Is.EqualTo(new[] { ("Telegram could not be reached.", Severity.Error) }));
        AssertTelegramFailureLogged(nameof(RequestException), null);
        AssertNoSnackbarContains(TelegramExceptionText);
    }

    [TestCase(2, 0, 0, AdminHistoryResult.Done, null)]
    [TestCase(1, 1, 0, AdminHistoryResult.Partial, "SomeChatsFailed")]
    [TestCase(1, 0, 1, AdminHistoryResult.Partial, "SomeChatsFailed")]
    [TestCase(0, 1, 1, AdminHistoryResult.Failed, "AllChatsFailed")]
    public async Task Broadcast_IsRecordedWithItsCounts(
        int sent,
        int unreachable,
        int failed,
        AdminHistoryResult result,
        string? reason)
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L]);
        SetupBroadcastDialog(DialogResult.Ok("MESSAGE-TEXT"));
        SetupBroadcast().Returns(new BroadcastResult(
            sent,
            Enumerable.Repeat(1L, unreachable).ToList(),
            Enumerable.Repeat(2L, failed).ToList()));
        var cut = RenderWithRows(2);

        await HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());

        var entry = AssertRecorded("message.broadcast", result, reason);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Target, Is.Null);
            Assert.That(entry.Details, Is.EqualTo(new[]
            {
                new AdminHistoryDetail("sent", sent.ToString()),
                new AdminHistoryDetail("unreachable", unreachable.ToString()),
                new AdminHistoryDetail("failed", failed.ToString()),
            }));
            Assert.That(entry.ToString(), Does.Not.Contain("MESSAGE-TEXT"));
        }
    }

    [Test]
    public async Task Broadcast_WhenItThrows_IsRecordedAsFailedWithTheReason()
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        SetupBroadcastDialog(DialogResult.Ok("MESSAGE-TEXT"));
        SetupBroadcast().ThrowsAsync(new InvalidOperationException("Bot not found"));
        var cut = RenderWithRows(1);

        await HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());

        var entry = AssertRecorded("message.broadcast", AdminHistoryResult.Failed, "Unexpected");
        Assert.That(entry.Details, Is.Empty);
    }

    [Test]
    public async Task Broadcast_WhenTelegramRejectsIt_IsRecordedWithTheTelegramError()
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        SetupBroadcastDialog(DialogResult.Ok("Hi"));
        SetupBroadcast().ThrowsAsync(new ApiRequestException(TelegramExceptionText, 403));
        var cut = RenderWithRows(1);

        await HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());

        var entry = AssertRecorded("message.broadcast", AdminHistoryResult.Failed, "RefusedByTelegram");
        Assert.That(entry.Details, Is.EqualTo(new[] { new AdminHistoryDetail("telegram-error", "403") }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Broadcast_WhenRefused_RecordsNothing(bool alreadyRunning)
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        SetupBroadcastDialog(DialogResult.Ok("Hi"));
        SetupBroadcast().ThrowsAsync(alreadyRunning
            ? new BotControlBusyException(TestBotName)
            : new BotNotConfiguredException(TestBotName));
        var cut = RenderWithRows(1);

        await HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task Broadcast_WhenCancelledOrWithoutChats_RecordsNothing()
    {
        SetupBroadcastDialog(DialogResult.Cancel());
        var cut = Render();
        cut.WaitForNUnitAssertion(() => Assert.That(cut.Markup, Does.Contain("No chats found.")));

        await HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());
        _databaseService.GetAllChatIds().Returns([1L]);
        await HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task Broadcast_ThatEndsAfterThePageIsClosed_IsRecorded()
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L]);
        SetupBroadcastDialog(DialogResult.Ok("Hi"));
        var pending = new TaskCompletionSource<BroadcastResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        SetupBroadcast().Returns(pending.Task);
        var cut = RenderWithRows(2);

        var broadcast = HeaderButton(cut, "Send message to all chats").ClickAsync(new MouseEventArgs());
        cut.WaitForNUnitAssertion(() => Assert.That(cut.Markup, Does.Contain("Sending messages")));
        await _context.DisposeComponentsAsync();
        pending.SetResult(new BroadcastResult(2, [], []));
        await broadcast;

        AssertRecorded("message.broadcast", AdminHistoryResult.Done, null);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task DeleteChat_IsRecordedWithTheChatAndItsNameWhenKnown(bool nameKnown)
    {
        _databaseService.GetAllChatIds().Returns([-100123L]);
        if (!nameKnown)
        {
            SetupGetChat(new Dictionary<long, Exception> { [-100123] = new ApiRequestException("Forbidden", 403) });
        }

        SetupConfirmation(true);
        var cut = RenderWithRows(1);
        cut.WaitForNUnitAssertion(() => Assert.That(NamesLoading(cut), Is.All.False));

        await RowButton(cut, 0, "Delete chat data").ClickAsync(new MouseEventArgs());

        var entry = AssertRecorded("chat.delete", AdminHistoryResult.Done, null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Target, Is.EqualTo("-100123"));
            Assert.That(entry.TargetName, Is.EqualTo(nameKnown ? "Chat -100123" : null));
            Assert.That(entry.Details, Is.Empty);
        }
    }

    [Test]
    public async Task DeleteChat_WhenItFails_IsRecordedAsFailedWithTheReason()
    {
        _databaseService.GetAllChatIds().Returns([123L]);
        _databaseService.DeleteChat(123).ThrowsAsync(new TimeoutException("db down"));
        SetupConfirmation(true);
        var cut = RenderWithRows(1);

        await RowButton(cut, 0, "Delete chat data").ClickAsync(new MouseEventArgs());

        var entry = AssertRecorded("chat.delete", AdminHistoryResult.Failed, "StoreUnavailable");
        Assert.That(entry.Target, Is.EqualTo("123"));
    }

    [Test]
    public async Task DeleteChat_WhenCancelled_RecordsNothing()
    {
        _databaseService.GetAllChatIds().Returns([123L]);
        SetupConfirmation(false);
        var cut = RenderWithRows(1);

        await RowButton(cut, 0, "Delete chat data").ClickAsync(new MouseEventArgs());

        Assert.That(_entries, Is.Empty);
    }

    [TestCase(0, AdminHistoryResult.Done, null)]
    [TestCase(1, AdminHistoryResult.Partial, "SomeChatsFailed")]
    [TestCase(2, AdminHistoryResult.Failed, "AllChatsFailed")]
    public async Task CleanUp_IsRecordedWithItsCounts(int failedDeletes, AdminHistoryResult result, string? reason)
    {
        _databaseService.GetAllChatIds().Returns([1L, 2L, 3L]);
        SetupGetChat(new Dictionary<long, Exception>
        {
            [1] = new ApiRequestException("Forbidden", 403),
            [2] = new ApiRequestException("Forbidden", 403),
        });
        foreach (var chatId in new[] { 1L, 2L }.Take(failedDeletes))
        {
            _databaseService.DeleteChat(chatId).ThrowsAsync(new InvalidOperationException("db down"));
        }

        SetupConfirmation(true);
        var cut = RenderWithRows(3);

        await HeaderButton(cut, "Clean up unreachable chats").ClickAsync(new MouseEventArgs());

        var entry = AssertRecorded("chat.cleanup", result, reason);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Target, Is.Null);
            Assert.That(entry.Details, Is.EqualTo(new[]
            {
                new AdminHistoryDetail("deleted", (2 - failedDeletes).ToString()),
                new AdminHistoryDetail("found", "2"),
            }));
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task CleanUp_WhenNothingIsDeleted_RecordsNothing(bool unreachableFound)
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        if (unreachableFound)
        {
            SetupGetChat(new Dictionary<long, Exception> { [1] = new ApiRequestException("Forbidden", 403) });
        }

        SetupConfirmation(false);
        var cut = RenderWithRows(1);

        await HeaderButton(cut, "Clean up unreachable chats").ClickAsync(new MouseEventArgs());

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task CleanUp_WhenBotIsNotConfigured_RecordsNothing()
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        var cut = RenderWithRows(1);
        _botService.Client.Returns(_ => throw new BotNotConfiguredException(TestBotName));

        await HeaderButton(cut, "Clean up unreachable chats").ClickAsync(new MouseEventArgs());

        Assert.That(_entries, Is.Empty);
    }

    [TestCase("Send message to all chats")]
    [TestCase("Clean up unreachable chats")]
    public async Task BroadcastOrCleanUp_WhenTheChatListCannotBeLoaded_RecordsNothing(string button)
    {
        _databaseService.GetAllChatIds().Returns([1L]);
        var cut = RenderWithRows(1);
        _databaseService.GetAllChatIds().ThrowsAsync(new TimeoutException("db down"));

        await HeaderButton(cut, button).ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Snackbars().Single().Severity, Is.EqualTo(Severity.Error));
            Assert.That(_entries, Is.Empty);
        }
    }

    private Task<BroadcastResult> SetupBroadcast() =>
        _broadcastService.Broadcast(TestBotName, Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<string>(), Arg.Any<IProgress<int>?>(), Arg.Any<CancellationToken>());

    private AdminHistoryEntry AssertRecorded(string action, AdminHistoryResult result, string? reason)
    {
        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Administrator, Is.EqualTo("admin"));
            Assert.That(entry.BotName, Is.EqualTo(TestBotName));
            Assert.That(entry.Action, Is.EqualTo(action));
            Assert.That(entry.Result, Is.EqualTo(result));
            Assert.That(entry.Reason, Is.EqualTo(reason));
        }

        return entry;
    }

    private IRenderedComponent<DashboardChats> Render()
    {
        return _context.Render<DashboardChats>(parameters => parameters
            .Add(x => x.BotName, TestBotName)
            .Add(x => x.Title, "Chats"));
    }

    private IRenderedComponent<DashboardChats> RenderWithRows(int count)
    {
        var cut = Render();
        cut.WaitForNUnitAssertion(() => Assert.That(Rows(cut), Has.Count.EqualTo(count)));
        return cut;
    }

    // A row shows that its chat is available with a copy-name button.
    private static List<Row> Rows(IRenderedComponent<DashboardChats> cut)
    {
        return cut.FindAll("tbody tr")
            .Where(row => row.QuerySelector("td[data-label='#']") != null)
            .Select(row => new Row(
                int.Parse(row.QuerySelector("td[data-label='#']")!.TextContent.Trim()),
                long.Parse(row.QuerySelector("td[data-label='ID']")!.TextContent.Trim()),
                row.QuerySelector(".chat-name")!.TextContent,
                row.QuerySelector("button[aria-label='Copy name']") != null))
            .ToList();
    }

    private static List<long> ShownIds(IRenderedComponent<DashboardChats> cut)
    {
        return cut.FindAll("td[data-label='ID']").Select(cell => long.Parse(cell.TextContent.Trim())).ToList();
    }

    private static List<bool> NamesLoading(IRenderedComponent<DashboardChats> cut)
    {
        return cut.FindAll("td[data-label='Name']")
            .Select(cell => cell.QuerySelector(".chat-name-loading") != null)
            .ToList();
    }

    private static AngleSharp.Dom.IElement RowButton(IRenderedComponent<DashboardChats> cut, int row, string label)
    {
        return cut.FindAll("tbody tr")[row].QuerySelector($"button[aria-label='{label}']")!;
    }

    private static AngleSharp.Dom.IElement ChatName(IRenderedComponent<DashboardChats> cut, int row)
    {
        return cut.FindAll("tbody tr")[row].QuerySelector("button.chat-name")!;
    }

    private static AngleSharp.Dom.IElement HeaderButton(IRenderedComponent<DashboardChats> cut, string label)
    {
        return cut.Find($".card-header button[aria-label='{label}']");
    }

    // The broadcast, clean-up and refresh buttons, in that order.
    private static List<bool> HeaderButtonsDisabled(IRenderedComponent<DashboardChats> cut)
    {
        return cut.FindAll(".card-header button").Select(button => button.HasAttribute("disabled")).ToList();
    }

    private static AngleSharp.Dom.IElement PagerButton(IRenderedComponent<DashboardChats> cut, string label)
    {
        return cut.Find($".mud-table-pagination button[aria-label='{label}']");
    }

    private static string PagerInfo(IRenderedComponent<DashboardChats> cut)
    {
        return cut.Find(".mud-table-page-number-information").TextContent.Trim();
    }

    private List<long> RequestedChatIds()
    {
        return _botService.Client.ReceivedCalls()
            .Select(call => call.GetArguments().OfType<GetChatRequest>().SingleOrDefault())
            .Where(request => request != null)
            .Select(request => request!.ChatId.Identifier!.Value)
            .ToList();
    }

    private IEnumerable<Snackbar> Snackbars() =>
        _context.Services.GetRequiredService<ISnackbar>().ShownSnackbars;

    private void AssertTelegramFailureLogged(string failureType, int? errorCode, long? chatId = null)
    {
        var failure = _logger.LoggedEntries().Where(entry => entry.Level == LogLevel.Error).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure, Has.Count.EqualTo(1));
            Assert.That(failure.Single()["BotName"], Is.EqualTo(TestBotName));
            Assert.That(failure.Single().Exception?.GetType().Name, Is.EqualTo(failureType));
            Assert.That(failure.Single()["ErrorCode"], Is.EqualTo(errorCode));
            Assert.That(failure.Single()["ChatId"], Is.EqualTo(chatId));
        }
    }

    private void AssertNoSnackbarContains(string text)
    {
        Assert.That(Snackbars().Where(s => s.Message?.Contains(text) == true), Is.Empty);
    }

    private void SetupBroadcastDialog(DialogResult result)
    {
        var reference = Substitute.For<IDialogReference>();
        reference.Result.Returns(result);
        _dialogService.ShowAsync<SendMessageDialog>(Arg.Any<string?>(), Arg.Any<DialogParameters>(), Arg.Any<DialogOptions?>())
            .Returns(reference);
    }

    private void SetupInfoDialog(DialogResult result)
    {
        var reference = Substitute.For<IDialogReference>();
        reference.Result.Returns(result);
        _dialogService.ShowAsync<ChatInfoDialog>(Arg.Any<string?>(), Arg.Any<DialogParameters>(), Arg.Any<DialogOptions?>())
            .Returns(reference);
    }

    private void SetupConfirmation(bool? answer)
    {
        _dialogService.ShowMessageBoxAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<DialogOptions>()).Returns(answer);
    }

    private void SetUpChatTitles()
    {
        SetupGetChat([]);
    }

    private void SetupGetChat(Dictionary<long, Exception> failures)
    {
        _botService.Client.SendRequest(Arg.Any<GetChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var id = call.Arg<GetChatRequest>().ChatId.Identifier!.Value;
                return failures.TryGetValue(id, out var failure)
                    ? Task.FromException<ChatFullInfo>(failure)
                    : Task.FromResult(new ChatFullInfo { Id = id, Title = $"Chat {id}" });
            });
    }
}
