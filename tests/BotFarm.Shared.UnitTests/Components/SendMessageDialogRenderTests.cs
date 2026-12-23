using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Shared.Components;
using BotFarm.TestKit;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using Telegram.Bot.Exceptions;

namespace BotFarm.Shared.UnitTests.Components;

/// <summary>
/// Renders <see cref="SendMessageDialog"/> through MudBlazor's dialog provider, as the dashboard opens it,
/// and drives it through its buttons.
/// </summary>
[TestFixture]
public class SendMessageDialogRenderTests : AdminUiTestFixture
{
    private const string ModulePath = "./_content/BotFarm.Shared/Components/SendMessageDialog.razor.js";
    private const string TestBotName = "TestBot";
    private const long TestChatId = 123;
    private const string TelegramExceptionText = "Bad Request: TELEGRAM-EXCEPTION-TEXT";

    private BunitContext _context = default!;
    private BunitJSModuleInterop _module = default!;
    private INotificationService _notificationService = default!;
    private ILogger<SendMessageDialog> _logger = default!;
    private IRenderedComponent<MudDialogProvider> _provider = default!;
    private List<AdminHistoryEntry> _entries = default!;

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _notificationService = Substitute.For<INotificationService>();
        _context.Services.AddSingleton(_notificationService);
        _logger = Substitute.For<ILogger<SendMessageDialog>>();
        _context.Services.AddSingleton(_logger);
        var history = Substitute.For<IAdminHistory>();
        _entries = [];
        history.RecordAsync(Arg.Do<AdminHistoryEntry>(_entries.Add));
        _context.Services.AddSingleton(history);
        _context.AddAuthorization().SetAuthorized("admin");

        _module = _context.JSInterop.SetupModule(ModulePath);
        _module.SetupVoid("initialize", _ => true);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [Test]
    public async Task Render_ShowsChatNameAndTelegramToolbar()
    {
        await ShowDialogAsync();

        Assert.That(_provider.Find(".mud-dialog-title").TextContent, Does.Contain("Send message to 'Test Chat'"));

        var toolbarButtons = _provider.FindAll(".mud-dialog-content button").Select(button => button.ClassName);
        Assert.That(
            toolbarButtons,
            Is.EquivalentTo(new[] { "ql-bold", "ql-italic", "ql-underline", "ql-strike", "ql-link", "ql-spoiler" }));
    }

    [Test]
    public async Task FirstRender_ImportsModuleAndInitializesEditorWithEditorAndToolbar()
    {
        await ShowDialogAsync();

        _provider.WaitForNUnitAssertion(() =>
        {
            var import = _context.JSInterop.VerifyInvoke("import");
            var initialize = _module.VerifyInvoke("initialize");
            Assert.That(import.Arguments, Is.EqualTo(new object?[] { ModulePath }));
            Assert.That(initialize.Arguments, Has.Count.EqualTo(2));
            Assert.That(initialize.Arguments, Has.All.InstanceOf<ElementReference>());
        });
    }

    [Test]
    public async Task LaterRender_DoesNotReinitializeEditor()
    {
        await ShowDialogAsync();
        _provider.WaitForNUnitAssertion(() => _module.VerifyInvoke("initialize"));
        _module.Setup<string?>("getContent", _ => true).SetResult(null);

        ClickAction("Send");

        _provider.WaitForNUnitAssertion(() =>
            Assert.That(Snackbars().Select(s => s.Message), Does.Contain("Message is empty")));
        _context.JSInterop.VerifyInvoke("import", calledTimes: 1);
        _module.VerifyInvoke("initialize", calledTimes: 1);
    }

    [Test]
    public async Task Send_WhileInFlight_DisablesButtonsAndShowsProgress_ThenClosesDialog()
    {
        var dialog = await ShowDialogAsync();
        _module.Setup<string?>("getContent", _ => true).SetResult("<b>Hello</b>");
        var send = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _notificationService.SendMessage(TestChatId, TestBotName, "<b>Hello</b>").Returns(send.Task);

        ClickAction("Send");

        _provider.WaitForNUnitAssertion(() =>
        {
            Assert.That(ActionButton("Send").HasAttribute("disabled"), Is.True);
            Assert.That(ActionButton("Cancel").HasAttribute("disabled"), Is.True);
            Assert.That(_provider.FindAll(".mud-dialog-actions .mud-progress-circular"), Has.Count.EqualTo(1));
        });

        send.SetResult();

        _provider.WaitForNUnitAssertion(() => Assert.That(_provider.FindAll(".mud-dialog"), Is.Empty));
        var result = await dialog.Result;
        await _notificationService.Received(1).SendMessage(TestChatId, TestBotName, "<b>Hello</b>");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result!.Canceled, Is.False);
            Assert.That(
                Snackbars().Select(s => (s.Message, s.Severity)),
                Does.Contain(("Message sent", Severity.Success)));
        }
    }

    [Test]
    public async Task Send_WhileInFlight_IgnoresASecondRequest()
    {
        await ShowDialogAsync();
        _module.Setup<string?>("getContent", _ => true).SetResult("Hi");
        var send = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _notificationService.SendMessage(TestChatId, TestBotName, "Hi").Returns(send.Task);

        ClickAction("Send");
        _provider.WaitForNUnitAssertion(() =>
            Assert.That(ActionButton("Send").HasAttribute("disabled"), Is.True));
        // The disabled button swallows a click, so the second request goes to the handler the click would reach.
        var second = _provider.InvokeAsync(() => _provider.FindComponent<SendMessageDialog>().Instance.Send());
        send.SetResult();
        await second;

        _provider.WaitForNUnitAssertion(() => Assert.That(_provider.FindAll(".mud-dialog"), Is.Empty));
        await _notificationService.Received(1).SendMessage(TestChatId, TestBotName, Arg.Any<string>());
        Assert.That(Snackbars().Count(s => s.Message == "Message sent"), Is.EqualTo(1));
    }

    [Test]
    public async Task Send_WithEmptyMessage_WarnsAndKeepsDialogOpen()
    {
        await ShowDialogAsync();
        _module.Setup<string?>("getContent", _ => true).SetResult(null);

        ClickAction("Send");

        _provider.WaitForNUnitAssertion(() =>
            Assert.That(
                Snackbars().Select(s => (s.Message, s.Severity)),
                Does.Contain(("Message is empty", Severity.Warning))));
        AssertDialogOpenAndIdle();
        await _notificationService.DidNotReceiveWithAnyArgs().SendMessage(default, default!, default!);
    }

    [Test]
    public async Task Send_WhenSendingFails_ShowsErrorAndKeepsDialogOpen()
    {
        await ShowDialogAsync();
        _module.Setup<string?>("getContent", _ => true).SetResult("Hello");
        _notificationService.SendMessage(TestChatId, TestBotName, "Hello")
            .Returns(Task.FromException(new InvalidOperationException("boom")));

        ClickAction("Send");

        _provider.WaitForNUnitAssertion(() =>
            Assert.That(
                Snackbars().Select(s => (s.Message, s.Severity)),
                Does.Contain(("Failed to send message.", Severity.Error))));
        AssertDialogOpenAndIdle();
    }

    [Test]
    public async Task Send_WhenTelegramRejectsTheMessage_ShowsTheErrorCodeAndLogsTheException()
    {
        await ShowDialogAsync();
        _module.Setup<string?>("getContent", _ => true).SetResult("Hi");
        _notificationService.SendMessage(TestChatId, TestBotName, "Hi")
            .Returns(Task.FromException(new ApiRequestException(TelegramExceptionText, 400)));

        ClickAction("Send");

        _provider.WaitForNUnitAssertion(() =>
            Assert.That(
                Snackbars().Select(s => (s.Message, s.Severity)),
                Does.Contain(("Telegram rejected the request (code 400).", Severity.Error))));
        AssertTelegramFailureLogged(nameof(ApiRequestException), 400);
        AssertDialogOpenAndIdle();
    }

    [Test]
    public async Task Send_WhenTelegramCannotBeReached_ShowsUnreachableAndLogsTheException()
    {
        await ShowDialogAsync();
        _module.Setup<string?>("getContent", _ => true).SetResult("Hi");
        _notificationService.SendMessage(TestChatId, TestBotName, "Hi")
            .Returns(Task.FromException(
                new RequestException(TelegramExceptionText, new HttpRequestException(TelegramExceptionText))));

        ClickAction("Send");

        _provider.WaitForNUnitAssertion(() =>
            Assert.That(
                Snackbars().Select(s => (s.Message, s.Severity)),
                Does.Contain(("Telegram could not be reached.", Severity.Error))));
        AssertTelegramFailureLogged(nameof(RequestException), null);
        AssertDialogOpenAndIdle();
    }

    [Test]
    public async Task Send_WhenBotIsNotConfigured_ShowsNotConfiguredAndKeepsDialogOpen()
    {
        await ShowDialogAsync();
        _module.Setup<string?>("getContent", _ => true).SetResult("Hi");
        _notificationService.SendMessage(TestChatId, TestBotName, "Hi")
            .Returns(Task.FromException(new BotNotConfiguredException(TestBotName)));

        ClickAction("Send");

        _provider.WaitForNUnitAssertion(() =>
            Assert.That(
                Snackbars().Select(s => (s.Message, s.Severity)),
                Does.Contain(("This bot is not configured. Enter its settings first.", Severity.Warning))));
        Assert.That(Snackbars().Where(s => s.Severity == Severity.Error), Is.Empty);
        AssertDialogOpenAndIdle();
    }

    [Test]
    public async Task Send_WithSubmitHandlerAccepting_ClosesWithMessageWithoutSending()
    {
        string? submitted = null;
        var dialog = await ShowDialogAsync(message =>
        {
            submitted = message;
            return Task.FromResult(true);
        });
        _module.Setup<string?>("getContent", _ => true).SetResult("Hi all\n");

        ClickAction("Send");

        _provider.WaitForNUnitAssertion(() => Assert.That(_provider.FindAll(".mud-dialog"), Is.Empty));
        var result = await dialog.Result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(submitted, Is.EqualTo("Hi all\n"));
            Assert.That(result!.Canceled, Is.False);
            Assert.That(result.Data, Is.EqualTo("Hi all\n"));
        }

        await _notificationService.DidNotReceiveWithAnyArgs().SendMessage(default, default!, default!);
    }

    [Test]
    public async Task Send_WithSubmitHandlerDeclining_KeepsDialogOpen()
    {
        var handlerCalls = 0;
        await ShowDialogAsync(_ =>
        {
            handlerCalls++;
            return Task.FromResult(false);
        });
        _module.Setup<string?>("getContent", _ => true).SetResult("Hi all\n");

        ClickAction("Send");

        _provider.WaitForNUnitAssertion(() => Assert.That(handlerCalls, Is.EqualTo(1)));
        AssertDialogOpenAndIdle();
        await _notificationService.DidNotReceiveWithAnyArgs().SendMessage(default, default!, default!);
    }

    [Test]
    public async Task Cancel_ClosesDialogWithoutSending()
    {
        var dialog = await ShowDialogAsync();

        ClickAction("Cancel");

        _provider.WaitForNUnitAssertion(() => Assert.That(_provider.FindAll(".mud-dialog"), Is.Empty));
        var result = await dialog.Result;
        Assert.That(result!.Canceled, Is.True);
        await _notificationService.DidNotReceiveWithAnyArgs().SendMessage(default, default!, default!);
    }

    [Test]
    public async Task Close_DisposesEditorModule()
    {
        var jsModule = Substitute.For<IJSObjectReference>();
        var jsRuntime = Substitute.For<IJSRuntime>();
        jsRuntime.InvokeAsync<IJSObjectReference>("import", Arg.Is<object?[]?>(args => (string?)args![0] == ModulePath))
            .Returns(jsModule);
        _context.Services.AddSingleton(jsRuntime);
        await ShowDialogAsync();
        _provider.WaitForNUnitAssertion(() =>
            jsModule.Received(1).InvokeAsync<Microsoft.JSInterop.Infrastructure.IJSVoidResult>(
                "initialize",
                Arg.Any<object?[]?>()));

        ClickAction("Cancel");

        _provider.WaitForNUnitAssertion(() => jsModule.Received(1).DisposeAsync());
    }

    [Test]
    public async Task Send_WhenSent_IsRecordedWithTheChatAndNotTheMessage()
    {
        await ShowDialogAsync();
        _module.Setup<string?>("getContent", _ => true).SetResult("MESSAGE-TEXT");

        await ActionButton("Send").ClickAsync(new MouseEventArgs());

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Administrator, Is.EqualTo("admin"));
            Assert.That(entry.BotName, Is.EqualTo(TestBotName));
            Assert.That(entry.Action, Is.EqualTo("message.send"));
            Assert.That(entry.Target, Is.EqualTo("123"));
            Assert.That(entry.TargetName, Is.EqualTo("Test Chat"));
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Done));
            Assert.That(entry.Reason, Is.Null);
            Assert.That(entry.Details, Is.Empty);
            Assert.That(entry.ToString(), Does.Not.Contain("MESSAGE-TEXT"));
        }
    }

    [TestCaseSource(nameof(SendFailures))]
    public async Task Send_WhenItFails_IsRecordedAsFailedWithTheReason(
        Exception failure,
        string reason,
        AdminHistoryDetail[] details)
    {
        await ShowDialogAsync();
        _module.Setup<string?>("getContent", _ => true).SetResult("MESSAGE-TEXT");
        _notificationService.SendMessage(TestChatId, TestBotName, "MESSAGE-TEXT")
            .Returns(Task.FromException(failure));

        await ActionButton("Send").ClickAsync(new MouseEventArgs());

        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Action, Is.EqualTo("message.send"));
            Assert.That(entry.Target, Is.EqualTo("123"));
            Assert.That(entry.TargetName, Is.EqualTo("Test Chat"));
            Assert.That(entry.Result, Is.EqualTo(AdminHistoryResult.Failed));
            Assert.That(entry.Reason, Is.EqualTo(reason));
            Assert.That(entry.Details, Is.EqualTo(details));
        }
    }

    private static IEnumerable<TestCaseData> SendFailures()
    {
        yield return new TestCaseData(
            new ApiRequestException(TelegramExceptionText, 400),
            "RefusedByTelegram",
            new[] { new AdminHistoryDetail("telegram-error", "400") }).SetArgDisplayNames("refused");
        yield return new TestCaseData(
            new RequestException(TelegramExceptionText, new HttpRequestException("network")),
            "Unreachable",
            Array.Empty<AdminHistoryDetail>()).SetArgDisplayNames("unreachable");
        yield return new TestCaseData(
            new InvalidOperationException("boom"),
            "Unexpected",
            Array.Empty<AdminHistoryDetail>()).SetArgDisplayNames("unexpected");
    }

    [Test]
    public async Task Send_WithEmptyMessage_RecordsNothing()
    {
        await ShowDialogAsync();
        _module.Setup<string?>("getContent", _ => true).SetResult(null);

        ClickAction("Send");

        _provider.WaitForNUnitAssertion(() =>
            Assert.That(Snackbars().Select(s => s.Message), Does.Contain("Message is empty")));
        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task Send_WhenBotIsNotConfigured_RecordsNothing()
    {
        await ShowDialogAsync();
        _module.Setup<string?>("getContent", _ => true).SetResult("Hi");
        _notificationService.SendMessage(TestChatId, TestBotName, "Hi")
            .Returns(Task.FromException(new BotNotConfiguredException(TestBotName)));

        ClickAction("Send");

        _provider.WaitForNUnitAssertion(() => Assert.That(Snackbars(), Is.Not.Empty));
        AssertDialogOpenAndIdle();
        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task Send_WithSubmitHandler_RecordsNothing()
    {
        await ShowDialogAsync(_ => Task.FromResult(true));
        _module.Setup<string?>("getContent", _ => true).SetResult("Hi all\n");

        ClickAction("Send");

        _provider.WaitForNUnitAssertion(() => Assert.That(_provider.FindAll(".mud-dialog"), Is.Empty));
        Assert.That(_entries, Is.Empty);
    }

    private async Task<IDialogReference> ShowDialogAsync(Func<string, Task<bool>>? submitHandler = null)
    {
        var parameters = new DialogParameters<SendMessageDialog>
        {
            { x => x.BotName, TestBotName },
            { x => x.ChatId, TestChatId },
            { x => x.ChatName, "Test Chat" },
            { x => x.SubmitHandler, submitHandler },
        };
        _provider = _context.Render<MudDialogProvider>();
        var dialogService = _context.Services.GetRequiredService<IDialogService>();
        return await _provider.InvokeAsync(() => dialogService.ShowAsync<SendMessageDialog>(null, parameters));
    }

    private void AssertDialogOpenAndIdle()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_provider.FindAll(".mud-dialog"), Has.Count.EqualTo(1));
            Assert.That(ActionButton("Send").HasAttribute("disabled"), Is.False);
            Assert.That(_provider.FindAll(".mud-dialog-actions .mud-progress-circular"), Is.Empty);
        }
    }

    // Also checks that no snackbar holds the exception text.
    private void AssertTelegramFailureLogged(string failureType, int? errorCode)
    {
        var failure = _logger.LoggedEntries().Where(entry => entry.Level == LogLevel.Error).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure, Has.Count.EqualTo(1));
            Assert.That(failure.Single()["BotName"], Is.EqualTo(TestBotName));
            Assert.That(failure.Single().Exception?.GetType().Name, Is.EqualTo(failureType));
            Assert.That(failure.Single()["ErrorCode"], Is.EqualTo(errorCode));
            Assert.That(Snackbars().Where(s => s.Message?.Contains(TelegramExceptionText) == true), Is.Empty);
        }
    }

    private AngleSharp.Dom.IElement ActionButton(string text) =>
        _provider.FindAll(".mud-dialog-actions button")
            .Single(button => button.TextContent.Trim().Equals(text, StringComparison.OrdinalIgnoreCase));

    private void ClickAction(string text) => ActionButton(text).Click();

    private IEnumerable<Snackbar> Snackbars() =>
        _context.Services.GetRequiredService<ISnackbar>().ShownSnackbars;
}
