namespace EncDotNet.S100.Diagnostics.Export;

/// <summary>
/// Which telemetry exporters a host turns on, read from the standard
/// OpenTelemetry environment variables plus the EncDotNet.S100 extras
/// (<see cref="FileExporterExtensions.FileExportEnvVar"/> and
/// <see cref="ConsoleExportEnvVar"/>). Shared by the viewer and the
/// <c>s100</c> CLI so both hosts honour the same variables.
/// </summary>
/// <remarks>
/// Every exporter is opt-in: the OTLP exporter for a signal is on only
/// when <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> or the signal's own
/// <c>OTEL_EXPORTER_OTLP_{SIGNAL}_ENDPOINT</c> is set, so a run without a
/// collector doesn't retry exports in the background. The OTLP exporter
/// itself reads the rest of the <c>OTEL_EXPORTER_OTLP_*</c> variables
/// (protocol, headers, timeout).
/// </remarks>
public sealed class TelemetryExportOptions
{
    /// <summary>
    /// The environment variable that, when <c>1</c>, adds the console
    /// exporter for traces, metrics and logs.
    /// </summary>
    public const string ConsoleExportEnvVar = "ENC_DOTNET_OTEL_CONSOLE";

    /// <summary>
    /// The wildcard that subscribes to every EncDotNet.S100 library's
    /// <c>ActivitySource</c> and <c>Meter</c>, which are named after their
    /// assembly.
    /// </summary>
    public const string SourceWildcard = "EncDotNet.S100.*";

    /// <summary>
    /// The <c>service.name</c> resource attribute: <c>OTEL_SERVICE_NAME</c>
    /// when set, otherwise the host's default.
    /// </summary>
    public required string ServiceName { get; init; }

    /// <summary>
    /// The newline-delimited JSON file traces and metrics are written to
    /// (<see cref="FileExporterExtensions.FileExportEnvVar"/>), or
    /// <see langword="null"/> when file export is off.
    /// </summary>
    public string? FilePath { get; init; }

    /// <summary>Whether the console exporter is on (<see cref="ConsoleExportEnvVar"/>).</summary>
    public bool Console { get; init; }

    /// <summary>Whether an OTLP endpoint is configured for traces.</summary>
    public bool OtlpTraces { get; init; }

    /// <summary>Whether an OTLP endpoint is configured for metrics.</summary>
    public bool OtlpMetrics { get; init; }

    /// <summary>Whether an OTLP endpoint is configured for logs.</summary>
    public bool OtlpLogs { get; init; }

    /// <summary>Whether any exporter receives traces.</summary>
    public bool ExportsTraces => OtlpTraces || Console || FilePath is not null;

    /// <summary>Whether any exporter receives metrics.</summary>
    public bool ExportsMetrics => OtlpMetrics || Console || FilePath is not null;

    /// <summary>Whether any exporter receives logs. The file exporter doesn't take logs.</summary>
    public bool ExportsLogs => OtlpLogs || Console;

    /// <summary>
    /// Reads the options from the environment.
    /// </summary>
    /// <param name="defaultServiceName">The <c>service.name</c> to use when
    /// <c>OTEL_SERVICE_NAME</c> isn't set.</param>
    /// <param name="getEnvironmentVariable">Environment lookup; defaults to
    /// <see cref="Environment.GetEnvironmentVariable(string)"/>.</param>
    public static TelemetryExportOptions FromEnvironment(
        string defaultServiceName,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultServiceName);
        var env = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;

        var serviceName = env("OTEL_SERVICE_NAME");
        var filePath = env(FileExporterExtensions.FileExportEnvVar);
        return new TelemetryExportOptions
        {
            ServiceName = string.IsNullOrWhiteSpace(serviceName) ? defaultServiceName : serviceName,
            FilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath,
            Console = string.Equals(env(ConsoleExportEnvVar), "1", StringComparison.Ordinal),
            OtlpTraces = IsOtlpEndpointConfigured(env, "TRACES"),
            OtlpMetrics = IsOtlpEndpointConfigured(env, "METRICS"),
            OtlpLogs = IsOtlpEndpointConfigured(env, "LOGS"),
        };
    }

    /// <summary>
    /// Whether an OTLP endpoint is configured for a signal, through
    /// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> or the signal's own
    /// <c>OTEL_EXPORTER_OTLP_{signal}_ENDPOINT</c>.
    /// </summary>
    /// <param name="getEnvironmentVariable">Environment lookup.</param>
    /// <param name="signal"><c>LOGS</c>, <c>TRACES</c> or <c>METRICS</c>.</param>
    public static bool IsOtlpEndpointConfigured(Func<string, string?> getEnvironmentVariable, string signal)
    {
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);
        ArgumentException.ThrowIfNullOrWhiteSpace(signal);
        return !string.IsNullOrWhiteSpace(getEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT"))
            || !string.IsNullOrWhiteSpace(getEnvironmentVariable($"OTEL_EXPORTER_OTLP_{signal}_ENDPOINT"));
    }
}
