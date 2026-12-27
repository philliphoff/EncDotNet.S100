using System.Globalization;
using EncDotNet.S100.Addins.Fleet;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Secrets;
using EncDotNet.S100.Viewer.Services.Voyages;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>Live sync state of a configured fleet provider source (#2226).</summary>
internal enum FleetSourceState
{
    /// <summary>Disabled or not started.</summary>
    Disconnected,

    /// <summary>Starting the add-in or opening the gRPC stream.</summary>
    Connecting,

    /// <summary>Connected and receiving or applying a fleet snapshot.</summary>
    Syncing,

    /// <summary>Connected and synchronised with the fleet provider.</summary>
    Synced,

    /// <summary>The source reported an error or failed to connect; cached fleets remain stale.</summary>
    Error,
}

/// <summary>Live runtime status of one configured <see cref="SavedFleetSource"/>.</summary>
/// <param name="SourceId">The source identifier.</param>
/// <param name="State">The current connection/sync state.</param>
/// <param name="Message">Optional status or error detail.</param>
/// <param name="LastSyncedAt">When the provider last completed a sync, if known.</param>
/// <param name="FleetCount">Number of synced (or cached offline) fleets owned by this source.</param>
/// <param name="VesselCount">Total number of vessels across fleets owned by this source.</param>
/// <param name="SupportsRefresh">Whether the source accepts on-demand refresh commands.</param>
/// <param name="IsSimulated">Whether the source reports synthetic/simulated fleet data.</param>
internal sealed record FleetSourceStatus(
    string SourceId,
    FleetSourceState State,
    string? Message,
    DateTimeOffset? LastSyncedAt,
    int FleetCount,
    int VesselCount,
    bool SupportsRefresh,
    bool IsSimulated);

/// <summary>Minimal abstraction over <see cref="AddinFleetFeed"/> to enable deterministic unit tests.</summary>
internal interface IFleetFeed : IAsyncDisposable
{
    /// <summary>Raised on a background thread when state, error, capabilities, or snapshot change.</summary>
    event EventHandler? Changed;

    /// <summary>Display name of the feed.</summary>
    string DisplayName { get; }

    /// <summary>Current feed state.</summary>
    AddinFleetFeedState State { get; }

    /// <summary>Current error message, if any.</summary>
    string? Error { get; }

    /// <summary>Capabilities reported by the provider, if connected.</summary>
    AddinFleetCapabilities? Capabilities { get; }

    /// <summary>Latest immutable fleet and voyage snapshot.</summary>
    AddinFleetSnapshot Snapshot { get; }

    /// <summary>Starts the feed.</summary>
    void Start();

    /// <summary>Stops the feed.</summary>
    Task StopAsync();

    /// <summary>Sends an on-demand refresh request to the provider.</summary>
    Task<bool> RequestRefreshAsync(string? reason = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// Host service that manages one <see cref="AddinFleetFeed"/> per enabled
/// <see cref="SavedFleetSource"/>, pushes synced read-only fleets into
/// <see cref="FleetState"/> and optional voyage assignments into
/// <see cref="VoyageBindingService"/>, and marks cached fleets stale on
/// disconnect or error (#2226).
/// </summary>
internal sealed class FleetSyncService : IDisposable
{
    private const string RemoteSecretPrefix = "fleet.";

    private readonly FleetState _fleets;
    private readonly VoyageBindingService? _voyages;
    private readonly AddinHostManager _addins;
    private readonly ISecretStore? _secrets;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly Func<SavedFleetSource, IFleetFeed>? _feedFactory;
    private readonly ILoggerFactory? _loggerFactory;
    private readonly string _addinsDirectory;
    private readonly List<SavedFleetSource> _sources = [];
    private readonly Dictionary<string, RunningSource> _running = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FleetSourceStatus> _statuses = new(StringComparer.Ordinal);
    private bool _started;
    private bool _addinSyncPosted;
    private bool _disposed;

    /// <summary>Creates the fleet sync service.</summary>
    /// <param name="fleets">The fleet state receiving synced read-only fleets and persisting source configs.</param>
    /// <param name="voyages">Optional voyage binding service receiving provider-pushed voyage routes.</param>
    /// <param name="addins">Local add-in host manager.</param>
    /// <param name="secrets">Optional platform secret store for secret option values.</param>
    /// <param name="time">The clock.</param>
    /// <param name="post">Dispatches callbacks onto the UI thread.</param>
    /// <param name="addinsDirectory">Directory scanned for local add-ins (shown in empty notices and Open folder).</param>
    /// <param name="feedFactory">Optional custom feed factory for tests.</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    public FleetSyncService(
        FleetState fleets,
        VoyageBindingService? voyages,
        AddinHostManager addins,
        ISecretStore? secrets,
        TimeProvider time,
        Action<Action> post,
        string? addinsDirectory = null,
        Func<SavedFleetSource, IFleetFeed>? feedFactory = null,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(fleets);
        ArgumentNullException.ThrowIfNull(addins);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(post);
        _fleets = fleets;
        _voyages = voyages;
        _addins = addins;
        _secrets = secrets;
        _time = time;
        _post = post;
        _addinsDirectory = addinsDirectory ?? string.Empty;
        _feedFactory = feedFactory;
        _loggerFactory = loggerFactory;

        foreach (var saved in _fleets.GetSavedSources())
        {
            if (string.IsNullOrWhiteSpace(saved.Id))
                continue;
            var clone = CloneSource(saved);
            _sources.Add(clone);
            _statuses[clone.Id] = BuildOfflineStatus(clone, FleetSourceState.Disconnected, message: null);
        }

        _addins.Changed += OnAddinsChanged;
    }

    /// <summary>Raised on the UI thread when configured sources or their live sync statuses change.</summary>
    public event EventHandler? Changed;

    /// <summary>Configured fleet provider sources in display order.</summary>
    public IReadOnlyList<SavedFleetSource> Sources => [.. _sources.Select(CloneSource)];

    /// <summary>Primary local add-ins folder path.</summary>
    public string AddinsDirectory => _addinsDirectory;

    /// <summary>Starts syncing all currently enabled fleet sources.</summary>
    public void Start()
    {
        if (_disposed || _started)
            return;
        _started = true;
        ReconcileAll();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Returns the current live status of <paramref name="sourceId"/>.</summary>
    /// <param name="sourceId">The fleet source identifier.</param>
    public FleetSourceStatus GetStatus(string sourceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        if (_statuses.TryGetValue(sourceId, out var status))
            return status;
        var source = _sources.FirstOrDefault(s => string.Equals(s.Id, sourceId, StringComparison.Ordinal));
        return source is not null
            ? BuildOfflineStatus(source, FleetSourceState.Disconnected, message: null)
            : new FleetSourceStatus(sourceId, FleetSourceState.Disconnected, null, null, 0, 0, SupportsRefresh: false, IsSimulated: false);
    }

    /// <summary>Returns all discovered local add-ins declaring <c>fleet.provider.v1</c>.</summary>
    public IReadOnlyList<DiscoveredAddin> GetAvailableAddins() =>
        [.. _addins.GetByCapability(AddinCapabilities.FleetProviderV1).Where(static a => a.Manifest is not null)];

    /// <summary>Rescans add-in search directories for newly dropped <c>fleet.provider.v1</c> add-ins.</summary>
    /// <returns>The discovered fleet provider add-ins after refreshing.</returns>
    public IReadOnlyList<DiscoveredAddin> RefreshAddins()
    {
        _addins.Refresh();
        return GetAvailableAddins();
    }

    /// <summary>Finds the discovered add-in referenced by <paramref name="source"/>, if any.</summary>
    /// <param name="source">The fleet source.</param>
    public DiscoveredAddin? FindAddin(SavedFleetSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Kind == FleetSourceKind.LocalAddin
            && !string.IsNullOrWhiteSpace(source.AddinId)
            && _addins.Get(source.AddinId) is { Manifest: not null } addin
            && addin.SupportsCapability(AddinCapabilities.FleetProviderV1)
                ? addin
                : null;
    }

    /// <summary>Returns why a local add-in source cannot currently run, or <see langword="null"/> when allowed and available.</summary>
    /// <param name="source">The fleet source.</param>
    public string? AddinProblem(SavedFleetSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Kind != FleetSourceKind.LocalAddin)
            return null;
        return FindAddin(source) switch
        {
            null => Strings.AisInput_AddinMissing,
            { IsAllowed: true } => null,
            { TrustState: AddinTrustState.Changed } => Strings.AisInputs_Problem_Changed,
            { TrustState: AddinTrustState.Denied } => Strings.AisInputs_Problem_Blocked,
            _ => Strings.AisInputs_Problem_NeedsReview,
        };
    }

    /// <summary>Returns the manifest option schema and defaults for a discovered local fleet add-in.</summary>
    /// <param name="addinId">The add-in identifier.</param>
    public IReadOnlyList<(SourceOptionField Field, string? Default)> OptionsForAddin(string addinId)
    {
        if (string.IsNullOrWhiteSpace(addinId)
            || _addins.Get(addinId) is not { Manifest: { } manifest } addin
            || !addin.SupportsCapability(AddinCapabilities.FleetProviderV1))
        {
            return [];
        }

        var defaults = AddinOptionSchemaMapper.ToDefaultOptions(manifest);
        return [.. AddinOptionSchemaMapper.ToSourceOptionFields(manifest).Select(f => (f, defaults.GetValueOrDefault(f.Name)))];
    }

    /// <summary>Parses and validates a remote fleet endpoint URL.</summary>
    /// <param name="text">The entered URL.</param>
    /// <param name="uri">The validated URI on success.</param>
    /// <param name="error">A localized validation message on failure.</param>
    public static bool TryValidateEndpointUrl(string? text, out Uri? uri, out string? error)
    {
        uri = null;
        error = null;
        var trimmed = text?.Trim() ?? string.Empty;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed)
            || parsed.Host.Length == 0
            || (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp))
        {
            error = Strings.FleetSources_Error_EndpointInvalid;
            return false;
        }

        if (!AddinChannelFactory.IsAllowedRemoteAddress(parsed))
        {
            error = Strings.FleetSources_Error_EndpointInvalid;
            return false;
        }

        if (parsed.UserInfo.Length > 0 || parsed.PathAndQuery != "/" || parsed.Fragment.Length > 0)
        {
            error = Strings.FleetSources_Error_EndpointPlain;
            return false;
        }

        uri = parsed;
        return true;
    }

    /// <summary>Adds a new configured fleet source, persists it (storing any secret options via <see cref="ISecretStore"/>), and starts it if enabled.</summary>
    /// <param name="source">The source configuration to add.</param>
    /// <param name="optionFields">Optional option schema used to identify secret options.</param>
    /// <returns>The normalized saved source.</returns>
    /// <exception cref="SecretStoreException">Thrown when a secret option cannot be written to <see cref="ISecretStore"/>.</exception>
    public SavedFleetSource AddSource(SavedFleetSource source, IEnumerable<SourceOptionField>? optionFields = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var normalized = NormalizeSource(source, generateIdIfMissing: true);
        normalized = StoreSecrets(normalized, optionFields);

        _sources.Add(normalized);
        _statuses[normalized.Id] = BuildOfflineStatus(normalized, FleetSourceState.Disconnected, message: null);
        PersistSources();

        if (_started)
            ReconcileSource(normalized);

        Changed?.Invoke(this, EventArgs.Empty);
        return CloneSource(normalized);
    }

    /// <summary>Updates an existing fleet source configuration, stores/rotates secrets, and restarts its feed when needed.</summary>
    /// <param name="source">The updated source configuration.</param>
    /// <param name="optionFields">Optional option schema used to identify secret options.</param>
    /// <returns>The normalized saved source.</returns>
    /// <exception cref="KeyNotFoundException">Thrown when no source with <see cref="SavedFleetSource.Id"/> exists.</exception>
    /// <exception cref="SecretStoreException">Thrown when a secret option cannot be written to <see cref="ISecretStore"/>.</exception>
    public SavedFleetSource UpdateSource(SavedFleetSource source, IEnumerable<SourceOptionField>? optionFields = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var index = _sources.FindIndex(s => string.Equals(s.Id, source.Id, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"Fleet source '{source.Id}' does not exist.");

        var previous = _sources[index];
        var normalized = NormalizeSource(source, generateIdIfMissing: false);
        normalized = StoreSecrets(normalized, optionFields);
        DeleteReplacedRemoteSecrets(previous, normalized);

        _sources[index] = normalized;
        PersistSources();

        var configChanged = !SourcesHaveSameConnection(previous, normalized);
        if (!normalized.Enabled)
        {
            StopFeed(normalized.Id, markStale: true);
            _statuses[normalized.Id] = BuildOfflineStatus(normalized, FleetSourceState.Disconnected, message: null);
        }
        else if (_started)
        {
            if (configChanged)
                StopFeed(normalized.Id, markStale: false);
            ReconcileSource(normalized);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return CloneSource(normalized);
    }

    /// <summary>Enables or disables a configured fleet source without deleting its cached fleets.</summary>
    /// <param name="sourceId">The source identifier.</param>
    /// <param name="enabled">Whether the source should sync.</param>
    /// <returns><see langword="true"/> if the source existed.</returns>
    public bool SetEnabled(string sourceId, bool enabled)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        var index = _sources.FindIndex(s => string.Equals(s.Id, sourceId, StringComparison.Ordinal));
        if (index < 0)
            return false;

        var existing = _sources[index];
        if (existing.Enabled == enabled)
            return true;

        var updated = CloneSource(existing);
        updated.Enabled = enabled;
        _sources[index] = updated;
        PersistSources();

        if (!enabled)
        {
            StopFeed(sourceId, markStale: true);
            _statuses[sourceId] = BuildOfflineStatus(updated, FleetSourceState.Disconnected, message: null);
        }
        else if (_started)
        {
            ReconcileSource(updated);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Permanently removes a configured fleet source, stops its feed, deletes its remote secrets,
    /// and removes its synced fleets and provider-pushed voyage bindings.
    /// </summary>
    /// <param name="sourceId">The source identifier.</param>
    /// <returns><see langword="true"/> if the source existed and was removed.</returns>
    public bool RemoveSource(string sourceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        var index = _sources.FindIndex(s => string.Equals(s.Id, sourceId, StringComparison.Ordinal));
        if (index < 0)
            return false;

        var removed = _sources[index];
        _sources.RemoveAt(index);
        StopFeed(sourceId, markStale: false);
        DeleteReplacedRemoteSecrets(removed, kept: null);
        _statuses.Remove(sourceId);

        _voyages?.RemoveProviderVoyages(sourceId);
        _fleets.RemoveProviderFleets(sourceId);
        PersistSources();

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Requests an immediate sync ("Sync now") from an enabled fleet source.</summary>
    /// <param name="sourceId">The source identifier.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns><see langword="true"/> when a refresh command was queued on the active stream.</returns>
    public async Task<bool> RefreshSourceAsync(string sourceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        if (_disposed)
            return false;

        if (!_running.TryGetValue(sourceId, out var running))
        {
            var source = _sources.FirstOrDefault(s => string.Equals(s.Id, sourceId, StringComparison.Ordinal));
            if (source is null || !source.Enabled)
                return false;
            if (_started)
                ReconcileSource(source);
            if (!_running.TryGetValue(sourceId, out running))
                return false;
        }

        return await running.Feed.RequestRefreshAsync("user", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether a live feed is currently active for <paramref name="sourceId"/>.</summary>
    /// <param name="sourceId">The source identifier.</param>
    internal bool IsRunning(string sourceId) => _running.ContainsKey(sourceId);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _addins.Changed -= OnAddinsChanged;
        foreach (var id in _running.Keys.ToArray())
            StopFeed(id, markStale: false);
    }

    private void OnAddinsChanged(object? sender, EventArgs e)
    {
        if (_disposed || _addinSyncPosted)
            return;
        _addinSyncPosted = true;
        _post(() =>
        {
            _addinSyncPosted = false;
            if (_disposed || !_started)
                return;
            ReconcileAll();
            Changed?.Invoke(this, EventArgs.Empty);
        });
    }

    private void ReconcileAll()
    {
        var activeIds = _sources.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in _running.Keys.Where(id => !activeIds.Contains(id)).ToArray())
            StopFeed(id, markStale: false);

        foreach (var source in _sources)
            ReconcileSource(source);
    }

    private void ReconcileSource(SavedFleetSource source)
    {
        if (_disposed)
            return;

        if (!source.Enabled)
        {
            StopFeed(source.Id, markStale: true);
            _statuses[source.Id] = BuildOfflineStatus(source, FleetSourceState.Disconnected, message: null);
            return;
        }

        if (source.Kind == FleetSourceKind.LocalAddin && _feedFactory is null)
        {
            if (AddinProblem(source) is { } problem)
            {
                StopFeed(source.Id, markStale: true);
                _statuses[source.Id] = BuildOfflineStatus(source, FleetSourceState.Error, problem);
                return;
            }
        }

        if (_running.ContainsKey(source.Id))
            return;

        IFleetFeed feed;
        try
        {
            feed = CreateFeed(source);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _fleets.MarkProviderStale(source.Id);
            _statuses[source.Id] = BuildOfflineStatus(source, FleetSourceState.Error, ex.Message);
            return;
        }

        var running = new RunningSource(source.Id, feed);
        running.Handler = (_, _) => _post(() => OnFeedChanged(running));
        feed.Changed += running.Handler;
        _running[source.Id] = running;
        _statuses[source.Id] = BuildOfflineStatus(source, FleetSourceState.Connecting, message: null);
        feed.Start();
    }

    private IFleetFeed CreateFeed(SavedFleetSource source)
    {
        if (_feedFactory is not null)
            return _feedFactory(CloneSource(source));

        var logger = _loggerFactory?.CreateLogger<AddinFleetFeed>();
        if (source.Kind == FleetSourceKind.RemoteEndpoint)
        {
            if (!TryValidateEndpointUrl(source.EndpointUrl, out var uri, out var error) || uri is null)
                throw new InvalidOperationException(error ?? Strings.FleetSources_Error_EndpointInvalid);
            var config = ResolveRemoteConfig(source);
            return new AddinFleetFeedAdapter(AddinFleetFeed.ForEndpoint(uri, config, _time, logger: logger));
        }

        if (AddinProblem(source) is { } problem || FindAddin(source)?.Manifest is not { } manifest)
            throw new InvalidOperationException(AddinProblem(source) ?? Strings.AisInput_AddinMissing);

        var resolved = ResolveLocalConfig(manifest, source);
        var missing = AddinOptionSchemaMapper.ToSourceOptionFields(manifest)
            .FirstOrDefault(f => f.Required && string.IsNullOrWhiteSpace(resolved.GetValueOrDefault(f.Name)));
        if (missing is not null)
        {
            throw new InvalidOperationException(
                string.Format(CultureInfo.CurrentCulture, Strings.AisInput_OptionMissingFormat, missing.Label));
        }

        return new AddinFleetFeedAdapter(AddinFleetFeed.ForAddin(
            _addins,
            manifest.Id,
            file => ResolveLocalConfig(file, source),
            _time,
            logger: logger));
    }

    private void OnFeedChanged(RunningSource running)
    {
        if (_disposed
            || !_running.TryGetValue(running.SourceId, out var current)
            || !ReferenceEquals(current, running))
        {
            return;
        }

        var source = _sources.FirstOrDefault(s => string.Equals(s.Id, running.SourceId, StringComparison.Ordinal));
        if (source is null)
            return;

        var feed = running.Feed;
        var state = feed.State;
        var snap = feed.Snapshot;
        var caps = feed.Capabilities;
        var providerName = !string.IsNullOrWhiteSpace(source.DisplayName)
            ? source.DisplayName
            : !string.IsNullOrWhiteSpace(caps?.ProviderName)
                ? caps.ProviderName
                : feed.DisplayName;

        switch (state)
        {
            case AddinFleetFeedState.Synced:
                {
                    var syncedAt = snap.LastSyncedAt ?? _time.GetUtcNow();
                    var syncedFleets = _fleets.SyncProviderFleets(source.Id, providerName, snap.Fleets, syncedAt);
                    _voyages?.SyncProviderVoyages(source.Id, snap.Voyages);
                    var vesselCount = syncedFleets.Sum(f => f.Vessels.Count);
                    _statuses[source.Id] = new FleetSourceStatus(
                        source.Id,
                        FleetSourceState.Synced,
                        snap.StatusMessage,
                        syncedAt,
                        syncedFleets.Count,
                        vesselCount,
                        SupportsRefresh: caps?.SupportsRefreshCommand ?? true,
                        IsSimulated: caps?.IsSimulated ?? false);
                    break;
                }
            case AddinFleetFeedState.Waiting:
                {
                    _fleets.MarkProviderStale(source.Id);
                    _statuses[source.Id] = BuildOfflineStatus(
                        source,
                        FleetSourceState.Error,
                        feed.Error ?? snap.StatusMessage,
                        caps?.IsSimulated ?? false);
                    break;
                }
            case AddinFleetFeedState.Connecting:
                {
                    _statuses[source.Id] = BuildOfflineStatus(
                        source,
                        FleetSourceState.Connecting,
                        snap.StatusMessage,
                        caps?.IsSimulated ?? false);
                    break;
                }
            case AddinFleetFeedState.Syncing:
                {
                    _statuses[source.Id] = BuildOfflineStatus(
                        source,
                        FleetSourceState.Syncing,
                        snap.StatusMessage,
                        caps?.IsSimulated ?? false);
                    break;
                }
            default:
                {
                    _fleets.MarkProviderStale(source.Id);
                    _statuses[source.Id] = BuildOfflineStatus(
                        source,
                        FleetSourceState.Disconnected,
                        snap.StatusMessage,
                        caps?.IsSimulated ?? false);
                    break;
                }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void StopFeed(string sourceId, bool markStale)
    {
        if (_running.Remove(sourceId, out var running))
        {
            if (running.Handler is { } handler)
                running.Feed.Changed -= handler;
            _ = running.Feed.DisposeAsync().AsTask();
        }

        if (markStale)
            _fleets.MarkProviderStale(sourceId);
    }

    private FleetSourceStatus BuildOfflineStatus(
        SavedFleetSource source,
        FleetSourceState state,
        string? message,
        bool isSimulated = false)
    {
        var cachedFleets = _fleets.GetProviderFleets(source.Id);
        var vesselCount = cachedFleets.Sum(f => f.Vessels.Count);
        DateTimeOffset? lastSynced = null;
        foreach (var fleet in cachedFleets)
        {
            var meta = _fleets.GetProviderInfo(fleet.Id);
            if (meta?.LastSyncedAt is { } ts && (lastSynced is null || ts > lastSynced))
                lastSynced = ts;
        }

        return new FleetSourceStatus(
            source.Id,
            state,
            message,
            lastSynced,
            cachedFleets.Count,
            vesselCount,
            SupportsRefresh: false,
            IsSimulated: isSimulated);
    }

    private Dictionary<string, string> ResolveLocalConfig(AddinManifestFile manifest, SavedFleetSource source) =>
        AddinSecretScope.ResolveConfig(
            manifest,
            source.Options,
            name => _secrets?.Read(name),
            Environment.GetEnvironmentVariable);

    private Dictionary<string, string> ResolveRemoteConfig(SavedFleetSource source)
    {
        var config = new Dictionary<string, string>(StringComparer.Ordinal);
        if (source.Options is null)
            return config;

        foreach (var (name, value) in source.Options)
        {
            if (SecretReference.NameOf(value) is { } secretName)
            {
                if (IsOwnRemoteSecret(source, secretName) && _secrets?.Read(secretName) is { } secretValue)
                    config[name] = secretValue;
            }
            else
            {
                config[name] = value;
            }
        }

        return config;
    }

    private SavedFleetSource StoreSecrets(SavedFleetSource source, IEnumerable<SourceOptionField>? optionFields)
    {
        var secretKeys = new HashSet<string>(StringComparer.Ordinal);
        if (source.SecretOptionKeys is not null)
            secretKeys.UnionWith(source.SecretOptionKeys.Where(k => !string.IsNullOrWhiteSpace(k)));
        if (optionFields is not null)
        {
            foreach (var field in optionFields.Where(static f => f.Kind == SourceOptionKind.Secret))
                secretKeys.Add(field.Name);
        }

        if (source.Options is null || secretKeys.Count == 0)
        {
            source.SecretOptionKeys = secretKeys.Count > 0 ? [.. secretKeys.Order(StringComparer.Ordinal)] : null;
            return source;
        }

        var options = new Dictionary<string, string>(source.Options, StringComparer.Ordinal);
        foreach (var key in secretKeys)
        {
            if (!options.TryGetValue(key, out var value) || string.IsNullOrEmpty(value) || SecretReference.IsReference(value))
                continue;

            if (_secrets is null)
                throw new SecretStoreException(Strings.FleetSources_Error_NoSecretStore);

            var secretName = source.Kind == FleetSourceKind.LocalAddin && !string.IsNullOrWhiteSpace(source.AddinId)
                ? AddinSecretScope.SecretName(source.AddinId, key)
                : RemoteSecretName(source.Id, key);
            _secrets.Write(secretName, value);
            options[key] = SecretReference.For(secretName);
        }

        source.Options = options.Count > 0 ? options : null;
        source.SecretOptionKeys = secretKeys.Count > 0 ? [.. secretKeys.Order(StringComparer.Ordinal)] : null;
        return source;
    }

    private void DeleteReplacedRemoteSecrets(SavedFleetSource previous, SavedFleetSource? kept)
    {
        if (previous.Kind != FleetSourceKind.RemoteEndpoint || previous.Options is null)
            return;

        foreach (var (name, value) in previous.Options)
        {
            if (SecretReference.NameOf(value) is not { } secretName
                || !IsOwnRemoteSecret(previous, secretName)
                || string.Equals(kept?.Options?.GetValueOrDefault(name), value, StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                _secrets?.Delete(secretName);
            }
            catch (SecretStoreException)
            {
                // Best-effort cleanup of orphaned remote secrets.
            }
        }
    }

    private SavedFleetSource NormalizeSource(SavedFleetSource source, bool generateIdIfMissing)
    {
        var id = string.IsNullOrWhiteSpace(source.Id) && generateIdIfMissing
            ? "source:" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..8]
            : source.Id.Trim();
        var addinId = source.Kind == FleetSourceKind.LocalAddin ? source.AddinId?.Trim() : null;
        var endpointUrl = source.Kind == FleetSourceKind.RemoteEndpoint ? source.EndpointUrl?.Trim() : null;
        var displayName = source.DisplayName.Trim();
        if (displayName.Length == 0)
        {
            displayName = source.Kind == FleetSourceKind.LocalAddin
                ? (_addins.Get(addinId ?? string.Empty)?.DisplayName ?? addinId ?? id)
                : (endpointUrl ?? id);
        }

        return new SavedFleetSource
        {
            Id = id,
            DisplayName = displayName,
            Enabled = source.Enabled,
            Kind = source.Kind,
            AddinId = string.IsNullOrWhiteSpace(addinId) ? null : addinId,
            EndpointUrl = string.IsNullOrWhiteSpace(endpointUrl) ? null : endpointUrl,
            Options = source.Options is { Count: > 0 }
                ? new Dictionary<string, string>(source.Options, StringComparer.Ordinal)
                : null,
            SecretOptionKeys = source.SecretOptionKeys is { Count: > 0 }
                ? [.. source.SecretOptionKeys.Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.Ordinal)]
                : null,
        };
    }

    private void PersistSources() => _fleets.SaveSources(_sources);

    private static string RemoteSecretName(string sourceId, string optionName) => $"{RemoteSecretPrefix}{sourceId}.{optionName}";

    private static bool IsOwnRemoteSecret(SavedFleetSource source, string secretName) =>
        secretName.StartsWith($"{RemoteSecretPrefix}{source.Id}.", StringComparison.Ordinal);

    private static bool SourcesHaveSameConnection(SavedFleetSource a, SavedFleetSource b)
    {
        if (a.Kind != b.Kind
            || !string.Equals(a.AddinId, b.AddinId, StringComparison.Ordinal)
            || !string.Equals(a.EndpointUrl, b.EndpointUrl, StringComparison.Ordinal))
        {
            return false;
        }

        var countA = a.Options?.Count ?? 0;
        var countB = b.Options?.Count ?? 0;
        if (countA != countB)
            return false;
        if (countA == 0)
            return true;

        foreach (var (key, value) in a.Options!)
        {
            if (!b.Options!.TryGetValue(key, out var other) || !string.Equals(value, other, StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    private static SavedFleetSource CloneSource(SavedFleetSource source) => new()
    {
        Id = source.Id,
        DisplayName = source.DisplayName,
        Enabled = source.Enabled,
        Kind = source.Kind,
        AddinId = source.AddinId,
        EndpointUrl = source.EndpointUrl,
        Options = source.Options is not null ? new Dictionary<string, string>(source.Options, StringComparer.Ordinal) : null,
        SecretOptionKeys = source.SecretOptionKeys is not null ? [.. source.SecretOptionKeys] : null,
    };

    private sealed class RunningSource(string sourceId, IFleetFeed feed)
    {
        public string SourceId { get; } = sourceId;

        public IFleetFeed Feed { get; } = feed;

        public EventHandler? Handler { get; set; }
    }

    private sealed class AddinFleetFeedAdapter(AddinFleetFeed inner) : IFleetFeed
    {
        public event EventHandler? Changed
        {
            add => inner.Changed += value;
            remove => inner.Changed -= value;
        }

        public string DisplayName => inner.DisplayName;

        public AddinFleetFeedState State => inner.State;

        public string? Error => inner.Error;

        public AddinFleetCapabilities? Capabilities => inner.Capabilities;

        public AddinFleetSnapshot Snapshot => inner.Snapshot;

        public void Start() => inner.Start();

        public Task StopAsync() => inner.StopAsync();

        public Task<bool> RequestRefreshAsync(string? reason = null, CancellationToken cancellationToken = default) =>
            inner.RequestRefreshAsync(reason, cancellationToken);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
