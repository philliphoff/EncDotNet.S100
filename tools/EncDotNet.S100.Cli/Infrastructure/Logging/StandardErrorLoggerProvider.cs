using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;

namespace EncDotNet.S100.Cli.Infrastructure.Logging;

/// <summary>
/// Writes entries to standard error at once, in the framework's console
/// formats, for commands that end. The framework's own console logger writes
/// from a background queue, which could lose the last entries of a short run
/// and put a warning after the error it explains.
/// </summary>
/// <param name="formatter">The format.</param>
internal sealed class StandardErrorLoggerProvider(ConsoleFormatter formatter) : ILoggerProvider, ISupportExternalScope
{
    private readonly Lock _gate = new();
    private IExternalScopeProvider? _scopes;

    /// <inheritdoc/>
    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    /// <inheritdoc/>
    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    /// <inheritdoc/>
    public void Dispose()
    {
    }

    private sealed class Logger(StandardErrorLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => owner._scopes?.Push(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var entry = new LogEntry<TState>(logLevel, category, eventId, state, exception, formatter);
            using var text = new StringWriter();
            owner.Write(entry, text);
        }
    }

    private void Write<TState>(LogEntry<TState> entry, StringWriter text)
    {
        formatter.Write(entry, _scopes, text);
        lock (_gate)
            Console.Error.Write(text.ToString());
    }
}
