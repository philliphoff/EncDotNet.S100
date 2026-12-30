using System.Globalization;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Routes;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Routing.Persistence;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.PassageCheck;
using EncDotNet.S100.Viewer.Services.Secrets;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>Live sync state of one configured route provider source.</summary>
internal enum RouteSourceState
{
    /// <summary>Disabled or not yet connected.</summary>
    Disconnected,

    /// <summary>Establishing a connection to the add-in or remote endpoint.</summary>
    Connecting,

    /// <summary>Connected and receiving route updates.</summary>
    Syncing,

    /// <summary>At least one snapshot has been synced.</summary>
    Synced,

    /// <summary>Failed to start, denied trust, or waiting to reconnect after an error.</summary>
    Error,
}

/// <summary>Live runtime status of one configured <see cref="SavedRouteSource"/>.</summary>
internal sealed record RouteSourceStatus(
    string SourceId,
    RouteSourceState State,
    string? Message,
    DateTimeOffset? LastSyncedAt,
    int RouteCount,
    bool SupportsRefresh,
    bool IsSimulated);

/// <summary>Testable abstraction over <see cref="AddinRouteFeed"/> for <see cref="RouteSyncService"/>.</summary>
internal interface IRouteFeed : IAsyncDisposable
{
    /// <summary>Raised when state, error, capabilities, or snapshot change.</summary>
    event EventHandler? Changed;

    /// <summary>Display name of the feed.</summary>
    string DisplayName { get; }

    /// <summary>Current feed connection/sync state.</summary>
    AddinRouteFeedState State { get; }

    /// <summary>Latest transport or provider error, if any.</summary>
    string? Error { get; }

    /// <summary>Latest reported provider capabilities, if connected.</summary>
    AddinRouteCapabilities? Capabilities { get; }

    /// <summary>Latest immutable route snapshot.</summary>
    AddinRouteSnapshot Snapshot { get; }

    /// <summary>Starts the feed.</summary>
    void Start();

    /// <summary>Stops the feed.</summary>
    Task StopAsync();

    /// <summary>Requests an immediate refresh from the provider.</summary>
    Task<bool> RequestRefreshAsync(string? reason = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// Manages configured <c>routes.provider.v1</c> sources (local add-ins and remote HTTPS
/// endpoints), hydrates cached routes offline on startup, pushes synced read-only routes
/// into <see cref="RoutesService"/> without stealing active selection, persists local
/// check settings and map-pin state via <see cref="CheckSettingsStore"/>, and marks
/// routes stale when a source disconnects or errors.
/// </summary>
internal sealed class RouteSyncService : IDisposable
{
    private const string RemoteSecretPrefix = "route-remote.";

    private readonly RoutesService _routes;
    private readonly CheckSettingsStore _checkSettings;
    private readonly RouteSourceCache _cache;
    private readonly AddinHostManager _addins;
    private readonly ISecretStore? _secrets;
    private readonly Func<RouteSourcesSettings?> _loadSettings;
    private readonly Action<RouteSourcesSettings> _saveSettings;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly string _addinsDirectory;
    private readonly INotificationService? _notifications;
    private readonly FollowPassageService? _follow;
    private readonly Func<SavedRouteSource, IRouteFeed>? _feedFactory;
    private readonly ILoggerFactory? _loggerFactory;

    private readonly List<SavedRouteSource> _sources = [];
    private readonly Dictionary<string, RunningSource> _running = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RouteSourceStatus> _statuses = new(StringComparer.Ordinal);
    private bool _started;
    private bool _disposed;
    private bool _addinSyncPosted;
    private bool _syncingRoutes;

    /// <summary>Creates the route sync service.</summary>
    public RouteSyncService(
        RoutesService routes,
        CheckSettingsStore checkSettings,
        RouteSourceCache cache,
        AddinHostManager addins,
        ISecretStore? secrets,
        Func<RouteSourcesSettings?> loadSettings,
        Action<RouteSourcesSettings> saveSettings,
        TimeProvider time,
        Action<Action> post,
        string? addinsDirectory = null,
        INotificationService? notifications = null,
        FollowPassageService? follow = null,
        Func<SavedRouteSource, IRouteFeed>? feedFactory = null,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(checkSettings);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(addins);
        ArgumentNullException.ThrowIfNull(loadSettings);
        ArgumentNullException.ThrowIfNull(saveSettings);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(post);

        _routes = routes;
        _checkSettings = checkSettings;
        _cache = cache;
        _addins = addins;
        _secrets = secrets;
        _loadSettings = loadSettings;
        _saveSettings = saveSettings;
        _time = time;
        _post = post;
        _addinsDirectory = addinsDirectory ?? string.Empty;
        _notifications = notifications;
        _follow = follow;
        _feedFactory = feedFactory;
        _loggerFactory = loggerFactory;

        foreach (var saved in loadSettings()?.Sources ?? [])
            _sources.Add(CloneSource(saved));

        _addins.Changed += OnAddinsChanged;
        _routes.Routes.Changed += OnRoutesChanged;
    }

    /// <summary>Raised on the UI thread when configured sources or live sync statuses change.</summary>
    public event EventHandler? Changed;

    /// <summary>Configured route provider sources in display order.</summary>
    public IReadOnlyList<SavedRouteSource> Sources => [.. _sources.Select(CloneSource)];

    /// <summary>Configured add-ins directory shown in the Route sources dialog.</summary>
    public string AddinsDirectory => _addinsDirectory;

    /// <summary>Whether any enabled route source currently has an error or add-in review problem.</summary>
    public bool HasAnyProblem => _sources.Any(s =>
        s.Enabled
        && (GetStatus(s.Id).State == RouteSourceState.Error || AddinProblem(s) is not null));

    /// <summary>Loads cached routes as stale and starts syncing all enabled configured route sources.</summary>
    public void Start()
    {
        if (_disposed || _started)
            return;
        _started = true;

        _cache.Load();
        foreach (var source in _sources)
        {
            if (source.Enabled)
                HydrateCachedRoutes(source);
        }

        ReconcileAll();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Gets the current live sync status for <paramref name="sourceId"/>.</summary>
    public RouteSourceStatus GetStatus(string sourceId)
    {
        if (_statuses.TryGetValue(sourceId, out var status))
            return status;
        var source = _sources.FirstOrDefault(s => string.Equals(s.Id, sourceId, StringComparison.Ordinal));
        return source is not null
            ? BuildOfflineStatus(source, RouteSourceState.Disconnected, message: null)
            : new RouteSourceStatus(sourceId, RouteSourceState.Disconnected, null, null, 0, SupportsRefresh: false, IsSimulated: false);
    }

    /// <summary>Returns all discovered local add-ins that declare <c>routes.provider.v1</c>.</summary>
    public IReadOnlyList<DiscoveredAddin> GetAvailableAddins() =>
        [.. _addins.GetByCapability(AddinCapabilities.RouteProviderV1)
            .Where(static a => a.Manifest is not null)
            .OrderBy(static a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Rescans the add-ins directory and returns discovered <c>routes.provider.v1</c> add-ins.</summary>
    public IReadOnlyList<DiscoveredAddin> RefreshAddins()
    {
        _addins.Refresh();
        return GetAvailableAddins();
    }

    /// <summary>Finds the discovered add-in record for a local add-in route source, if present.</summary>
    public DiscoveredAddin? FindAddin(SavedRouteSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Kind == RouteProviderSourceKind.LocalAddin
            && !string.IsNullOrWhiteSpace(source.AddinId)
            && _addins.Get(source.AddinId) is { Manifest: not null } addin
            && addin.SupportsCapability(AddinCapabilities.RouteProviderV1)
                ? addin
                : null;
    }

    /// <summary>Returns a localized problem message when a local add-in source cannot currently run, or <see langword="null"/> when runnable.</summary>
    public string? AddinProblem(SavedRouteSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Kind != RouteProviderSourceKind.LocalAddin)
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

    /// <summary>Returns option fields and defaults for a discovered local route provider add-in.</summary>
    public IReadOnlyList<(SourceOptionField Field, string? Default)> OptionsForAddin(string addinId)
    {
        if (string.IsNullOrWhiteSpace(addinId)
            || _addins.Get(addinId) is not { Manifest: { } manifest } addin
            || !addin.SupportsCapability(AddinCapabilities.RouteProviderV1))
        {
            return [];
        }

        var defaults = AddinOptionSchemaMapper.ToDefaultOptions(manifest);
        return [.. AddinOptionSchemaMapper.ToSourceOptionFields(manifest).Select(f => (f, defaults.GetValueOrDefault(f.Name)))];
    }

    /// <summary>Validates a remote <c>routes.provider.v1</c> endpoint URL.</summary>
    public static bool TryValidateEndpointUrl(string? text, out Uri? uri, out string? error)
    {
        uri = null;
        error = null;
        var trimmed = text?.Trim() ?? string.Empty;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed)
            || parsed.Host.Length == 0
            || (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp))
        {
            error = Strings.RouteSources_Error_EndpointInvalid;
            return false;
        }

        if (!AddinChannelFactory.IsAllowedRemoteAddress(parsed))
        {
            error = Strings.RouteSources_Error_EndpointInvalid;
            return false;
        }

        if (parsed.UserInfo.Length > 0 || parsed.PathAndQuery != "/" || parsed.Fragment.Length > 0)
        {
            error = Strings.RouteSources_Error_EndpointPlain;
            return false;
        }

        uri = parsed;
        return true;
    }

    /// <summary>Adds a new configured route source, persists it, and starts syncing if enabled.</summary>
    public SavedRouteSource AddSource(SavedRouteSource source, IEnumerable<SourceOptionField>? optionFields = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var normalized = NormalizeSource(source, generateIdIfMissing: true);
        normalized = StoreSecrets(normalized, optionFields);

        _sources.Add(normalized);
        _statuses[normalized.Id] = BuildOfflineStatus(normalized, RouteSourceState.Disconnected, message: null);
        PersistSources();

        if (_started)
            ReconcileSource(normalized);

        Changed?.Invoke(this, EventArgs.Empty);
        return CloneSource(normalized);
    }

    /// <summary>Updates an existing route source configuration and reconciles its feed.</summary>
    public SavedRouteSource UpdateSource(SavedRouteSource source, IEnumerable<SourceOptionField>? optionFields = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var index = _sources.FindIndex(s => string.Equals(s.Id, source.Id, StringComparison.Ordinal));
        if (index < 0)
            throw new KeyNotFoundException($"Route source '{source.Id}' does not exist.");

        var previous = _sources[index];
        var normalized = NormalizeSource(source, generateIdIfMissing: false);
        normalized = StoreSecrets(normalized, optionFields);
        DeleteReplacedRemoteSecrets(previous, normalized);

        _sources[index] = normalized;
        PersistSources();

        var configChanged = !SourcesHaveSameConnection(previous, normalized);
        if (!normalized.Enabled)
        {
            StopFeed(normalized.Id, markStale: false);
            RemoveRoutesForSource(normalized.Id, announceCheckEnd: true);
            _statuses[normalized.Id] = BuildOfflineStatus(normalized, RouteSourceState.Disconnected, message: null);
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

    /// <summary>Enables or disables a configured route source; disabling removes its routes from the Routes panel.</summary>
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
            StopFeed(sourceId, markStale: false);
            RemoveRoutesForSource(sourceId, announceCheckEnd: true);
            _statuses[sourceId] = BuildOfflineStatus(updated, RouteSourceState.Disconnected, message: null);
        }
        else if (_started)
        {
            HydrateCachedRoutes(updated);
            ReconcileSource(updated);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Permanently removes a configured route source, stops its feed, deletes its cache and remote secrets, and removes its routes.</summary>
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
        _cache.Remove(sourceId);

        RemoveRoutesForSource(sourceId, announceCheckEnd: true);
        PersistSources();

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Requests an immediate sync ("Sync now" / "Retry") from an enabled route source.</summary>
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
    internal bool IsRunning(string sourceId) => _running.ContainsKey(sourceId);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _addins.Changed -= OnAddinsChanged;
        _routes.Routes.Changed -= OnRoutesChanged;
        foreach (var id in _running.Keys.ToArray())
            StopFeed(id, markStale: false);
    }

    private void HydrateCachedRoutes(SavedRouteSource source)
    {
        if (_cache.Get(source.Id) is not { Routes.Count: > 0 } cached)
            return;

        var providerName = !string.IsNullOrWhiteSpace(source.DisplayName) ? source.DisplayName : cached.ProviderName;
        var decoded = DecodeRoutes(source.Id, providerName, cached.Routes, cached.LastSyncedAt, isStale: true);
        if (decoded.Count == 0)
            return;

        ApplySyncedRoutes(source.Id, decoded);
    }

    private void OnRoutesChanged(object? sender, EventArgs e)
    {
        if (_disposed || _syncingRoutes)
            return;

        var saved = false;
        foreach (var route in _routes.Routes.Routes)
        {
            if (route.Source is not { Kind: RouteSourceKind.Provider } source)
                continue;

            saved |= _checkSettings.Set(source.CheckSettingsKey, route.LocalCheckSettings);
            saved |= _checkSettings.SetPinned(source.CheckSettingsKey, route.IsPinnedOnMap);
        }

        if (saved)
            _checkSettings.Save();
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

    private void ReconcileSource(SavedRouteSource source)
    {
        if (_disposed)
            return;

        if (!source.Enabled)
        {
            StopFeed(source.Id, markStale: false);
            _statuses[source.Id] = BuildOfflineStatus(source, RouteSourceState.Disconnected, message: null);
            return;
        }

        if (source.Kind == RouteProviderSourceKind.LocalAddin && _feedFactory is null)
        {
            if (AddinProblem(source) is { } problem)
            {
                StopFeed(source.Id, markStale: true);
                _statuses[source.Id] = BuildOfflineStatus(source, RouteSourceState.Error, problem);
                return;
            }
        }

        if (_running.ContainsKey(source.Id))
            return;

        IRouteFeed feed;
        try
        {
            feed = CreateFeed(source);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            MarkProviderStale(source.Id);
            _statuses[source.Id] = BuildOfflineStatus(source, RouteSourceState.Error, ex.Message);
            return;
        }

        var running = new RunningSource(source.Id, feed);
        running.Handler = (_, _) => _post(() => OnFeedChanged(running));
        feed.Changed += running.Handler;
        _running[source.Id] = running;
        _statuses[source.Id] = BuildOfflineStatus(source, RouteSourceState.Connecting, message: null);
        feed.Start();
    }

    private IRouteFeed CreateFeed(SavedRouteSource source)
    {
        if (_feedFactory is not null)
            return _feedFactory(CloneSource(source));

        var logger = _loggerFactory?.CreateLogger<AddinRouteFeed>();
        if (source.Kind == RouteProviderSourceKind.RemoteEndpoint)
        {
            if (!TryValidateEndpointUrl(source.EndpointUrl, out var uri, out var error) || uri is null)
                throw new InvalidOperationException(error ?? Strings.RouteSources_Error_EndpointInvalid);
            var config = ResolveRemoteConfig(source);
            return new AddinRouteFeedAdapter(AddinRouteFeed.ForEndpoint(uri, config, _time, logger: logger));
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

        return new AddinRouteFeedAdapter(AddinRouteFeed.ForAddin(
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
            case AddinRouteFeedState.Synced:
                {
                    var syncedAt = snap.LastSyncedAt ?? _time.GetUtcNow();
                    var decoded = DecodeRoutes(source.Id, providerName, snap.Routes, syncedAt, isStale: false);
                    ApplySyncedRoutes(source.Id, decoded);
                    _cache.Set(source.Id, providerName, syncedAt, snap.Routes);
                    _statuses[source.Id] = new RouteSourceStatus(
                        source.Id,
                        RouteSourceState.Synced,
                        snap.StatusMessage,
                        syncedAt,
                        decoded.Count,
                        SupportsRefresh: caps?.SupportsRefreshCommand ?? true,
                        IsSimulated: caps?.IsSimulated ?? false);
                    break;
                }
            case AddinRouteFeedState.Waiting:
                {
                    MarkProviderStale(source.Id);
                    _statuses[source.Id] = BuildOfflineStatus(
                        source,
                        RouteSourceState.Error,
                        feed.Error ?? snap.StatusMessage,
                        caps?.IsSimulated ?? false);
                    break;
                }
            case AddinRouteFeedState.Connecting:
                {
                    _statuses[source.Id] = BuildOfflineStatus(
                        source,
                        RouteSourceState.Connecting,
                        snap.StatusMessage,
                        caps?.IsSimulated ?? false);
                    break;
                }
            case AddinRouteFeedState.Syncing:
                {
                    _statuses[source.Id] = BuildOfflineStatus(
                        source,
                        RouteSourceState.Syncing,
                        snap.StatusMessage,
                        caps?.IsSimulated ?? false);
                    break;
                }
            default:
                {
                    MarkProviderStale(source.Id);
                    _statuses[source.Id] = BuildOfflineStatus(
                        source,
                        RouteSourceState.Disconnected,
                        snap.StatusMessage,
                        caps?.IsSimulated ?? false);
                    break;
                }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static List<Route> DecodeRoutes(
        string providerId,
        string providerName,
        IReadOnlyList<AddinContributedRoute> routes,
        DateTimeOffset? syncedAt,
        bool isStale)
    {
        var decoded = new List<Route>(routes.Count);
        foreach (var item in routes)
        {
            if (ProviderRouteDecoder.Decode(providerId, providerName, item, syncedAt, isStale) is { } route)
                decoded.Add(route);
        }

        return decoded;
    }

    private void ApplySyncedRoutes(string sourceId, IReadOnlyList<Route> incoming)
    {
        var activeBefore = _routes.Routes.ActiveRoute;
        var wasCheckingActive = _routes.IsCheckModeActive && activeBefore is not null;
        ProviderRouteSyncResult result;
        _syncingRoutes = true;
        try
        {
            result = _routes.Routes.SyncProviderRoutes(sourceId, incoming, RestoreLocalState);
        }
        finally
        {
            _syncingRoutes = false;
        }

        if (wasCheckingActive && activeBefore is not null && result.Removed.Contains(activeBefore))
            EndCheckForRemovedRoute(activeBefore);
    }

    private void RestoreLocalState(Route route)
    {
        if (route.Source is not { } source)
            return;
        if (_checkSettings.Get(source.CheckSettingsKey) is { } kept)
            route.ApplyLocalCheckSettings(kept);
        if (_checkSettings.IsPinned(source.CheckSettingsKey))
            route.SetPinnedOnMap(true);
    }

    private void RemoveRoutesForSource(string sourceId, bool announceCheckEnd)
    {
        var activeBefore = _routes.Routes.ActiveRoute;
        var wasCheckingActive = _routes.IsCheckModeActive && activeBefore is not null;
        IReadOnlyList<Route> removed;
        _syncingRoutes = true;
        try
        {
            removed = _routes.Routes.RemoveProviderRoutes(sourceId);
        }
        finally
        {
            _syncingRoutes = false;
        }

        if (announceCheckEnd && wasCheckingActive && activeBefore is not null && removed.Contains(activeBefore))
            EndCheckForRemovedRoute(activeBefore);
    }

    private void MarkProviderStale(string sourceId)
    {
        _syncingRoutes = true;
        try
        {
            _routes.Routes.MarkProviderRoutesStale(sourceId);
        }
        finally
        {
            _syncingRoutes = false;
        }
    }

    private void EndCheckForRemovedRoute(Route removedRoute)
    {
        _follow?.SetOn(false);
        _routes.IsCheckModeActive = false;
        if (_notifications is not null)
        {
            _notifications.Create(Strings.Toast_Info)
                .WithSeverity(NotificationSeverity.Info)
                .WithContent(string.Format(CultureInfo.CurrentCulture, Strings.Toast_ProviderCheckRouteEndedFormat, removedRoute.Name))
                .AutoDismiss(TimeSpan.FromSeconds(6))
                .Show();
        }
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
            MarkProviderStale(sourceId);
    }

    private RouteSourceStatus BuildOfflineStatus(
        SavedRouteSource source,
        RouteSourceState state,
        string? message,
        bool isSimulated = false)
    {
        var count = 0;
        DateTimeOffset? lastSynced = null;
        foreach (var route in _routes.Routes.Routes)
        {
            if (route.Source is { Kind: RouteSourceKind.Provider } rs
                && string.Equals(rs.ProviderId, source.Id, StringComparison.Ordinal))
            {
                count++;
                if (rs.LastSyncedAt is { } ts && (lastSynced is null || ts > lastSynced))
                    lastSynced = ts;
            }
        }

        if (lastSynced is null && _cache.Get(source.Id) is { LastSyncedAt: { } cachedTs })
            lastSynced = cachedTs;

        return new RouteSourceStatus(
            source.Id,
            state,
            message,
            lastSynced,
            count,
            SupportsRefresh: false,
            IsSimulated: isSimulated);
    }

    private Dictionary<string, string> ResolveLocalConfig(AddinManifestFile manifest, SavedRouteSource source) =>
        AddinSecretScope.ResolveConfig(
            manifest,
            source.Options,
            name => _secrets?.Read(name),
            Environment.GetEnvironmentVariable);

    private Dictionary<string, string> ResolveRemoteConfig(SavedRouteSource source)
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

    private SavedRouteSource StoreSecrets(SavedRouteSource source, IEnumerable<SourceOptionField>? optionFields)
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
                throw new SecretStoreException(Strings.RouteSources_Error_NoSecretStore);

            var secretName = source.Kind == RouteProviderSourceKind.LocalAddin && !string.IsNullOrWhiteSpace(source.AddinId)
                ? AddinSecretScope.SecretName(source.AddinId, key)
                : RemoteSecretName(source.Id, key);
            _secrets.Write(secretName, value);
            options[key] = SecretReference.For(secretName);
        }

        source.Options = options.Count > 0 ? options : null;
        source.SecretOptionKeys = secretKeys.Count > 0 ? [.. secretKeys.Order(StringComparer.Ordinal)] : null;
        return source;
    }

    private void DeleteReplacedRemoteSecrets(SavedRouteSource previous, SavedRouteSource? kept)
    {
        if (previous.Kind != RouteProviderSourceKind.RemoteEndpoint || previous.Options is null)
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

    private SavedRouteSource NormalizeSource(SavedRouteSource source, bool generateIdIfMissing)
    {
        var id = string.IsNullOrWhiteSpace(source.Id) && generateIdIfMissing
            ? "route-source:" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..8]
            : source.Id.Trim();
        var addinId = source.Kind == RouteProviderSourceKind.LocalAddin ? source.AddinId?.Trim() : null;
        var endpointUrl = source.Kind == RouteProviderSourceKind.RemoteEndpoint ? source.EndpointUrl?.Trim() : null;
        var displayName = source.DisplayName.Trim();
        if (displayName.Length == 0)
        {
            displayName = source.Kind == RouteProviderSourceKind.LocalAddin
                ? (_addins.Get(addinId ?? string.Empty)?.DisplayName ?? addinId ?? id)
                : (endpointUrl ?? id);
        }

        return new SavedRouteSource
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

    private void PersistSources() => _saveSettings(new RouteSourcesSettings
    {
        Sources = [.. _sources.Select(CloneSource)],
    });

    private static string RemoteSecretName(string sourceId, string optionName) => $"{RemoteSecretPrefix}{sourceId}.{optionName}";

    private static bool IsOwnRemoteSecret(SavedRouteSource source, string secretName) =>
        secretName.StartsWith($"{RemoteSecretPrefix}{source.Id}.", StringComparison.Ordinal);

    private static bool SourcesHaveSameConnection(SavedRouteSource a, SavedRouteSource b)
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

    private static SavedRouteSource CloneSource(SavedRouteSource source) => new()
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

    private sealed class RunningSource(string sourceId, IRouteFeed feed)
    {
        public string SourceId { get; } = sourceId;

        public IRouteFeed Feed { get; } = feed;

        public EventHandler? Handler { get; set; }
    }

    private sealed class AddinRouteFeedAdapter(AddinRouteFeed inner) : IRouteFeed
    {
        public event EventHandler? Changed
        {
            add => inner.Changed += value;
            remove => inner.Changed -= value;
        }

        public string DisplayName => inner.DisplayName;

        public AddinRouteFeedState State => inner.State;

        public string? Error => inner.Error;

        public AddinRouteCapabilities? Capabilities => inner.Capabilities;

        public AddinRouteSnapshot Snapshot => inner.Snapshot;

        public void Start() => inner.Start();

        public Task StopAsync() => inner.StopAsync();

        public Task<bool> RequestRefreshAsync(string? reason = null, CancellationToken cancellationToken = default) =>
            inner.RequestRefreshAsync(reason, cancellationToken);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
