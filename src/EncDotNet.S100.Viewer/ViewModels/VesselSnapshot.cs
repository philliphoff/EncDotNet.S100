using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>The predicted encounter of own ship and a vessel.</summary>
/// <param name="ClosestMetres">The distance at the closest approach.</param>
/// <param name="TimeToClosest">The time until then.</param>
/// <param name="IsApproaching">Whether the range is closing.</param>
/// <param name="Kind">The geometry.</param>
/// <param name="BowCrossingMetres">Where it crosses own ship's bow line, negative astern, if it does.</param>
internal sealed record VesselEncounter(
    double ClosestMetres,
    TimeSpan TimeToClosest,
    bool IsApproaching,
    ColregsEncounterKind Kind,
    double? BowCrossingMetres);

/// <summary>An AIS target's values, read from its feature's attributes (<see cref="AisTargetAttributes"/>).</summary>
internal sealed record VesselSnapshot
{
    // At or below this speed, a vessel that doesn't say what it's doing is stopped.
    private const double StoppedKnots = 0.2;

    /// <summary>The MMSI, if the source gave one.</summary>
    public uint? Mmsi { get; init; }

    /// <summary>The name it sends, if any.</summary>
    public string? Name { get; init; }

    /// <summary>The kind of ship.</summary>
    public AisShipTypeClass ShipType { get; init; }

    /// <summary>The raw ship type code it sends, if any (ITU-R M.1371-5 Table 53).</summary>
    public int? ShipTypeCode { get; init; }

    /// <summary>The navigation status it sends, if any.</summary>
    public AisNavigationStatus? Status { get; init; }

    /// <summary>Whether it's at anchor, moored or stopped.</summary>
    public bool IsStationary { get; init; }

    /// <summary>Whether it's reporting, carried forward or lost.</summary>
    public TargetLifecycleState State { get; init; }

    /// <summary>Whether it's this boat's own transponder.</summary>
    public bool IsOwnTransponder { get; init; }

    /// <summary>The last position, or <see langword="null"/> when the panel never saw one.</summary>
    public GeoPosition? Position { get; init; }

    /// <summary>Speed over ground in knots.</summary>
    public double? SpeedKnots { get; init; }

    /// <summary>Course over ground in degrees true.</summary>
    public double? CourseDegrees { get; init; }

    /// <summary>Heading in degrees true.</summary>
    public double? HeadingDegrees { get; init; }

    /// <summary>Rate of turn in degrees a minute.</summary>
    public double? TurnDegreesPerMinute { get; init; }

    /// <summary>The call sign.</summary>
    public string? CallSign { get; init; }

    /// <summary>The IMO number.</summary>
    public uint? Imo { get; init; }

    /// <summary>The destination it sends.</summary>
    public string? Destination { get; init; }

    /// <summary>When it expects to arrive.</summary>
    public DateTimeOffset? Eta { get; init; }

    /// <summary>The draught in metres.</summary>
    public double? DraughtMetres { get; init; }

    /// <summary>The length in metres.</summary>
    public double? LengthMetres { get; init; }

    /// <summary>The beam in metres.</summary>
    public double? BeamMetres { get; init; }

    /// <summary>When any input last heard it.</summary>
    public DateTimeOffset LastHeard { get; init; }

    /// <summary>The inputs that hear it.</summary>
    public IReadOnlyList<AisTargetSourceReport> Reports { get; init; } = [];

    /// <summary>Whether the source marks it as a close approach.</summary>
    public bool IsDangerous { get; init; }

    /// <summary>The range from own ship in metres; <see langword="null"/> while own ship is off.</summary>
    public double? RangeMetres { get; init; }

    /// <summary>The true bearing from own ship in degrees; <see langword="null"/> while own ship is off.</summary>
    public double? BearingDegrees { get; init; }

    /// <summary>The predicted encounter; <see langword="null"/> while own ship is off.</summary>
    public VesselEncounter? Encounter { get; init; }

    /// <summary>What automatic tags read.</summary>
    public VesselTagFacts TagFacts => new(ShipTypeCode, Status, DraughtMetres);

    /// <summary>The vessel after it stopped reporting: nothing is predicted from its last values.</summary>
    public VesselSnapshot AsLost() => this with
    {
        State = TargetLifecycleState.Lost,
        Encounter = null,
        RangeMetres = null,
        BearingDegrees = null,
    };

    /// <summary>Reads a target, or returns <see langword="null"/> when its feature has no usable position.</summary>
    /// <param name="feature">The target's feature.</param>
    /// <param name="own">Own ship's position, or <see langword="null"/> while it's off.</param>
    public static VesselSnapshot? From(DynamicFeature feature, GeoPosition? own)
    {
        ArgumentNullException.ThrowIfNull(feature);
        if (PositionOf(feature) is not { } position)
            return null;

        var status = Get<AisNavigationStatus>(feature, AisTargetAttributes.NavigationStatus);
        var speed = Finite(feature.Motion?.SpeedOverGround?.TotalKnots);
        var reports = feature.Attributes.TryGetValue(AisTargetAttributes.SourceReports, out var value)
            && value is IReadOnlyList<AisTargetSourceReport> list ? list : [];

        double? range = null;
        double? bearing = null;
        if (own is { } from)
        {
            range = Get<double>(feature, AisTargetAttributes.RangeMetres)
                ?? VesselGeoMath.DistanceMetres(from.Latitude, from.Longitude, position.Latitude, position.Longitude);
            bearing = Get<double>(feature, AisTargetAttributes.BearingDegrees)
                ?? VesselGeoMath.InitialBearingDegrees(from.Latitude, from.Longitude, position.Latitude, position.Longitude);
        }

        var hull = feature.VesselGeometry is { LengthMetres: > 0, BeamMetres: > 0 } geometry ? geometry : null;
        return new VesselSnapshot
        {
            Mmsi = Get<uint>(feature, AisTargetAttributes.Mmsi),
            Name = GetText(feature, "vesselName"),
            ShipType = Get<AisShipTypeClass>(feature, AisTargetAttributes.ShipTypeClass) ?? AisShipTypeClass.Unknown,
            ShipTypeCode = Get<int>(feature, AisTargetAttributes.ShipType),
            Status = status,
            IsStationary = Get<bool>(feature, AisTargetAttributes.IsStationary) ?? LooksStationary(status, speed),
            State = Get<TargetLifecycleState>(feature, AisTargetAttributes.LifecycleState) ?? TargetLifecycleState.Active,
            IsOwnTransponder = Get<bool>(feature, AisTargetAttributes.IsOwnVessel) ?? false,
            Position = position,
            SpeedKnots = speed,
            CourseDegrees = Finite(feature.Motion?.CourseOverGround?.TotalDegrees),
            HeadingDegrees = Finite(feature.Motion?.Heading?.TotalDegrees),
            TurnDegreesPerMinute = Finite(Get<double>(feature, "rateOfTurnDegPerMin")),
            CallSign = GetText(feature, "callSign"),
            Imo = Get<uint>(feature, "imoNumber") is { } imo and not 0 ? imo : null,
            Destination = GetText(feature, "destination"),
            Eta = Get<DateTimeOffset>(feature, "eta"),
            DraughtMetres = Get<double>(feature, AisTargetAttributes.DraughtMetres) is { } draught and > 0 ? draught : null,
            LengthMetres = hull?.LengthMetres,
            BeamMetres = hull?.BeamMetres,
            LastHeard = reports.Count > 0 ? reports.Max(r => r.LastReceivedAt) : feature.LastUpdated,
            Reports = reports,
            IsDangerous = Get<bool>(feature, AisTargetAttributes.IsDangerous) ?? false,
            RangeMetres = range,
            BearingDegrees = bearing,
            Encounter = own is null ? null : EncounterOf(feature),
        };
    }

    /// <summary>The position of a point feature, or <see langword="null"/> when it has no usable one.</summary>
    /// <param name="feature">The feature.</param>
    public static GeoPosition? PositionOf(DynamicFeature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        return feature.GeometryType == GeometryType.Point
            && feature.Coordinates.Count > 0
            && feature.Coordinates[0] is { Latitude: >= -90 and <= 90, Longitude: >= -180 and <= 180 } position
            ? position
            : null;
    }

    private static VesselEncounter? EncounterOf(DynamicFeature feature) =>
        Get<double>(feature, AisTargetAttributes.CpaMetres) is { } closest
        && Get<double>(feature, AisTargetAttributes.TcpaSeconds) is { } seconds
            ? new VesselEncounter(
                closest,
                TimeSpan.FromSeconds(seconds),
                Get<bool>(feature, AisTargetAttributes.IsApproaching) ?? seconds > 0,
                Get<ColregsEncounterKind>(feature, AisTargetAttributes.EncounterKind) ?? ColregsEncounterKind.None,
                Get<double>(feature, AisTargetAttributes.BowCrossingMetres))
            : null;

    private static bool LooksStationary(AisNavigationStatus? status, double? speed) =>
        status is AisNavigationStatus.AtAnchor or AisNavigationStatus.Moored or AisNavigationStatus.Aground
        || speed <= StoppedKnots;

    private static double? Finite(double? value) => value is { } v && double.IsFinite(v) ? v : null;

    private static string? GetText(DynamicFeature feature, string key) =>
        feature.Attributes.TryGetValue(key, out var value) && value is string text && !string.IsNullOrWhiteSpace(text)
            ? text.Trim()
            : null;

    private static T? Get<T>(DynamicFeature feature, string key)
        where T : struct
        => feature.Attributes.TryGetValue(key, out var value) && value is T typed ? typed : null;
}
