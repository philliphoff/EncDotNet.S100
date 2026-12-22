using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Datasets.Pipelines;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Addins.Tests;

/// <summary>How the host stops an add-in process.</summary>
[Collection(SampleAddinCollection.Name)]
public sealed partial class AddinStopTests
{
    [Fact]
    public async Task An_addin_that_wont_stop_has_exited_once_the_host_is_disposed()
    {
        var ct = TestContext.Current.CancellationToken;
        var manifest = new AddinManifestFile
        {
            Id = "sample.ais.simulator",
            Version = "1.0.0",
            DisplayName = "Slow-stopping AIS add-in",
            Executable = "dotnet",
            Arguments = [OutOfProcGrpcAisAddinTests.FindSampleAddinDll(), "--slow-stop"],
            Capabilities = [AddinCapabilities.AisProviderV1],
            Options = [new AddinManifestOption { Name = "ApiToken", Kind = SourceOptionKind.Secret }],
        };
        var log = new CapturingLoggerFactory();
        var host = new OutOfProcAddinHost(manifest, SampleAddinCollection.HostOptions, log);
        Process process;
        try
        {
            await host.StartAsync(ct);
            process = Process.GetProcessById(await log.WaitForProcessIdAsync(ct));
        }
        catch
        {
            await host.DisposeAsync();
            throw;
        }

        using (process)
        {
            // The add-in takes 30 seconds to stop, so the host has to end it, and on
            // Windows its folder stays locked until the process has gone.
            await host.DisposeAsync();
            Assert.True(process.HasExited);
        }
    }

    [GeneratedRegex(@"process (\d+), slow to stop")]
    private static partial Regex ProcessIdLine();

    private sealed class CapturingLoggerFactory : ILoggerFactory, ILogger
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public async Task<int> WaitForProcessIdAsync(CancellationToken cancellationToken)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(SampleAddinCollection.WaitTimeout);
            while (true)
            {
                foreach (var line in _lines)
                {
                    if (ProcessIdLine().Match(line) is { Success: true } match)
                        return int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                }

                await Task.Delay(50, limit.Token);
            }
        }

        public ILogger CreateLogger(string categoryName) => this;

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _lines.Enqueue(formatter(state, exception));
    }
}
