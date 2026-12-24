using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>Hands each log entry to a callback as its category, level and text (the exception's included).</summary>
internal sealed class LineLogger(Action<string, LogLevel, string> write, string category = "") : ILoggerFactory, ILogger
{
    public LineLogger(Action<string> write)
        : this((_, _, line) => write(line))
    {
    }

    public ILogger CreateLogger(string categoryName) => new LineLogger(write, categoryName);

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public bool IsEnabled(LogLevel logLevel) => true;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        write(category, logLevel, exception is null ? formatter(state, exception) : formatter(state, exception) + Environment.NewLine + exception);

    public void Dispose()
    {
    }
}

/// <summary>Collects what a server logs as errors.</summary>
internal sealed class ErrorLog
{
    private readonly List<string> _lines = [];

    public ILoggerFactory Loggers => new LineLogger((_, level, line) =>
    {
        if (level < LogLevel.Error)
            return;
        lock (_lines)
            _lines.Add(line);
    });

    public override string ToString()
    {
        lock (_lines)
            return string.Concat(_lines.Select(l => l + Environment.NewLine));
    }
}
