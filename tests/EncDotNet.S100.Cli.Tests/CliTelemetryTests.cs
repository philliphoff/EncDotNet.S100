using System.Diagnostics;
using System.Text.Json;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Updates;
using EncDotNet.S100.Diagnostics.Export;
using EncDotNet.S100.TestSupport;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// Covers the CLI's opt-in OpenTelemetry (issue #1909): off without an
/// exporter, the root span joins the caller's trace through
/// <c>TRACEPARENT</c>, and the file exporter receives the command, convert
/// and validate spans before the run returns.
/// </summary>
/// <remarks>
/// Each run sets its own <c>TRACEPARENT</c> and the assertions read only spans
/// in that trace: the exporter's listener is process-wide, so spans from tests
/// running alongside can land in the same file.
/// </remarks>
[Collection(ConsoleCollection.Name)]
public sealed class CliTelemetryTests : IDisposable
{
    private const string ParentSpanId = "b7ad6b7169203331";

    private readonly string _dir = Directory.CreateTempSubdirectory("s100-cli-telemetry-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void Start_WithoutExporters_RecordsNothing()
    {
        using var telemetry = CliTelemetry.Start("1.0.0", Env([]), TextWriter.Null);
        using var command = telemetry.StartCommand(["list-specs"]);

        Assert.False(telemetry.IsEnabled);
        Assert.Null(command.Activity);
    }

    [Fact]
    public async Task Run_FileExport_LeavesOutputUnchanged()
    {
        var withoutTelemetry = await RunAsync(["list-specs"], Env([]));
        var file = Path.Combine(_dir, "unused.jsonl");
        var withTelemetry = await RunAsync(["list-specs"], Env([(FileExporterExtensions.FileExportEnvVar, file)]));

        Assert.Equal(0, withoutTelemetry.Exit);
        Assert.Equal(withoutTelemetry.Stdout, withTelemetry.Stdout);
        Assert.Equal(string.Empty, withoutTelemetry.Stderr);
        Assert.Equal(string.Empty, withTelemetry.Stderr);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task Run_UnwritableTelemetryFileWarnsAndRunsTheCommand()
    {
        var blocker = Path.Combine(_dir, "not-a-folder");
        File.WriteAllText(blocker, string.Empty);

        var result = await RunAsync(["list-specs"], Env([
            (FileExporterExtensions.FileExportEnvVar, Path.Combine(blocker, "telemetry.jsonl")),
        ]));

        Assert.Equal(0, result.Exit);
        Assert.StartsWith("Telemetry is off:", result.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void TryGetParentContext_ParsesTraceParentAndState()
    {
        var traceId = ActivityTraceId.CreateRandom();

        var parsed = CliTelemetry.TryGetParentContext(
            Env([("TRACEPARENT", TraceParent(traceId)), ("TRACESTATE", "vendor=value")]),
            out var context);

        Assert.True(parsed);
        Assert.Equal(traceId, context.TraceId);
        Assert.Equal(ParentSpanId, context.SpanId.ToHexString());
        Assert.Equal("vendor=value", context.TraceState);
        Assert.True(context.IsRemote);
        Assert.False(CliTelemetry.TryGetParentContext(Env([("TRACEPARENT", "not-a-traceparent")]), out _));
        Assert.False(CliTelemetry.TryGetParentContext(Env([]), out _));
    }

    [Fact]
    public async Task Run_RootSpanJoinsTheCallersTrace()
    {
        var traceId = ActivityTraceId.CreateRandom();
        var file = Path.Combine(_dir, "list-specs.jsonl");

        var result = await RunAsync(["list-specs"], Env([
            (FileExporterExtensions.FileExportEnvVar, file),
            ("TRACEPARENT", TraceParent(traceId)),
            ("OTEL_SERVICE_NAME", "s100-test"),
        ]));

        Assert.Equal(0, result.Exit);
        var root = Assert.Single(ReadSpans(file, traceId), s => s.Name == "s100 list-specs");
        Assert.Equal(ParentSpanId, root.ParentSpanId);
        Assert.Equal("list-specs", root.Tags["s100.cli.command"]);
        Assert.Equal("0", root.Tags["process.exit.code"]);
        Assert.Equal("Ok", root.Status);
    }

    [Fact]
    public async Task Run_FailingCommandRecordsItsExitCode()
    {
        var traceId = ActivityTraceId.CreateRandom();
        var file = Path.Combine(_dir, "failing.jsonl");

        var result = await RunAsync(["info", Path.Combine(_dir, "missing.h5")], Env([
            (FileExporterExtensions.FileExportEnvVar, file),
            ("TRACEPARENT", TraceParent(traceId)),
        ]));

        Assert.NotEqual(0, result.Exit);
        var root = Assert.Single(ReadSpans(file, traceId), s => s.ParentSpanId == ParentSpanId);
        Assert.Equal(result.Exit.ToString(System.Globalization.CultureInfo.InvariantCulture), root.Tags["process.exit.code"]);
        Assert.Equal("Error", root.Status);
    }

    [Fact]
    public async Task Run_S57ConvertExportsConvertAndTranslationSpans()
    {
        var traceId = ActivityTraceId.CreateRandom();
        var file = Path.Combine(_dir, "convert.jsonl");
        var source = SyntheticS57Cell.Write(_dir, "US5TEST.000", productSpecification: 1);
        var output = Path.Combine(_dir, "converted.000");

        var result = await RunAsync(["s57", "convert", "-o", output, source], Env([
            (FileExporterExtensions.FileExportEnvVar, file),
            ("TRACEPARENT", TraceParent(traceId)),
        ]));

        Assert.Equal(0, result.Exit);
        var spans = ReadSpans(file, traceId);
        var root = Assert.Single(spans, s => s.Name == "s100 s57 convert");
        Assert.Equal(source, root.Tags["s100.cli.input"]);
        var convert = Assert.Single(spans, s => s.Name == "s100.cli.s57.convert");
        Assert.Equal(root.SpanId, convert.ParentSpanId);
        Assert.Contains(spans, s => s.Name == "s100.cli.s57.open" && s.ParentSpanId == convert.SpanId);
        Assert.Contains(spans, s => s.Name == "s100.cli.s101.write" && s.ParentSpanId == convert.SpanId);
        var translate = Assert.Single(spans, s => s.Name == "s100.s57.translate");
        Assert.Equal(convert.SpanId, translate.ParentSpanId);
        Assert.Equal("S-101 2.0.0", translate.Tags["s100.s57.target"]);
        Assert.Contains(spans, s => s.Name == "s100.s57.translate.features" && s.ParentSpanId == translate.SpanId);
    }

    [Fact]
    public async Task Run_ValidateExportsValidateSpan()
    {
        var traceId = ActivityTraceId.CreateRandom();
        var file = Path.Combine(_dir, "validate.jsonl");
        var dataset = SyntheticS57Cell.Write(_dir, "US5TEST.000", productSpecification: 1);

        var result = await RunAsync(["validate", dataset, "--format", "json"], Env([
            (FileExporterExtensions.FileExportEnvVar, file),
            ("TRACEPARENT", TraceParent(traceId)),
        ]));

        var spans = ReadSpans(file, traceId);
        var root = Assert.Single(spans, s => s.Name == "s100 validate");
        Assert.Equal(dataset, root.Tags["s100.cli.dataset"]);
        Assert.Equal(result.Exit.ToString(System.Globalization.CultureInfo.InvariantCulture), root.Tags["process.exit.code"]);
        var validate = Assert.Single(spans, s => s.Name == "s100.cli.validate");
        Assert.Equal(root.SpanId, validate.ParentSpanId);
    }

    private static string TraceParent(ActivityTraceId traceId) => $"00-{traceId.ToHexString()}-{ParentSpanId}-01";

    private static Func<string, string?> Env((string Name, string Value)[] values) =>
        name => values.FirstOrDefault(v => v.Name == name).Value;

    private static async Task<(int Exit, string Stdout, string Stderr)> RunAsync(
        string[] args, Func<string, string?> env)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(stdout),
        });
        var original = AnsiConsole.Console;
        var originalOut = Console.Out;
        AnsiConsole.Console = console;
        Console.SetOut(stdout);
        try
        {
            var exit = await CliRunner.RunAsync(
                args,
                new CliVersionInfo("1.0.0", "1.0.0"),
                DisabledCliUpdateChecker.Instance,
                stderr,
                console,
                getEnvironmentVariable: env);
            return (exit, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            AnsiConsole.Console = original;
            Console.SetOut(originalOut);
        }
    }

    private static List<Span> ReadSpans(string path, ActivityTraceId traceId)
    {
        var spans = new List<Span>();
        foreach (var line in File.ReadAllLines(path))
        {
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            if (root.GetProperty("kind").GetString() != "span"
                || root.GetProperty("traceId").GetString() != traceId.ToHexString())
            {
                continue;
            }

            var tags = new Dictionary<string, string>();
            if (root.TryGetProperty("tags", out var tagElement))
            {
                foreach (var tag in tagElement.EnumerateObject())
                {
                    tags[tag.Name] = tag.Value.GetString() ?? string.Empty;
                }
            }
            spans.Add(new Span(
                root.GetProperty("name").GetString() ?? string.Empty,
                root.GetProperty("spanId").GetString() ?? string.Empty,
                root.TryGetProperty("parentSpanId", out var parent) ? parent.GetString() : null,
                root.GetProperty("status").GetString() ?? string.Empty,
                tags));
        }
        return spans;
    }

    private sealed record Span(
        string Name, string SpanId, string? ParentSpanId, string Status, Dictionary<string, string> Tags);
}
