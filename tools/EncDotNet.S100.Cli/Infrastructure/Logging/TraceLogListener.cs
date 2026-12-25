using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Cli.Infrastructure.Logging;

/// <summary>
/// Sends the libraries' <see cref="Trace"/> output to the running command's
/// log, under <see cref="LogCategories.Diagnostics"/>.
/// </summary>
/// <remarks>
/// The portrayal pipelines trace host and Lua diagnostics, for example the
/// expected, spec-compliant <c>OBSTRN07</c> "Neither valueOfSounding or
/// defaultClearanceDepth have a value" fallbacks. They're for finding out why
/// a chart looks as it does, so informational traces log at debug; only
/// traced warnings and errors keep their level.
/// </remarks>
internal sealed class TraceLogListener : TraceListener
{
    private static readonly Lazy<TraceLogListener> Installed = new(() =>
    {
        var listener = new TraceLogListener();
        Trace.Listeners.Add(listener);
        return listener;
    });

    private TraceLogListener()
        : base("s100-log")
    {
    }

    /// <inheritdoc/>
    public override bool IsThreadSafe => true;

    /// <summary>Starts listening, once for the process.</summary>
    public static void Install() => _ = Installed.Value;

    /// <inheritdoc/>
    public override void Write(string? message) => Log(LogLevel.Debug, message);

    /// <inheritdoc/>
    public override void WriteLine(string? message) => Log(LogLevel.Debug, message);

    /// <inheritdoc/>
    public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message) =>
        Log(Level(eventType), message);

    /// <inheritdoc/>
    public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? format, params object?[]? args) =>
        Log(Level(eventType), args is { Length: > 0 } && format is not null
            ? string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args)
            : format);

    private static LogLevel Level(TraceEventType type) => type switch
    {
        TraceEventType.Critical => LogLevel.Critical,
        TraceEventType.Error => LogLevel.Error,
        TraceEventType.Warning => LogLevel.Warning,
        _ => LogLevel.Debug,
    };

    private static void Log(LogLevel level, string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;
        var logger = CliLog.Loggers.CreateLogger(LogCategories.Diagnostics);
        if (logger.IsEnabled(level))
            logger.Log(level, "{Trace}", message);
    }
}
