using System.Security.Cryptography;
using EncDotNet.S100.Addins.Protocol;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>
/// Serves the host-context services to one launch of one add-in: on its own
/// Unix domain socket, in a folder only the user can open, with a token made
/// for the launch.
/// </summary>
internal sealed class AddinHostServicesEndpoint : IAsyncDisposable
{
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(2);

    private readonly WebApplication _app;
    private readonly string _directory;
    private int _disposed;

    private AddinHostServicesEndpoint(WebApplication app, string directory, string socketPath, string token)
    {
        _app = app;
        _directory = directory;
        SocketPath = socketPath;
        Token = token;
    }

    /// <summary>The socket the add-in connects to.</summary>
    public string SocketPath { get; }

    /// <summary>The token the add-in sends with each call.</summary>
    public string Token { get; }

    /// <summary>The variables that tell the add-in where the endpoint is.</summary>
    public IEnumerable<KeyValuePair<string, string>> EnvironmentVariables =>
    [
        new(AddinHostServices.UnixSocketEnvironmentVariable, SocketPath),
        new(AddinHostServices.TokenEnvironmentVariable, Token),
    ];

    /// <summary>Starts serving <paramref name="catalog"/> to the add-in <paramref name="manifest"/> describes.</summary>
    /// <param name="catalog">The services the host serves.</param>
    /// <param name="manifest">The add-in; it's granted the host services it declares.</param>
    /// <param name="parentDirectory">The folder in which to make the endpoint's own folder.</param>
    /// <param name="loggerFactory">Logs refused calls.</param>
    /// <param name="cancellationToken">Cancels starting.</param>
    /// <returns>The running endpoint.</returns>
    public static async Task<AddinHostServicesEndpoint> StartAsync(
        AddinHostServiceCatalog catalog,
        AddinManifestFile manifest,
        string parentDirectory,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        // Short, as the add-in's own socket is: macOS limits a socket path to 104 bytes.
        var directory = Path.Combine(parentDirectory, $"s100-h-{Guid.NewGuid().ToString("N")[..12]}");
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            // Only the user can reach the socket, whatever the parent folder allows.
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var socketPath = Path.Combine(directory, "host.sock");
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var caller = new AddinCaller(manifest.Id, [.. manifest.HostServices]);

        WebApplication? app = null;
        try
        {
            // An empty builder reads no configuration, so the host's own
            // environment (ASPNETCORE_URLS, say) can't add listeners.
            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
            builder.Services.Replace(ServiceDescriptor.Singleton(loggerFactory));
            builder.WebHost.UseKestrelCore().ConfigureKestrel(kestrel =>
                kestrel.ListenUnixSocket(socketPath, listen => listen.Protocols = HttpProtocols.Http2));
            builder.Services.AddRoutingCore();
            builder.Services.AddGrpc(options => options.Interceptors.Add<AddinHostServicesInterceptor>());
            builder.Services.AddSingleton(new AddinHostServicesGate(catalog, caller, token));
            builder.Services.AddSingleton(new HostInfoService(catalog, caller));
            foreach (var service in catalog.Services)
            {
                service.Register(builder.Services);
            }

            app = builder.Build();
            app.UseRouting();
            app.MapGrpcService<HostInfoService>();
            foreach (var service in catalog.Services)
            {
                service.Map(app);
            }

            await app.StartAsync(cancellationToken).ConfigureAwait(false);
            return new AddinHostServicesEndpoint(app, directory, socketPath, token);
        }
        catch
        {
            if (app is not null)
            {
                await app.DisposeAsync().ConfigureAwait(false);
            }

            TryDeleteDirectory(directory);
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            using var stopCts = new CancellationTokenSource(StopTimeout);
            await _app.StopAsync(stopCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // An add-in's Watch call that didn't end in time; disposing ends it.
        }

        await _app.DisposeAsync().ConfigureAwait(false);
        TryDeleteDirectory(_directory);
    }

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left in the temporary folder; nothing listens on it.
        }
    }
}
