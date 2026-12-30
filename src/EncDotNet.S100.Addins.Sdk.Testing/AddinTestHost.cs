using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using Grpc.Net.Client;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>
/// Runs an add-in for a test and connects to it over a real Unix domain
/// socket, so the test covers the transport as well as the add-in's code.
/// </summary>
/// <remarks>
/// <see cref="StartAsync"/> runs an add-in built with the SDK in the test
/// process. <see cref="StartProcessAsync"/> runs a program, in any language, as
/// the host does: with <c>--uds</c>, waiting for its <c>READY</c> line, and
/// closing its standard input to stop it.
/// </remarks>
/// <example>
/// <code language="csharp">
/// await using var host = await AddinTestHost.StartAsync(builder => builder.AddAisProvider&lt;HarbourAisProvider&gt;());
/// var report = await AisProviderConformance.RunAsync(host.Channel, new AisConformanceOptions());
/// report.ThrowIfFailed();
/// </code>
/// </example>
public sealed class AddinTestHost : IAsyncDisposable
{
    /// <summary>The identity of an add-in started by <see cref="StartAsync"/> without one.</summary>
    public static AddinIdentity DefaultIdentity { get; } = new("tests.addin", "1.0.0") { DisplayName = "Test add-in" };

    private readonly AddinApplication? _application;
    private readonly Process? _process;
    private readonly ConcurrentQueue<string> _log = new();
    private readonly string? _dataDirectory;

    private AddinTestHost(string socketPath, AddinApplication? application, Process? process, string? dataDirectory)
    {
        SocketPath = socketPath;
        _application = application;
        _process = process;
        _dataDirectory = dataDirectory;
        Channel = CreateChannel(socketPath);
    }

    /// <summary>The socket the add-in listens on.</summary>
    public string SocketPath { get; }

    /// <summary>
    /// A channel to the add-in. A host-side test can wrap it in the host's own
    /// client, such as <c>GrpcAisMessageSource</c>.
    /// </summary>
    public GrpcChannel Channel { get; }

    /// <summary>The add-in, when it runs in the test process; <c>null</c> for a child process.</summary>
    public AddinApplication? Application => _application;

    /// <summary>What a child process wrote to standard error, a line at a time; empty for an add-in in the test process.</summary>
    public IReadOnlyCollection<string> Log => _log;

    /// <summary>
    /// Builds an add-in with the SDK and runs it in the test process, on a new
    /// socket.
    /// </summary>
    /// <param name="configure">Configures the add-in, as its <c>Program</c> does.</param>
    /// <param name="identity">The add-in's identity; <see cref="DefaultIdentity"/> when <c>null</c>.</param>
    /// <param name="hostServices">
    /// The host services its <see cref="IHostContext"/> reads; when
    /// <c>null</c>, it runs without a host, whatever the test's environment says.
    /// </param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The running add-in.</returns>
    public static async Task<AddinTestHost> StartAsync(
        Action<AddinApplicationBuilder> configure,
        AddinIdentity? identity = null,
        FakeHostServices? hostServices = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var socketPath = NewSocketPath();
        var builder = AddinApplication.CreateBuilder(["--uds", socketPath], identity ?? DefaultIdentity);
        configure(builder);
        builder.Services.PostConfigure<AddinHostContextOptions>(options =>
        {
            options.SocketPath = hostServices?.SocketPath;
            options.Token = hostServices?.Token;
        });
        var application = builder.Build();
        try
        {
            await application.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await application.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        return new AddinTestHost(socketPath, application, process: null, dataDirectory: null);
    }

    /// <summary>
    /// Starts a program as the host starts an add-in, and waits for its
    /// <c>READY</c> line.
    /// </summary>
    /// <param name="fileName">The program, such as <c>dotnet</c> or the add-in's executable.</param>
    /// <param name="arguments">Its arguments; <c>--uds &lt;path&gt;</c> is added.</param>
    /// <param name="workingDirectory">Its working directory, normally the add-in's folder; the current directory when <c>null</c>.</param>
    /// <param name="readyTimeout">How long to wait for <c>READY</c>; 30 seconds when <c>null</c>.</param>
    /// <param name="hostServices">
    /// The host services it reads: it gets their socket and token in
    /// <c>S100_ADDIN_HOST_UDS_PATH</c> and <c>S100_ADDIN_HOST_TOKEN</c>, as from
    /// the host. When <c>null</c>, both are removed from its environment.
    /// </param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The running add-in.</returns>
    /// <exception cref="InvalidOperationException">The program exited or didn't print <c>READY</c> in time.</exception>
    /// <remarks>
    /// The program gets <c>S100_ADDIN_UDS_PATH</c> and a new, empty
    /// <c>S100_ADDIN_DATA_DIR</c>. Unlike the host, it also inherits the test's
    /// environment.
    /// </remarks>
    public static async Task<AddinTestHost> StartProcessAsync(
        string fileName,
        IEnumerable<string> arguments,
        string? workingDirectory = null,
        TimeSpan? readyTimeout = null,
        FakeHostServices? hostServices = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(arguments);
        var socketPath = NewSocketPath();
        var dataDirectory = Directory.CreateTempSubdirectory("s100-addin-data-").FullName;
        var start = new ProcessStartInfo(fileName)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.ArgumentList.Add("--uds");
        start.ArgumentList.Add(socketPath);
        start.Environment[AddinCapabilities.UnixSocketEnvironmentVariable] = socketPath;
        start.Environment[AddinCapabilities.DataDirectoryEnvironmentVariable] = dataDirectory;
        start.Environment[AddinHostServices.UnixSocketEnvironmentVariable] = hostServices?.SocketPath;
        start.Environment[AddinHostServices.TokenEnvironmentVariable] = hostServices?.Token;

        var process = Process.Start(start) ?? throw new InvalidOperationException($"'{fileName}' didn't start.");
        var host = new AddinTestHost(socketPath, application: null, process, dataDirectory);
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is { } line)
            {
                host._log.Enqueue(line);
            }
        };
        process.BeginErrorReadLine();

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(readyTimeout ?? TimeSpan.FromSeconds(30));
            while (true)
            {
                string? line;
                try
                {
                    line = await process.StandardOutput.ReadLineAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new InvalidOperationException($"The add-in didn't print {AddinCapabilities.ReadyPrefix} in time.{host.LogTail()}");
                }

                if (line is null)
                {
                    await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                    throw new InvalidOperationException(
                        $"The add-in exited with code {process.ExitCode} before printing {AddinCapabilities.ReadyPrefix}.{host.LogTail()}");
                }

                if (line.StartsWith(AddinCapabilities.ReadyPrefix, StringComparison.Ordinal))
                {
                    break;
                }
            }
        }
        catch
        {
            await host.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        return host;
    }

    /// <summary>Creates a client for the add-in's lifecycle service.</summary>
    /// <returns>The client.</returns>
    public AddinHost.AddinHostClient CreateHostClient() => new(Channel);

    /// <summary>Creates a client for the add-in's <c>ais.provider.v1</c> service.</summary>
    /// <returns>The client.</returns>
    public AisTestClient CreateAisClient() => new(Channel);

    /// <summary>Creates a client for the add-in's <c>position.provider.v1</c> service.</summary>
    /// <returns>The client.</returns>
    public PositionTestClient CreatePositionClient() => new(Channel);

    /// <summary>Creates a client for the add-in's <c>sonar.provider.v1</c> service.</summary>
    /// <returns>The client.</returns>
    public SonarTestClient CreateSonarClient() => new(Channel);

    /// <summary>Creates a client for the add-in's <c>alerts.provider.v1</c> service.</summary>
    /// <returns>The client.</returns>
    public AlertsTestClient CreateAlertsClient() => new(Channel);

    /// <summary>Creates a client for the add-in's <c>fleet.provider.v1</c> service.</summary>
    /// <returns>The client.</returns>
    public FleetTestClient CreateFleetClient() => new(Channel);

    /// <summary>Creates a client for the add-in's <c>routes.provider.v1</c> service.</summary>
    /// <returns>The client.</returns>
    public RouteTestClient CreateRouteClient() => new(Channel);

    /// <summary>
    /// Closes a child process's standard input, as the host does when it no
    /// longer wants the add-in, and waits for the process to exit.
    /// </summary>
    /// <param name="timeout">How long to wait.</param>
    /// <returns>The exit code, or <c>null</c> when the process didn't exit in time.</returns>
    /// <exception cref="InvalidOperationException">The add-in runs in the test process.</exception>
    public async Task<int?> CloseInputAndWaitForExitAsync(TimeSpan timeout)
    {
        var process = _process ?? throw new InvalidOperationException("The add-in runs in the test process; only a child process has a standard input.");
        process.StandardInput.Close();
        return await WaitForExitAsync(timeout).ConfigureAwait(false);
    }

    /// <summary>Waits for a child process to exit, for example after <c>Shutdown</c>.</summary>
    /// <param name="timeout">How long to wait.</param>
    /// <returns>The exit code, or <c>null</c> when the process didn't exit in time.</returns>
    /// <exception cref="InvalidOperationException">The add-in runs in the test process.</exception>
    public async Task<int?> WaitForExitAsync(TimeSpan timeout)
    {
        var process = _process ?? throw new InvalidOperationException("The add-in runs in the test process.");
        using var wait = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(wait.Token).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>Stops the add-in, and deletes its socket and data folder.</summary>
    /// <returns>A task that completes when the add-in has stopped.</returns>
    public async ValueTask DisposeAsync()
    {
        Channel.Dispose();
        if (_application is not null)
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await _application.StopAsync(stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Gave up waiting for calls to end.
            }

            await _application.DisposeAsync().ConfigureAwait(false);
        }

        if (_process is not null)
        {
            if (!_process.HasExited)
            {
                try
                {
                    _process.StandardInput.Close();
                }
                catch (IOException)
                {
                    // Already closed.
                }

                if (await WaitForExitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false) is null)
                {
                    _process.Kill(entireProcessTree: true);
                    await _process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }

            _process.Dispose();
        }

        TryDelete(() => File.Delete(SocketPath));
        if (_dataDirectory is not null)
        {
            TryDelete(() => Directory.Delete(_dataDirectory, recursive: true));
        }
    }

    // Socket paths are limited to about 100 bytes, and the temporary folder on macOS is long.
    private static string NewSocketPath()
    {
        var folder = !OperatingSystem.IsWindows() && Directory.Exists("/tmp") ? "/tmp" : Path.GetTempPath();
        return Path.Combine(folder, $"s100-test-{Guid.NewGuid():N}"[..20] + ".sock");
    }

    private static GrpcChannel CreateChannel(string socketPath)
    {
        var endpoint = new UnixDomainSocketEndPoint(socketPath);
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (_, cancellationToken) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
            EnableMultipleHttp2Connections = true,
        };
        return GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = handler, DisposeHttpClient = true });
    }

    private string LogTail() => _log.IsEmpty ? string.Empty : $" Its last messages: {string.Join(" | ", _log.TakeLast(5))}";

    private static void TryDelete(Action delete)
    {
        try
        {
            delete();
        }
        catch (IOException)
        {
            // Still in use; the temporary folder is cleaned up eventually.
        }
        catch (UnauthorizedAccessException)
        {
            // As above.
        }
    }
}
