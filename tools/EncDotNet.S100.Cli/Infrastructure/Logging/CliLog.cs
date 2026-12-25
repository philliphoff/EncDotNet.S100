using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Cli.Infrastructure.Logging;

/// <summary>
/// The running command's loggers (issue #2206), for the code that has no
/// other way to get them: commands are created by Spectre, and much of what
/// they call is static.
/// </summary>
internal static class CliLog
{
    // The loggers follow the command's own flow, so commands run side by side
    // in one process (the tests) keep theirs. Threads that outlive a command,
    // such as the work scheduler's, have no flow and use the latest.
    private static readonly AsyncLocal<CliLoggerFactory?> Flow = new();
    private static readonly Lazy<CliLoggerFactory> Default = new(
        () => CliLoggerFactory.Create(LogOptions.Create(LogDestination.Command, [], verbose: false, format: null, static _ => null), LogDestination.Command));

    private static volatile CliLoggerFactory? _latest;

    /// <summary>The running command's loggers; warnings to standard error when no command set any.</summary>
    public static CliLoggerFactory Loggers => Flow.Value ?? _latest ?? Default.Value;

    /// <summary>Makes <paramref name="loggers"/> the running command's, and sends <see cref="System.Diagnostics.Trace"/> output to them.</summary>
    /// <param name="loggers">The loggers.</param>
    public static void Use(CliLoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(loggers);
        Flow.Value = loggers;
        _latest = loggers;
        TraceLogListener.Install();
    }

    /// <summary>Logs a warning.</summary>
    /// <param name="category">One of <see cref="LogCategories"/>.</param>
    /// <param name="message">The warning, as text rather than a template; nothing is logged for <see langword="null"/>.</param>
    public static void Warn(string category, string? message)
    {
        if (message is not null)
            Loggers.CreateLogger(category).LogWarning("{Warning}", message);
    }

    /// <summary>Logs warnings.</summary>
    /// <param name="category">One of <see cref="LogCategories"/>.</param>
    /// <param name="messages">The warnings, as text rather than templates.</param>
    public static void Warn(string category, IEnumerable<string> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        foreach (var message in messages)
            Warn(category, message);
    }
}
