using System.Threading.Channels;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Routes.V1;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Timing;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Addins.Routes;

/// <summary>
/// The curated routes of a <c>routes.provider.v1</c> service: an add-in in its
/// own process, or an endpoint on another computer. While started, it keeps the
/// add-in running, validates and merges full snapshots and incremental updates
/// into an immutable <see cref="Snapshot"/>, and sends on-demand refresh
/// requests.
/// </summary>
/// <remarks>
/// <para>
/// When the call fails or the add-in ends it, the feed retains its last
/// synchronised routes while reporting <see cref="AddinRouteFeedState.Waiting"/>,
/// and tries again after a wait that grows from
/// <see cref="AddinRouteFeedOptions.FirstRetryDelay"/> to
/// <see cref="AddinRouteFeedOptions.MaxRetryDelay"/>. Calling
/// <see cref="StopAsync"/> clears the snapshot back to
/// <see cref="AddinRouteSnapshot.Empty"/>.
/// </para>
/// <para>
/// <see cref="Changed"/> is raised on a background thread. Every member is
/// safe to call from any thread.
/// </para>
/// </remarks>
public sealed class AddinRouteFeed : IAsyncDisposable
{
    /// <summary>The longest route id or associated fleet id.</summary>
    public const int MaxIdLength = 128;

    /// <summary>The longest route, group, waypoint, author, or port name.</summary>
    public const int MaxNameLength = 200;

    /// <summary>The longest tag string.</summary>
    public const int MaxTagLength = 64;

    /// <summary>The longest description, leg note, or status message.</summary>
    public const int MaxTextLength = 2000;

    /// <summary>The longest metadata key.</summary>
    public const int MaxMetadataKeyLength = 128;

    /// <summary>The longest metadata value.</summary>
    public const int MaxMetadataValueLength = 1000;

    private static readonly long MinUnixMs = DateTimeOffset.MinValue.ToUnixTimeMilliseconds();
    private static readonly long MaxUnixMs = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();

    private readonly Func<Connection> _createConnection;
    private readonly TimeProvider _time;
    private readonly AddinRouteFeedOptions _options;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, AddinContributedRoute> _routes = new(StringComparer.Ordinal);
    private Channel<string>? _refreshes;
    private CancellationTokenSource? _stop;
    private Task? _run;
    private AddinRouteFeedState _state;
    private string? _error;
    private string? _statusMessage;
    private DateTimeOffset? _lastSyncedAt;
    private AddinRouteCapabilities? _capabilities;
    private AddinRouteSnapshot _snapshot = AddinRouteSnapshot.Empty;

    private AddinRouteFeed(
        Func<Connection> createConnection,
        string displayName,
        TimeProvider timeProvider,
        AddinRouteFeedOptions? options,
        ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _createConnection = createConnection;
        DisplayName = displayName;
        _time = timeProvider;
        _options = options ?? new AddinRouteFeedOptions();
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Raised on a background thread when <see cref="State"/>, <see cref="Error"/>, <see cref="Capabilities"/>, or <see cref="Snapshot"/> change.</summary>
    public event EventHandler? Changed;

    /// <summary>The name the feed's messages use: the add-in's id or the address.</summary>
    public string DisplayName { get; }

    /// <summary>What the feed is doing.</summary>
    public AddinRouteFeedState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <summary>Why it's <see cref="AddinRouteFeedState.Waiting"/>, or <see langword="null"/>.</summary>
    public string? Error
    {
        get
        {
            lock (_gate)
            {
                return _error;
            }
        }
    }

    /// <summary>The capabilities reported by the provider on its latest connection, or <see langword="null"/> before connecting.</summary>
    public AddinRouteCapabilities? Capabilities
    {
        get
        {
            lock (_gate)
            {
                return _capabilities;
            }
        }
    }

    /// <summary>The latest immutable snapshot of contributed routes and sync status.</summary>
    public AddinRouteSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                return _snapshot;
            }
        }
    }

    /// <summary>
    /// A local add-in. Its process is started when the feed starts, if the user
    /// has allowed it, and can be shared with its other capabilities.
    /// </summary>
    /// <param name="addins">The add-ins.</param>
    /// <param name="addinId">The add-in's id.</param>
    /// <param name="resolveConfig">Gives the options to send, from the add-in's manifest. Called at each connection.</param>
    /// <param name="timeProvider">The clock the waits run on.</param>
    /// <param name="options">The waits and limits; <see langword="null"/> for the defaults.</param>
    /// <param name="logger">Receives failures and refused payloads.</param>
    /// <returns>The feed, not started.</returns>
    public static AddinRouteFeed ForAddin(
        AddinHostManager addins,
        string addinId,
        Func<AddinManifestFile, IReadOnlyDictionary<string, string>> resolveConfig,
        TimeProvider timeProvider,
        AddinRouteFeedOptions? options = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(addins);
        ArgumentException.ThrowIfNullOrWhiteSpace(addinId);
        ArgumentNullException.ThrowIfNull(resolveConfig);
        return new AddinRouteFeed(() => new AddinConnection(addins, addinId, resolveConfig), addinId, timeProvider, options, logger);
    }

    /// <summary>A service at an address.</summary>
    /// <param name="address">An address that <see cref="AddinChannelFactory.IsAllowedRemoteAddress"/> accepts.</param>
    /// <param name="config">The options to send, with any secrets resolved.</param>
    /// <param name="timeProvider">The clock the waits run on.</param>
    /// <param name="options">The waits and limits; <see langword="null"/> for the defaults.</param>
    /// <param name="logger">Receives failures and refused payloads.</param>
    /// <returns>The feed, not started.</returns>
    public static AddinRouteFeed ForEndpoint(
        Uri address,
        IReadOnlyDictionary<string, string> config,
        TimeProvider timeProvider,
        AddinRouteFeedOptions? options = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(config);
        if (!AddinChannelFactory.IsAllowedRemoteAddress(address))
        {
            throw new ArgumentException("The address must use https, unless it's on this computer.", nameof(address));
        }

        return new AddinRouteFeed(
            () => new ChannelConnection(() => AddinChannelFactory.CreateRemoteChannel(address), config),
            address.ToString(),
            timeProvider,
            options,
            logger);
    }

    /// <summary>A feed over channels <paramref name="createChannel"/> makes, for tests.</summary>
    internal static AddinRouteFeed ForChannel(
        Func<GrpcChannel> createChannel,
        IReadOnlyDictionary<string, string> config,
        TimeProvider timeProvider,
        AddinRouteFeedOptions? options = null,
        ILogger? logger = null) =>
        new(() => new ChannelConnection(createChannel, config), "test", timeProvider, options, logger);

    /// <summary>Starts the feed: the add-in is started or connected to, and kept running until <see cref="StopAsync"/>.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_run is not null)
            {
                return;
            }

            _stop = new CancellationTokenSource();
            _state = AddinRouteFeedState.Connecting;
            _error = null;
            _statusMessage = null;
            RebuildSnapshotLocked();
            var token = _stop.Token;
            _run = Task.Run(() => RunAsync(token));
        }

        OnChanged();
    }

    /// <summary>Stops the feed, ends the call, releases the add-in, and resets the snapshot to empty.</summary>
    /// <returns>A task that completes when the feed has stopped.</returns>
    public async Task StopAsync()
    {
        Task? run;
        CancellationTokenSource? stop;
        lock (_gate)
        {
            (run, stop) = (_run, _stop);
            _run = null;
            _stop = null;
        }

        if (run is null || stop is null)
        {
            return;
        }

        await stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await run.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }

        stop.Dispose();
        lock (_gate)
        {
            _routes.Clear();
            _refreshes = null;
            _state = AddinRouteFeedState.Stopped;
            _error = null;
            _statusMessage = null;
            _lastSyncedAt = null;
            _capabilities = null;
            _snapshot = AddinRouteSnapshot.Empty;
        }

        OnChanged();
    }

    /// <summary>Sends an on-demand refresh request to the connected route provider.</summary>
    /// <param name="reason">Optional reason for the refresh (for example <c>"user"</c>).</param>
    /// <param name="cancellationToken">Cancels waiting to enqueue the request.</param>
    /// <returns>
    /// <see langword="true"/> if the request was queued on an active stream;
    /// <see langword="false"/> if the feed is stopped or disconnected.
    /// </returns>
    public async Task<bool> RequestRefreshAsync(string? reason = null, CancellationToken cancellationToken = default)
    {
        Channel<string>? refreshes;
        lock (_gate)
        {
            refreshes = _refreshes;
        }

        if (refreshes is null)
        {
            return false;
        }

        try
        {
            await refreshes.Writer.WriteAsync(reason ?? string.Empty, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (ChannelClosedException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => new(StopAsync());

    internal static (AddinContributedRoute? Route, string? Problem) DecodeRoute(
        ContributedRouteProto proto,
        AddinRouteFeedOptions options)
    {
        if (proto is null)
        {
            return (null, "route is null");
        }

        var routeId = proto.RouteId?.Trim();
        if (string.IsNullOrEmpty(routeId) || routeId.Length > MaxIdLength)
        {
            return (null, $"route_id length must be between 1 and {MaxIdLength}");
        }

        var name = proto.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
        {
            return (null, $"route '{routeId}' name length must be between 1 and {MaxNameLength}");
        }

        if (proto.HasEdition && proto.Edition < 0)
        {
            return (null, $"route '{routeId}' edition '{proto.Edition}' must be non-negative");
        }

        var hasRtz = proto.HasRtzXml && !string.IsNullOrWhiteSpace(proto.RtzXml);
        var hasS421 = proto.HasS421Payload && proto.S421Payload.Length > 0;
        var hasWaypoints = proto.Waypoints.Count > 0;

        if (!hasWaypoints && !hasRtz && !hasS421)
        {
            return (null, $"route '{routeId}' has no waypoints, RTZ XML, or S-421 payload");
        }

        if (hasWaypoints && proto.Waypoints.Count < 2)
        {
            return (null, $"route '{routeId}' has fewer than 2 waypoints");
        }

        if (proto.Waypoints.Count > options.MaxWaypointsPerRoute)
        {
            return (null, $"route '{routeId}' exceeds the maximum of {options.MaxWaypointsPerRoute} waypoints");
        }

        if (proto.Legs.Count > 0 && proto.Legs.Count != proto.Waypoints.Count - 1)
        {
            return (null, $"route '{routeId}' has {proto.Legs.Count} legs for {proto.Waypoints.Count} waypoints");
        }

        if (hasRtz && proto.RtzXml.Length > options.MaxRtzXmlLength)
        {
            return (null, $"route '{routeId}' RTZ XML exceeds {options.MaxRtzXmlLength} characters");
        }

        if (hasS421 && proto.S421Payload.Length > options.MaxS421PayloadBytes)
        {
            return (null, $"route '{routeId}' S-421 payload exceeds {options.MaxS421PayloadBytes} bytes");
        }

        if (!TryDecodeDefaults(proto.Defaults, out var defaults, out var defaultsProblem))
        {
            return (null, $"route '{routeId}' defaults: {defaultsProblem}");
        }

        List<AddinRouteWaypoint>? waypoints = null;
        if (hasWaypoints)
        {
            waypoints = new List<AddinRouteWaypoint>(proto.Waypoints.Count);
            for (var i = 0; i < proto.Waypoints.Count; i++)
            {
                var wp = proto.Waypoints[i];
                if (!double.IsFinite(wp.Latitude) || wp.Latitude is < -90 or > 90
                    || !double.IsFinite(wp.Longitude) || wp.Longitude is < -180 or > 180)
                {
                    return (null, $"route '{routeId}' waypoint {i} has out-of-range position ({wp.Latitude}, {wp.Longitude})");
                }

                if (wp.HasTurnRadiusNm && (!double.IsFinite(wp.TurnRadiusNm) || wp.TurnRadiusNm < 0))
                {
                    return (null, $"route '{routeId}' waypoint {i} turn_radius_nm '{wp.TurnRadiusNm}' must be finite and non-negative");
                }

                waypoints.Add(new AddinRouteWaypoint(
                    new GeoPosition(wp.Latitude, wp.Longitude),
                    wp.HasNumber ? wp.Number : null,
                    ClampOptional(wp.Name, MaxNameLength),
                    wp.HasFixed ? wp.Fixed : null,
                    wp.HasTurnRadiusNm ? wp.TurnRadiusNm : null));
            }
        }

        List<AddinRouteLeg>? legs = null;
        if (proto.Legs.Count > 0)
        {
            legs = new List<AddinRouteLeg>(proto.Legs.Count);
            for (var i = 0; i < proto.Legs.Count; i++)
            {
                if (!TryDecodeLeg(proto.Legs[i], out var leg, out var legProblem))
                {
                    return (null, $"route '{routeId}' leg {i}: {legProblem}");
                }

                legs.Add(leg!);
            }
        }

        var tags = DecodeStringList(proto.Tags, options.MaxTagsPerRoute, MaxTagLength);
        var fleetIds = DecodeStringList(proto.FleetIds, options.MaxFleetIdsPerRoute, MaxIdLength);
        var metadata = DecodeMetadata(proto.Metadata, options.MaxMetadataEntries);

        var category = proto.Category switch
        {
            RouteCategoryProto.RouteCategoryStandard => AddinRouteCategory.Standard,
            RouteCategoryProto.RouteCategoryContingency => AddinRouteCategory.Contingency,
            RouteCategoryProto.RouteCategoryCorridor => AddinRouteCategory.Corridor,
            RouteCategoryProto.RouteCategoryRecommended => AddinRouteCategory.Recommended,
            _ => AddinRouteCategory.Unspecified,
        };

        var route = new AddinContributedRoute(
            routeId,
            name,
            edition: proto.HasEdition ? proto.Edition : null,
            group: ClampOptional(proto.Group, MaxNameLength),
            category: category,
            tags: tags,
            fleetIds: fleetIds,
            isBidirectional: proto.IsBidirectional,
            author: ClampOptional(proto.Author, MaxNameLength),
            description: ClampOptional(proto.Description, MaxTextLength),
            departurePortId: ClampOptional(proto.DeparturePortId, MaxNameLength),
            arrivalPortId: ClampOptional(proto.ArrivalPortId, MaxNameLength),
            validityStart: DecodeTimestamp(proto.HasValidityStartUnixMs, proto.ValidityStartUnixMs),
            validityEnd: DecodeTimestamp(proto.HasValidityEndUnixMs, proto.ValidityEndUnixMs),
            updatedAt: DecodeTimestamp(proto.HasUpdatedAtUnixMs, proto.UpdatedAtUnixMs),
            metadata: metadata,
            defaults: defaults,
            waypoints: waypoints,
            legs: legs,
            rtzXml: hasRtz ? proto.RtzXml : null,
            s421Payload: hasS421 ? proto.S421Payload.Memory : ReadOnlyMemory<byte>.Empty);

        return (route, null);
    }

    private static bool TryDecodeDefaults(
        RoutePassageDefaultsProto? proto,
        out AddinRoutePassageDefaults? result,
        out string? problem)
    {
        result = null;
        problem = null;
        if (proto is null)
        {
            return true;
        }

        if (!TryDecodePositive(proto.HasPlannedSpeedKn, proto.PlannedSpeedKn, "planned_speed_kn", out var speed, out problem)
            || !TryDecodeNonNegative(proto.HasPortXtdM, proto.PortXtdM, "port_xtd_m", out var portXtd, out problem)
            || !TryDecodeNonNegative(proto.HasStarboardXtdM, proto.StarboardXtdM, "starboard_xtd_m", out var stbdXtd, out problem)
            || !TryDecodeNonNegative(proto.HasDraftM, proto.DraftM, "draft_m", out var draft, out problem)
            || !TryDecodeNonNegative(proto.HasSquatM, proto.SquatM, "squat_m", out var squat, out problem)
            || !TryDecodeNonNegative(proto.HasRequiredUkcM, proto.RequiredUkcM, "required_ukc_m", out var ukc, out problem)
            || !TryDecodeNonNegative(proto.HasAirDraftM, proto.AirDraftM, "air_draft_m", out var airDraft, out problem)
            || !TryDecodeNonNegative(proto.HasRequiredAirGapM, proto.RequiredAirGapM, "required_air_gap_m", out var airGap, out problem))
        {
            return false;
        }

        result = new AddinRoutePassageDefaults(speed, portXtd, stbdXtd, draft, squat, ukc, airDraft, airGap);
        return true;
    }

    private static bool TryDecodeLeg(
        RouteLegProto proto,
        out AddinRouteLeg? result,
        out string? problem)
    {
        result = null;
        problem = null;
        if (proto is null)
        {
            problem = "leg is null";
            return false;
        }

        if (!TryDecodePositive(proto.HasPlannedSpeedKn, proto.PlannedSpeedKn, "planned_speed_kn", out var speed, out problem)
            || !TryDecodeNonNegative(proto.HasPortXtdM, proto.PortXtdM, "port_xtd_m", out var portXtd, out problem)
            || !TryDecodeNonNegative(proto.HasStarboardXtdM, proto.StarboardXtdM, "starboard_xtd_m", out var stbdXtd, out problem)
            || !TryDecodeNonNegative(proto.HasPortChannelLimitM, proto.PortChannelLimitM, "port_channel_limit_m", out var portCl, out problem)
            || !TryDecodeNonNegative(proto.HasStarboardChannelLimitM, proto.StarboardChannelLimitM, "starboard_channel_limit_m", out var stbdCl, out problem)
            || !TryDecodeNonNegative(proto.HasSafetyContourM, proto.SafetyContourM, "safety_contour_m", out var contour, out problem)
            || !TryDecodeNonNegative(proto.HasSafetyDepthM, proto.SafetyDepthM, "safety_depth_m", out var depth, out problem)
            || !TryDecodeNonNegative(proto.HasSogMinKn, proto.SogMinKn, "sog_min_kn", out var sogMin, out problem)
            || !TryDecodePositive(proto.HasSogMaxKn, proto.SogMaxKn, "sog_max_kn", out var sogMax, out problem)
            || !TryDecodeNonNegative(proto.HasDraftM, proto.DraftM, "draft_m", out var draft, out problem)
            || !TryDecodeNonNegative(proto.HasStaticUkcM, proto.StaticUkcM, "static_ukc_m", out var staticUkc, out problem)
            || !TryDecodeNonNegative(proto.HasDynamicUkcM, proto.DynamicUkcM, "dynamic_ukc_m", out var dynamicUkc, out problem)
            || !TryDecodeNonNegative(proto.HasSafetyMarginM, proto.SafetyMarginM, "safety_margin_m", out var margin, out problem))
        {
            return false;
        }

        var geometry = proto.Geometry switch
        {
            RouteLegGeometryProto.RouteLegGeometryLoxodrome => AddinRouteLegGeometry.Loxodrome,
            RouteLegGeometryProto.RouteLegGeometryGeodesic => AddinRouteLegGeometry.Geodesic,
            _ => AddinRouteLegGeometry.Unspecified,
        };

        result = new AddinRouteLeg(
            geometry,
            speed,
            portXtd,
            stbdXtd,
            portCl,
            stbdCl,
            contour,
            depth,
            sogMin,
            sogMax,
            draft,
            staticUkc,
            dynamicUkc,
            margin,
            ClampOptional(proto.Note, MaxTextLength));
        return true;
    }

    private static bool TryDecodePositive(bool hasValue, double value, string name, out double? result, out string? problem)
    {
        result = null;
        problem = null;
        if (!hasValue)
        {
            return true;
        }

        if (!double.IsFinite(value) || value <= 0)
        {
            problem = $"{name} '{value}' must be finite and positive";
            return false;
        }

        result = value;
        return true;
    }

    private static bool TryDecodeNonNegative(bool hasValue, double value, string name, out double? result, out string? problem)
    {
        result = null;
        problem = null;
        if (!hasValue)
        {
            return true;
        }

        if (!double.IsFinite(value) || value < 0)
        {
            problem = $"{name} '{value}' must be finite and non-negative";
            return false;
        }

        result = value;
        return true;
    }

    private static DateTimeOffset? DecodeTimestamp(bool hasValue, long unixMs) =>
        hasValue && unixMs >= MinUnixMs && unixMs <= MaxUnixMs
            ? DateTimeOffset.FromUnixTimeMilliseconds(unixMs)
            : null;

    private static List<string>? DecodeStringList(IReadOnlyList<string> source, int maxCount, int maxLength)
    {
        if (source.Count == 0)
        {
            return null;
        }

        var result = new List<string>(Math.Min(source.Count, maxCount));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in source)
        {
            if (result.Count >= maxCount)
            {
                break;
            }

            if (ClampOptional(raw, maxLength) is { } cleaned && seen.Add(cleaned))
            {
                result.Add(cleaned);
            }
        }

        return result.Count > 0 ? result : null;
    }

    private static Dictionary<string, string>? DecodeMetadata(IDictionary<string, string> source, int maxEntries)
    {
        if (source.Count == 0)
        {
            return null;
        }

        var result = new Dictionary<string, string>(Math.Min(source.Count, maxEntries), StringComparer.Ordinal);
        foreach (var (k, v) in source)
        {
            if (result.Count >= maxEntries)
            {
                break;
            }

            var key = ClampOptional(k, MaxMetadataKeyLength);
            if (key is null)
            {
                continue;
            }

            result[key] = Clamp(v ?? string.Empty, MaxMetadataValueLength);
        }

        return result.Count > 0 ? result : null;
    }

    private static string? ClampOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static string Clamp(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private static string ErrorText(Exception exception) => exception is RpcException rpc
        ? rpc.StatusCode == StatusCode.Unimplemented ? $"It doesn't offer {AddinCapabilities.RouteProviderV1}."
            : rpc.Status.DebugException is { } inner && rpc.StatusCode == StatusCode.Unavailable ? inner.GetBaseException().Message
            : rpc.Status.Detail is { Length: > 0 } detail ? detail : rpc.Message
        : exception.Message;

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var connection = _createConnection();
        var delay = _options.FirstRetryDelay;
        while (!cancellationToken.IsCancellationRequested)
        {
            string? failure;
            try
            {
                await ReadAsync(connection, cancellationToken).ConfigureAwait(false);
                failure = "The add-in ended the call.";
                delay = _options.FirstRetryDelay;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled && cancellationToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // Any failure is reported and retried.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failure = ErrorText(ex);
                _logger.LogWarning(ex, "Route feed from {Feed} failed: {Error}", DisplayName, failure);
                await connection.ResetAsync().ConfigureAwait(false);
            }

            lock (_gate)
            {
                _refreshes?.Writer.TryComplete();
                _refreshes = null;
                _state = AddinRouteFeedState.Waiting;
                _error = failure;
                _statusMessage = failure;
                RebuildSnapshotLocked();
            }

            OnChanged();
            try
            {
                await Task.Delay(delay, _time.GetRealTime(), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, _options.MaxRetryDelay.Ticks));
            lock (_gate)
            {
                _state = AddinRouteFeedState.Connecting;
                _statusMessage = null;
                RebuildSnapshotLocked();
            }

            OnChanged();
        }
    }

    private async Task ReadAsync(Connection connection, CancellationToken cancellationToken)
    {
        var (channel, config) = await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var client = new RouteProvider.RouteProviderClient(channel);

        using var capsTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        capsTimeout.CancelAfter(_options.CapabilitiesTimeout);
        var protoCapabilities = await client.GetCapabilitiesAsync(
            new GetRouteCapabilitiesRequest(),
            cancellationToken: capsTimeout.Token).ConfigureAwait(false);

        var capabilities = new AddinRouteCapabilities(
            protoCapabilities.ProviderName.Trim(),
            protoCapabilities.IsSimulated,
            protoCapabilities.SupportsRefreshCommand,
            protoCapabilities.RecommendedSyncIntervalSeconds > 0
                ? TimeSpan.FromSeconds(protoCapabilities.RecommendedSyncIntervalSeconds)
                : null);

        lock (_gate)
        {
            _capabilities = capabilities;
        }

        using var call = client.Stream(cancellationToken: cancellationToken);
        var subscribe = new RouteSubscribeRequest();
        foreach (var (name, value) in config)
        {
            subscribe.Config[name] = value;
        }

        await call.RequestStream.WriteAsync(new RouteClientCommand { Subscribe = subscribe }, cancellationToken).ConfigureAwait(false);

        var refreshes = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
        lock (_gate)
        {
            _refreshes = refreshes;
        }

        using var stopWriting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var writer = WriteRefreshesAsync(call.RequestStream, refreshes.Reader, stopWriting.Token);
        try
        {
            while (await call.ResponseStream.MoveNext(cancellationToken).ConfigureAwait(false))
            {
                Apply(call.ResponseStream.Current);
            }
        }
        finally
        {
            refreshes.Writer.TryComplete();
            await stopWriting.CancelAsync().ConfigureAwait(false);
            try
            {
                await writer.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or RpcException or InvalidOperationException)
            {
                // The call is over.
            }
        }
    }

    private static async Task WriteRefreshesAsync(
        IClientStreamWriter<RouteClientCommand> stream,
        ChannelReader<string> refreshes,
        CancellationToken cancellationToken)
    {
        await foreach (var reason in refreshes.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            await stream.WriteAsync(
                new RouteClientCommand { Refresh = new RouteRefreshRequest { Reason = reason } },
                cancellationToken).ConfigureAwait(false);
        }
    }

    private void Apply(RouteServerEvent message)
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            var hasData = message.IsFullSnapshot
                || message.Routes.Count > 0
                || message.RemovedRouteIds.Count > 0;

            if (message.IsFullSnapshot)
            {
                _routes.Clear();
            }
            else
            {
                foreach (var removedId in message.RemovedRouteIds)
                {
                    _routes.Remove(removedId);
                }
            }

            foreach (var routeProto in message.Routes)
            {
                var (route, problem) = DecodeRoute(routeProto, _options);
                if (route is null)
                {
                    _logger.LogWarning("{Feed} sent a route that was refused: {Problem}.", DisplayName, problem);
                    continue;
                }

                if (!_routes.ContainsKey(route.RouteId) && _routes.Count >= _options.MaxRoutes)
                {
                    _logger.LogWarning("{Feed} sent more than {Max} routes; '{Id}' was refused.", DisplayName, _options.MaxRoutes, route.RouteId);
                    continue;
                }

                _routes[route.RouteId] = route;
            }

            if (message.Status is { } status)
            {
                if (status.HasLastSyncedUnixMs && status.LastSyncedUnixMs > 0 && status.LastSyncedUnixMs <= MaxUnixMs)
                {
                    _lastSyncedAt = DateTimeOffset.FromUnixTimeMilliseconds(status.LastSyncedUnixMs);
                }

                switch (status.State)
                {
                    case RouteStreamState.Connecting:
                        _state = AddinRouteFeedState.Connecting;
                        _error = null;
                        _statusMessage = ClampOptional(status.Message, MaxTextLength);
                        break;
                    case RouteStreamState.Syncing:
                        _state = AddinRouteFeedState.Syncing;
                        _error = null;
                        _statusMessage = ClampOptional(status.Message, MaxTextLength);
                        break;
                    case RouteStreamState.Synced:
                        _state = AddinRouteFeedState.Synced;
                        _error = null;
                        _statusMessage = ClampOptional(status.Message, MaxTextLength);
                        if (!status.HasLastSyncedUnixMs)
                        {
                            _lastSyncedAt = now;
                        }

                        break;
                    case RouteStreamState.Error:
                        _state = AddinRouteFeedState.Waiting;
                        _error = status.Message is { Length: > 0 } text ? Clamp(text, MaxTextLength) : "The add-in reported an error.";
                        _statusMessage = _error;
                        break;
                }
            }
            else if (hasData)
            {
                if (_state is AddinRouteFeedState.Connecting or AddinRouteFeedState.Syncing)
                {
                    _state = AddinRouteFeedState.Synced;
                }

                _lastSyncedAt = now;
            }

            RebuildSnapshotLocked();
        }

        OnChanged();
    }

    private void RebuildSnapshotLocked()
    {
        _snapshot = new AddinRouteSnapshot(
            [.. _routes.Values],
            _state,
            _statusMessage,
            _lastSyncedAt);
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private abstract class Connection : IAsyncDisposable
    {
        public abstract Task<(GrpcChannel Channel, IReadOnlyDictionary<string, string> Config)> OpenAsync(CancellationToken cancellationToken);

        public virtual ValueTask ResetAsync() => ValueTask.CompletedTask;

        public abstract ValueTask DisposeAsync();
    }

    private sealed class ChannelConnection(Func<GrpcChannel> createChannel, IReadOnlyDictionary<string, string> config) : Connection
    {
        private GrpcChannel? _channel;

        public override Task<(GrpcChannel Channel, IReadOnlyDictionary<string, string> Config)> OpenAsync(CancellationToken cancellationToken) =>
            Task.FromResult((_channel ??= createChannel(), config));

        public override ValueTask DisposeAsync()
        {
            _channel?.Dispose();
            _channel = null;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class AddinConnection(
        AddinHostManager addins,
        string addinId,
        Func<AddinManifestFile, IReadOnlyDictionary<string, string>> resolveConfig) : Connection
    {
        private IAddinLease? _lease;

        public override async Task<(GrpcChannel Channel, IReadOnlyDictionary<string, string> Config)> OpenAsync(CancellationToken cancellationToken)
        {
            if (_lease is { Host.Status: { State: OutOfProcAddinState.Restarting or OutOfProcAddinState.Starting } status })
            {
                throw new InvalidOperationException(status.Error ?? "The add-in is being started again.");
            }

            if (_lease is not { Host: { IsRunning: true, Channel: not null } })
            {
                await DisposeAsync().ConfigureAwait(false);
                _lease = await addins.AcquireAsync(addinId, AddinCapabilities.RouteProviderV1, cancellationToken).ConfigureAwait(false);
            }

            return (_lease.Host.Channel ?? _lease.Channel, resolveConfig(_lease.ManifestFile));
        }

        public override async ValueTask DisposeAsync()
        {
            if (_lease is { } lease)
            {
                _lease = null;
                await lease.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
