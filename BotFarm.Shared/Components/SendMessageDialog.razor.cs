using BotFarm.Core.Abstractions;
using System.Globalization;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using BotFarm.Shared.Utilities;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MudBlazor;
using Telegram.Bot.Exceptions;

namespace BotFarm.Shared.Components;

/// <summary>
/// Rich-text editor for composing a Telegram HTML message, which is sent to one chat or handed to
/// <see cref="SubmitHandler"/>.
/// </summary>
public partial class SendMessageDialog : DashboardComponentBase, IAsyncDisposable
{
    private const string ModulePath = "./_content/BotFarm.Shared/Components/SendMessageDialog.razor.js";

    private ElementReference _editor;
    private ElementReference _toolbar;
    private IJSObjectReference? _module;
    private bool _sending;

    [CascadingParameter]
    protected IMudDialogInstance MudDialog { get; set; } = default!;

    /// <summary>
    /// The ID of the chat the message is sent to.
    /// </summary>
    [Parameter]
    public long ChatId { get; set; }

    /// <summary>
    /// The chat name shown in the dialog title.
    /// </summary>
    [Parameter]
    public string ChatName { get; set; } = string.Empty;

    /// <summary>
    /// The dialog title. Defaults to naming <see cref="ChatName"/>.
    /// </summary>
    [Parameter]
    public string? Title { get; set; }

    /// <summary>
    /// The text of the send button. Defaults to the localized "Send".
    /// </summary>
    [Parameter]
    public string? SendText { get; set; }

    /// <summary>
    /// When set, receives the composed message in place of sending it to <see cref="ChatId"/>. The dialog closes with
    /// the message as its result only when the handler returns <see langword="true"/>.
    /// </summary>
    [Parameter]
    public Func<string, Task<bool>>? SubmitHandler { get; set; }

    [Inject] protected ILogger<SendMessageDialog> Logger { get; set; } = default!;
    [Inject] protected INotificationService NotificationService { get; set; } = default!;
    [Inject] protected IAdminHistory History { get; set; } = default!;
    [Inject] protected AuthenticationStateProvider AuthenticationStateProvider { get; set; } = default!;
    [Inject] protected IStringLocalizer<SendMessageDialog> L { get; set; } = default!;

    /// <inheritdoc />
    protected override IStringLocalizer Localizer => L;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        try
        {
            _module = await JSRuntime.InvokeAsync<IJSObjectReference>("import", ModulePath);
            await _module.InvokeVoidAsync("initialize", _editor, _toolbar);
        }
        catch (JSException ex)
        {
            Logger.LogError(ex, "Failed to initialize message editor");
            Snackbar.Add(L["SendMessage.EditorFailed"], Severity.Error);
        }
    }

    /// <summary>
    /// Sends the message or passes it to <see cref="SubmitHandler"/>, and closes the dialog on success. Ignored while a
    /// previous send is still in flight.
    /// </summary>
    protected internal async Task Send()
    {
        if (_sending || _module == null)
        {
            return;
        }

        _sending = true;
        try
        {
            var message = await _module.InvokeAsync<string?>("getContent", _editor);
            if (string.IsNullOrWhiteSpace(message))
            {
                Snackbar.Add(L["SendMessage.Empty"], Severity.Warning);
                return;
            }

            if (SubmitHandler != null)
            {
                if (await SubmitHandler(message))
                {
                    MudDialog.Close(DialogResult.Ok(message));
                }

                return;
            }

            var entry = new AdminHistoryEntry
            {
                Administrator = await AuthenticationStateProvider.GetUserNameAsync(),
                BotName = BotName,
                Action = AdminActions.MessageSend,
                Target = ChatId.ToString(CultureInfo.InvariantCulture),
                TargetName = ChatName,
                Result = AdminHistoryResult.Done
            };
            try
            {
                await NotificationService.SendMessage(ChatId, BotName, message);
            }
            catch (Exception ex)
            {
                await History.RecordFailureAsync(entry, ex);
                throw;
            }

            Snackbar.Add(L["SendMessage.Sent"], Severity.Success);
            MudDialog.Close(DialogResult.Ok(true));
            await History.RecordAsync(entry);
        }
        catch (BotNotConfiguredException)
        {
            Snackbar.Add(L["Common.NotConfigured"], Severity.Warning);
        }
        catch (RequestException ex)
        {
            LogTelegramFailure(Logger, ex, "sending a message");
            Snackbar.Add(GetTelegramFailureMessage(ex), Severity.Error);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to send message");
            Snackbar.Add(L["SendMessage.Error"], Severity.Error);
        }
        finally
        {
            _sending = false;
        }
    }

    private void Cancel() => MudDialog.Cancel();

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (_module == null)
        {
            return;
        }

        try
        {
            await _module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
            // The circuit is gone, so the module was already released with it.
        }
    }
}
