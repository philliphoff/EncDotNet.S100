using System.Reflection;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// An out-of-process add-in: a gRPC server that serves the <c>AddinHost</c>
/// lifecycle service and the add-in's capabilities, and follows the host's
/// child-process handshake.
/// </summary>
/// <example>
/// <code language="csharp">
/// var builder = AddinApplication.CreateBuilder(args);
/// builder.AddOptions&lt;MyOptions&gt;();
/// builder.AddCapability&lt;MyAisProvider&gt;(AddinCapabilities.AisProviderV1);
/// return await builder.Build().RunAsync();
/// </code>
/// </example>
public sealed class AddinApplication : IAsyncDisposable
{
    private readonly WebApplication _web;
    private readonly AddinListenOptions? _listen;

    internal AddinApplication(WebApplication web, AddinManifest manifest, IAddinEnvironment environment, AddinListenOptions? listen)
    {
        _web = web;
        _listen = listen;
        Manifest = manifest;
        Environment = environment;
    }

    /// <summary>The add-in's services.</summary>
    public IServiceProvider Services => _web.Services;

    /// <summary>The manifest the add-in reports in <c>GetManifest</c>.</summary>
    public AddinManifest Manifest { get; }

    /// <summary>Where the add-in runs.</summary>
    public IAddinEnvironment Environment { get; }

    /// <summary>
    /// Where the add-in listens once started: the socket path, or the
    /// <c>http://</c> address of its port. It's the address the <c>READY</c> line gives.
    /// </summary>
    public string? Address { get; private set; }

    /// <summary>
    /// Creates a builder for an add-in whose identity is in its entry assembly,
    /// written there by the SDK's MSBuild targets from the project's properties.
    /// </summary>
    /// <param name="args">The command line. The host passes <c>--uds &lt;path&gt;</c>; <c>--port &lt;number&gt;</c> listens on a TCP port instead.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="InvalidOperationException">The entry assembly has no add-in identity.</exception>
    public static AddinApplicationBuilder CreateBuilder(string[] args)
    {
        var assembly = Assembly.GetEntryAssembly()
            ?? throw new InvalidOperationException("There's no entry assembly to read the add-in identity from; pass an AddinIdentity.");
        return CreateBuilder(args, AddinIdentity.FromAssembly(assembly));
    }

    /// <summary>Creates a builder for an add-in with the given identity.</summary>
    /// <param name="args">The command line. The host passes <c>--uds &lt;path&gt;</c>; <c>--port &lt;number&gt;</c> listens on a TCP port instead.</param>
    /// <param name="identity">The add-in's identity.</param>
    /// <returns>The builder.</returns>
    public static AddinApplicationBuilder CreateBuilder(string[] args, AddinIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(identity);
        return new AddinApplicationBuilder(args, identity, System.Environment.GetEnvironmentVariable);
    }

    /// <summary>
    /// Starts listening. Unlike <see cref="RunAsync"/>, it doesn't print the
    /// <c>READY</c> line or watch standard input, which suits a test.
    /// </summary>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>A task that completes when the add-in accepts connections.</returns>
    /// <exception cref="InvalidOperationException">The command line and environment give nowhere to listen.</exception>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        var listen = _listen ?? throw new InvalidOperationException(NoTransportMessage);
        if (listen.SocketPath is { } socketPath && File.Exists(socketPath))
        {
            // A socket left by an earlier run would stop Kestrel from binding.
            File.Delete(socketPath);
        }

        await _web.StartAsync(cancellationToken).ConfigureAwait(false);
        Address = listen switch
        {
            { Transport: AddinTransport.Tcp, Port: 0 } => _web.Urls.First(),
            { Transport: AddinTransport.Tcp } tcp => $"http://localhost:{tcp.Port}",
            _ => listen.SocketPath,
        };
    }

    /// <summary>Stops the add-in.</summary>
    /// <param name="cancellationToken">Ends a graceful stop early.</param>
    /// <returns>A task that completes when the add-in has stopped.</returns>
    public Task StopAsync(CancellationToken cancellationToken = default) => _web.StopAsync(cancellationToken);

    /// <summary>
    /// Runs the add-in as the host expects: starts listening, prints
    /// <c>READY &lt;address&gt;</c> on standard output, and stops when standard
    /// input reaches its end, when the host calls <c>Shutdown</c>, or when the
    /// process is asked to stop.
    /// </summary>
    /// <param name="cancellationToken">Stops the add-in.</param>
    /// <returns>The exit code: 0, or 1 when there's nowhere to listen.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        if (_listen is null)
        {
            await Console.Error.WriteLineAsync(NoTransportMessage).ConfigureAwait(false);
            return 1;
        }

        var lifetime = _web.Services.GetRequiredService<IHostApplicationLifetime>();
        using var stopOnCancel = cancellationToken.Register(lifetime.StopApplication);

        await StartAsync(cancellationToken).ConfigureAwait(false);
        await Console.Out.WriteLineAsync($"{AddinCapabilities.ReadyPrefix} {Address}").ConfigureAwait(false);
        await Console.Out.FlushAsync(CancellationToken.None).ConfigureAwait(false);

        // The host keeps standard input open while it runs; its end means the
        // host has gone, so the add-in must not outlive it.
        _ = Task.Run(async () =>
        {
            try
            {
                while (await Console.In.ReadLineAsync(lifetime.ApplicationStopping).ConfigureAwait(false) is not null)
                {
                    // Keep reading until the end.
                }
            }
            catch (IOException)
            {
                // The pipe closed.
            }
            catch (OperationCanceledException)
            {
                // Stopping for another reason.
                return;
            }

            lifetime.StopApplication();
        }, CancellationToken.None);

        await _web.WaitForShutdownAsync(CancellationToken.None).ConfigureAwait(false);
        return 0;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _web.DisposeAsync();

    private const string NoTransportMessage =
        $"Nowhere to listen: pass --uds <path> or --port <number>, or set {AddinCapabilities.UnixSocketEnvironmentVariable}.";
}
