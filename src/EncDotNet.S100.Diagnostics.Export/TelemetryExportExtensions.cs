using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace EncDotNet.S100.Diagnostics.Export;

/// <summary>
/// Adds the exporters a <see cref="TelemetryExportOptions"/> turns on to an
/// OpenTelemetry provider builder, so every host wires OTLP, console and
/// file export the same way.
/// </summary>
public static class TelemetryExportExtensions
{
    /// <summary>
    /// Adds the trace exporters <paramref name="options"/> turns on: OTLP,
    /// console and the file exporter.
    /// </summary>
    /// <param name="builder">The tracer provider builder.</param>
    /// <param name="options">Which exporters to add.</param>
    public static TracerProviderBuilder AddS100Exporters(
        this TracerProviderBuilder builder, TelemetryExportOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);

        if (options.FilePath is { } path)
        {
            builder.AddFileExporter(path);
        }
        if (options.OtlpTraces)
        {
            builder.AddOtlpExporter();
        }
        if (options.Console)
        {
            builder.AddConsoleExporter();
        }
        return builder;
    }

    /// <summary>
    /// Adds the metric exporters <paramref name="options"/> turns on: OTLP,
    /// console and the file exporter.
    /// </summary>
    /// <param name="builder">The meter provider builder.</param>
    /// <param name="options">Which exporters to add.</param>
    public static MeterProviderBuilder AddS100Exporters(
        this MeterProviderBuilder builder, TelemetryExportOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);

        if (options.FilePath is { } path)
        {
            builder.AddFileExporter(path);
        }
        if (options.OtlpMetrics)
        {
            builder.AddOtlpExporter();
        }
        if (options.Console)
        {
            builder.AddConsoleExporter();
        }
        return builder;
    }

    /// <summary>
    /// Adds the log exporters <paramref name="options"/> turns on: OTLP and
    /// console. The file exporter doesn't take logs.
    /// </summary>
    /// <param name="logging">The OpenTelemetry logger options.</param>
    /// <param name="options">Which exporters to add.</param>
    public static OpenTelemetryLoggerOptions AddS100Exporters(
        this OpenTelemetryLoggerOptions logging, TelemetryExportOptions options)
    {
        ArgumentNullException.ThrowIfNull(logging);
        ArgumentNullException.ThrowIfNull(options);

        if (options.OtlpLogs)
        {
            logging.AddOtlpExporter();
        }
        if (options.Console)
        {
            logging.AddConsoleExporter();
        }
        return logging;
    }
}
