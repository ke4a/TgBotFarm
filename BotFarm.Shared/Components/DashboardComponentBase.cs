using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MudBlazor;
using Telegram.Bot.Exceptions;

namespace BotFarm.Shared.Components;

/// <summary>
/// Shared base class for dashboard components that operate on a selected bot.
/// </summary>
public abstract class DashboardComponentBase : ComponentBase
{
    private readonly CultureInfo _pageCulture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _pageUICulture = CultureInfo.CurrentUICulture;

    [Inject] protected IJSRuntime JSRuntime { get; set; } = default!;
    [Inject] protected ISnackbar Snackbar { get; set; } = default!;
    [Inject] protected IDialogService DialogService { get; set; } = default!;

    /// <summary>
    /// The time zone times are shown in, cascaded by <see cref="MainLayout"/>.
    /// </summary>
    [CascadingParameter] protected DisplayTimeZone DisplayTimeZone { get; set; } = DisplayTimeZone.ServerLocal;

    [Parameter, EditorRequired]
    public string BotName { get; set; } = string.Empty;

    /// <summary>
    /// The localizer the derived component uses, which also supplies the shared <c>Common.*</c> texts of
    /// this base class.
    /// </summary>
    protected abstract IStringLocalizer Localizer { get; }

    /// <summary>
    /// Runs <paramref name="work"/> on the component's renderer in the culture of the page the component belongs to.
    /// Use it to update the component from a change raised outside the page, such as an event of a background service.
    /// </summary>
    /// <remarks>
    /// <see cref="ComponentBase.InvokeAsync(Func{Task})"/> alone would keep the caller's culture, which on a background
    /// thread is the server's default.
    /// </remarks>
    protected Task InvokeInPageCultureAsync(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        return InvokeAsync(async () =>
        {
            CultureInfo.CurrentCulture = _pageCulture;
            CultureInfo.CurrentUICulture = _pageUICulture;
            await work();
        });
    }

    /// <summary>
    /// Copies <paramref name="text"/> to the user's clipboard and confirms with a snackbar.
    /// </summary>
    /// <param name="label">The operator-visible name of what is copied, shown in the snackbar.</param>
    protected async Task CopyToClipboard(string text, string label, ILogger logger)
    {
        try
        {
            await JSRuntime.InvokeVoidAsync("navigator.clipboard.writeText", text);
            Snackbar.Add(Localizer["Common.Copied", label], Severity.Info);
        }
        catch (JSException ex)
        {
            logger.LogError(ex, "Failed to copy {Label} to clipboard", label);
            Snackbar.Add(Localizer["Common.Error.CopyFailed", label], Severity.Error);
        }
    }

    /// <summary>
    /// Logs a failed Telegram request as an error with the bot name, the exception and, when Telegram answered, its
    /// error code.
    /// </summary>
    /// <param name="operation">What the component asked Telegram to do, for example <c>sending a message</c>.</param>
    /// <param name="chatId">The chat the request was about, when there is one.</param>
    protected void LogTelegramFailure(ILogger logger, RequestException exception, string operation, long? chatId = null)
    {
        if (chatId is { } id)
        {
            logger.LogError(
                exception,
                "Telegram request failed for bot {BotName} while {Operation} for chat '{ChatId}' (error code {ErrorCode}).",
                BotName,
                operation,
                id,
                (exception as ApiRequestException)?.ErrorCode);
            return;
        }

        logger.LogError(
            exception,
            "Telegram request failed for bot {BotName} while {Operation} (error code {ErrorCode}).",
            BotName,
            operation,
            (exception as ApiRequestException)?.ErrorCode);
    }

    /// <summary>
    /// The localized message for a failed Telegram request. It never contains the exception text.
    /// </summary>
    protected string GetTelegramFailureMessage(RequestException exception) =>
        exception is ApiRequestException apiException
            ? Localizer["Common.TelegramRejected", apiException.ErrorCode]
            : Localizer["Common.TelegramUnreachable"];
}
