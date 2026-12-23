using System.Globalization;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Shared;
using BotFarm.Shared.Utilities;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;
using MudBlazor;

namespace BotFarm.Pages;

/// <summary>
/// History page, which lists the administrator actions, newest first, filtered by bot, action type and problems, and
/// downloads the matching ones as a CSV file.
/// </summary>
public partial class HistoryDashboard
{
    /// <summary>
    /// The time zone times are shown in, cascaded by <see cref="MainLayout"/>.
    /// </summary>
    [CascadingParameter] private DisplayTimeZone DisplayTimeZone { get; set; } = DisplayTimeZone.ServerLocal;

    private readonly int[] _pageSizeOptions = [10, 25, 50, 100];
    private MudTable<AdminHistoryEntry>? _table;
    private bool _loading = true;
    private bool _loadFailed;
    private int _totalCount;
    private AdminHistoryFilter _filter = new();
    private string? _appliedAddressBot;

    /// <summary>
    /// The bot the page address asks for.
    /// </summary>
    [SupplyParameterFromQuery(Name = "bot")] private string? AddressBot { get; set; }

    [Inject] private IEnumerable<IBotModule> BotModules { get; set; } = default!;
    [Inject] private IAdminHistory History { get; set; } = default!;
    [Inject] private IJSRuntime JSRuntime { get; set; } = default!;
    [Inject] private ILogger<HistoryDashboard> Logger { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;
    [Inject] private TimeProvider TimeProvider { get; set; } = default!;
    [Inject] private IStringLocalizer<HistoryDashboard> L { get; set; } = default!;

    // The address's bot is offered even when it is not installed, so its entries can be seen.
    private IEnumerable<string> BotChoices =>
        BotModules.Select(module => module.Name).Union(string.IsNullOrEmpty(AddressBot) ? [] : [AddressBot]);

    private string EmptyText =>
        _loadFailed ? L["History.LoadError"]
        : _filter == new AdminHistoryFilter() ? L["History.Empty"]
        : L["History.NoMatches"];

    // Parameters are also set again when the layout learns the time zone, which must not undo a chosen bot.
    protected override Task OnParametersSetAsync()
    {
        if (AddressBot == _appliedAddressBot)
        {
            return Task.CompletedTask;
        }

        _appliedAddressBot = AddressBot;
        return ApplyFilter(_filter with { BotName = AddressBot });
    }

    private Task Refresh() => _table!.ReloadServerData();

    private Task SelectBot(string? botName) => ApplyFilter(_filter with { BotName = botName });

    private Task SelectActionType(string? actionType) => ApplyFilter(_filter with { ActionType = actionType });

    private Task ShowProblemsOnly(bool problemsOnly) => ApplyFilter(_filter with { ProblemsOnly = problemsOnly });

    private Task ApplyFilter(AdminHistoryFilter filter)
    {
        _filter = filter;
        // The count of the previous filter's entries says nothing about these if their load fails.
        _totalCount = 0;

        // Before the table is rendered, its first load is still to come.
        if (_table is null)
        {
            return Task.CompletedTask;
        }

        if (_table.CurrentPage == 0)
        {
            return _table.ReloadServerData();
        }

        // A table that changes its page loads by itself.
        _table.NavigateTo(Page.First);
        return Task.CompletedTask;
    }

    private string BotChoiceText(string? botName) => botName switch
    {
        null => L["History.Filter.All"],
        "" => L["History.Filter.App"],
        _ => botName
    };

    private string ActionTypeChoiceText(string? actionType) =>
        actionType is null ? L["History.Filter.All"] : Text("Type", actionType);

    // The table renders itself after a load, but not the card header that depends on it.
    private async Task<TableData<AdminHistoryEntry>> LoadPage(TableState state, CancellationToken cancellationToken)
    {
        _loading = true;
        StateHasChanged();
        try
        {
            var page = await History.FindAsync(
                _filter,
                state.Page * state.PageSize,
                state.PageSize,
                cancellationToken);
            // What a superseded load read must not change what the newer one left behind.
            cancellationToken.ThrowIfCancellationRequested();
            _loading = false;
            _loadFailed = false;
            _totalCount = page.TotalCount;
            StateHasChanged();
            return new TableData<AdminHistoryEntry> { Items = page.Entries, TotalItems = page.TotalCount };
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            Logger.LogError(ex, "Failed to load the action history.");
            Snackbar.Add(L["History.LoadError"], Severity.Error);
            _loading = false;
            _loadFailed = true;
            StateHasChanged();
            // A smaller total would make the table leave this page and load again by itself.
            return new TableData<AdminHistoryEntry> { Items = [], TotalItems = _totalCount };
        }
    }

    private async Task DownloadCsv()
    {
        try
        {
            var entries = (await History.FindAsync(_filter)).Entries;
            var separator = await UsesDecimalComma() ? ';' : ',';
            using var file = new MemoryStream(AdminHistoryCsv.Write(entries, separator));
            var date = TimeProvider.GetUtcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            await JSRuntime.DownloadAsync(file, $"botfarm-history-{date}.csv");
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to download the action history.");
            Snackbar.Add(L["History.DownloadError"], Severity.Error);
        }
    }

    private async Task<bool> UsesDecimalComma()
    {
        try
        {
            return await JSRuntime.InvokeAsync<bool>("usesDecimalComma");
        }
        catch (JSException ex)
        {
            Logger.LogWarning(ex, "Failed to ask the browser for its decimal separator.");
            return false;
        }
    }

    private string AdministratorText(AdminHistoryEntry entry) => entry switch
    {
        { Administrator: null } => L["History.UnknownAdmin"],
        { TelegramUserId: { } userId } => L["History.TelegramAdmin", entry.Administrator, userId],
        _ => entry.Administrator
    };

    private string ActionText(AdminHistoryEntry entry)
    {
        var action = Text("Action", entry.Action);
        return entry.Target is { } target ? $"{action}: {TargetText(entry, target)}" : action;
    }

    // A chat without a name is stored with an empty one.
    private string TargetText(AdminHistoryEntry entry, string target)
    {
        if (!string.IsNullOrEmpty(entry.TargetName))
        {
            return $"{entry.TargetName} ({target})";
        }

        return entry.Action is AdminActions.SettingsSave or AdminActions.SettingsReset
            ? Text("Target", target)
            : target;
    }

    // Detail values are numbers, which are shown as they are, or names of settings and places.
    private IEnumerable<string> DetailLines(AdminHistoryEntry entry) =>
        entry.Details
            .GroupBy(detail => detail.Code, detail => Text("Setting", detail.Value))
            .Select(group => $"{Text("Detail", group.Key)}: {string.Join(", ", group)}");

    // A code without a text, such as one a later version stored, is shown as it is.
    private string Text(string family, string code)
    {
        var text = L[$"History.{family}.{code}"];
        return text.ResourceNotFound ? code : text.Value;
    }

    private static Color ResultColor(AdminHistoryResult result) => result switch
    {
        AdminHistoryResult.Done => Color.Success,
        AdminHistoryResult.Partial => Color.Warning,
        AdminHistoryResult.Failed => Color.Error,
        _ => Color.Default
    };
}
