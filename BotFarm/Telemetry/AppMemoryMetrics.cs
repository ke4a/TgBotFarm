using System.Diagnostics.Metrics;
using BotFarm.Core.Telemetry;
using BotFarm.Extensions;
using BotFarm.Health;
using Microsoft.Extensions.Options;

namespace BotFarm.Telemetry;

/// <summary>
/// Reports the app's memory use, GC heap size and memory warning threshold, in bytes, on the meter
/// <see cref="UpdateMetrics.MeterName"/>.
/// </summary>
/// <remarks>
/// They come from the same sources as <see cref="MemoryHealthCheck"/>, so the chart matches the health check.
/// </remarks>
internal sealed class AppMemoryMetrics
{
    public AppMemoryMetrics(IMeterFactory meterFactory, IOptionsMonitor<MemoryCheckOptions> memoryCheckOptions)
    {
        var meter = meterFactory.Create(UpdateMetrics.MeterName);
        meter.CreateObservableGauge(
            "botfarm.memory.used",
            ProcessMemory.GetUsedBytes,
            "By",
            "Private memory of the process on Windows, its working set on other systems.");
        meter.CreateObservableGauge(
            "botfarm.memory.gc_heap",
            () => GC.GetGCMemoryInfo().HeapSizeBytes,
            "By",
            "Size of the managed heap, measured at the last garbage collection.");
        meter.CreateObservableGauge(
            "botfarm.memory.threshold",
            () => memoryCheckOptions.Get(HealthCheckExtensions.MemoryCheckName).Threshold,
            "By",
            "Memory use at which the memory health check fails.");
    }
}
