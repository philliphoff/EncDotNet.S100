using System.Collections.ObjectModel;
using System.Globalization;

namespace EncDotNet.S100.Addins.Sdk.Fleet;

/// <summary>What a fleet provider is doing.</summary>
public enum FleetProviderState
{
    /// <summary>Connecting to the upstream fleet management system.</summary>
    Connecting,

    /// <summary>Fetching or applying a fleet sync.</summary>
    Syncing,

    /// <summary>Synchronised with the upstream fleet source.</summary>
    Synced,

    /// <summary>The upstream source cannot be reached or returned an error. The message says why.</summary>
    Error,
}

/// <summary>Event arguments raised when the host requests an on-demand fleet refresh.</summary>
public sealed class FleetRefreshRequestedEventArgs : EventArgs
{
    /// <summary>Creates refresh event arguments.</summary>
    /// <param name="reason">Optional reason supplied by the host, or <see langword="null"/> when none was given.</param>
    public FleetRefreshRequestedEventArgs(string? reason)
    {
        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason;
    }

    /// <summary>Optional reason supplied by the host (for example <c>"user"</c>).</summary>
    public string? Reason { get; }
}

/// <summary>A named collection of managed vessels supplied by a fleet provider.</summary>
public sealed class FleetDefinition
{
    /// <summary>The longest <see cref="Id"/>.</summary>
    public const int MaxIdLength = 128;

    /// <summary>The longest <see cref="Name"/>.</summary>
    public const int MaxNameLength = 200;

    /// <summary>Stable unique identifier for this fleet (1 to <see cref="MaxIdLength"/> characters).</summary>
    public required string Id { get; init; }

    /// <summary>Display name of the fleet (1 to <see cref="MaxNameLength"/> characters).</summary>
    public required string Name { get; init; }

    /// <summary>Optional short label or abbreviation for compact UI badges.</summary>
    public string? ShortLabel { get; init; }

    /// <summary>Optional logical colour key used by presentation layers to style fleet markers.</summary>
    public string? ColourKey { get; init; }

    /// <summary>Managed vessels belonging to this fleet.</summary>
    public IReadOnlyList<FleetVesselProfile> Vessels { get; init; } = [];

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id) || Id.Length > MaxIdLength)
        {
            throw new ArgumentException($"A fleet's id is from 1 to {MaxIdLength} characters.", nameof(Id));
        }

        if (string.IsNullOrWhiteSpace(Name) || Name.Length > MaxNameLength)
        {
            throw new ArgumentException($"A fleet's name is from 1 to {MaxNameLength} characters.", nameof(Name));
        }

        ArgumentNullException.ThrowIfNull(Vessels, nameof(Vessels));
        foreach (var vessel in Vessels)
        {
            ArgumentNullException.ThrowIfNull(vessel, nameof(Vessels));
            vessel.Validate();
        }
    }
}

/// <summary>
/// Static profile and operational limits for a managed fleet vessel, using SI
/// metric units.
/// </summary>
public sealed class FleetVesselProfile
{
    /// <summary>Validated 7-digit IMO ship identification number, when known.</summary>
    public int? Imo { get; init; }

    /// <summary>Currently bound AIS Maritime Mobile Service Identity, when known.</summary>
    public int? BoundMmsi { get; init; }

    /// <summary>Vessel name.</summary>
    public string? Name { get; init; }

    /// <summary>Radio call sign.</summary>
    public string? CallSign { get; init; }

    /// <summary>ITU-R M.1371-5 Table 53 ship type code (0..99), when known.</summary>
    public int? ShipType { get; init; }

    /// <summary>Overall length (LOA) in metres.</summary>
    public double? LengthOverallMetres { get; init; }

    /// <summary>Extreme breadth (beam) in metres.</summary>
    public double? BeamMetres { get; init; }

    /// <summary>Static design or operational draught in metres.</summary>
    public double? DesignDraughtMetres { get; init; }

    /// <summary>Allowance for hydrodynamic squat in metres.</summary>
    public double? SquatAllowanceMetres { get; init; }

    /// <summary>Required minimum under-keel clearance (UKC) in metres.</summary>
    public double? RequiredUkcMetres { get; init; }

    /// <summary>Height from waterline to highest mast or structure (air draft) in metres.</summary>
    public double? AirDraftMetres { get; init; }

    /// <summary>Required minimum vertical clearance margin (air gap) in metres.</summary>
    public double? RequiredAirGapMetres { get; init; }

    /// <summary>Maximum operational wind speed limit in metres per second.</summary>
    public double? MaxWindMetresPerSecond { get; init; }

    /// <summary>Maximum operational significant wave height limit in metres.</summary>
    public double? MaxWaveMetres { get; init; }

    /// <summary>Free-form operator notes for this vessel.</summary>
    public string? Notes { get; init; }

    /// <summary>Arbitrary key/value metadata.</summary>
    public IReadOnlyDictionary<string, string> Metadata { get; init; } = ReadOnlyDictionary<string, string>.Empty;

    internal void Validate()
    {
        if (Imo is null && BoundMmsi is null)
        {
            throw new ArgumentException("A vessel profile must specify an Imo, a BoundMmsi, or both.", nameof(Imo));
        }

        if (Imo is { } imo && !IsValidImo(imo))
        {
            throw new ArgumentException($"'{imo}' is not a valid 7-digit IMO number.", nameof(Imo));
        }

        if (BoundMmsi is <= 0)
        {
            throw new ArgumentException("BoundMmsi must be greater than zero.", nameof(BoundMmsi));
        }

        if (ShipType is < 0 or > 255)
        {
            throw new ArgumentException("ShipType must be between 0 and 255.", nameof(ShipType));
        }

        ValidateNonNegative(LengthOverallMetres, nameof(LengthOverallMetres));
        ValidateNonNegative(BeamMetres, nameof(BeamMetres));
        ValidateNonNegative(DesignDraughtMetres, nameof(DesignDraughtMetres));
        ValidateNonNegative(SquatAllowanceMetres, nameof(SquatAllowanceMetres));
        ValidateNonNegative(RequiredUkcMetres, nameof(RequiredUkcMetres));
        ValidateNonNegative(AirDraftMetres, nameof(AirDraftMetres));
        ValidateNonNegative(RequiredAirGapMetres, nameof(RequiredAirGapMetres));
        ValidateNonNegative(MaxWindMetresPerSecond, nameof(MaxWindMetresPerSecond));
        ValidateNonNegative(MaxWaveMetres, nameof(MaxWaveMetres));
        ArgumentNullException.ThrowIfNull(Metadata, nameof(Metadata));
    }

    internal static bool IsValidImo(int value)
    {
        if (value is < 1_000_000 or > 9_999_999)
        {
            return false;
        }

        var checkDigit = value % 10;
        var remaining = value / 10;
        var sum = 0;
        for (var weight = 2; weight <= 7; weight++)
        {
            sum += (remaining % 10) * weight;
            remaining /= 10;
        }

        return (sum % 10) == checkDigit;
    }

    private static void ValidateNonNegative(double? value, string name)
    {
        if (value is { } number && (!double.IsFinite(number) || number < 0))
        {
            throw new ArgumentException($"{name} must be finite and non-negative.", name);
        }
    }
}

/// <summary>One planned waypoint in a voyage assignment.</summary>
/// <param name="Latitude">WGS-84 latitude in decimal degrees (−90 to 90).</param>
/// <param name="Longitude">WGS-84 longitude in decimal degrees (−180 to 180).</param>
public sealed record FleetWaypoint(double Latitude, double Longitude)
{
    /// <summary>Optional waypoint name.</summary>
    public string? Name { get; init; }

    /// <summary>Optional planned speed over ground for the leg ending at this waypoint, in knots.</summary>
    public double? PlannedSpeedKnots { get; init; }

    /// <summary>Optional planned UTC arrival time at this waypoint.</summary>
    public DateTimeOffset? PlannedEta { get; init; }

    /// <summary>Optional port cross-track distance limit for the leg ending at this waypoint, in metres.</summary>
    public double? PortCrossTrackLimitMetres { get; init; }

    /// <summary>Optional starboard cross-track distance limit for the leg ending at this waypoint, in metres.</summary>
    public double? StarboardCrossTrackLimitMetres { get; init; }

    internal void Validate()
    {
        if (!(Latitude is >= -90 and <= 90))
        {
            throw new ArgumentException("A waypoint's latitude must be from -90 to 90 degrees.", nameof(Latitude));
        }

        if (!(Longitude is >= -180 and <= 180))
        {
            throw new ArgumentException("A waypoint's longitude must be from -180 to 180 degrees.", nameof(Longitude));
        }

        if (PlannedSpeedKnots is { } speed && (!double.IsFinite(speed) || speed <= 0))
        {
            throw new ArgumentException("PlannedSpeedKnots must be finite and positive.", nameof(PlannedSpeedKnots));
        }

        if (PortCrossTrackLimitMetres is { } port && (!double.IsFinite(port) || port < 0))
        {
            throw new ArgumentException("PortCrossTrackLimitMetres must be finite and non-negative.", nameof(PortCrossTrackLimitMetres));
        }

        if (StarboardCrossTrackLimitMetres is { } stbd && (!double.IsFinite(stbd) || stbd < 0))
        {
            throw new ArgumentException("StarboardCrossTrackLimitMetres must be finite and non-negative.", nameof(StarboardCrossTrackLimitMetres));
        }
    }
}

/// <summary>A planned voyage route assignment for a managed vessel.</summary>
public sealed class FleetVoyageAssignment
{
    /// <summary>
    /// Durable vessel key (for example <c>"imo:9074729"</c> or
    /// <c>"mmsi:366999111"</c>).
    /// </summary>
    public required string VesselKey { get; init; }

    /// <summary>Stable identifier for the planned route or voyage.</summary>
    public required string RouteId { get; init; }

    /// <summary>Optional human-readable route name.</summary>
    public string? RouteName { get; init; }

    /// <summary>Ordered planned waypoints defining the route legs.</summary>
    public IReadOnlyList<FleetWaypoint> Waypoints { get; init; } = [];

    /// <summary>Optional raw IEC 61174 RTZ XML route document.</summary>
    public string? RtzXml { get; init; }

    /// <summary>Optional raw IHO S-421 route plan payload.</summary>
    public ReadOnlyMemory<byte> S421Payload { get; init; }

    internal void Validate()
    {
        if (!IsValidVesselKey(VesselKey))
        {
            throw new ArgumentException($"'{VesselKey}' is not a valid vessel key (expected 'imo:<7 digits>' or 'mmsi:<digits>').", nameof(VesselKey));
        }

        if (string.IsNullOrWhiteSpace(RouteId) || RouteId.Length > FleetDefinition.MaxIdLength)
        {
            throw new ArgumentException($"A voyage's route id is from 1 to {FleetDefinition.MaxIdLength} characters.", nameof(RouteId));
        }

        ArgumentNullException.ThrowIfNull(Waypoints, nameof(Waypoints));
        foreach (var waypoint in Waypoints)
        {
            ArgumentNullException.ThrowIfNull(waypoint, nameof(Waypoints));
            waypoint.Validate();
        }
    }

    internal static bool IsValidVesselKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.StartsWith("imo:", StringComparison.OrdinalIgnoreCase))
        {
            return int.TryParse(trimmed[4..], NumberStyles.None, CultureInfo.InvariantCulture, out var imo)
                && FleetVesselProfile.IsValidImo(imo);
        }

        if (trimmed.StartsWith("mmsi:", StringComparison.OrdinalIgnoreCase))
        {
            return uint.TryParse(trimmed[5..], NumberStyles.None, CultureInfo.InvariantCulture, out var mmsi)
                && mmsi > 0;
        }

        return false;
    }
}

/// <summary>Incremental changes to fleets and voyage assignments since the previous event.</summary>
public sealed class FleetDelta
{
    /// <summary>Fleets to insert or replace by id.</summary>
    public IReadOnlyList<FleetDefinition> UpsertedFleets { get; init; } = [];

    /// <summary>Ids of fleets removed since the previous update.</summary>
    public IReadOnlyList<string> RemovedFleetIds { get; init; } = [];

    /// <summary>Voyage assignments to insert or replace by vessel key.</summary>
    public IReadOnlyList<FleetVoyageAssignment> UpsertedVoyages { get; init; } = [];

    /// <summary>Vessel keys whose voyage assignments were removed.</summary>
    public IReadOnlyList<string> RemovedVoyageVesselKeys { get; init; } = [];

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(UpsertedFleets, nameof(UpsertedFleets));
        ArgumentNullException.ThrowIfNull(RemovedFleetIds, nameof(RemovedFleetIds));
        ArgumentNullException.ThrowIfNull(UpsertedVoyages, nameof(UpsertedVoyages));
        ArgumentNullException.ThrowIfNull(RemovedVoyageVesselKeys, nameof(RemovedVoyageVesselKeys));

        foreach (var fleet in UpsertedFleets)
        {
            ArgumentNullException.ThrowIfNull(fleet, nameof(UpsertedFleets));
            fleet.Validate();
        }

        foreach (var id in RemovedFleetIds)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("RemovedFleetIds must not contain empty entries.", nameof(RemovedFleetIds));
            }
        }

        foreach (var voyage in UpsertedVoyages)
        {
            ArgumentNullException.ThrowIfNull(voyage, nameof(UpsertedVoyages));
            voyage.Validate();
        }

        foreach (var key in RemovedVoyageVesselKeys)
        {
            if (!FleetVoyageAssignment.IsValidVesselKey(key))
            {
                throw new ArgumentException($"'{key}' is not a valid vessel key.", nameof(RemovedVoyageVesselKeys));
            }
        }
    }
}
