using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking;

/// <summary>Where a vessel is along a route it is following.</summary>
public sealed record RouteProgress
{
    // Below this a course over ground is noise (0.5 kn).
    private const double MovingMetresPerSecond = 0.25;

    // A vessel on a course further than this from a leg's isn't following it.
    private const double MaxCourseDifferenceDegrees = 90.0;

    // How much better the next leg must fit before the vessel moves on to it,
    // so the leg doesn't flicker in a turn. Both parts of a fit run from 0 to 1.
    private const double NextLegMargin = 0.2;

    private const double SearchStepMetres = 20_000.0;

    /// <summary>The cross-track limit of a side of a leg that sets none: 0.25 NM.</summary>
    public static Length DefaultCrossTrackLimit { get; } = Length.FromNauticalMiles(0.25);

    /// <summary>The leg the vessel is on, from 0.</summary>
    public required int LegIndex { get; init; }

    /// <summary>The vessel's own position, which is up to the cross-track limit off the leg.</summary>
    public required GeoPosition Position { get; init; }

    /// <summary>How far the vessel is off the leg, positive to starboard.</summary>
    public required Length CrossTrack { get; init; }

    /// <summary>The distance from the vessel straight to the end of its leg and on along the remaining legs.</summary>
    public required Length DistanceToGo { get; init; }

    /// <summary>
    /// Finds the leg <paramref name="vessel"/> is on: one whose cross-track
    /// limit it is within, and whose course is within 90° of its own.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Where a route crosses itself or doubles back, several legs can be in
    /// reach. With <paramref name="previous"/> the vessel stays on its leg, and
    /// moves on to the next one once that fits its position and course better;
    /// the other legs are searched only when it's on neither. Without it, the
    /// best fit of all legs is used, and the earliest of equal ones.
    /// </para>
    /// <para>A vessel without a course, or slower than 0.5 kn, is placed by position alone.</para>
    /// </remarks>
    /// <param name="legs">The route's legs, in order.</param>
    /// <param name="vessel">The vessel.</param>
    /// <param name="previous">The last result for the same vessel and route, or <see langword="null"/>.</param>
    /// <param name="defaultLimit">The limit of a side that sets none; <see cref="DefaultCrossTrackLimit"/> when <see langword="null"/>.</param>
    /// <returns>The progress, or <see langword="null"/> when the vessel isn't on the route or has passed its end.</returns>
    public static RouteProgress? Locate(
        IReadOnlyList<EncounterRouteLeg> legs,
        EncounterParticipant vessel,
        RouteProgress? previous = null,
        Length? defaultLimit = null)
    {
        ArgumentNullException.ThrowIfNull(legs);
        ArgumentNullException.ThrowIfNull(vessel);
        var limitMetres = (defaultLimit ?? DefaultCrossTrackLimit).TotalMetres;
        var course = vessel.SpeedOverGround is { } speed && speed.TotalMetresPerSecond < MovingMetresPerSecond
            ? null
            : (vessel.CourseOverGround ?? vessel.Heading)?.Normalized().TotalDegrees;

        (int Index, LegFit Fit)? best = null;
        if (previous is not null && previous.LegIndex >= 0 && previous.LegIndex < legs.Count)
        {
            var index = previous.LegIndex;
            var current = Fit(legs[index], vessel.Position, course, limitMetres);
            while (index + 1 < legs.Count
                && Fit(legs[index + 1], vessel.Position, course, limitMetres) is { } next
                && (current is not { IsPastEnd: false } here || next.Score + NextLegMargin < here.Score))
            {
                index++;
                current = next;
            }

            if (current is { } fit)
            {
                best = (index, fit);
            }
        }

        if (best is null)
        {
            for (var i = 0; i < legs.Count; i++)
            {
                if (Fit(legs[i], vessel.Position, course, limitMetres) is { } fit
                    && (best is not { } b
                        || (b.Fit.IsPastEnd && !fit.IsPastEnd)
                        || (b.Fit.IsPastEnd == fit.IsPastEnd && fit.Score < b.Fit.Score - 1e-6)))
                {
                    best = (i, fit);
                }
            }
        }

        if (best is not { } found || (found.Fit.IsPastEnd && found.Index == legs.Count - 1))
        {
            return null;
        }

        var leg = legs[found.Index];
        var toGo = leg.DistanceMetres(vessel.Position, leg.End);
        for (var i = found.Index + 1; i < legs.Count; i++)
        {
            toGo += legs[i].LengthMetres;
        }

        return new RouteProgress
        {
            LegIndex = found.Index,
            Position = vessel.Position,
            CrossTrack = Length.FromMetres(found.Fit.CrossTrackMetres),
            DistanceToGo = Length.FromMetres(toGo),
        };
    }

    private static LegFit? Fit(EncounterRouteLeg leg, GeoPosition position, double? course, double defaultLimitMetres)
    {
        var length = leg.LengthMetres;
        if (!(length > 0.0))
        {
            return null;
        }

        // The nearest of points spread along the leg, then steps along its
        // tangent: a rhumb line or great circle is nearly straight in between.
        var steps = Math.Clamp((int)Math.Ceiling(length / SearchStepMetres), 1, 500);
        var fraction = 0.0;
        var nearest = double.PositiveInfinity;
        for (var k = 0; k <= steps; k++)
        {
            var f = (double)k / steps;
            var distance = Wgs84Geodesy.GeodesicDistanceMetres(leg.Interpolate(leg.Start, leg.End, f), position);
            if (distance < nearest)
            {
                (nearest, fraction) = (distance, f);
            }
        }

        double legCourse, along, across;
        for (var pass = 0; ; pass++)
        {
            var point = leg.Interpolate(leg.Start, leg.End, fraction);
            // At the very end there is no bearing to it; just before, it's the same.
            legCourse = leg.BearingDegrees(leg.Interpolate(leg.Start, leg.End, Math.Min(fraction, 0.999)), leg.End);
            var offset = Wgs84Geodesy.GeodesicDistanceMetres(point, position);
            var (sin, cos) = Math.SinCos((Wgs84Geodesy.GeodesicInitialBearingDegrees(point, position) - legCourse) * Math.PI / 180.0);
            (along, across) = (offset * cos, offset * sin);
            var refined = Math.Clamp(fraction + (along / length), 0.0, 1.0);
            if (pass == 5 || Math.Abs(refined - fraction) * length < 0.1)
            {
                break;
            }

            fraction = refined;
        }

        // Beside the leg `along` is nil; before its start or past its end it's what is left over.
        var away = double.Hypot(along, across);
        var limit = (across < 0.0 ? leg.PortLimit : leg.StarboardLimit)?.TotalMetres ?? defaultLimitMetres;
        if (away > limit)
        {
            return null;
        }

        var turn = course is { } c ? Math.Abs(TargetKinematics.ShortestSignedAngleDegrees(legCourse, c)) : 0.0;
        if (turn > MaxCourseDifferenceDegrees)
        {
            return null;
        }

        var score = (limit > 0.0 ? away / limit : 0.0) + (turn / MaxCourseDifferenceDegrees);
        return new LegFit(across, score, fraction >= 1.0 && along >= 0.0);
    }

    private readonly record struct LegFit(double CrossTrackMetres, double Score, bool IsPastEnd);
}
