using System.Diagnostics;
using System.Diagnostics.Metrics;
using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Diagnostics;
using EncDotNet.S100.Diagnostics.Export;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// Opt-in OpenTelemetry for one <c>s100</c> run (issue #1909): exports the
/// <c>EncDotNet.S100.*</c> traces and metrics, the command's log and, for a
/// serve command, ASP.NET Core's HTTP metrics through whichever exporters the
/// environment turns on (<see cref="TelemetryExportOptions"/>), and flushes
/// them when the run ends.
/// </summary>
/// <remarks>
/// With no exporter configured no provider is built, so no listener is
/// attached and every <see cref="ActivitySource.StartActivity(string, ActivityKind)"/>
/// returns <see langword="null"/>: the run pays nothing. Telemetry never
/// writes to stdout or stderr, except the console exporter, which a user
/// turns on explicitly with <c>ENC_DOTNET_OTEL_CONSOLE=1</c>.
/// </remarks>
internal sealed class CliTelemetry : IDisposable
{
    /// <summary>The CLI's <see cref="ActivitySource"/> and <see cref="Meter"/> name.</summary>
    public const string SourceName = "EncDotNet.S100.Cli";

    /// <summary>The <c>service.name</c> when <c>OTEL_SERVICE_NAME</c> isn't set.</summary>
    public const string DefaultServiceName = "s100";

    /// <summary>The W3C trace-context variable a caller sets to make the run join its trace.</summary>
    public const string TraceParentEnvVar = "TRACEPARENT";

    /// <summary>The W3C trace-state variable that goes with <see cref="TraceParentEnvVar"/>.</summary>
    public const string TraceStateEnvVar = "TRACESTATE";

    /// <summary>The root span of every command.</summary>
    public const string CommandActivityName = "s100.cli.command";

    public static readonly ActivitySource ActivitySource =
        S100Telemetry.CreateActivitySource(typeof(CliTelemetry), SourceName);

    private static readonly Meter Meter = S100Telemetry.CreateMeter(typeof(CliTelemetry), SourceName);

    private static readonly Histogram<double> CommandDuration = Meter.CreateHistogram<double>(
        "s100.cli.command.duration",
        unit: "ms",
        description: "Wall-clock duration of one s100 command.");

    /// <summary>
    /// ASP.NET Core's meter for requests: <c>http.server.request.duration</c>
    /// and <c>http.server.active_requests</c>. Its tags have the route's
    /// template, not the path or the client's address.
    /// </summary>
    private const string HttpServerMeter = "Microsoft.AspNetCore.Hosting";

    private readonly Action<ILoggingBuilder>? _addLogExport;
    private readonly TracerProvider? _tracerProvider;
    private readonly MeterProvider? _meterProvider;
    private readonly Func<string, string?> _getEnvironmentVariable;
    private readonly EventHandler? _processExit;
    private ILoggerFactory? _loggers;
    private int _disposed;

    private CliTelemetry(
        TracerProvider? tracerProvider,
        MeterProvider? meterProvider,
        Func<string, string?> getEnvironmentVariable,
        Action<ILoggingBuilder>? addLogExport = null)
    {
        _addLogExport = addLogExport;
        _tracerProvider = tracerProvider;
        _meterProvider = meterProvider;
        _getEnvironmentVariable = getEnvironmentVariable;
        if (tracerProvider is not null || meterProvider is not null || addLogExport is not null)
        {
            // A last-chance flush for a run that ends without returning through
            // CliRunner, such as a SIGTERM to a serve command.
            _processExit = (_, _) => Dispose();
            AppDomain.CurrentDomain.ProcessExit += _processExit;
        }
    }

    /// <summary>Whether traces or metrics are exported, so commands are recorded.</summary>
    public bool IsEnabled => _tracerProvider is not null || _meterProvider is not null;

    /// <summary>Whether the command's log is exported.</summary>
    public bool ExportsLogs => _addLogExport is not null;

    /// <summary>
    /// Adds the log exporters to a command's loggers, whose levels and masking
    /// apply to what's exported.
    /// </summary>
    /// <param name="builder">The logging builder.</param>
    public void AddLogExport(ILoggingBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _addLogExport?.Invoke(builder);
    }

    /// <summary>Disposes <paramref name="loggers"/> with this, which sends the entries still queued for export.</summary>
    /// <param name="loggers">The command's loggers.</param>
    public void FlushOnDispose(ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(loggers);
        _loggers = loggers;
    }

    /// <summary>
    /// Builds the providers the environment asks for, or none.
    /// </summary>
    /// <param name="serviceVersion">The <c>service.version</c> resource attribute.</param>
    /// <param name="getEnvironmentVariable">Environment lookup.</param>
    /// <param name="standardError">Where to warn when the configured exporters
    /// can't start, such as an <c>ENC_DOTNET_OTEL_FILE</c> in a folder that
    /// can't be written; the command then runs without telemetry.</param>
    public static CliTelemetry Start(
        string serviceVersion, Func<string, string?> getEnvironmentVariable, TextWriter standardError)
    {
        ArgumentNullException.ThrowIfNull(serviceVersion);
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);
        ArgumentNullException.ThrowIfNull(standardError);

        var options = TelemetryExportOptions.FromEnvironment(DefaultServiceName, getEnvironmentVariable);
        if (!options.ExportsTraces && !options.ExportsMetrics && !options.ExportsLogs)
        {
            return new CliTelemetry(null, null, getEnvironmentVariable);
        }

        try
        {
            return Build(options, serviceVersion, getEnvironmentVariable);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            standardError.WriteLine($"Telemetry is off: {ex.Message}");
            return new CliTelemetry(null, null, getEnvironmentVariable);
        }
    }

    private static CliTelemetry Build(
        TelemetryExportOptions options, string serviceVersion, Func<string, string?> getEnvironmentVariable)
    {
        var resource = ResourceBuilder.CreateDefault()
            .AddService(serviceName: options.ServiceName, serviceVersion: serviceVersion);

        Action<ILoggingBuilder>? addLogExport = options.ExportsLogs
            ? builder => builder.AddOpenTelemetry(logging =>
            {
                logging.SetResourceBuilder(resource);
                logging.IncludeFormattedMessage = true;
                logging.IncludeScopes = true;
                logging.ParseStateValues = true;
                logging.AddS100Exporters(options);
            })
            : null;

        // The default parent-based sampler keeps a caller's sampling decision
        // (TRACEPARENT's sampled flag) and honours OTEL_TRACES_SAMPLER.
        var tracerProvider = options.ExportsTraces
            ? Sdk.CreateTracerProviderBuilder()
                .SetResourceBuilder(resource)
                .AddSource(TelemetryExportOptions.SourceWildcard)
                .AddS100Exporters(options)
                .Build()
            : null;
        try
        {
            var meterProvider = options.ExportsMetrics
                ? Sdk.CreateMeterProviderBuilder()
                    .SetResourceBuilder(resource)
                    .AddMeter(TelemetryExportOptions.SourceWildcard)
                    .AddMeter(HttpServerMeter)
                    .AddS100Exporters(options)
                    .Build()
                : null;
            return new CliTelemetry(tracerProvider, meterProvider, getEnvironmentVariable, addLogExport);
        }
        catch
        {
            tracerProvider?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Starts the root span of a command, parented to the caller's trace when
    /// <see cref="TraceParentEnvVar"/> holds a valid W3C <c>traceparent</c>.
    /// </summary>
    /// <param name="args">The command line, used to name the span once
    /// Spectre has resolved the command.</param>
    public CommandScope StartCommand(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (!IsEnabled)
        {
            return new CommandScope(null, args);
        }

        var parent = TryGetParentContext(_getEnvironmentVariable, out var context) ? context : default;
        var activity = ActivitySource.StartActivity(CommandActivityName, ActivityKind.Internal, parent);
        if (activity is not null)
        {
            activity.DisplayName = DefaultServiceName;
        }
        return new CommandScope(activity, args);
    }

    /// <summary>
    /// Reads the caller's trace context from <see cref="TraceParentEnvVar"/>
    /// and <see cref="TraceStateEnvVar"/> (W3C Trace Context §3.2, §3.3).
    /// </summary>
    internal static bool TryGetParentContext(Func<string, string?> getEnvironmentVariable, out ActivityContext context)
    {
        var traceParent = getEnvironmentVariable(TraceParentEnvVar);
        if (string.IsNullOrWhiteSpace(traceParent))
        {
            context = default;
            return false;
        }
        return ActivityContext.TryParse(
            traceParent.Trim(), getEnvironmentVariable(TraceStateEnvVar), isRemote: true, out context);
    }

    /// <summary>Marks <paramref name="activity"/> failed with <paramref name="exception"/>.</summary>
    public static void RecordException(Activity? activity, Exception exception)
    {
        if (activity is null)
        {
            return;
        }
        activity.AddException(exception);
        activity.SetStatus(ActivityStatusCode.Error, exception.Message);
    }

    /// <summary>
    /// Flushes and shuts down the providers so a short run doesn't drop its
    /// telemetry. Safe to call more than once.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        if (_processExit is not null)
        {
            AppDomain.CurrentDomain.ProcessExit -= _processExit;
        }
        _loggers?.Dispose();
        _tracerProvider?.Dispose();
        _meterProvider?.Dispose();
    }

    /// <summary>
    /// The root span of one command. Also the Spectre interceptor that names
    /// it after the resolved command and tags its key options.
    /// </summary>
    internal sealed class CommandScope : ICommandInterceptor, IDisposable
    {
        private readonly IReadOnlyList<string> _args;
        private readonly long _startTimestamp = Stopwatch.GetTimestamp();
        private string? _command;

        internal CommandScope(Activity? activity, IReadOnlyList<string> args)
        {
            Activity = activity;
            _args = args;
        }

        /// <summary>The root span, or <see langword="null"/> when nothing records it.</summary>
        public Activity? Activity { get; }

        /// <inheritdoc/>
        public void Intercept(CommandContext context, CommandSettings settings)
        {
            _command = CommandPath(context.Name);
            if (Activity is null)
            {
                return;
            }

            Activity.DisplayName = $"{DefaultServiceName} {_command}";
            Activity.SetTag("s100.cli.command", _command);
            switch (settings)
            {
                case DatasetOptionsSettings dataset:
                    Activity.SetTag("s100.cli.dataset", dataset.DatasetPath);
                    break;
                case S57ConvertCommandSettings convert:
                    Activity.SetTag("s100.cli.input", convert.SourcePath);
                    Activity.SetTag("s100.cli.output", convert.OutputPath);
                    Activity.SetTag("s100.cli.target", convert.Target);
                    break;
            }
        }

        /// <inheritdoc/>
        public void InterceptResult(CommandContext context, CommandSettings settings, ref int result)
        {
        }

        /// <summary>Records the exit code and ends the span.</summary>
        /// <param name="exitCode">The process exit code.</param>
        public void Complete(int exitCode)
        {
            if (CommandDuration.Enabled)
            {
                CommandDuration.Record(
                    Stopwatch.GetElapsedTime(_startTimestamp).TotalMilliseconds,
                    new KeyValuePair<string, object?>("s100.cli.command", _command ?? "(none)"),
                    new KeyValuePair<string, object?>("process.exit.code", exitCode));
            }

            if (Activity is null)
            {
                return;
            }

            Activity.SetTag("process.exit.code", exitCode);
            Activity.SetStatus(
                exitCode == 0 ? ActivityStatusCode.Ok : ActivityStatusCode.Error,
                exitCode == 0 ? null : $"exit code {exitCode}");
            Activity.Stop();
        }

        /// <inheritdoc/>
        public void Dispose() => Activity?.Dispose();

        // "s57 convert" from "s57 convert -o out.000 in.000": the arguments up
        // to the resolved command's name, which follows its branches.
        private string CommandPath(string name)
        {
            for (var i = 0; i < _args.Count; i++)
            {
                if (string.Equals(_args[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return string.Join(' ', _args.Take(i + 1));
                }
            }
            return name;
        }
    }
}
