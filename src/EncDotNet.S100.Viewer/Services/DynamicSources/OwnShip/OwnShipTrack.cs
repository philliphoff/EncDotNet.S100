using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Routing;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// A route as own ship follows it in Track (own-ship UX design P6): the legs
/// with their cross-track limits and passage speeds, and a label for each
/// waypoint. A copy, so the simulation can read it off the UI thread while
/// the route is edited.
/// </summary>
internal sealed record OwnShipTrack
{
    /// <summary>The cross-track limit of a side of a leg that sets none: 0.25 NM.</summary>
    public static double DefaultCrossTrackLimitMetres { get; } = Length.FromNauticalMiles(0.25).TotalMetres;

    // Legs are sampled this far apart before the nearest point is refined.
    private const double SearchStepMetres = 20_000.0;

    /// <summary>Creates a track.</summary>
    /// <param name="routeId">The followed route's id.</param>
    /// <param name="routeName">The followed route's name, or <see langword="null"/>.</param>
    /// <param name="legs">The legs, in order; at least one.</param>
    /// <param name="waypointLabels">A label per waypoint, one more than the legs.</param>
    public OwnShipTrack(string routeId, string? routeName, IReadOnlyList<OwnShipTrackLeg> legs, IReadOnlyList<string> waypointLabels)
    {
        ArgumentNullException.ThrowIfNull(routeId);
        ArgumentNullException.ThrowIfNull(legs);
        ArgumentNullException.ThrowIfNull(waypointLabels);
        if (legs.Count == 0)
            throw new ArgumentException("A track needs at least one leg.", nameof(legs));
        if (waypointLabels.Count != legs.Count + 1)
            throw new ArgumentException("A track needs a label per waypoint.", nameof(waypointLabels));
        RouteId = routeId;
        RouteName = routeName;
        Legs = legs;
        WaypointLabels = waypointLabels;
    }

    /// <summary>The followed route's id.</summary>
    public string RouteId { get; }

    /// <summary>The followed route's name, or <see langword="null"/>.</summary>
    public string? RouteName { get; }

    /// <summary>The legs, in order.</summary>
    public IReadOnlyList<OwnShipTrackLeg> Legs { get; }

    /// <summary>"WP 3", or the waypoint's name, for each waypoint.</summary>
    public IReadOnlyList<string> WaypointLabels { get; }

    /// <summary>
    /// The track of <paramref name="route"/>: its legs at their effective
    /// passage speeds (the leg's, else the route's) and cross-track limits
    /// (0.25 NM where none is set). Call it on the UI thread.
    /// </summary>
    /// <param name="route">The route.</param>
    /// <returns>The track, or <see langword="null"/> when the route has no leg.</returns>
    public static OwnShipTrack? From(Route route)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (route.Legs.Count == 0)
            return null;
        var passage = RouteEtas.ToPassageLegs(route);
        var legs = new OwnShipTrackLeg[passage.Count];
        for (var i = 0; i < legs.Length; i++)
        {
            var leg = passage[i];
            legs[i] = new OwnShipTrackLeg(
                leg.Points[0],
                leg.Points[^1],
                leg.Geometry == Navigation.LegGeometry.GreatCircle,
                Limit(leg.PortLimit),
                Limit(leg.StarboardLimit),
                leg.Speed is { TotalKnots: > 0 } speed ? speed.TotalKnots : null);
        }

        var labels = new string[route.Waypoints.Count];
        for (var i = 0; i < labels.Length; i++)
        {
            var waypoint = route.Waypoints[i];
            labels[i] = !string.IsNullOrWhiteSpace(waypoint.Name)
                ? waypoint.Name.Trim()
                : string.Format(CultureInfo.CurrentCulture, Strings.OwnShipTrack_WaypointFormat, i + 1);
        }
        return new OwnShipTrack(route.Id, route.Name, legs, labels);

        static double Limit(Length? limit) =>
            limit is { TotalMetres: > 0 } l ? l.TotalMetres : DefaultCrossTrackLimitMetres;
    }

    /// <summary>
    /// Where <paramref name="position"/> is relative to leg
    /// <paramref name="legIndex"/>.
    /// </summary>
    /// <param name="legIndex">The leg, from 0.</param>
    /// <param name="position">The position.</param>
    /// <returns>The position's place along and across the leg.</returns>
    public OwnShipTrackFix Locate(int legIndex, GeoPosition position)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(legIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(legIndex, Legs.Count);
        return Project(legIndex, Legs[legIndex], position);
    }

    /// <summary>
    /// The nearest point of the track ahead of <paramref name="position"/>:
    /// the leg whose nearest point is closest, and the next leg when that
    /// point is the leg's end. The earliest leg wins a tie.
    /// </summary>
    /// <param name="position">The position.</param>
    /// <returns>The position relative to the leg to join.</returns>
    public OwnShipTrackFix Nearest(GeoPosition position)
    {
        OwnShipTrackFix? best = null;
        for (var i = 0; i < Legs.Count; i++)
        {
            var fix = Project(i, Legs[i], position);
            if (best is null || fix.OffTrackMetres < best.OffTrackMetres - 1e-3)
                best = fix;
        }

        var found = best ?? Project(0, Legs[0], position);
        return found.Fraction >= 1.0 && found.LegIndex + 1 < Legs.Count
            ? Project(found.LegIndex + 1, Legs[found.LegIndex + 1], position)
            : found;
    }

    private static OwnShipTrackFix Project(int index, OwnShipTrackLeg leg, GeoPosition position)
    {
        var length = leg.LengthMetres;
        if (!(length > 0.0))
        {
            var distance = Wgs84Geodesy.GeodesicDistanceMetres(leg.Start, position);
            return new OwnShipTrackFix(index, 1.0, 0.0, 0.0, distance, 0.0, distance);
        }

        // The nearest of points spread along the leg, then steps along its
        // tangent: a rhumb line or great circle is nearly straight in between.
        var steps = Math.Clamp((int)Math.Ceiling(length / SearchStepMetres), 1, 500);
        var fraction = 0.0;
        var nearest = double.PositiveInfinity;
        for (var k = 0; k <= steps; k++)
        {
            var f = (double)k / steps;
            var d = Wgs84Geodesy.GeodesicDistanceMetres(leg.Interpolate(f), position);
            if (d < nearest)
                (nearest, fraction) = (d, f);
        }

        double course, along, across;
        for (var pass = 0; ; pass++)
        {
            var point = leg.Interpolate(fraction);
            // At the very end there is no bearing to it; just before, it's the same.
            course = leg.Bearing(leg.Interpolate(Math.Min(fraction, 0.999)), leg.End);
            var offset = Wgs84Geodesy.GeodesicDistanceMetres(point, position);
            var (sin, cos) = Math.SinCos((Wgs84Geodesy.GeodesicInitialBearingDegrees(point, position) - course) * Math.PI / 180.0);
            (along, across) = (offset * cos, offset * sin);
            var refined = Math.Clamp(fraction + (along / length), 0.0, 1.0);
            if (pass == 5 || Math.Abs(refined - fraction) * length < 0.1)
                break;
            fraction = refined;
        }

        // Beside the leg `along` is nil; before its start or past its end it's what is left over.
        var toEnd = Wgs84Geodesy.GeodesicDistanceMetres(position, leg.End);
        return new OwnShipTrackFix(index, fraction, along, across, toEnd, course, double.Hypot(along, across));
    }
}

/// <summary>One leg of an <see cref="OwnShipTrack"/>.</summary>
/// <param name="Start">The waypoint the leg leaves.</param>
/// <param name="End">The waypoint the leg reaches.</param>
/// <param name="IsGreatCircle">Whether the leg is a great circle; otherwise a rhumb line.</param>
/// <param name="PortLimitMetres">The cross-track limit to port, in metres.</param>
/// <param name="StarboardLimitMetres">The cross-track limit to starboard, in metres.</param>
/// <param name="SpeedKnots">The leg's passage speed (else the route's), in knots, or <see langword="null"/> when neither sets one.</param>
internal sealed record OwnShipTrackLeg(
    GeoPosition Start,
    GeoPosition End,
    bool IsGreatCircle,
    double PortLimitMetres,
    double StarboardLimitMetres,
    double? SpeedKnots)
{
    /// <summary>The leg's length, in metres.</summary>
    public double LengthMetres => IsGreatCircle
        ? Wgs84Geodesy.GeodesicDistanceMetres(Start, End)
        : Wgs84Geodesy.RhumbDistanceMetres(Start, End);

    /// <summary>The leg's course leaving <see cref="Start"/>, degrees true.</summary>
    public double InitialCourseDeg => Bearing(Start, End);

    /// <summary>The leg's course arriving at <see cref="End"/>, degrees true.</summary>
    public double FinalCourseDeg => Bearing(Interpolate(0.999), End);

    /// <summary>The cross-track limit on the side of <paramref name="crossTrackMetres"/> (positive is starboard).</summary>
    /// <param name="crossTrackMetres">A cross-track distance.</param>
    public double LimitMetres(double crossTrackMetres) => crossTrackMetres < 0.0 ? PortLimitMetres : StarboardLimitMetres;

    /// <summary>The bearing from one point to another along the leg's kind of line.</summary>
    internal double Bearing(GeoPosition from, GeoPosition to) => IsGreatCircle
        ? Wgs84Geodesy.GeodesicInitialBearingDegrees(from, to)
        : Wgs84Geodesy.RhumbBearingDegrees(from, to);

    /// <summary>The point <paramref name="fraction"/> of the way along the leg.</summary>
    internal GeoPosition Interpolate(double fraction) => IsGreatCircle
        ? Wgs84Geodesy.GeodesicInterpolate(Start, End, fraction)
        : Wgs84Geodesy.RhumbInterpolate(Start, End, fraction);
}

/// <summary>Where a position is relative to a leg of an <see cref="OwnShipTrack"/>.</summary>
/// <param name="LegIndex">The leg, from 0.</param>
/// <param name="Fraction">How far along the leg the nearest point is, from 0 at its start to 1 at its end.</param>
/// <param name="AlongMetres">How far before the start (negative) or past the end (positive) of the leg the position is; 0 beside it.</param>
/// <param name="CrossTrackMetres">How far off the leg the position is, positive to starboard.</param>
/// <param name="DistanceToEndMetres">The distance straight to the leg's end, in metres.</param>
/// <param name="LegCourseDeg">The leg's course at the nearest point, degrees true.</param>
/// <param name="OffTrackMetres">The distance to the nearest point of the leg, in metres.</param>
internal sealed record OwnShipTrackFix(
    int LegIndex,
    double Fraction,
    double AlongMetres,
    double CrossTrackMetres,
    double DistanceToEndMetres,
    double LegCourseDeg,
    double OffTrackMetres)
{
    /// <summary>Whether the position is past the leg's end.</summary>
    public bool IsPastEnd => Fraction >= 1.0 && AlongMetres >= 0.0;
}
