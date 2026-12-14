using System.Reflection;
using BotFarm.Core.Telemetry;
using BotFarm.Telemetry;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

namespace BotFarm.Extensions;

/// <summary>
/// Registers the export of BotFarm's metrics and logs over OTLP.
/// </summary>
public static class TelemetryExtensions
{
    /// <summary>Name of .NET's built-in meter for garbage collection, thread pool, CPU and process memory.</summary>
    internal const string RuntimeMeterName = "System.Runtime";

    /// <summary>The <c>service.name</c> resource attribute of the exported metrics and logs.</summary>
    internal const string ServiceName = "BotFarm";

    /// <summary>How often the collected metrics are exported.</summary>
    internal static readonly TimeSpan ExportInterval = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Turns on the OTLP export of metrics and logs when an endpoint is set in <c>Telemetry:OtlpEndpoint</c> or
    /// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c>. When neither is set, nothing is registered.
    /// </summary>
    /// <remarks>
    /// Export headers are never logged. Log export failures are not logged either, since those lines would go to the
    /// failing export too; a metric export outage reports the same endpoint being down.
    /// <c>Logging:OpenTelemetry:LogLevel</c> sets levels for the log export alone.
    /// </remarks>
    public static IServiceCollection AddBotFarmTelemetry(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = OtlpExportSettings.Resolve(configuration);
        if (settings is null)
        {
            return services;
        }

        services.AddSingleton(settings);
        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(
                serviceName: ServiceName,
                serviceVersion: GetInformationalVersion()))
            .WithMetrics(metrics => metrics
                .AddMeter(UpdateMetrics.MeterName, RuntimeMeterName)
                .AddReader(CreateReader))
            .WithLogging(
                logging => logging.AddProcessor(CreateLogProcessor),
                options => options.IncludeFormattedMessage = true);

        services.AddSingleton<AppMemoryMetrics>();

        // After AddOpenTelemetry, so the meter provider is listening when the zeros are recorded.
        services.AddHostedService<TelemetryStartupService>();

        return services;
    }

    private static MetricReader CreateReader(IServiceProvider serviceProvider)
    {
        var options = serviceProvider.GetRequiredService<OtlpExportSettings>()
            .CreateExporterOptions(Core.Constants.Telemetry.MetricsPath);
        var exporter = new LoggingMetricExporter(
            options,
            serviceProvider.GetRequiredService<ILogger<LoggingMetricExporter>>());

        return new PeriodicExportingMetricReader(exporter, (int)ExportInterval.TotalMilliseconds);
    }

    private static BaseProcessor<LogRecord> CreateLogProcessor(IServiceProvider serviceProvider)
    {
        var options = serviceProvider.GetRequiredService<OtlpExportSettings>()
            .CreateExporterOptions(Core.Constants.Telemetry.LogsPath);

        return new BatchLogRecordExportProcessor(new OtlpLogExporter(options));
    }

    private static string? GetInformationalVersion()
    {
        return typeof(TelemetryExtensions).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
    }
}
