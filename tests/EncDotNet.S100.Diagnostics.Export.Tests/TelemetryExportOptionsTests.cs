namespace EncDotNet.S100.Diagnostics.Export.Tests;

/// <summary>
/// Covers reading the exporters a host turns on from the environment: all
/// off by default, OTLP per signal only with an endpoint.
/// </summary>
public class TelemetryExportOptionsTests
{
    private static Func<string, string?> Env(params (string Name, string Value)[] values) =>
        name => values.FirstOrDefault(v => v.Name == name).Value;

    [Fact]
    public void FromEnvironment_TurnsEverythingOffByDefault()
    {
        var options = TelemetryExportOptions.FromEnvironment("s100", Env());

        Assert.Equal("s100", options.ServiceName);
        Assert.Null(options.FilePath);
        Assert.False(options.Console);
        Assert.False(options.ExportsTraces);
        Assert.False(options.ExportsMetrics);
        Assert.False(options.ExportsLogs);
    }

    [Fact]
    public void FromEnvironment_ReadsServiceNameFileAndConsole()
    {
        var options = TelemetryExportOptions.FromEnvironment("s100", Env(
            ("OTEL_SERVICE_NAME", "chart-builder"),
            (FileExporterExtensions.FileExportEnvVar, "telemetry.jsonl"),
            (TelemetryExportOptions.ConsoleExportEnvVar, "1")));

        Assert.Equal("chart-builder", options.ServiceName);
        Assert.Equal("telemetry.jsonl", options.FilePath);
        Assert.True(options.Console);
        Assert.True(options.ExportsTraces);
        Assert.True(options.ExportsMetrics);
        Assert.True(options.ExportsLogs);
        Assert.False(options.OtlpTraces);
    }

    [Fact]
    public void FromEnvironment_IgnoresBlankValues()
    {
        var options = TelemetryExportOptions.FromEnvironment("s100", Env(
            ("OTEL_SERVICE_NAME", " "),
            (FileExporterExtensions.FileExportEnvVar, " "),
            ("OTEL_EXPORTER_OTLP_ENDPOINT", "  ")));

        Assert.Equal("s100", options.ServiceName);
        Assert.Null(options.FilePath);
        Assert.False(options.ExportsTraces);
    }

    [Fact]
    public void IsOtlpEndpointConfigured_TrueWithGeneralEndpoint()
    {
        var env = Env(("OTEL_EXPORTER_OTLP_ENDPOINT", "http://localhost:4317"));

        Assert.True(TelemetryExportOptions.IsOtlpEndpointConfigured(env, "LOGS"));
        Assert.True(TelemetryExportOptions.FromEnvironment("s100", env).OtlpTraces);
    }

    [Fact]
    public void IsOtlpEndpointConfigured_HonoursSignalSpecificEndpoint()
    {
        var env = Env(("OTEL_EXPORTER_OTLP_METRICS_ENDPOINT", "http://localhost:4318/v1/metrics"));

        Assert.True(TelemetryExportOptions.IsOtlpEndpointConfigured(env, "METRICS"));
        Assert.False(TelemetryExportOptions.IsOtlpEndpointConfigured(env, "TRACES"));
    }
}
