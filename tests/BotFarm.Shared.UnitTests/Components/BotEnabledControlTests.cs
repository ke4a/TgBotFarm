using AngleSharp.Dom;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Shared.Components;
using BotFarm.TestKit;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;

namespace BotFarm.Shared.UnitTests.Components;

/// <summary>
/// Renders <see cref="BotEnabledControl"/> inside a parent that reloads the status whenever the control
/// asks it to, as the dashboard and the Webhook card do.
/// </summary>
[TestFixture]
public class BotEnabledControlTests : AdminUiTestFixture
{
    private const string BotName = "TestBot";

    private BunitContext _context = default!;
    private IBotControlService _controlService = default!;
    private IBotSettingsService _settingsService = default!;
    private List<BotRuntimeStatus> _statuses = default!;
    private IAdminHistory _history = default!;
    private List<AdminHistoryEntry> _entries = default!;

    [SetUp]
    public void SetUp()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddAdminLocalizationForTests();
        _context.Services.AddMudServices();
        _context.Services.AddLogging();
        _controlService = Substitute.For<IBotControlService>();
        _statuses = [];
        _controlService.GetStatuses().Returns(_ => _statuses.ToList());
        _context.Services.AddSingleton(_controlService);
        _settingsService = Substitute.For<IBotSettingsService>();
        _settingsService.GetView(BotName)
            .Returns(new BotSettingsView { BotName = BotName, State = BotSettingsState.Incomplete });
        _context.Services.AddSingleton(_settingsService);
        _history = Substitute.For<IAdminHistory>();
        _entries = [];
        _history.RecordAsync(Arg.Do<AdminHistoryEntry>(_entries.Add));
        _context.Services.AddSingleton(_history);
        _context.AddAuthorization().SetAuthorized("admin");
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DisposeAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Toggle_SubmitsExplicitTarget(bool enabled)
    {
        _statuses.Add(Status(!enabled, BotRuntimeState.Applied));
        var cut = _context.Render<StatusHost>();

        await Switch(cut).ChangeAsync(new ChangeEventArgs { Value = enabled });

        await _controlService.Received(1).SetEnabledAsync(BotName, enabled, Arg.Any<CancellationToken>());
    }

    [Test]
    public void Toggle_ShowsApplyingWhileRequestRunsThenFinalState()
    {
        _statuses.Add(Status(false, BotRuntimeState.Applied));
        var response = new TaskCompletionSource<BotRuntimeStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        _controlService.SetEnabledAsync(BotName, true, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            _statuses[0] = Status(true, BotRuntimeState.Pending, applied: false);
            return response.Task;
        });
        var cut = _context.Render<StatusHost>();

        Switch(cut).Change(true);

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Applying..."));
            Assert.That(Switch(cut).HasAttribute("disabled"), Is.True);
            Assert.That(Switch(cut).HasAttribute("checked"), Is.True);
        });

        _statuses[0] = Status(true, BotRuntimeState.Applied);
        response.SetResult(_statuses[0]);

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Not.Contain("Applying..."));
            Assert.That(Switch(cut).HasAttribute("disabled"), Is.False);
            Assert.That(Switch(cut).HasAttribute("checked"), Is.True);
        });
        Assert.That(cut.Instance.ChangeCount, Is.EqualTo(2));
    }

    [Test]
    public void Toggle_WhenSaveFails_ShowsRetryableErrorWithoutProviderDetail()
    {
        _statuses.Add(Status(false, BotRuntimeState.Applied));
        _controlService.SetEnabledAsync(BotName, true, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            _statuses[0] = Status(true, BotRuntimeState.Unknown, applied: false);
            return Task.FromException<BotRuntimeStatus>(new InvalidOperationException("secret-bearing provider detail"));
        });
        var cut = _context.Render<StatusHost>();

        Switch(cut).Change(true);

        cut.WaitForNUnitAssertion(() =>
        {
            var alert = cut.Find(".mud-alert");
            Assert.That(alert.TextContent, Does.Contain("could not be saved"));
            Assert.That(alert.TextContent, Does.Not.Contain("secret-bearing"));
        });
        Assert.That(Switch(cut).HasAttribute("disabled"), Is.True);
        _controlService.DidNotReceive().RetryAsync(BotName, Arg.Any<CancellationToken>());
    }

    [Test]
    public void Toggle_WhenBotIsBusy_ShowsInfoWithoutError()
    {
        _statuses.Add(Status(false, BotRuntimeState.Applied));
        _controlService.SetEnabledAsync(BotName, true, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<BotRuntimeStatus>(new BotControlBusyException(BotName)));
        var snackbars = _context.Render<MudSnackbarProvider>();
        var cut = _context.Render<StatusHost>();

        Switch(cut).Change(true);

        snackbars.WaitForNUnitAssertion(() => Assert.That(snackbars.Markup, Does.Contain("already being updated")));
        Assert.That(cut.FindAll(".mud-alert"), Is.Empty);
    }

    [Test]
    public void Retry_OnErrorState_SubmitsRetryAndClearsProblem()
    {
        _statuses.Add(Status(true, BotRuntimeState.Error, applied: false));
        _controlService.RetryAsync(BotName, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            _statuses[0] = Status(true, BotRuntimeState.Applied);
            return _statuses[0];
        });
        var cut = _context.Render<StatusHost>();
        Assert.That(cut.Find(".mud-alert").TextContent, Does.Contain("could not be applied"));

        RetryButton(cut).Click();

        cut.WaitForNUnitAssertion(() => Assert.That(cut.FindAll(".mud-alert"), Is.Empty));
        _controlService.Received(1).RetryAsync(BotName, Arg.Any<CancellationToken>());
        Assert.That(Switch(cut).HasAttribute("disabled"), Is.False);
    }

    [TestCase(BotRuntimeState.Applied, false, null)]
    [TestCase(BotRuntimeState.Pending, true, null)]
    [TestCase(BotRuntimeState.Error, true, "saved state")]
    [TestCase(BotRuntimeState.Unknown, true, "not confirmed")]
    public void State_SetsSwitchAndProblemMessage(BotRuntimeState state, bool switchDisabled, string? problem)
    {
        _statuses.Add(Status(true, state, applied: false));

        var cut = _context.Render<StatusHost>();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Switch(cut).HasAttribute("disabled"), Is.EqualTo(switchDisabled));
            if (problem is null)
            {
                Assert.That(cut.FindAll(".mud-alert"), Is.Empty);
            }
            else
            {
                Assert.That(cut.Find(".mud-alert").TextContent, Does.Contain(problem));
            }
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void NotConfigured_ShowsNotConfiguredDisablesTheSwitchAndOffersTheSettings(bool desired)
    {
        _statuses.Add(Status(desired, BotRuntimeState.NotConfigured, applied: false));

        var cut = _context.Render<StatusHost>();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Find(".bot-not-configured").TextContent, Does.Contain("Not configured"));
            Assert.That(Switch(cut).HasAttribute("disabled"), Is.True);
            Assert.That(cut.FindAll(".bot-not-configured a"), Is.Empty);
            Assert.That(
                cut.FindAll(".mud-alert button").Select(button => button.TextContent.Trim()),
                Is.EqualTo(new[] { "Open settings" }));
        }
    }

    [Test]
    public void OpenSettings_OpensTheSettingsDialogOfTheBot()
    {
        _statuses.Add(Status(false, BotRuntimeState.NotConfigured, applied: false));
        var dialogs = _context.Render<MudDialogProvider>();
        var cut = _context.Render<StatusHost>();

        cut.Find(".open-settings").Click();

        dialogs.WaitForNUnitAssertion(() =>
        {
            Assert.That(dialogs.Markup, Does.Contain("Settings of TestBot"));
            Assert.That(dialogs.FindAll(".token-input input"), Has.Count.EqualTo(1));
        });
        _settingsService.Received().GetView(BotName);
    }

    [Test]
    public void SavedSettings_ReloadTheStatusAndReportTheSave()
    {
        _statuses.Add(Status(false, BotRuntimeState.NotConfigured, applied: false));
        _settingsService.SaveAsync(BotName, Arg.Any<BotSettingsChange>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                _statuses[0] = Status(false, BotRuntimeState.Applied);
                return new BotSettingsSaveResult.Saved(
                    new BotSettingsView { BotName = BotName, State = BotSettingsState.Configured },
                    _statuses[0],
                    null);
            });
        var dialogs = _context.Render<MudDialogProvider>();
        var cut = _context.Render<StatusHost>();

        cut.Find(".open-settings").Click();
        dialogs.WaitForNUnitAssertion(() => Assert.That(dialogs.FindAll(".token-input input"), Has.Count.EqualTo(1)));
        dialogs.Find(".token-input input").Change("123456:TEST-TOKEN");
        dialogs.Find(".admin-chat-input input").Change("42");
        dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Save").Click();

        cut.WaitForNUnitAssertion(() =>
        {
            Assert.That(cut.Instance.SettingsSavedCount, Is.EqualTo(1));
            Assert.That(cut.Instance.ChangeCount, Is.EqualTo(1));
            Assert.That(cut.FindAll(".bot-not-configured"), Is.Empty);
        });
    }

    [Test]
    public void CanceledSettings_LeaveTheStatusAlone()
    {
        _statuses.Add(Status(false, BotRuntimeState.NotConfigured, applied: false));
        var dialogs = _context.Render<MudDialogProvider>();
        var cut = _context.Render<StatusHost>();

        cut.Find(".open-settings").Click();
        dialogs.WaitForNUnitAssertion(() => Assert.That(dialogs.FindAll(".token-input input"), Has.Count.EqualTo(1)));
        dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Cancel").Click();

        dialogs.WaitForNUnitAssertion(() => Assert.That(dialogs.FindAll(".token-input input"), Is.Empty));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cut.Instance.SettingsSavedCount, Is.Zero);
            Assert.That(cut.Instance.ChangeCount, Is.Zero);
        }
    }

    [Test]
    public void UnknownStateWithoutSavedTarget_SaysStateIsUnknown()
    {
        _statuses.Add(new BotRuntimeStatus(BotName, null, null, BotRuntimeState.Unknown, null, null));

        var cut = _context.Render<StatusHost>();

        Assert.That(cut.Find(".mud-alert").TextContent, Does.Contain("Bot state is unknown"));
        Assert.That(RetryButton(cut), Is.Not.Null);
    }

    [TestCase(true, BotRuntimeState.Applied, "bot.enable", AdminHistoryResult.Done, null)]
    [TestCase(false, BotRuntimeState.Applied, "bot.disable", AdminHistoryResult.Done, null)]
    [TestCase(true, BotRuntimeState.Error, "bot.enable", AdminHistoryResult.Partial, "NotApplied")]
    [TestCase(false, BotRuntimeState.Unknown, "bot.disable", AdminHistoryResult.Partial, "NotApplied")]
    public async Task Toggle_IsRecordedWithItsResult(
        bool enabled,
        BotRuntimeState ends,
        string action,
        AdminHistoryResult result,
        string? reason)
    {
        _statuses.Add(Status(!enabled, BotRuntimeState.Applied));
        _controlService.SetEnabledAsync(BotName, enabled, Arg.Any<CancellationToken>())
            .Returns(Status(enabled, ends));
        var cut = _context.Render<StatusHost>();

        await Switch(cut).ChangeAsync(new ChangeEventArgs { Value = enabled });

        AssertRecorded(action, result, reason);
    }

    [TestCase(BotRuntimeState.Applied, AdminHistoryResult.Done, null)]
    [TestCase(BotRuntimeState.Error, AdminHistoryResult.Failed, "NotApplied")]
    [TestCase(BotRuntimeState.Unknown, AdminHistoryResult.Failed, "NotApplied")]
    public async Task Retry_IsRecordedWithItsResult(BotRuntimeState ends, AdminHistoryResult result, string? reason)
    {
        _statuses.Add(Status(true, BotRuntimeState.Error, applied: false));
        _controlService.RetryAsync(BotName, Arg.Any<CancellationToken>()).Returns(Status(true, ends));
        var cut = _context.Render<StatusHost>();

        await RetryButton(cut).ClickAsync(new MouseEventArgs());

        AssertRecorded("bot.retry", result, reason);
    }

    [TestCase(true, "StoreUnavailable")]
    [TestCase(false, "Unexpected")]
    public async Task Toggle_WhenItThrows_IsRecordedAsFailedWithTheReason(bool storeFailed, string reason)
    {
        _statuses.Add(Status(false, BotRuntimeState.Applied));
        var inner = storeFailed ? new PersistenceException("write failed") : null;
        _controlService.SetEnabledAsync(BotName, true, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<BotRuntimeStatus>(new InvalidOperationException("not confirmed", inner)));
        var cut = _context.Render<StatusHost>();

        await Switch(cut).ChangeAsync(new ChangeEventArgs { Value = true });

        AssertRecorded("bot.enable", AdminHistoryResult.Failed, reason);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Toggle_WhenRefused_RecordsNothing(bool busy)
    {
        _statuses.Add(Status(false, BotRuntimeState.Applied));
        Exception refusal = busy ? new BotControlBusyException(BotName) : new BotNotConfiguredException(BotName);
        _controlService.SetEnabledAsync(BotName, true, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<BotRuntimeStatus>(refusal));
        var cut = _context.Render<StatusHost>();

        await Switch(cut).ChangeAsync(new ChangeEventArgs { Value = true });

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task Retry_WhenTheBotIsBusy_RecordsNothing()
    {
        _statuses.Add(Status(true, BotRuntimeState.Error, applied: false));
        _controlService.RetryAsync(BotName, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<BotRuntimeStatus>(new BotControlBusyException(BotName)));
        var cut = _context.Render<StatusHost>();

        await RetryButton(cut).ClickAsync(new MouseEventArgs());

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public async Task Retry_WhenTheBotTurnsOutNotConfigured_RecordsNothing()
    {
        _statuses.Add(Status(true, BotRuntimeState.Error, applied: false));
        _controlService.RetryAsync(BotName, Arg.Any<CancellationToken>())
            .Returns(Status(true, BotRuntimeState.NotConfigured, applied: false));
        var cut = _context.Render<StatusHost>();

        await RetryButton(cut).ClickAsync(new MouseEventArgs());

        Assert.That(_entries, Is.Empty);
    }

    [Test]
    public void Toggle_WhileTheHistoryIsSlow_ShowsTheFinalState()
    {
        _statuses.Add(Status(false, BotRuntimeState.Applied));
        _controlService.SetEnabledAsync(BotName, true, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            _statuses[0] = Status(true, BotRuntimeState.Applied);
            return _statuses[0];
        });
        var recording = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _history.RecordAsync(Arg.Any<AdminHistoryEntry>()).Returns(recording.Task);
        var cut = _context.Render<StatusHost>();

        Switch(cut).Change(true);

        cut.WaitForNUnitAssertion(() =>
        {
            _history.Received(1).RecordAsync(Arg.Any<AdminHistoryEntry>());
            Assert.That(cut.Markup, Does.Not.Contain("Applying..."));
            Assert.That(Switch(cut).HasAttribute("disabled"), Is.False);
            Assert.That(Switch(cut).HasAttribute("checked"), Is.True);
            Assert.That(cut.Instance.ChangeCount, Is.EqualTo(2));
        });
        recording.SetResult();
    }

    [Test]
    public async Task Toggle_IsRecordedBeforeTheParentHasReloaded()
    {
        _controlService.SetEnabledAsync(BotName, true, Arg.Any<CancellationToken>())
            .Returns(Status(true, BotRuntimeState.Applied));
        var reload = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = _context.Render<BotEnabledControl>(parameters => parameters
            .Add(x => x.Status, Status(false, BotRuntimeState.Applied))
            .Add(x => x.OnStatusChanged, (bool finished) => finished ? reload.Task : Task.CompletedTask));

        var toggle = cut.Find("input[role=switch]").ChangeAsync(new ChangeEventArgs { Value = true });

        AssertRecorded("bot.enable", AdminHistoryResult.Done, null);
        reload.SetResult();
        await toggle;
    }

    private void AssertRecorded(string action, AdminHistoryResult result, string? reason)
    {
        var entry = _entries.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Administrator, Is.EqualTo("admin"));
            Assert.That(entry.BotName, Is.EqualTo(BotName));
            Assert.That(entry.Action, Is.EqualTo(action));
            Assert.That(entry.Target, Is.Null);
            Assert.That(entry.Result, Is.EqualTo(result));
            Assert.That(entry.Reason, Is.EqualTo(reason));
            Assert.That(entry.Details, Is.Empty);
        }
    }

    private static BotRuntimeStatus Status(bool desired, BotRuntimeState state, bool? applied = null) =>
        new(BotName, desired, applied ?? desired, state, DateTime.UtcNow, null);

    private static IElement Switch(IRenderedComponent<StatusHost> cut) =>
        cut.Find("input[role=switch]");

    private static IElement RetryButton(IRenderedComponent<StatusHost> cut) =>
        cut.FindAll(".mud-alert button").Single(button => button.TextContent.Trim() == "Retry");

    private sealed class StatusHost : ComponentBase
    {
        private BotRuntimeStatus _status = default!;

        [Inject] private IBotControlService ControlService { get; set; } = default!;

        public int ChangeCount { get; private set; }

        public int SettingsSavedCount { get; private set; }

        protected override void OnInitialized() => Reload();

        private void Reload() => _status = ControlService.GetStatuses().Single();

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BotEnabledControl>(0);
            builder.AddComponentParameter(1, nameof(BotEnabledControl.Status), _status);
            builder.AddComponentParameter(2, nameof(BotEnabledControl.OnStatusChanged),
                EventCallback.Factory.Create<bool>(this, () =>
                {
                    ChangeCount++;
                    Reload();
                }));
            builder.AddComponentParameter(3, nameof(BotEnabledControl.OnSettingsSaved),
                EventCallback.Factory.Create(this, () => SettingsSavedCount++));
            builder.CloseComponent();
        }
    }
}
