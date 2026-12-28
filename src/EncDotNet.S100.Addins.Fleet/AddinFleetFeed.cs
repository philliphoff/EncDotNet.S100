using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading.Channels;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Fleet.V1;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Timing;
using EncDotNet.S100.Tracking.Fleet;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Addins.Fleet;

/// <summary>
/// The fleets and voyage assignments of a <c>fleet.provider.v1</c> service:
/// an add-in in its own process, or an endpoint on another computer. While
/// started, it keeps the add-in running, validates and merges full snapshots
/// and incremental updates into an immutable <see cref="Snapshot"/>, and sends
/// on-demand refresh requests.
/// </summary>
/// <remarks>
/// <para>
/// When the call fails or the add-in ends it, the feed retains its last
/// synchronised fleet definitions while reporting
/// <see cref="AddinFleetFeedState.Waiting"/>, and tries again after a wait
/// that grows from <see cref="AddinFleetFeedOptions.FirstRetryDelay"/> to
/// <see cref="AddinFleetFeedOptions.MaxRetryDelay"/>. Calling
/// <see cref="StopAsync"/> clears the snapshot back to
/// <see cref="AddinFleetSnapshot.Empty"/>.
/// </para>
/// <para>
/// Fleet definitions, vessel profiles, and voyage assignments that violate
/// schema or payload limits are refused or clamped and logged.
/// </para>
/// <para>
/// <see cref="Changed"/> is raised on a background thread. Every member is
/// safe to call from any thread.
/// </para>
/// </remarks>
public sealed class AddinFleetFeed : IAsyncDisposable
{
    /// <summary>The longest fleet id or route id.</summary>
    public const int MaxIdLength = 128;

    /// <summary>The longest fleet, vessel, route, or waypoint name.</summary>
    public const int MaxNameLength = 200;

    /// <summary>The longest fleet short label.</summary>
    public const int MaxShortLabelLength = 32;

    /// <summary>The longest fleet colour key.</summary>
    public const int MaxColourKeyLength = 64;

    /// <summary>The longest vessel radio call sign.</summary>
    public const int MaxCallSignLength = 32;

    /// <summary>The longest vessel notes string.</summary>
    public const int MaxNotesLength = 2000;

    /// <summary>The longest metadata key.</summary>
    public const int MaxMetadataKeyLength = 128;

    /// <summary>The longest metadata value.</summary>
    public const int MaxMetadataValueLength = 1000;

    private static readonly long MaxUnixMs = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();

    private readonly Func<Connection> _createConnection;
    private readonly TimeProvider _time;
    private readonly AddinFleetFeedOptions _options;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, FleetDefinition> _fleets = new(StringComparer.Ordinal);
    private readonly Dictionary<VesselKey, AddinFleetVoyage> _voyages = [];
    private Channel<string>? _refreshes;
    private CancellationTokenSource? _stop;
    private Task? _run;
    private AddinFleetFeedState _state;
    private string? _error;
    private string? _statusMessage;
    private DateTimeOffset? _lastSyncedAt;
    private AddinFleetCapabilities? _capabilities;
    private AddinFleetSnapshot _snapshot = AddinFleetSnapshot.Empty;

    private AddinFleetFeed(
        Func<Connection> createConnection,
        string displayName,
        TimeProvider timeProvider,
        AddinFleetFeedOptions? options,
        ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _createConnection = createConnection;
        DisplayName = displayName;
        _time = timeProvider;
        _options = options ?? new AddinFleetFeedOptions();
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Raised on a background thread when <see cref="State"/>, <see cref="Error"/>, <see cref="Capabilities"/>, or <see cref="Snapshot"/> change.</summary>
    public event EventHandler? Changed;

    /// <summary>The name the feed's messages use: the add-in's id or the address.</summary>
    public string DisplayName { get; }

    /// <summary>What the feed is doing.</summary>
    public AddinFleetFeedState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <summary>Why it's <see cref="AddinFleetFeedState.Waiting"/>, or <see langword="null"/>.</summary>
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
    public AddinFleetCapabilities? Capabilities
    {
        get
        {
            lock (_gate)
            {
                return _capabilities;
            }
        }
    }

    /// <summary>The latest immutable snapshot of fleets, voyages, and sync status.</summary>
    public AddinFleetSnapshot Snapshot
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
    public static AddinFleetFeed ForAddin(
        AddinHostManager addins,
        string addinId,
        Func<AddinManifestFile, IReadOnlyDictionary<string, string>> resolveConfig,
        TimeProvider timeProvider,
        AddinFleetFeedOptions? options = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(addins);
        ArgumentException.ThrowIfNullOrWhiteSpace(addinId);
        ArgumentNullException.ThrowIfNull(resolveConfig);
        return new AddinFleetFeed(() => new AddinConnection(addins, addinId, resolveConfig), addinId, timeProvider, options, logger);
    }

    /// <summary>A service at an address.</summary>
    /// <param name="address">An address that <see cref="AddinChannelFactory.IsAllowedRemoteAddress"/> accepts.</param>
    /// <param name="config">The options to send, with any secrets resolved.</param>
    /// <param name="timeProvider">The clock the waits run on.</param>
    /// <param name="options">The waits and limits; <see langword="null"/> for the defaults.</param>
    /// <param name="logger">Receives failures and refused payloads.</param>
    /// <returns>The feed, not started.</returns>
    public static AddinFleetFeed ForEndpoint(
        Uri address,
        IReadOnlyDictionary<string, string> config,
        TimeProvider timeProvider,
        AddinFleetFeedOptions? options = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(config);
        if (!AddinChannelFactory.IsAllowedRemoteAddress(address))
        {
            throw new ArgumentException("The address must use https, unless it's on this computer.", nameof(address));
        }

        return new AddinFleetFeed(
            () => new ChannelConnection(() => AddinChannelFactory.CreateRemoteChannel(address), config),
            address.ToString(),
            timeProvider,
            options,
            logger);
    }

    /// <summary>A feed over channels <paramref name="createChannel"/> makes, for tests.</summary>
    internal static AddinFleetFeed ForChannel(
        Func<GrpcChannel> createChannel,
        IReadOnlyDictionary<string, string> config,
        TimeProvider timeProvider,
        AddinFleetFeedOptions? options = null,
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
            _state = AddinFleetFeedState.Connecting;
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
            _fleets.Clear();
            _voyages.Clear();
            _refreshes = null;
            _state = AddinFleetFeedState.Stopped;
            _error = null;
            _statusMessage = null;
            _lastSyncedAt = null;
            _capabilities = null;
            _snapshot = AddinFleetSnapshot.Empty;
        }

        OnChanged();
    }

    /// <summary>
    /// Sends an on-demand refresh request to the connected fleet provider.
    /// </summary>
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

    /// <summary>Decodes and validates a fleet definition, or returns the reason it was refused.</summary>
    internal static (FleetDefinition? Fleet, string? Problem) DecodeFleet(
        FleetDefinitionProto proto,
        AddinFleetFeedOptions options,
        ILogger? logger = null,
        string? displayName = null)
    {
        ArgumentNullException.ThrowIfNull(proto);
        ArgumentNullException.ThrowIfNull(options);

        var id = proto.Id.Trim();
        if (id.Length is 0 or > MaxIdLength)
        {
            return (null, $"its id is empty or longer than {MaxIdLength} characters");
        }

        var name = proto.Name.Trim();
        if (name.Length is 0 or > MaxNameLength)
        {
            return (null, $"its name is empty or longer than {MaxNameLength} characters");
        }

        var shortLabel = ClampOptional(proto.ShortLabel, MaxShortLabelLength);
        var colourKey = ClampOptional(proto.ColourKey, MaxColourKeyLength);

        var maxVessels = Math.Max(0, options.MaxVesselsPerFleet);
        var vesselCount = Math.Min(proto.Vessels.Count, maxVessels);
        if (proto.Vessels.Count > maxVessels)
        {
            logger?.LogWarning(
                "{Feed} fleet '{FleetId}' supplied {Count} vessels; clamping to {Max}.",
                displayName ?? "fleet",
                id,
                proto.Vessels.Count,
                maxVessels);
        }

        var vessels = new List<VesselProfile>(vesselCount);
        var seenKeys = new HashSet<VesselKey>();
        for (var i = 0; i < vesselCount; i++)
        {
            var (vessel, problem) = DecodeVessel(proto.Vessels[i], options);
            if (vessel is null)
            {
                logger?.LogWarning(
                    "{Feed} fleet '{FleetId}' vessel at index {Index} was refused: {Problem}.",
                    displayName ?? "fleet",
                    id,
                    i,
                    problem);
                continue;
            }

            if (!seenKeys.Add(vessel.Key))
            {
                logger?.LogWarning(
                    "{Feed} fleet '{FleetId}' contained duplicate vessel key '{Key}'; keeping the first entry.",
                    displayName ?? "fleet",
                    id,
                    vessel.Key);
                continue;
            }

            vessels.Add(vessel);
        }

        return (new FleetDefinition
        {
            Id = id,
            Name = name,
            ShortLabel = shortLabel,
            ColourKey = colourKey,
            IsReadOnly = true,
            Vessels = vessels,
        }, null);
    }

    /// <summary>Decodes and validates a voyage assignment, or returns the reason it was refused.</summary>
    internal static (AddinFleetVoyage? Voyage, string? Problem) DecodeVoyage(
        FleetVoyageAssignmentProto proto,
        AddinFleetFeedOptions options)
    {
        ArgumentNullException.ThrowIfNull(proto);
        ArgumentNullException.ThrowIfNull(options);

        if (!VesselKey.TryParse(proto.VesselKey, out var vesselKey))
        {
            return (null, $"its vessel_key '{proto.VesselKey}' is not a valid canonical vessel key");
        }

        var routeId = proto.RouteId.Trim();
        if (routeId.Length is 0 or > MaxIdLength)
        {
            return (null, $"its route_id is empty or longer than {MaxIdLength} characters");
        }

        var routeName = ClampOptional(proto.RouteName, MaxNameLength);

        var maxWaypoints = Math.Max(0, options.MaxWaypointsPerVoyage);
        if (proto.Waypoints.Count > maxWaypoints)
        {
            return (null, $"it has {proto.Waypoints.Count} waypoints, exceeding the limit of {maxWaypoints}");
        }

        var waypoints = new AddinFleetWaypoint[proto.Waypoints.Count];
        for (var i = 0; i < proto.Waypoints.Count; i++)
        {
            var wp = proto.Waypoints[i];
            if (!(wp.Latitude is >= -90 and <= 90) || !(wp.Longitude is >= -180 and <= 180))
            {
                return (null, $"waypoint {i} has coordinates ({wp.Latitude}, {wp.Longitude}) outside WGS-84 bounds");
            }

            Speed? speed = null;
            if (wp.HasPlannedSpeedKn)
            {
                if (!double.IsFinite(wp.PlannedSpeedKn) || wp.PlannedSpeedKn <= 0)
                {
                    return (null, $"waypoint {i} has non-positive planned speed {wp.PlannedSpeedKn}");
                }

                speed = Speed.FromKnots(wp.PlannedSpeedKn);
            }

            DateTimeOffset? eta = null;
            if (wp.HasPlannedEtaUnixMs)
            {
                if (wp.PlannedEtaUnixMs < 0 || wp.PlannedEtaUnixMs > MaxUnixMs)
                {
                    return (null, $"waypoint {i} has out-of-range ETA timestamp {wp.PlannedEtaUnixMs}");
                }

                eta = DateTimeOffset.FromUnixTimeMilliseconds(wp.PlannedEtaUnixMs);
            }

            Length? portLimit = null;
            if (wp.HasLegXtdPortM)
            {
                if (!double.IsFinite(wp.LegXtdPortM) || wp.LegXtdPortM < 0)
                {
                    return (null, $"waypoint {i} has invalid port XTD limit {wp.LegXtdPortM}");
                }

                portLimit = Length.FromMetres(wp.LegXtdPortM);
            }

            Length? stbdLimit = null;
            if (wp.HasLegXtdStbdM)
            {
                if (!double.IsFinite(wp.LegXtdStbdM) || wp.LegXtdStbdM < 0)
                {
                    return (null, $"waypoint {i} has invalid starboard XTD limit {wp.LegXtdStbdM}");
                }

                stbdLimit = Length.FromMetres(wp.LegXtdStbdM);
            }

            waypoints[i] = new AddinFleetWaypoint(
                new GeoPosition(wp.Latitude, wp.Longitude),
                ClampOptional(wp.Name, MaxNameLength),
                speed,
                eta,
                portLimit,
                stbdLimit);
        }

        string? rtzXml = null;
        if (proto.HasRtzXml && !string.IsNullOrWhiteSpace(proto.RtzXml))
        {
            if (proto.RtzXml.Length > options.MaxRtzXmlLength)
            {
                return (null, $"its rtz_xml payload is {proto.RtzXml.Length} characters, exceeding the limit of {options.MaxRtzXmlLength}");
            }

            rtzXml = proto.RtzXml;
        }

        ReadOnlyMemory<byte> s421Payload = ReadOnlyMemory<byte>.Empty;
        if (proto.HasS421Payload && proto.S421Payload.Length > 0)
        {
            if (proto.S421Payload.Length > options.MaxS421PayloadBytes)
            {
                return (null, $"its s421_payload is {proto.S421Payload.Length} bytes, exceeding the limit of {options.MaxS421PayloadBytes}");
            }

            s421Payload = proto.S421Payload.ToByteArray();
        }

        return (new AddinFleetVoyage(vesselKey, routeId, routeName, waypoints, rtzXml, s421Payload), null);
    }

    private static (VesselProfile? Vessel, string? Problem) DecodeVessel(
        FleetVesselProfileProto proto,
        AddinFleetFeedOptions options)
    {
        ImoNumber? imo = null;
        if (proto.HasImo)
        {
            if (!ImoNumber.TryCreate(proto.Imo, out var parsedImo))
            {
                return (null, $"IMO '{proto.Imo}' is not a valid 7-digit IMO number");
            }

            imo = parsedImo;
        }

        uint? boundMmsi = null;
        if (proto.HasBoundMmsi)
        {
            if (proto.BoundMmsi <= 0)
            {
                return (null, $"bound_mmsi '{proto.BoundMmsi}' must be greater than zero");
            }

            boundMmsi = (uint)proto.BoundMmsi;
        }

        if (imo is null && boundMmsi is null)
        {
            return (null, "vessel must specify an IMO number or a bound MMSI");
        }

        if (!TryDecodeLength(proto.HasLengthOverallM, proto.LengthOverallM, "length_overall_m", out var length, out var problem)
            || !TryDecodeLength(proto.HasBeamM, proto.BeamM, "beam_m", out var beam, out problem)
            || !TryDecodeDepth(proto.HasDesignDraughtM, proto.DesignDraughtM, "design_draught_m", out var draught, out problem)
            || !TryDecodeDepth(proto.HasSquatAllowanceM, proto.SquatAllowanceM, "squat_allowance_m", out var squat, out problem)
            || !TryDecodeDepth(proto.HasRequiredUkcM, proto.RequiredUkcM, "required_ukc_m", out var ukc, out problem)
            || !TryDecodeLength(proto.HasAirDraftM, proto.AirDraftM, "air_draft_m", out var airDraft, out problem)
            || !TryDecodeLength(proto.HasRequiredAirGapM, proto.RequiredAirGapM, "required_air_gap_m", out var airGap, out problem)
            || !TryDecodeSpeed(proto.HasMaxWindMps, proto.MaxWindMps, "max_wind_mps", out var maxWind, out problem)
            || !TryDecodeLength(proto.HasMaxWaveM, proto.MaxWaveM, "max_wave_m", out var maxWave, out problem))
        {
            return (null, problem);
        }

        var metadata = BuildMetadata(proto, options.MaxMetadataEntries);
        return (new VesselProfile
        {
            Key = VesselKey.FromIdentity(imo, boundMmsi),
            Imo = imo,
            BoundMmsi = boundMmsi,
            Name = ClampOptional(proto.Name, MaxNameLength),
            CallSign = ClampOptional(proto.CallSign, MaxCallSignLength),
            Length = length,
            Beam = beam,
            Draft = draught,
            Squat = squat,
            RequiredUkc = ukc,
            AirDraft = airDraft,
            RequiredAirGap = airGap,
            MaxWindSpeed = maxWind,
            MaxWaveHeight = maxWave,
            Notes = ClampOptional(proto.Notes, MaxNotesLength),
            Metadata = metadata,
        }, null);
    }

    private static IReadOnlyDictionary<string, string> BuildMetadata(FleetVesselProfileProto proto, int maxEntries)
    {
        var limit = Math.Max(0, maxEntries);
        if (limit == 0 || (proto.Metadata.Count == 0 && !proto.HasShipType))
        {
            return ReadOnlyDictionary<string, string>.Empty;
        }

        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (rawKey, rawValue) in proto.Metadata)
        {
            if (dict.Count >= limit)
            {
                break;
            }

            var key = ClampOptional(rawKey, MaxMetadataKeyLength);
            if (key is null)
            {
                continue;
            }

            dict[key] = Clamp(rawValue ?? string.Empty, MaxMetadataValueLength);
        }

        if (proto.HasShipType && proto.ShipType is >= 0 and <= 255 && dict.Count < limit && !dict.ContainsKey("shipType"))
        {
            dict["shipType"] = proto.ShipType.ToString(CultureInfo.InvariantCulture);
        }

        return dict;
    }

    private static bool TryDecodeLength(bool hasValue, double value, string name, out Length? result, out string? problem)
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

        result = Length.FromMetres(value);
        return true;
    }

    private static bool TryDecodeDepth(bool hasValue, double value, string name, out Depth? result, out string? problem)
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

        result = Depth.FromMetres(value);
        return true;
    }

    private static bool TryDecodeSpeed(bool hasValue, double value, string name, out Speed? result, out string? problem)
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

        result = Speed.FromMetresPerSecond(value);
        return true;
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
        ? rpc.StatusCode == StatusCode.Unimplemented ? $"It doesn't offer {AddinCapabilities.FleetProviderV1}."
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
                _logger.LogWarning(ex, "Fleet feed from {Feed} failed: {Error}", DisplayName, failure);
                await connection.ResetAsync().ConfigureAwait(false);
            }

            lock (_gate)
            {
                _refreshes?.Writer.TryComplete();
                _refreshes = null;
                _state = AddinFleetFeedState.Waiting;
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
                _state = AddinFleetFeedState.Connecting;
                _statusMessage = null;
                RebuildSnapshotLocked();
            }

            OnChanged();
        }
    }

    private async Task ReadAsync(Connection connection, CancellationToken cancellationToken)
    {
        var (channel, config) = await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var client = new FleetProvider.FleetProviderClient(channel);

        using var capsTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        capsTimeout.CancelAfter(_options.CapabilitiesTimeout);
        var protoCapabilities = await client.GetCapabilitiesAsync(
            new GetFleetCapabilitiesRequest(),
            cancellationToken: capsTimeout.Token).ConfigureAwait(false);

        var capabilities = new AddinFleetCapabilities(
            protoCapabilities.ProviderName.Trim(),
            protoCapabilities.IsSimulated,
            protoCapabilities.SupportsVoyageRoutes,
            protoCapabilities.SupportsRefreshCommand,
            protoCapabilities.RecommendedSyncIntervalSeconds > 0
                ? TimeSpan.FromSeconds(protoCapabilities.RecommendedSyncIntervalSeconds)
                : null);

        lock (_gate)
        {
            _capabilities = capabilities;
        }

        using var call = client.Stream(cancellationToken: cancellationToken);
        var subscribe = new FleetSubscribeRequest();
        foreach (var (name, value) in config)
        {
            subscribe.Config[name] = value;
        }

        await call.RequestStream.WriteAsync(new FleetClientCommand { Subscribe = subscribe }, cancellationToken).ConfigureAwait(false);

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
        IClientStreamWriter<FleetClientCommand> stream,
        ChannelReader<string> refreshes,
        CancellationToken cancellationToken)
    {
        await foreach (var reason in refreshes.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            await stream.WriteAsync(
                new FleetClientCommand { Refresh = new FleetRefreshRequest { Reason = reason } },
                cancellationToken).ConfigureAwait(false);
        }
    }

    private void Apply(FleetServerEvent message)
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            var hasData = message.IsFullSnapshot
                || message.Fleets.Count > 0
                || message.RemovedFleetIds.Count > 0
                || message.Voyages.Count > 0
                || message.RemovedVoyageVesselKeys.Count > 0;

            if (message.IsFullSnapshot)
            {
                _fleets.Clear();
                _voyages.Clear();
            }
            else
            {
                foreach (var removedId in message.RemovedFleetIds)
                {
                    _fleets.Remove(removedId);
                }

                foreach (var removedKey in message.RemovedVoyageVesselKeys)
                {
                    if (VesselKey.TryParse(removedKey, out var parsedKey))
                    {
                        _voyages.Remove(parsedKey);
                    }
                }
            }

            foreach (var fleetProto in message.Fleets)
            {
                var (fleet, problem) = DecodeFleet(fleetProto, _options, _logger, DisplayName);
                if (fleet is null)
                {
                    _logger.LogWarning("{Feed} sent a fleet definition that was refused: {Problem}.", DisplayName, problem);
                    continue;
                }

                if (!_fleets.ContainsKey(fleet.Id) && _fleets.Count >= _options.MaxFleets)
                {
                    _logger.LogWarning("{Feed} sent more than {Max} fleets; '{Id}' was refused.", DisplayName, _options.MaxFleets, fleet.Id);
                    continue;
                }

                _fleets[fleet.Id] = fleet;
            }

            foreach (var voyageProto in message.Voyages)
            {
                var (voyage, problem) = DecodeVoyage(voyageProto, _options);
                if (voyage is null)
                {
                    _logger.LogWarning("{Feed} sent a voyage assignment that was refused: {Problem}.", DisplayName, problem);
                    continue;
                }

                if (!_voyages.ContainsKey(voyage.VesselKey) && _voyages.Count >= _options.MaxVoyages)
                {
                    _logger.LogWarning("{Feed} sent more than {Max} voyages; '{Key}' was refused.", DisplayName, _options.MaxVoyages, voyage.VesselKey);
                    continue;
                }

                _voyages[voyage.VesselKey] = voyage;
            }

            if (message.Status is { } status)
            {
                if (status.HasLastSyncedUnixMs && status.LastSyncedUnixMs > 0 && status.LastSyncedUnixMs <= MaxUnixMs)
                {
                    _lastSyncedAt = DateTimeOffset.FromUnixTimeMilliseconds(status.LastSyncedUnixMs);
                }

                switch (status.State)
                {
                    case FleetStreamState.Connecting:
                        _state = AddinFleetFeedState.Connecting;
                        _error = null;
                        _statusMessage = ClampOptional(status.Message, MaxNotesLength);
                        break;
                    case FleetStreamState.Syncing:
                        _state = AddinFleetFeedState.Syncing;
                        _error = null;
                        _statusMessage = ClampOptional(status.Message, MaxNotesLength);
                        break;
                    case FleetStreamState.Synced:
                        _state = AddinFleetFeedState.Synced;
                        _error = null;
                        _statusMessage = ClampOptional(status.Message, MaxNotesLength);
                        if (!status.HasLastSyncedUnixMs)
                        {
                            _lastSyncedAt = now;
                        }

                        break;
                    case FleetStreamState.Error:
                        _state = AddinFleetFeedState.Waiting;
                        _error = status.Message is { Length: > 0 } text ? Clamp(text, MaxNotesLength) : "The add-in reported an error.";
                        _statusMessage = _error;
                        break;
                }
            }
            else if (hasData)
            {
                if (_state is AddinFleetFeedState.Connecting or AddinFleetFeedState.Syncing)
                {
                    _state = AddinFleetFeedState.Synced;
                }

                _lastSyncedAt = now;
            }

            RebuildSnapshotLocked();
        }

        OnChanged();
    }

    private void RebuildSnapshotLocked()
    {
        _snapshot = new AddinFleetSnapshot(
            [.. _fleets.Values],
            [.. _voyages.Values],
            _state,
            _statusMessage,
            _lastSyncedAt);
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>How the feed reaches its service.</summary>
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
            // The host starts a crashed add-in again by itself. Leasing it anew meanwhile
            // would take the process away from its other capabilities.
            if (_lease is { Host.Status: { State: OutOfProcAddinState.Restarting or OutOfProcAddinState.Starting } status })
            {
                throw new InvalidOperationException(status.Error ?? "The add-in is being started again.");
            }

            if (_lease is not { Host: { IsRunning: true, Channel: not null } })
            {
                await DisposeAsync().ConfigureAwait(false);
                _lease = await addins.AcquireAsync(addinId, AddinCapabilities.FleetProviderV1, cancellationToken).ConfigureAwait(false);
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
