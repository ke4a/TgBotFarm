using BotFarm.Components;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Extensions;
using BotFarm.Logging;
using BotFarm.Shared;
using BotFarm.Shared.Utilities;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;
using MudBlazor;

namespace BotFarm.Pages;

/// <summary>
/// Code-behind for the operational dashboard page.
/// </summary>
public partial class Dashboard : IAsyncDisposable
{
    /// <summary>
    /// The time zone times are shown in, cascaded by <see cref="MainLayout"/>.
    /// </summary>
    [CascadingParameter] private DisplayTimeZone DisplayTimeZone { get; set; } = DisplayTimeZone.ServerLocal;

    private readonly List<BotRuntimeStatus> _botStatuses = [];
    private readonly CancellationTokenSource _disposal = new();
    private bool _pollingBotStatuses;
    private ElementReference _uptimeElement;
    private IJSObjectReference? _uptimeModule;
    private IJSObjectReference? _uptimeTicker;
    private bool _loadingStats;
    private bool _loadingLogs;
    private bool _loadingBotStatuses;
    private bool _shuttingDown;
    private bool _disposed;
    private long? _usedMemoryBytes;
    private long? _memoryThresholdBytes;
    private string? _uptime;
    private string? _logsDirectory;
    private readonly List<LogFileEntry> _logFiles = [];

    [Inject] private HealthCheckService HealthChecks { get; set; } = default!;
    [Inject] private IHostApplicationLifetime ApplicationLifetime { get; set; } = default!;
    [Inject] protected ILogger<Dashboard> Logger { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;
    [Inject] private IDialogService DialogService { get; set; } = default!;
    [Inject] private IAppSettingsService SettingsService { get; set; } = default!;
    [Inject] private LogLevelController LogLevels { get; set; } = default!;
    [Inject] private IJSRuntime JSRuntime { get; set; } = default!;
    [Inject] private IAdminHistory History { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthenticationStateProvider { get; set; } = default!;
    [Inject] protected IBotControlService BotControlService { get; set; } = default!;
    [Inject] private IMetricsLinks Links { get; set; } = default!;
    [Inject] protected IAppDataPaths DataPaths { get; set; } = default!;
    [Inject] protected IStringLocalizer<Dashboard> L { get; set; } = default!;
    [Inject] protected IStringLocalizer<SharedResources> Units { get; set; } = default!;

    protected override async Task OnInitializedAsync()
    {
        LoadBotStatuses();
        await Task.WhenAll(LoadHealth(), LoadLogs());
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        // The browser keeps the uptime ticking, so it needs no server renders after this.
        var seconds = (DateTime.UtcNow - Program.StartTime).TotalSeconds;
        var module = await JSRuntime.InvokeAsync<IJSObjectReference>("import", "./js/uptime.js");
        if (_disposed)
        {
            // The page was left while the module loaded, so DisposeAsync never saw it.
            await DisposeUptimeAsync(null, module);
            return;
        }

        _uptimeModule = module;
        var ticker = await module.InvokeAsync<IJSObjectReference>("startUptime", _uptimeElement, seconds);
        if (_disposed)
        {
            // The page was left while the ticker started, so its interval must be cleared here.
            await DisposeUptimeAsync(ticker, null);
            return;
        }

        _uptimeTicker = ticker;
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        await _disposal.CancelAsync();
        _disposal.Dispose();
        var ticker = _uptimeTicker;
        var module = _uptimeModule;
        _uptimeTicker = null;
        _uptimeModule = null;
        await DisposeUptimeAsync(ticker, module);
    }

    private static async Task DisposeUptimeAsync(IJSObjectReference? ticker, IJSObjectReference? module)
    {
        try
        {
            if (ticker is not null)
            {
                await ticker.InvokeVoidAsync("dispose");
                await ticker.DisposeAsync();
            }

            if (module is not null)
            {
                await module.DisposeAsync();
            }
        }
        catch (Exception ex) when (ex is JSDisconnectedException or TaskCanceledException or ObjectDisposedException)
        {
            // The circuit is gone or closing, so the page and its ticker are gone too.
        }
    }

    /// <summary>
    /// How often the bot statuses are read again while a bot's state is still being applied.
    /// </summary>
    protected virtual TimeSpan PendingBotStatusPollInterval => TimeSpan.FromSeconds(3);

    /// <summary>
    /// Reads the bot statuses. They are read again while any bot is <see cref="BotRuntimeState.Pending"/>, so the card
    /// settles without a manual refresh.
    /// </summary>
    protected void LoadBotStatuses()
    {
        _loadingBotStatuses = true;
        try
        {
            _botStatuses.Clear();
            _botStatuses.AddRange(BotControlService.GetStatuses());
        }
        finally
        {
            _loadingBotStatuses = false;
        }

        _ = PollPendingBotStatusesAsync();
    }

    private async Task PollPendingBotStatusesAsync()
    {
        if (_pollingBotStatuses || _disposed)
        {
            return;
        }

        _pollingBotStatuses = true;
        try
        {
            while (_botStatuses.Any(status => status.Status == BotRuntimeState.Pending))
            {
                await Task.Delay(PendingBotStatusPollInterval, _disposal.Token);
                _botStatuses.Clear();
                _botStatuses.AddRange(BotControlService.GetStatuses());
                StateHasChanged();
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // The page was left, so there is nothing to keep up to date.
        }
        finally
        {
            _pollingBotStatuses = false;
        }
    }

    private async Task LoadHealth()
    {
        _loadingStats = true;
        try
        {
            var report = await HealthChecks.CheckHealthAsync(registration => registration.Tags.Contains("BotFarmHealth"));

            if (report.Entries.TryGetValue("AppStats", out var appStats)
                && appStats.Data.TryGetValue("Uptime", out var uptimeValue))
            {
                _uptime = Convert.ToString(uptimeValue);
            }

            if (report.Entries.TryGetValue(HealthCheckExtensions.MemoryCheckName, out var memory))
            {
                _usedMemoryBytes = ReadInt64(memory.Data, "UsedBytes");
                _memoryThresholdBytes = ReadInt64(memory.Data, "ThresholdBytes");
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load health data.");
            Snackbar.Add(L["Dashboard.Error.Health"], Severity.Error);
        }
        finally
        {
            _loadingStats = false;
        }
    }

    protected async Task LoadLogs()
    {
        _loadingLogs = true;
        try
        {
            _logsDirectory = GetLogsDirectory();

            if (string.IsNullOrWhiteSpace(_logsDirectory))
            {
                return;
            }

            var files = Directory.GetFiles(_logsDirectory);
            _logFiles.Clear();
            foreach (var file in files.OrderByDescending(File.GetLastWriteTimeUtc))
            {
                var info = new FileInfo(file);
                _logFiles.Add(new LogFileEntry(_logFiles.Count + 1, info.Name, info.Length, info.LastWriteTimeUtc));
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load log files.");
            Snackbar.Add(L["Dashboard.Error.Logs"], Severity.Error);
        }
        finally
        {
            _loadingLogs = false;
        }
    }

    private string? GetLogsDirectory()
    {
        var logsFolder = DataPaths.Logs;
        if (Directory.Exists(logsFolder))
        {
            return logsFolder;
        }

        return null;
    }

    private async Task ViewLog(LogFileEntry logFile)
    {
        if (string.IsNullOrWhiteSpace(_logsDirectory))
        {
            Snackbar.Add(L["Dashboard.Logs.FolderNotFound"], Severity.Error);
            return;
        }

        var filePath = Path.Combine(_logsDirectory, logFile.Name);
        if (!File.Exists(filePath))
        {
            Snackbar.Add(L["Dashboard.Logs.FileNotFound"], Severity.Error);
            await LoadLogs();
            return;
        }

        var parameters = new DialogParameters<LogViewerDialog>
        {
            { x => x.FilePath, filePath }
        };

        var options = new DialogOptions
        {
            CloseButton = true,
            MaxWidth = MaxWidth.ExtraLarge,
            FullWidth = true
        };

        _ = await DialogService.ShowAsync<LogViewerDialog>(logFile.Name, parameters, options);
    }

    private async Task DownloadLog(LogFileEntry logFile)
    {
        if (string.IsNullOrWhiteSpace(_logsDirectory))
        {
            Snackbar.Add(L["Dashboard.Logs.FolderNotFound"], Severity.Error);
            return;
        }

        var filePath = Path.Combine(_logsDirectory, logFile.Name);
        if (!File.Exists(filePath))
        {
            Snackbar.Add(L["Dashboard.Logs.FileNotFound"], Severity.Error);
            await LoadLogs();
            return;
        }

        await JSRuntime.DownloadAsync(filePath, logFile.Name);
    }

    private async Task ConfirmShutdown()
    {
        var dialog = await DialogService.ShowMessageBoxAsync(
            L["Dashboard.Shutdown.Title"],
            L["Dashboard.Shutdown.Confirm"],
            yesText: L["Dashboard.Shutdown.Yes"],
            noText: L["Common.Cancel"],
            options: new DialogOptions { CloseButton = true, MaxWidth = MaxWidth.Small });

        if (dialog.HasValue && dialog.Value)
        {
            await Shutdown();
        }
    }

    private async Task Shutdown()
    {
        if (_shuttingDown)
        {
            return;
        }

        _shuttingDown = true;
        try
        {
            var administrator = await AuthenticationStateProvider.GetUserNameAsync();
            Snackbar.Add(L["Dashboard.Shutdown.Stopping"], Severity.Warning);
            Logger.LogWarning("Shutdown from Dashboard.");
            // Recorded before the stop begins, so the entry is stored while the application still runs.
            await History.RecordAsync(new AdminHistoryEntry
            {
                Administrator = administrator,
                Action = AdminActions.AppShutdown,
                Result = AdminHistoryResult.Requested
            });
            ApplicationLifetime.StopApplication();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to shut down application.");
            Snackbar.Add(L["Dashboard.Shutdown.Error"], Severity.Error);
            _shuttingDown = false;
        }
    }

    private string RestartEveryText =>
        ((AppGroupSettingsDocument)SettingsService.GetSettings(AppSettingsGroup.App)).RestartEveryHours is > 0 and var hours
            ? L["Dashboard.App.RestartEvery.Hours", hours]
            : L["Dashboard.App.RestartEvery.Off"];

    private Task ShowHealthChecks() => HealthChecksDialog.ShowAsync(DialogService, L, DisplayTimeZone);

    private Task EditLogSettings() => LogSettingsDialog.ShowAsync(DialogService, L, DisplayTimeZone);

    private async Task EditAppSettings()
    {
        if (await AppSettingsDialog.ShowAsync(DialogService, L, DisplayTimeZone))
        {
            await LoadHealth();
        }
    }

    private double? MemoryPercent =>
        _usedMemoryBytes is { } usedMemory && _memoryThresholdBytes is > 0 and var threshold
            ? Math.Min(100d, usedMemory * 100d / threshold)
            : null;

    private Color MemoryColor => _usedMemoryBytes >= _memoryThresholdBytes
        ? Color.Error
        : MemoryPercent >= 75 ? Color.Warning : Color.Success;

    private string? MemoryText => _usedMemoryBytes is { } usedMemory
        ? FormatUtils.FormatBytes(usedMemory, 0, Units)
        : null;

    private string MemoryCaption => _usedMemoryBytes is { } usedMemory && _memoryThresholdBytes is > 0 and var threshold
        ? L["Dashboard.App.MemoryOfThreshold",
            Math.Round(usedMemory * 100d / threshold, MidpointRounding.AwayFromZero),
            FormatUtils.FormatBytes(threshold, 0, Units)]
        : string.Empty;

    private static long? ReadInt64(IReadOnlyDictionary<string, object> data, string key)
    {
        return data.TryGetValue(key, out var value) ? ToInt64(value) : null;
    }

    private static long ToInt64(object? value)
    {
        return value switch
        {
            null => 0,
            long longValue => longValue,
            int intValue => intValue,
            _ => Convert.ToInt64(value)
        };
    }

    private sealed record LogFileEntry(int Number, string Name, long Size, DateTime LastModified);
}
