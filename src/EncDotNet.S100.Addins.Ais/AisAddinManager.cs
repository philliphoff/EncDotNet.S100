using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.DynamicSources.Ais;
using Grpc.Net.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Addins.Ais;

/// <summary>
/// Configuration for a remote HTTP/2 gRPC AIS provider endpoint.
/// </summary>
public sealed record RemoteAisAddinConfig
{
    /// <summary>Stable provider identifier (for example <c>"remote.boat-pi"</c>).</summary>
    public required string Id { get; init; }

    /// <summary>Human-readable display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Absolute HTTP/2 or HTTPS endpoint URI.</summary>
    public required Uri Endpoint { get; init; }

    /// <summary>Relative priority rank in <see cref="AggregatedAisFeatureSource"/>.</summary>
    public int Priority { get; init; }

    /// <summary>Optional resolved provider configuration options.</summary>
    public IReadOnlyDictionary<string, string>? Options { get; init; }
}

/// <summary>
/// Manages local out-of-process AIS add-ins (discovered via
/// <see cref="AddinDiscovery"/>) and remote gRPC AIS endpoints, exposing each
/// active add-in as an <see cref="AisProviderEntry"/> ready to feed
/// <see cref="AggregatedAisFeatureSource"/>.
/// </summary>
public sealed class AisAddinManager : IAsyncDisposable
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<AisAddinManager> _logger;
    private readonly OutOfProcAddinOptions _hostOptions;
    private readonly List<OutOfProcAddinHost> _localHosts = [];
    private readonly List<GrpcChannel> _remoteChannels = [];
    private readonly List<AisProviderEntry> _entries = [];
    private bool _disposed;

    /// <summary>Creates an AIS add-in manager.</summary>
    /// <param name="hostOptions">Optional out-of-process lifecycle supervision options.</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    public AisAddinManager(
        OutOfProcAddinOptions? hostOptions = null,
        ILoggerFactory? loggerFactory = null)
    {
        _hostOptions = hostOptions ?? OutOfProcAddinOptions.Default;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggerFactory.CreateLogger<AisAddinManager>();
    }

    /// <summary>Active provider entries backed by started local and remote gRPC AIS add-ins.</summary>
    public IReadOnlyList<AisProviderEntry> Providers => _entries;

    /// <summary>Supervised local out-of-process add-in hosts currently managed.</summary>
    public IReadOnlyList<OutOfProcAddinHost> LocalHosts => _localHosts;

    /// <summary>
    /// Discovers local <c>addin.json</c> manifests with the
    /// <see cref="AddinCapabilities.AisProviderV1"/> capability under
    /// <paramref name="searchDirectories"/>, starts each process, resolves
    /// options using the add-in's runtime <see cref="Protocol.V1.AddinManifest"/>,
    /// and returns their <see cref="AisProviderEntry"/> instances.
    /// </summary>
    public async Task<IReadOnlyList<AisProviderEntry>> StartLocalAddinsAsync(
        IEnumerable<string> searchDirectories,
        Func<Protocol.V1.AddinManifest, IReadOnlyDictionary<string, string>?>? configResolver = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var manifests = AddinDiscovery.Discover(searchDirectories, AddinCapabilities.AisProviderV1, _logger);
        var started = new List<AisProviderEntry>();

        foreach (var manifest in manifests)
        {
            var host = new OutOfProcAddinHost(manifest, _hostOptions, _loggerFactory);
            try
            {
                var runtime = await host.StartAsync(cancellationToken).ConfigureAwait(false);
                if (!runtime.Capabilities.Contains(AddinCapabilities.AisProviderV1, StringComparer.OrdinalIgnoreCase))
                {
                    _logger.LogWarning("Add-in {Id} does not advertise capability {Cap}; skipping.", runtime.Id, AddinCapabilities.AisProviderV1);
                    await host.DisposeAsync().ConfigureAwait(false);
                    continue;
                }

                var config = configResolver?.Invoke(runtime);
                var source = new GrpcAisMessageSource(host, config, _loggerFactory);
                var entry = new AisProviderEntry
                {
                    ProviderId = runtime.Id,
                    MessageSource = source,
                    Priority = manifest.Priority,
                };

                _localHosts.Add(host);
                _entries.Add(entry);
                started.Add(entry);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.LogWarning(ex, "Failed to start local AIS add-in {Id}.", manifest.Id);
                await host.DisposeAsync().ConfigureAwait(false);
            }
        }

        return started;
    }

    /// <summary>Registers a remote HTTP/2 gRPC AIS endpoint as a provider entry.</summary>
    public AisProviderEntry AddRemoteEndpoint(RemoteAisAddinConfig remote)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(remote);

        var channel = AddinChannelFactory.CreateRemoteChannel(remote.Endpoint);
        var source = new GrpcAisMessageSource(
            channel,
            new AisSourceMetadata
            {
                DisplayName = remote.DisplayName,
                Description = $"Remote gRPC AIS provider ({remote.Endpoint}).",
            },
            remote.Options,
            _loggerFactory);
        var entry = new AisProviderEntry
        {
            ProviderId = remote.Id,
            MessageSource = source,
            Priority = remote.Priority,
        };

        _remoteChannels.Add(channel);
        _entries.Add(entry);
        return entry;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var host in _localHosts)
        {
            await host.DisposeAsync().ConfigureAwait(false);
        }

        _localHosts.Clear();

        foreach (var channel in _remoteChannels)
        {
            channel.Dispose();
        }

        _remoteChannels.Clear();
        _entries.Clear();
    }
}
