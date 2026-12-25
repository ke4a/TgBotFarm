using System.Globalization;
using BotFarm.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace BotFarm.Components;

/// <summary>
/// Runs every registered health check on demand and lists the results.
/// </summary>
public partial class HealthChecksDialog
{
    private static readonly DialogOptions DialogOptions = new()
    {
        MaxWidth = MaxWidth.Large,
        FullWidth = true,
        CloseButton = true,
        CloseOnEscapeKey = true,
    };

    private readonly List<HealthEntry> _entries = [];
    private HealthReport? _report;
    private DateTime? _checkedAt;
    private bool _loading;
    private bool _failed;

    /// <summary>
    /// The time zone the time of the last run is shown in.
    /// </summary>
    [Parameter]
    public DisplayTimeZone DisplayTimeZone { get; set; } = DisplayTimeZone.ServerLocal;

    [Inject] private HealthCheckService HealthChecks { get; set; } = default!;
    [Inject] private ILogger<HealthChecksDialog> Logger { get; set; } = default!;
    [Inject] private IStringLocalizer<HealthChecksDialog> L { get; set; } = default!;

    /// <summary>
    /// Opens the dialog.
    /// </summary>
    /// <param name="displayTimeZone">The time zone the time of the last run is shown in.</param>
    public static Task ShowAsync(
        IDialogService dialogService,
        IStringLocalizer localizer,
        DisplayTimeZone displayTimeZone)
    {
        var parameters = new DialogParameters<HealthChecksDialog> { { x => x.DisplayTimeZone, displayTimeZone } };
        return dialogService.ShowAsync<HealthChecksDialog>(localizer["Health.Title"], parameters, DialogOptions);
    }

    protected override Task OnInitializedAsync() => LoadReport();

    private async Task LoadReport()
    {
        _loading = true;
        try
        {
            _report = await HealthChecks.CheckHealthAsync();
            _checkedAt = DateTime.UtcNow;
            _entries.Clear();
            _entries.AddRange(_report.Entries
                .OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
                .Select(entry => new HealthEntry(entry.Key, entry.Value)));
            _failed = false;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to run health checks.");
            _report = null;
            _checkedAt = null;
            _failed = true;
        }
        finally
        {
            _loading = false;
        }
    }

    private string StatusText(HealthStatus status) => status switch
    {
        HealthStatus.Healthy => L["Health.Status.Healthy"],
        HealthStatus.Degraded => L["Health.Status.Degraded"],
        _ => L["Health.Status.Unhealthy"]
    };

    private static Color StatusColor(HealthStatus status) => status switch
    {
        HealthStatus.Healthy => Color.Success,
        HealthStatus.Degraded => Color.Warning,
        _ => Color.Error
    };

    private static string FormatValue(object? value) =>
        Convert.ToString(value, CultureInfo.CurrentCulture) ?? string.Empty;

    private sealed record HealthEntry(string Name, HealthReportEntry Entry);
}
