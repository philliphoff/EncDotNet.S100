using System.Collections.Concurrent;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Host.HostServices;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Datasets.Pipelines;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// Starts a local add-in for the <c>s100 addin</c> commands the way SoundCharts
/// does, with <see cref="OutOfProcAddinHost"/>, and keeps what it writes to
/// standard error for error messages.
/// </summary>
internal static class AddinRunner
{
    /// <summary>The host services s100 serves: none, so that add-ins see theirs as not in this host.</summary>
    private static readonly AddinHostServiceCatalog NoHostServices = new("s100", []);

    /// <summary>The last lines of standard error shown with a start failure.</summary>
    private const int ErrorTailLines = 10;

    /// <summary>Finds the add-ins in <paramref name="folder"/>: the folder itself, and each subfolder, with an <c>addin.json</c>.</summary>
    public static IReadOnlyList<DiscoveredAddinManifest> Discover(string folder) =>
        AddinDiscovery.DiscoverAll([Path.GetFullPath(folder)]);

    /// <summary>Starts the add-in and completes the handshake, as SoundCharts would.</summary>
    /// <param name="manifest">The add-in's <c>addin.json</c>.</param>
    /// <param name="timeout">How long the add-in may take to say it's ready.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The running add-in, or why it didn't start.</returns>
    public static async Task<AddinStart> StartAsync(AddinManifestFile manifest, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var log = new StandardErrorLog(manifest.Id);
        var host = new OutOfProcAddinHost(
            manifest,
            new OutOfProcAddinOptions
            {
                StartupTimeout = timeout,
                MaxConsecutiveRestarts = 0,
                // s100 has no own ship or view to share: an add-in that declares
                // host services gets HostInfo alone, which reports each as not in this host.
                HostServices = NoHostServices,
            },
            log);
        try
        {
            var runtime = await host.StartAsync(cancellationToken).ConfigureAwait(false);
            return new AddinStart(host, runtime, null, log);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            await host.DisposeAsync().ConfigureAwait(false);
            var message = ex.Message;
            var tail = log.Tail(ErrorTailLines);
            if (tail.Count > 0)
            {
                message += Environment.NewLine + "The add-in wrote:" + Environment.NewLine
                    + string.Join(Environment.NewLine, tail.Select(l => "  " + l));
            }

            return new AddinStart(null, null, message, log);
        }
    }

    /// <summary>
    /// What differs between <c>addin.json</c> and what the add-in says about
    /// itself, beyond what <see cref="OutOfProcAddinHost.ValidateRuntimeManifest"/>
    /// refuses. SoundCharts runs the add-in anyway, but shows and checks what
    /// <c>addin.json</c> says, so each one is usually an <c>addin.json</c> that
    /// wasn't regenerated.
    /// </summary>
    public static IReadOnlyList<string> CompareManifests(AddinManifestFile file, AddinManifest runtime)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(runtime);
        var differences = new List<string>();
        Compare("version", file.Version, runtime.Version);
        Compare("displayName", file.DisplayName, runtime.DisplayName);
        Compare("description", file.Description, runtime.Description);

        foreach (var capability in file.Capabilities)
        {
            if (!runtime.Capabilities.Contains(capability, StringComparer.OrdinalIgnoreCase))
                differences.Add($"addin.json declares capability '{capability}', which the add-in doesn't offer.");
        }

        var runtimeOptions = runtime.Options.ToDictionary(o => o.Name, StringComparer.Ordinal);
        foreach (var option in file.Options)
        {
            if (!runtimeOptions.Remove(option.Name, out var offered))
            {
                differences.Add($"addin.json declares option '{option.Name}', which the add-in doesn't take.");
                continue;
            }

            var kind = AddinOptionSchemaMapper.MapKind(offered.Kind);
            if (kind != option.Kind)
                differences.Add($"Option '{option.Name}' is {Name(option.Kind)} in addin.json but {Name(kind)} in the add-in.");
            if (offered.Required != option.Required)
                differences.Add($"Option '{option.Name}' is {(option.Required ? "required" : "optional")} in addin.json but {(offered.Required ? "required" : "optional")} in the add-in.");
        }

        foreach (var name in runtimeOptions.Keys)
            differences.Add($"The add-in takes option '{name}', which addin.json doesn't declare, so SoundCharts doesn't show it.");

        return differences;

        void Compare(string field, string? inFile, string? inAddin)
        {
            if (!string.IsNullOrEmpty(inAddin) && !string.Equals(inFile ?? string.Empty, inAddin, StringComparison.Ordinal))
                differences.Add($"{field} is '{inFile}' in addin.json but '{inAddin}' in the add-in.");
        }

        static string Name(SourceOptionKind kind) => kind.ToString().ToLowerInvariant();
    }

    /// <summary>The result of <see cref="StartAsync"/>.</summary>
    internal sealed record AddinStart(OutOfProcAddinHost? Host, AddinManifest? Runtime, string? Error, StandardErrorLog Log);

    /// <summary>Keeps the lines the add-in writes to standard error, which the host logs.</summary>
    internal sealed class StandardErrorLog(string addinId) : ILoggerFactory, ILogger
    {
        private readonly string _prefix = $"[addin:{addinId}] ";
        private readonly ConcurrentQueue<string> _lines = new();

        public IReadOnlyList<string> Tail(int count) => [.. _lines.TakeLast(count)];

        public ILogger CreateLogger(string categoryName) => this;

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);
            if (!message.StartsWith(_prefix, StringComparison.Ordinal))
                return;

            _lines.Enqueue(message[_prefix.Length..]);
            while (_lines.Count > ErrorTailLines)
                _lines.TryDequeue(out _);
        }
    }
}
