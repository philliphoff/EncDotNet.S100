using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Routing;

namespace EncDotNet.S100.Viewer.Services.CrossSections;

// Services.Depth is a namespace.
using Depth = EncDotNet.S100.Quantities.Depth;

/// <summary>Where a cross section's needed depth comes from (D8).</summary>
internal enum CrossSectionNeedSource
{
    /// <summary>The leg of the active route that the line crosses.</summary>
    CrossedLeg,

    /// <summary>The active route's leg that needs the most water: the line crosses none with a draft.</summary>
    DeepestLeg,

    /// <summary>The mariner's Safety Depth: there's no active route with a draft.</summary>
    SafetyDepth,
}

/// <summary>
/// Values typed for this section only (D8). Each is <c>null</c> when it isn't
/// edited. <see cref="Needed"/> applies without a route's draft, the others
/// with one.
/// </summary>
internal sealed record CrossSectionEdits
{
    public static readonly CrossSectionEdits None = new();

    public Depth? Draft { get; init; }

    public Depth? Squat { get; init; }

    public Depth? RequiredUkc { get; init; }

    public Depth? Needed { get; init; }
}

/// <summary>The depth a vessel needs at the section, and what it's made of (D8).</summary>
/// <param name="Source">Where it comes from.</param>
/// <param name="LegName">The route leg, such as "2 → 3", or <c>null</c> without one.</param>
/// <param name="Draft">The draft, or <c>null</c> for the Safety Depth.</param>
/// <param name="Squat">The squat; zero when there's none.</param>
/// <param name="RequiredUkc">The required under-keel clearance, or <c>null</c> when none is set.</param>
/// <param name="Needed">Draft, squat and required UKC together, or the Safety Depth.</param>
/// <param name="IsEdited">Whether a typed value applies.</param>
internal sealed record CrossSectionNeed(
    CrossSectionNeedSource Source,
    string? LegName,
    Depth? Draft,
    Depth Squat,
    Depth? RequiredUkc,
    Depth Needed,
    bool IsEdited)
{
    /// <summary>Points a great-circle leg is cut into for the crossing test.</summary>
    private const int CurveSegments = 32;

    /// <summary>
    /// The needed depth for a line. With several crossed legs it's the one
    /// that needs the most water, so the width is never overstated. The water
    /// level plays no part (D8).
    /// </summary>
    public static CrossSectionNeed Resolve(GeoPosition a, GeoPosition b, Route? route, Depth safetyDepth, CrossSectionEdits edits)
    {
        ArgumentNullException.ThrowIfNull(edits);
        var legs = route is null ? [] : RouteEtas.ToPassageLegs(route).Where(l => l.Draft is not null).ToList();
        if (legs.Count == 0)
        {
            return new CrossSectionNeed(
                CrossSectionNeedSource.SafetyDepth,
                null,
                null,
                Depth.FromMetres(0),
                null,
                edits.Needed ?? safetyDepth,
                edits.Needed is not null);
        }

        var crossed = legs.Where(l => Crosses(a, b, l)).ToList();
        var leg = (crossed.Count > 0 ? crossed : legs).MaxBy(Total)!;
        var draft = edits.Draft ?? leg.Draft!.Value;
        var squat = edits.Squat ?? leg.Squat;
        var ukc = edits.RequiredUkc ?? leg.RequiredUkc;
        return new CrossSectionNeed(
            crossed.Count > 0 ? CrossSectionNeedSource.CrossedLeg : CrossSectionNeedSource.DeepestLeg,
            leg.Name,
            draft,
            squat,
            ukc,
            Depth.FromMetres(draft.TotalMetres + squat.TotalMetres + (ukc?.TotalMetres ?? 0)),
            edits.Draft is not null || edits.Squat is not null || edits.RequiredUkc is not null);
    }

    private static double Total(PassageLeg leg) =>
        (leg.Draft?.TotalMetres ?? 0) + leg.Squat.TotalMetres + (leg.RequiredUkc?.TotalMetres ?? 0);

    /// <summary>Whether the line A–B crosses a leg, on the chart's projection.</summary>
    internal static bool Crosses(GeoPosition a, GeoPosition b, PassageLeg leg)
    {
        var start = Project(a, a.Longitude);
        var end = Project(b, a.Longitude);
        for (var i = 1; i < leg.Points.Count; i++)
        {
            // A rhumb line is straight on Mercator; a great circle is cut into short chords.
            var segments = leg.Geometry == LegGeometry.GreatCircle ? CurveSegments : 1;
            var from = Project(leg.Points[i - 1], a.Longitude);
            for (var s = 1; s <= segments; s++)
            {
                var position = s == segments
                    ? leg.Points[i]
                    : PassageGeodesy.Interpolate(leg.Points[i - 1], leg.Points[i], s / (double)segments, leg.Geometry);
                var to = Project(position, a.Longitude);
                // Keep the chord short across the antimeridian.
                to.X += 360 * Math.Round((from.X - to.X) / 360);
                if (Intersect(start, end, from, to))
                    return true;
                from = to;
            }
        }

        return false;
    }

    // Mercator, in degrees, with longitudes taken round the line's own.
    private static (double X, double Y) Project(GeoPosition p, double centre)
    {
        var x = p.Longitude - centre;
        x -= 360 * Math.Round(x / 360);
        var latitude = Math.Clamp(p.Latitude, -89.5, 89.5) * Math.PI / 180;
        return (x, Math.Log(Math.Tan((Math.PI / 4) + (latitude / 2))) * 180 / Math.PI);
    }

    private static bool Intersect((double X, double Y) p, (double X, double Y) q, (double X, double Y) r, (double X, double Y) s)
    {
        static double Side((double X, double Y) a, (double X, double Y) b, (double X, double Y) c) =>
            ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));
        static bool Within((double X, double Y) a, (double X, double Y) b, (double X, double Y) c) =>
            c.X >= Math.Min(a.X, b.X) && c.X <= Math.Max(a.X, b.X) && c.Y >= Math.Min(a.Y, b.Y) && c.Y <= Math.Max(a.Y, b.Y);

        var d1 = Side(r, s, p);
        var d2 = Side(r, s, q);
        var d3 = Side(p, q, r);
        var d4 = Side(p, q, s);
        if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0)))
            return true;
        return (d1 == 0 && Within(r, s, p))
            || (d2 == 0 && Within(r, s, q))
            || (d3 == 0 && Within(p, q, r))
            || (d4 == 0 && Within(p, q, s));
    }
}
