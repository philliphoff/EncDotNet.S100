using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking;

/// <summary>
/// One leg of a route a vessel is following, for
/// <see cref="RouteProgress.Locate"/> and <see cref="EncounterAnalyzer.EvaluateAgainstRoute"/>.
/// </summary>
public sealed record EncounterRouteLeg
{
    /// <summary>The waypoint the leg starts at.</summary>
    public required GeoPosition Start { get; init; }

    /// <summary>The waypoint the leg ends at.</summary>
    public required GeoPosition End { get; init; }

    /// <summary>Whether the leg is a great circle (the WGS-84 geodesic). The default is a rhumb line.</summary>
    public bool IsGreatCircle { get; init; }

    /// <summary>How far to port of the leg still counts as on it, or <see langword="null"/> when the route sets no limit.</summary>
    public Length? PortLimit { get; init; }

    /// <summary>How far to starboard of the leg still counts as on it, or <see langword="null"/> when the route sets no limit.</summary>
    public Length? StarboardLimit { get; init; }

    internal double LengthMetres => DistanceMetres(Start, End);

    internal double DistanceMetres(GeoPosition from, GeoPosition to) => IsGreatCircle
        ? Wgs84Geodesy.GeodesicDistanceMetres(from, to)
        : Wgs84Geodesy.RhumbDistanceMetres(from, to);

    internal double BearingDegrees(GeoPosition from, GeoPosition to) => IsGreatCircle
        ? Wgs84Geodesy.GeodesicInitialBearingDegrees(from, to)
        : Wgs84Geodesy.RhumbBearingDegrees(from, to);

    internal GeoPosition Interpolate(GeoPosition from, GeoPosition to, double fraction) => IsGreatCircle
        ? Wgs84Geodesy.GeodesicInterpolate(from, to, fraction)
        : Wgs84Geodesy.RhumbInterpolate(from, to, fraction);
}
