using EncDotNet.S100.Addins.Ais;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Secrets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>
/// Coordinates local drop-in out-of-process gRPC AIS add-ins and configured
/// remote HTTP/2 gRPC AIS endpoints for SoundCharts, registering every active
/// provider into <see cref="AisProviderRegistry"/> so they fuse seamlessly into
/// the single aggregated AIS map layer.
/// </summary>
internal sealed class AisAddinLoader : IAsyncDisposable, IDisposable
{
    private readonly ViewerDataPaths _paths;
    private readonly ViewerSettings _settings;
    private readonly AisProviderRegistry _registry;
    private readonly ISecretStore? _secretStore;
    private readonly ILogger<AisAddinLoader> _logger;
    private readonly AisAddinManager _manager;
    private int _started;
    private int _disposed;

    /// <summary>Creates the AIS add-in loader.</summary>
    public AisAddinLoader(
        ViewerDataPaths paths,
        ViewerSettings settings,
        AisProviderRegistry registry,
        ISecretStore? secretStore = null,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(registry);
        _paths = paths;
        _settings = settings;
        _registry = registry;
        _secretStore = secretStore;
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<AisAddinLoader>();
        _manager = new AisAddinManager(loggerFactory: loggerFactory);
    }

    /// <summary>Underlying add-in manager supervising local child processes and remote channels.</summary>
    public AisAddinManager Manager => _manager;

    /// <summary>
    /// Discovers local <c>addin.json</c> AIS add-ins, connects configured remote
    /// gRPC endpoints, and registers every provider into
    /// <see cref="AisProviderRegistry"/>. Safe to call more than once (idempotent).
    /// </summary>
    public async Task<IReadOnlyList<AisProviderEntry>> StartAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0 || Volatile.Read(ref _disposed) != 0)
        {
            return _manager.Providers;
        }

        var registered = new List<AisProviderEntry>();

        // 1. Local out-of-process gRPC add-ins discovered on disk.
        var directories = new List<string> { _paths.AddinsDirectory };
        if (_settings.AisOverlay?.AddinDirectories is { Count: > 0 } extraDirs)
        {
            foreach (var dir in extraDirs)
            {
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    directories.Add(dir);
                }
            }
        }

        try
        {
            var localEntries = await _manager.StartLocalAddinsAsync(
                directories,
                ResolveAddinConfig,
                cancellationToken).ConfigureAwait(false);
            foreach (var entry in localEntries)
            {
                _registry.RegisterProvider(entry);
                registered.Add(entry);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to discover or start local AIS add-ins.");
        }

        // 2. Remote HTTP/2 gRPC AIS provider endpoints from ViewerSettings.
        if (_settings.AisOverlay?.RemoteGrpcEndpoints is { Count: > 0 } remotes)
        {
            foreach (var remote in remotes)
            {
                if (string.IsNullOrWhiteSpace(remote.Id)
                    || string.IsNullOrWhiteSpace(remote.Endpoint)
                    || !Uri.TryCreate(remote.Endpoint, UriKind.Absolute, out var uri))
                {
                    _logger.LogWarning("Skipping invalid remote AIS gRPC endpoint entry '{Id}' ({Endpoint}).", remote.Id, remote.Endpoint);
                    continue;
                }

                try
                {
                    var entry = _manager.AddRemoteEndpoint(new RemoteAisAddinConfig
                    {
                        Id = remote.Id.Trim(),
                        DisplayName = string.IsNullOrWhiteSpace(remote.DisplayName) ? remote.Id.Trim() : remote.DisplayName,
                        Endpoint = uri,
                        Priority = remote.Priority,
                        Options = ResolveRawOptions(remote.Options),
                    });
                    _registry.RegisterProvider(entry);
                    registered.Add(entry);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _logger.LogWarning(ex, "Failed to register remote AIS gRPC endpoint '{Id}'.", remote.Id);
                }
            }
        }

        return registered;
    }

    private IReadOnlyDictionary<string, string>? ResolveAddinConfig(Addins.Protocol.V1.AddinManifest manifest)
    {
        if (manifest.Options.Count == 0 && manifest.DefaultOptions.Count == 0)
        {
            return null;
        }

        var fields = AddinOptionSchemaMapper.ToSourceOptionFields(manifest);
        var context = new SourceCreationContext { ReadSecret = _secretStore is null ? null : _secretStore.Read };
        var defaults = new Dictionary<string, string>(manifest.DefaultOptions, StringComparer.Ordinal);
        return context.ResolveSecretOptions(fields, defaults);
    }

    private IReadOnlyDictionary<string, string>? ResolveRawOptions(Dictionary<string, string>? options)
    {
        if (options is null || options.Count == 0)
        {
            return null;
        }

        var context = new SourceCreationContext { ReadSecret = _secretStore is null ? null : _secretStore.Read };
        var resolved = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in options)
        {
            if (SecretReference.IsReference(value))
            {
                if (context.ResolveSecret(value) is { } secret)
                {
                    resolved[key] = secret;
                }
            }
            else
            {
                resolved[key] = value;
            }
        }

        return resolved;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (var entry in _manager.Providers.ToArray())
        {
            await _registry.UnregisterProviderAsync(entry.ProviderId).ConfigureAwait(false);
        }

        await _manager.DisposeAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
