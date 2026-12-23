using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace BotFarm.Pages;

/// <summary>
/// History page, which lists the administrator actions, newest first.
/// </summary>
public partial class HistoryDashboard
{
    /// <summary>
    /// The time zone times are shown in, cascaded by <see cref="MainLayout"/>.
    /// </summary>
    [CascadingParameter] private DisplayTimeZone DisplayTimeZone { get; set; } = DisplayTimeZone.ServerLocal;

    private readonly int[] _pageSizeOptions = [10, 25, 50, 100];
    private MudTable<AdminHistoryEntry>? _table;
    private bool _loadFailed;
    private int _totalCount;

    [Inject] private IAdminHistory History { get; set; } = default!;
    [Inject] private ILogger<HistoryDashboard> Logger { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;
    [Inject] private IStringLocalizer<HistoryDashboard> L { get; set; } = default!;

    private Task Refresh() => _table!.ReloadServerData();

    private async Task<TableData<AdminHistoryEntry>> LoadPage(TableState state, CancellationToken cancellationToken)
    {
        try
        {
            var page = await History.FindAsync(
                new AdminHistoryFilter(),
                state.Page * state.PageSize,
                state.PageSize,
                cancellationToken);
            _loadFailed = false;
            _totalCount = page.TotalCount;
            return new TableData<AdminHistoryEntry> { Items = page.Entries, TotalItems = page.TotalCount };
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            Logger.LogError(ex, "Failed to load the action history.");
            Snackbar.Add(L["History.LoadError"], Severity.Error);
            _loadFailed = true;
            // A smaller total would make the table leave this page and load again by itself.
            return new TableData<AdminHistoryEntry> { Items = [], TotalItems = _totalCount };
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
