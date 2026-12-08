using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Helpers;
using BotFarm.Core.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MudBlazor;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;

namespace BotFarm.Shared.Components;

/// <summary>
/// Lists known chats for the selected bot, supports sending ad-hoc messages to one chat or to all of them, and
/// deletes the data of single chats or of every chat the bot can no longer reach.
/// </summary>
public partial class DashboardChats : DashboardComponentBase, IDisposable
{
    /// <summary>
    /// The card title. Defaults to the localized "Chats".
    /// </summary>
    [Parameter]
    public string? Title { get; set; }

    private const int MaxConcurrentChatFetches = 5;

    /// <summary>
    /// Longest chat name shown; longer names are cut with an ellipsis and shown in full in a tooltip.
    /// </summary>
    public const int MaxNameLength = 45;
    private readonly int[] _pageSizeOptions = [10, 25, 50, 100];
    private readonly Dictionary<long, string> _chatNames = new();
    private Task<List<long>> _chatIdsTask = Task.FromResult(new List<long>());
    private MudTable<ChatRow>? _table;
    private bool _loadingChatIds;
    private bool _working;
    private int _progressDone;
    private int _progressTotal;
    private string _progressLabel = string.Empty;
    private bool _isDisposed;
    private IDatabaseService _databaseService = default!;
    private IBotService _botService = default!;

    private static readonly DialogOptions SendMessageDialogOptions = new()
    {
        MaxWidth = MaxWidth.Small,
        FullWidth = true,
        CloseButton = true,
        CloseOnEscapeKey = true,
        BackdropClick = false,
    };

    private static readonly DialogOptions ChatInfoDialogOptions = new()
    {
        MaxWidth = MaxWidth.Small,
        FullWidth = true,
        CloseButton = true,
        CloseOnEscapeKey = true,
    };

    [Inject] protected IBotRegistry BotRegistry { get; set; } = default!;
    [Inject] protected ILogger<DashboardChats> Logger { get; set; } = default!;
    [Inject] protected IBroadcastService BroadcastService { get; set; } = default!;
    [Inject] protected IStringLocalizer<DashboardChats> L { get; set; } = default!;

    /// <inheritdoc />
    protected override IStringLocalizer Localizer => L;

    protected override async Task OnInitializedAsync()
    {
        _databaseService = BotRegistry.GetService<IDatabaseService>(BotName);
        _botService = BotRegistry.GetService<IBotService>(BotName);
        await LoadChatIds(true);
    }

    /// <summary>
    /// Reloads the list of chat IDs from the database and refetches the current page, including cached chat names.
    /// </summary>
    protected async Task RefreshChats()
    {
        _chatNames.Clear();
        await ReloadChats(false);
    }

    private async Task ReloadChats(bool noToast)
    {
        await LoadChatIds(noToast);
        if (_table != null)
        {
            await _table.ReloadServerData();
        }
    }

    /// <summary>
    /// Loads the IDs of all known chats. Chat details are fetched later, one page at a time.
    /// </summary>
    protected async Task LoadChatIds(bool noToast)
    {
        _loadingChatIds = true;
        try
        {
            _chatIdsTask = FetchChatIds(noToast);
            await _chatIdsTask;
        }
        finally
        {
            _loadingChatIds = false;
        }
    }

    private async Task<List<long>> FetchChatIds(bool noToast)
    {
        try
        {
            var chatIds = (await _databaseService.GetAllChatIds()).ToList();
            if (!noToast)
            {
                Snackbar.Add(L["Chats.Load.Found", chatIds.Count], Severity.Success);
            }

            return chatIds;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load chats");
            Snackbar.Add(L["Chats.Load.Error"], Severity.Error);
            return [];
        }
    }

    /// <summary>
    /// Builds the requested table page at once from the chat IDs and the names read before, with a placeholder for
    /// every name still to be read. Those names are then read from Telegram in parallel, and each row is completed as
    /// its answer arrives. Chats that could not be fetched are shown as unavailable and retried on the next load. For
    /// a bot that is not configured, every chat is shown as unavailable together with a "not configured" message.
    /// </summary>
    protected async Task<TableData<ChatRow>> LoadPage(TableState state, CancellationToken cancellationToken)
    {
        var chatIds = await _chatIdsTask;
        var offset = state.Page * state.PageSize;
        var rows = chatIds
            .Skip(offset)
            .Take(state.PageSize)
            .Select((id, i) => _chatNames.TryGetValue(id, out var name)
                ? new ChatRow(offset + i + 1, id, name, true)
                : new ChatRow(offset + i + 1, id, string.Empty, false) { NameLoading = true })
            .ToList();

        if (rows.Exists(row => row.NameLoading))
        {
            _ = LoadNames(rows, cancellationToken);
        }

        return new TableData<ChatRow> { Items = rows, TotalItems = chatIds.Count };
    }

    /// <summary>
    /// Reads the names the rows are still waiting for and completes each row as its name arrives. Stops when the
    /// table asks for another page.
    /// </summary>
    private async Task LoadNames(List<ChatRow> rows, CancellationToken cancellationToken)
    {
        var missing = rows
            .Select((row, index) => (row.Id, Index: index, row.NameLoading))
            .Where(row => row.NameLoading)
            .ToList();
        var notConfigured = 0;
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = MaxConcurrentChatFetches,
            CancellationToken = cancellationToken,
        };

        try
        {
            await Parallel.ForEachAsync(missing, options, async (row, ct) =>
            {
                string? name = null;
                try
                {
                    var chat = await _botService.Client.GetChat(row.Id, ct);
                    name = GetChatName(chat);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (BotNotConfiguredException)
                {
                    Interlocked.Exchange(ref notConfigured, 1);
                }
                catch (RequestException ex)
                {
                    LogTelegramFailure(Logger, ex, "loading a chat", row.Id);
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex, "Error while getting chat '{ChatId}'", row.Id);
                }

                await InvokeAsync(() => ShowName(rows, row.Index, name));
            });

            if (notConfigured != 0)
            {
                await InvokeAsync(() =>
                {
                    if (!_isDisposed)
                    {
                        ShowNotConfigured();
                    }
                });
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The table asked for another page, which reads its own names.
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load chat names");
        }
    }

    /// <summary>
    /// Puts the name into its row, or marks the chat as unavailable when <paramref name="name"/> is null.
    /// </summary>
    private void ShowName(List<ChatRow> rows, int index, string? name)
    {
        if (_isDisposed)
        {
            return;
        }

        var row = rows[index];
        if (name is null)
        {
            rows[index] = row with { Name = L["Chats.Unavailable"], NameLoading = false };
        }
        else
        {
            _chatNames[row.Id] = name;
            rows[index] = row with { Name = name, Available = true, NameLoading = false };
        }

        StateHasChanged();
    }

    /// <summary>
    /// Opens the dialog for composing and sending a message to the chat.
    /// </summary>
    protected Task SendMessage(ChatRow chat)
    {
        var parameters = new DialogParameters<SendMessageDialog>
        {
            { x => x.BotName, BotName },
            { x => x.ChatId, chat.Id },
            { x => x.ChatName, chat.Name },
        };

        return DialogService.ShowAsync<SendMessageDialog>(null, parameters, SendMessageDialogOptions);
    }

    /// <summary>
    /// Opens the chat info dialog and, when the operator picks one of its actions, opens the message dialog for the
    /// chat or starts deleting it.
    /// </summary>
    protected async Task ShowInfo(ChatRow chat)
    {
        var parameters = new DialogParameters<ChatInfoDialog>
        {
            { x => x.BotName, BotName },
            { x => x.ChatId, chat.Id },
            { x => x.ChatName, chat.Available ? chat.Name : null },
        };

        var dialog = await DialogService.ShowAsync<ChatInfoDialog>(null, parameters, ChatInfoDialogOptions);
        var result = await dialog.Result;
        if (result is not { Canceled: false, Data: ChatInfoResult choice })
        {
            return;
        }

        if (choice.Action == ChatInfoAction.Delete)
        {
            await DeleteChat(chat);
        }
        else if (choice.ChatName is { } name)
        {
            await SendMessage(chat with { Name = name, Available = true });
        }
    }

    /// <summary>
    /// Asks for confirmation, then deletes the chat and all data the bot stores for it.
    /// </summary>
    protected async Task DeleteChat(ChatRow chat)
    {
        var label = chat.Available ? $"'{chat.Name}' ({chat.Id})" : chat.Id.ToString();
        var confirmed = await DialogService.ShowMessageBoxAsync(
            L["Chats.Delete.Title"],
            L["Chats.Delete.Confirm", label, BotName],
            yesText: L["Common.Delete"],
            noText: L["Common.Cancel"],
            options: new DialogOptions { CloseButton = true, MaxWidth = MaxWidth.Small });

        if (confirmed != true)
        {
            return;
        }

        _working = true;
        try
        {
            await _databaseService.DeleteChat(chat.Id);
            _chatNames.Remove(chat.Id);
            Snackbar.Add(L["Chats.Delete.Done", chat.Id], Severity.Success);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to delete chat '{ChatId}'", chat.Id);
            Snackbar.Add(L["Chats.Delete.Error", chat.Id], Severity.Error);
        }
        finally
        {
            _working = false;
        }

        await ReloadChats(true);
    }

    /// <summary>
    /// Checks every known chat with Telegram, then, after confirmation, deletes the chats the bot can no longer
    /// reach (see <see cref="ChatReachability.IsUnreachable"/>) together with all their data. Chats whose check
    /// failed for another reason are kept.
    /// </summary>
    protected async Task CleanUpUnreachableChats()
    {
        _working = true;
        try
        {
            List<long> chatIds;
            try
            {
                chatIds = (await _databaseService.GetAllChatIds()).ToList();
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Failed to load chats");
                Snackbar.Add(L["Chats.Load.Error"], Severity.Error);
                return;
            }

            var (unreachable, failed, notConfigured) = await FindUnreachableChats(chatIds);
            if (notConfigured)
            {
                ShowNotConfigured();
                return;
            }

            var failedNote = failed > 0 ? " " + L["Chats.CleanUp.FailedNote", failed] : string.Empty;

            if (unreachable.Count == 0)
            {
                Snackbar.Add(L["Chats.CleanUp.NoneFound"] + failedNote, failed > 0 ? Severity.Warning : Severity.Info);
                return;
            }

            var confirmed = await DialogService.ShowMessageBoxAsync(
                L["Chats.CleanUp.Title"],
                L["Chats.CleanUp.Confirm", unreachable.Count, chatIds.Count, BotName] + failedNote,
                yesText: L["Common.Delete"],
                noText: L["Common.Cancel"],
                options: new DialogOptions { CloseButton = true, MaxWidth = MaxWidth.Small });

            if (confirmed != true)
            {
                return;
            }

            var deleted = 0;
            foreach (var chatId in unreachable)
            {
                try
                {
                    await _databaseService.DeleteChat(chatId);
                    _chatNames.Remove(chatId);
                    deleted++;
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex, "Failed to delete chat '{ChatId}'", chatId);
                }
            }

            if (deleted == unreachable.Count)
            {
                Snackbar.Add(L["Chats.CleanUp.Done", deleted], Severity.Success);
            }
            else
            {
                Snackbar.Add(L["Chats.CleanUp.Partial", deleted, unreachable.Count], Severity.Warning);
            }
        }
        finally
        {
            _working = false;
            ResetProgress();
        }

        await ReloadChats(true);
    }

    /// <summary>
    /// Requests every chat from Telegram, a few at a time, and returns the chats the bot can no longer reach, the
    /// number of chats whose check failed for another reason, and whether the bot is not configured.
    /// </summary>
    private async Task<(List<long> Unreachable, int Failed, bool NotConfigured)> FindUnreachableChats(List<long> chatIds)
    {
        var unreachable = new System.Collections.Concurrent.ConcurrentBag<long>();
        var failed = 0;
        var notConfigured = 0;
        StartProgress(L["Chats.CleanUp.Progress"], chatIds.Count);
        await ReportProgress();

        var options = new ParallelOptions { MaxDegreeOfParallelism = MaxConcurrentChatFetches };
        await Parallel.ForEachAsync(chatIds, options, async (id, ct) =>
        {
            try
            {
                await _botService.Client.GetChat(id, ct);
            }
            catch (Exception ex) when (ChatReachability.IsUnreachable(ex))
            {
                unreachable.Add(id);
            }
            catch (BotNotConfiguredException)
            {
                Interlocked.Exchange(ref notConfigured, 1);
            }
            catch (RequestException ex)
            {
                Interlocked.Increment(ref failed);
                LogTelegramFailure(Logger, ex, "checking a chat", id);
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref failed);
                Logger.LogWarning(ex, "Could not check chat '{ChatId}'", id);
            }

            var done = Interlocked.Increment(ref _progressDone);
            if (done % 10 == 0 || done == chatIds.Count)
            {
                await ReportProgress();
            }
        });

        return (unreachable.Order().ToList(), failed, notConfigured != 0);
    }

    /// <summary>
    /// Opens the message editor for all known chats and, after confirmation, sends the message to every chat with
    /// Telegram-friendly pacing. Chats that cannot receive it are counted and skipped, so they never stop the
    /// broadcast. Once started, the broadcast runs to the end even if the page is closed; only the progress and
    /// result display are dropped then, and the outcome is still logged.
    /// </summary>
    protected async Task BroadcastMessage()
    {
        List<long> chatIds;
        try
        {
            chatIds = (await _databaseService.GetAllChatIds()).ToList();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load chats");
            Snackbar.Add(L["Chats.Load.Error"], Severity.Error);
            return;
        }

        if (chatIds.Count == 0)
        {
            Snackbar.Add(L["Chats.Broadcast.NoChats"], Severity.Info);
            return;
        }

        var parameters = new DialogParameters<SendMessageDialog>
        {
            { x => x.BotName, BotName },
            { x => x.Title, L["Chats.Broadcast.DialogTitle", chatIds.Count].Value },
            { x => x.SendText, L["Chats.Broadcast.SendAll"].Value },
            { x => x.SubmitHandler, _ => ConfirmBroadcast(chatIds.Count) },
        };

        var dialog = await DialogService.ShowAsync<SendMessageDialog>(null, parameters, SendMessageDialogOptions);
        var result = await dialog.Result;
        if (result is not { Canceled: false, Data: string message })
        {
            return;
        }

        _working = true;
        StartProgress(L["Chats.Broadcast.Progress"], chatIds.Count);
        try
        {
            var progress = new SyncProgress(done =>
            {
                _progressDone = done;
                if (!_isDisposed && (done % 10 == 0 || done == chatIds.Count))
                {
                    _ = ReportProgress();
                }
            });

            var broadcast = await BroadcastService.Broadcast(BotName, chatIds, message, progress);
            if (!_isDisposed)
            {
                ShowBroadcastResult(broadcast, chatIds.Count);
            }
        }
        catch (BotNotConfiguredException)
        {
            if (!_isDisposed)
            {
                ShowNotConfigured();
            }
        }
        catch (RequestException ex)
        {
            LogTelegramFailure(Logger, ex, "sending a message to all chats");
            if (!_isDisposed)
            {
                Snackbar.Add(GetTelegramFailureMessage(ex), Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to send message to all chats");
            if (!_isDisposed)
            {
                Snackbar.Add(L["Chats.Broadcast.Error"], Severity.Error);
            }
        }
        finally
        {
            _working = false;
            ResetProgress();
        }
    }

    private async Task<bool> ConfirmBroadcast(int chatCount)
    {
        var confirmed = await DialogService.ShowMessageBoxAsync(
            L["Chats.Broadcast.Title"],
            L["Chats.Broadcast.Confirm", BotName, chatCount],
            yesText: L["Common.Send"],
            noText: L["Common.Cancel"],
            options: new DialogOptions { CloseButton = true, MaxWidth = MaxWidth.Small });

        return confirmed == true;
    }

    private void ShowNotConfigured()
    {
        Snackbar.Add(L["Common.NotConfigured"], Severity.Warning);
    }

    private void ShowBroadcastResult(BroadcastResult result, int total)
    {
        var notes = new List<string>();
        if (result.Unreachable.Count > 0)
        {
            notes.Add(L["Chats.Broadcast.UnreachableNote", result.Unreachable.Count]);
        }

        if (result.Failed.Count > 0)
        {
            notes.Add(L["Chats.Broadcast.FailedNote", result.Failed.Count]);
        }

        string text = L["Chats.Broadcast.Result", result.Sent, total];
        if (notes.Count == 0)
        {
            Snackbar.Add(text, Severity.Success);
        }
        else
        {
            Snackbar.Add($"{text}; {string.Join(", ", notes)}", Severity.Warning);
        }
    }

    private void StartProgress(string label, int total)
    {
        _progressLabel = label;
        _progressDone = 0;
        _progressTotal = total;
    }

    private void ResetProgress()
    {
        _progressDone = 0;
        _progressTotal = 0;
    }

    /// <summary>
    /// Re-renders the component so the progress of a long-running chat operation is shown.
    /// </summary>
    protected virtual Task ReportProgress()
    {
        return InvokeAsync(StateHasChanged);
    }

    /// <summary>
    /// Marks the component as gone, so a broadcast that is still running stops updating it.
    /// </summary>
    public void Dispose()
    {
        GC.SuppressFinalize(this);
        _isDisposed = true;
    }

    /// <summary>
    /// Reports progress on the calling thread, unlike <see cref="Progress{T}"/>, which posts to a captured context.
    /// </summary>
    private sealed class SyncProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    private static string GetChatName(ChatFullInfo chat)
    {
        return !string.IsNullOrWhiteSpace(chat.Title)
            ? chat.Title
            : $"{chat.FirstName} {chat.LastName}".Trim();
    }

    /// <summary>
    /// A table row for one chat. <paramref name="Available"/> is false when Telegram could not return the chat, and
    /// while its name is still being read.
    /// </summary>
    protected sealed record ChatRow(int Number, long Id, string Name, bool Available)
    {
        /// <summary>
        /// Whether the chat's name is still being read from Telegram.
        /// </summary>
        public bool NameLoading { get; init; }
    }
}
