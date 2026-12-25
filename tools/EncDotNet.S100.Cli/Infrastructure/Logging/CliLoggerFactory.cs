using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;

namespace EncDotNet.S100.Cli.Infrastructure.Logging;

/// <summary>
/// The CLI's logger factory (issue #2206): the console, filtered and
/// formatted by a <see cref="LogOptions"/>, with every secret given to
/// <see cref="Redact"/> masked before any output sees an entry.
/// </summary>
/// <remarks>
/// The masking wraps the whole factory rather than one output, so it covers
/// entries the CLI doesn't write, such as ASP.NET Core's with a request's
/// full URL, and whatever output is added later.
/// </remarks>
internal sealed class CliLoggerFactory : ILoggerFactory
{
    /// <summary>
    /// Entries kept while the console catches up. Past it, entries are
    /// dropped: a supervising process that stops reading standard output must
    /// not stop the server.
    /// </summary>
    private const int MaxQueuedEntries = 10_000;

    private readonly ILoggerFactory _inner;
    private readonly SecretRedactor _redactor = new();
    private volatile bool _disposed;

    /// <summary>Wraps a factory; the CLI itself uses <see cref="Create"/>.</summary>
    /// <param name="inner">The factory whose outputs receive the masked entries. Disposed with this one.</param>
    internal CliLoggerFactory(ILoggerFactory inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    /// <summary>Creates the factory over the console.</summary>
    /// <param name="options">The levels and format.</param>
    /// <param name="destination">
    /// Which stream entries go to. A server's are queued, so it never waits
    /// for the console; a command's are written at once and without a time.
    /// </param>
    /// <param name="addOutputs">Adds outputs beside the console, such as an exporter. The same levels and masking apply to them.</param>
    /// <returns>The factory. A server disposes it to write the entries still queued.</returns>
    public static CliLoggerFactory Create(LogOptions options, LogDestination destination, Action<ILoggingBuilder>? addOutputs = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var isCommand = destination == LogDestination.Command;
        return new CliLoggerFactory(LoggerFactory.Create(builder =>
        {
            Filter(builder, options);
            builder.AddConsole(console =>
            {
                console.LogToStandardErrorThreshold = destination == LogDestination.Server ? LogLevel.Warning : LogLevel.Trace;
                console.QueueFullMode = ConsoleLoggerQueueFullMode.DropWrite;
                console.MaxQueueLength = MaxQueuedEntries;
            });
            const string timestamp = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
            if (options.Json)
            {
                builder.AddJsonConsole(json =>
                {
                    json.TimestampFormat = timestamp;
                    json.UseUtcTimestamp = true;
                });
            }
            else
            {
                builder.AddSimpleConsole(text =>
                {
                    text.SingleLine = true;
                    text.TimestampFormat = isCommand ? null : timestamp + "' '";
                    text.UseUtcTimestamp = true;
                    if (isCommand)
                        text.ColorBehavior = LoggerColorBehavior.Disabled;
                });
            }

            if (isCommand)
            {
                // Keep the formats AddConsole registered, but not its queue.
                var name = options.Json ? ConsoleFormatterNames.Json : ConsoleFormatterNames.Simple;
                builder.ClearProviders();
                builder.Services.AddSingleton<ILoggerProvider>(services =>
                    new StandardErrorLoggerProvider(services.GetServices<ConsoleFormatter>().First(f => f.Name == name)));
            }

            addOutputs?.Invoke(builder);
        }));
    }

    /// <summary>Applies the levels of <paramref name="options"/> to a logging builder.</summary>
    /// <param name="builder">The builder.</param>
    /// <param name="options">The levels.</param>
    internal static void Filter(ILoggingBuilder builder, LogOptions options)
    {
        foreach (var (category, level) in options.Levels)
        {
            if (category.Length == 0)
                builder.SetMinimumLevel(level);
            else
                builder.AddFilter(category, level);
        }
    }

    /// <summary>Masks <paramref name="secret"/> in every entry from now on, whatever its level or category.</summary>
    /// <param name="secret">The secret, such as an access token; <see langword="null"/> or empty for none.</param>
    public void Redact(string? secret) => _redactor.Add(secret);

    /// <inheritdoc/>
    public ILogger CreateLogger(string categoryName) =>
        _disposed ? NullLogger.Instance : new RedactingLogger(_inner.CreateLogger(categoryName), _redactor);

    /// <inheritdoc/>
    public void AddProvider(ILoggerProvider provider) => _inner.AddProvider(provider);

    /// <inheritdoc/>
    public void Dispose()
    {
        _disposed = true;
        _inner.Dispose();
    }
}
