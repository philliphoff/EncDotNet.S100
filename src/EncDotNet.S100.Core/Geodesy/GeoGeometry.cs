using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Geodesy;

/// <summary>
/// Planar tests on WGS-84 positions: whether a position lies in a polygon,
/// where two segments cross, and a polygon's bounding box.
/// </summary>
/// <remarks>
/// <para>
/// The tests treat longitude and latitude as plane coordinates (x east,
/// y north), so edges are straight lines in degrees. That suits the short
/// edges of chart features, watch areas and track segments. Fractions along
/// a segment and the side of a line are the same in any affine plane, so they
/// agree with a local projection centred near the shapes.
/// </para>
/// <para>
/// Longitudes may be given in −180..180 or 0..360, and a shape may cross the
/// antimeridian: each step along a ring or segment is taken the short way
/// round (at most 180° of longitude), and a position matches a ring at any of
/// its 360° copies. A shape must span less than 360° of longitude, so a ring
/// round a pole is out of scope.
/// </para>
/// </remarks>
public static class GeoGeometry
{
    // How far past either end of a segment a crossing still counts, as a fraction of it.
    private const double CrossingTolerance = 1e-9;

    /// <summary>
    /// Whether a position lies inside a ring, by the even-odd rule.
    /// </summary>
    /// <remarks>
    /// A point exactly on the ring follows the half-open rule of the ray cast:
    /// on a shared edge or vertex it is inside exactly one of the rings that
    /// share it, so the areas of a tiling (such as the sectors of a watch
    /// area) never both claim it nor both miss it. For a ring drawn with
    /// straight north–south and east–west edges, that puts its southern and
    /// western edges inside and its northern and eastern edges outside.
    /// </remarks>
    /// <param name="ring">The ring's vertices, closed or not (a repeated last vertex is harmless).</param>
    /// <param name="point">The position to test.</param>
    /// <returns><see langword="true"/> when the position is inside; <see langword="false"/> for a ring of fewer than three vertices.</returns>
    public static bool RingContains(IReadOnlyList<GeoPosition> ring, GeoPosition point)
    {
        ArgumentNullException.ThrowIfNull(ring);
        if (ring.Count < 3)
        {
            return false;
        }

        // Even-odd ray cast eastward, with one parity per 360° copy of the
        // point; the ring is unwrapped from its first vertex.
        var y = point.Latitude;
        var x = point.Longitude;
        bool west = false, centre = false, east = false;
        var first = ring[0];
        var previous = first;
        var previousRaw = first.Longitude;
        var offset = 0.0;
        for (var i = 1; i <= ring.Count; i++)
        {
            // The closing edge returns to the first vertex as it was given.
            GeoPosition current;
            if (i == ring.Count)
            {
                current = first;
            }
            else
            {
                var raw = ring[i];
                offset += Unwrap(raw.Longitude - previousRaw);
                previousRaw = raw.Longitude;
                current = new GeoPosition(raw.Latitude, raw.Longitude + offset);
            }

            // Order the edge's ends by latitude, so an edge two rings share
            // gives the same crossing whichever way each ring runs.
            var (low, high) = previous.Latitude <= current.Latitude ? (previous, current) : (current, previous);
            if (low.Latitude <= y && y < high.Latitude)
            {
                var crossing = (high.Longitude - low.Longitude) * (y - low.Latitude) / (high.Latitude - low.Latitude) + low.Longitude;
                west ^= x - 360 < crossing;
                centre ^= x < crossing;
                east ^= x + 360 < crossing;
            }

            previous = current;
        }

        return west || centre || east;
    }

    /// <summary>
    /// Whether a position lies inside a polygon: inside its exterior ring and
    /// outside each of its holes.
    /// </summary>
    /// <remarks>
    /// Points on a ring follow the rule <see cref="RingContains"/> describes;
    /// a point on a hole's edge is decided by the hole.
    /// </remarks>
    /// <param name="exteriorRing">The exterior ring.</param>
    /// <param name="interiorRings">The interior rings (holes).</param>
    /// <param name="point">The position to test.</param>
    /// <returns><see langword="true"/> when the position is inside the polygon.</returns>
    public static bool Contains(
        IReadOnlyList<GeoPosition> exteriorRing,
        IReadOnlyList<IReadOnlyList<GeoPosition>> interiorRings,
        GeoPosition point)
    {
        ArgumentNullException.ThrowIfNull(exteriorRing);
        ArgumentNullException.ThrowIfNull(interiorRings);
        if (!RingContains(exteriorRing, point))
        {
            return false;
        }

        foreach (var hole in interiorRings)
        {
            if (RingContains(hole, point))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether a position lies inside a surface: inside its exterior ring and outside its holes.</summary>
    /// <param name="surface">The surface.</param>
    /// <param name="point">The position to test.</param>
    /// <returns><see langword="true"/> when the position is inside the surface.</returns>
    public static bool Contains(SurfacePart surface, GeoPosition point)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return Contains(surface.ExteriorRing, surface.InteriorRings, point);
    }

    /// <summary>Whether a position lies inside any of the surfaces, such as the surfaces of one feature.</summary>
    /// <param name="surfaces">The surfaces.</param>
    /// <param name="point">The position to test.</param>
    /// <returns><see langword="true"/> when the position is inside at least one surface.</returns>
    public static bool Contains(IReadOnlyList<SurfacePart> surfaces, GeoPosition point)
    {
        ArgumentNullException.ThrowIfNull(surfaces);
        foreach (var surface in surfaces)
        {
            if (Contains(surface, point))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether any part of a feature's geometry lies inside or crosses the
    /// edge of any of the surfaces, such as a navigational warning and a watch
    /// area.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The shape meets the surfaces when one of its points or vertices is
    /// inside a surface, when one of its edges crosses an edge of a surface,
    /// or when a surface lies wholly inside the shape's polygon. Edges are
    /// straight in degrees, as in the other tests here.
    /// </para>
    /// <para>
    /// A shape with no coordinates, such as a text-only warning, meets nothing.
    /// </para>
    /// </remarks>
    /// <param name="surfaces">The surfaces, such as the surfaces of a watch area.</param>
    /// <param name="shape">The feature's geometry.</param>
    /// <returns><see langword="true"/> when the shape and the surfaces meet.</returns>
    public static bool Intersects(IReadOnlyList<SurfacePart> surfaces, S100FeatureGeometry shape)
    {
        ArgumentNullException.ThrowIfNull(surfaces);
        ArgumentNullException.ThrowIfNull(shape);
        if (!shape.HasGeometry)
        {
            return false;
        }

        var lines = new List<IReadOnlyList<GeoPosition>>(shape.Curves);
        if (shape.ExteriorRing.Count > 0)
        {
            lines.Add(Closed(shape.ExteriorRing));
        }

        lines.AddRange(shape.InteriorRings.Where(r => r.Count > 0).Select(Closed));
        foreach (var vertex in shape.Points.Concat(lines.SelectMany(l => l)))
        {
            if (Contains(surfaces, vertex))
            {
                return true;
            }
        }

        foreach (var surface in surfaces)
        {
            // A surface wholly inside the shape's polygon has no vertex or edge
            // of the shape in it.
            if (surface.ExteriorRing.Count > 0
                && shape.ExteriorRing.Count >= 3
                && Contains(shape.ExteriorRing, shape.InteriorRings, surface.ExteriorRing[0]))
            {
                return true;
            }

            foreach (var ring in surface.InteriorRings.Prepend(surface.ExteriorRing))
            {
                if (ring.Count >= 2 && lines.Any(line => Crosses(line, Closed(ring))))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether any edge of one path crosses any edge of the other.
    private static bool Crosses(IReadOnlyList<GeoPosition> a, IReadOnlyList<GeoPosition> b)
    {
        for (var i = 1; i < a.Count; i++)
        {
            for (var j = 1; j < b.Count; j++)
            {
                if (Crossing(a[i - 1], a[i], b[j - 1], b[j]) is not null)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // A ring with its first vertex repeated at the end, so its closing edge is one of its edges.
    private static IReadOnlyList<GeoPosition> Closed(IReadOnlyList<GeoPosition> ring) =>
        ring.Count > 1 && ring[0] != ring[^1] ? [.. ring, ring[0]] : ring;

    /// <summary>
    /// Where the segment <paramref name="from"/>–<paramref name="to"/> crosses
    /// the line <paramref name="lineStart"/>–<paramref name="lineEnd"/>, and
    /// from which side of the line.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Parallel and collinear segments don't cross. A crossing within rounding
    /// of an end of either segment counts and is clamped to that end, so a
    /// line through a vertex of a path is found on both of the vertex's
    /// segments; a caller that counts crossings rather than testing the
    /// stretches between them must allow for that.
    /// </para>
    /// <para>
    /// The side is that of <paramref name="from"/>, looking along the line
    /// from <paramref name="lineStart"/> to <paramref name="lineEnd"/>. When
    /// <paramref name="from"/> is on the line, it is the side opposite
    /// <paramref name="to"/>.
    /// </para>
    /// </remarks>
    /// <param name="from">The start of the moving segment, such as a vessel's previous position.</param>
    /// <param name="to">The end of the moving segment, such as its latest position.</param>
    /// <param name="lineStart">The start of the line crossed.</param>
    /// <param name="lineEnd">The end of the line crossed.</param>
    /// <returns>The crossing, or <see langword="null"/> when the segments don't cross.</returns>
    public static SegmentCrossing? Crossing(GeoPosition from, GeoPosition to, GeoPosition lineStart, GeoPosition lineEnd)
    {
        // Work relative to `from`, each longitude taken the short way round.
        var rx = Wrap(to.Longitude - from.Longitude);
        var ry = to.Latitude - from.Latitude;
        var px = Wrap(lineStart.Longitude - from.Longitude);
        var py = lineStart.Latitude - from.Latitude;
        var sx = Wrap(lineEnd.Longitude - lineStart.Longitude);
        var sy = lineEnd.Latitude - lineStart.Latitude;
        var denominator = rx * sy - ry * sx;
        if (denominator == 0)
        {
            return null;
        }

        var u = (px * sy - py * sx) / denominator;
        var t = (px * ry - py * rx) / denominator;
        if (u is < -CrossingTolerance or > 1 + CrossingTolerance || t is < -CrossingTolerance or > 1 + CrossingTolerance)
        {
            return null;
        }

        // The side of `from` (the origin) relative to the line: the cross
        // product of the line's direction with (from − lineStart).
        var side = sy * px - sx * py;
        if (side == 0)
        {
            // `from` is on the line: it came from the side opposite `to`.
            side = -(sx * (ry - py) - sy * (rx - px));
        }

        return new SegmentCrossing(Math.Clamp(u, 0, 1), Math.Clamp(t, 0, 1), side > 0 ? LineSide.Left : LineSide.Right);
    }

    /// <summary>
    /// The bounding box of a ring or path, the short way round each step.
    /// </summary>
    /// <remarks>
    /// The box's longitudes are in −180..180. A box that crosses the
    /// antimeridian has <see cref="BoundingBox.WestLongitude"/> east of
    /// <see cref="BoundingBox.EastLongitude"/>; a shape spanning 360° or more
    /// gets −180..180.
    /// </remarks>
    /// <param name="positions">The positions, at least one.</param>
    /// <returns>The bounding box.</returns>
    /// <exception cref="ArgumentException"><paramref name="positions"/> is empty.</exception>
    public static BoundingBox Bounds(IReadOnlyList<GeoPosition> positions)
    {
        ArgumentNullException.ThrowIfNull(positions);
        if (positions.Count == 0)
        {
            throw new ArgumentException("At least one position is needed.", nameof(positions));
        }

        var south = positions[0].Latitude;
        var north = south;
        var west = positions[0].Longitude;
        var east = west;
        var offset = 0.0;
        for (var i = 1; i < positions.Count; i++)
        {
            var p = positions[i];
            south = Math.Min(south, p.Latitude);
            north = Math.Max(north, p.Latitude);
            offset += Unwrap(p.Longitude - positions[i - 1].Longitude);
            var longitude = p.Longitude + offset;
            west = Math.Min(west, longitude);
            east = Math.Max(east, longitude);
        }

        if (east - west >= 360)
        {
            return new BoundingBox(south, -180, north, 180);
        }

        // West in [−180, 180), east in (−180, 180].
        var westNormal = west - 360 * Math.Floor((west + 180) / 360);
        var eastNormal = east - 360 * Math.Ceiling((east - 180) / 360);
        return new BoundingBox(south, westNormal, north, eastNormal);
    }

    /// <summary>The bounding box of a surface's exterior ring.</summary>
    /// <param name="surface">The surface.</param>
    /// <returns>The bounding box, as <see cref="Bounds(IReadOnlyList{GeoPosition})"/> gives it.</returns>
    public static BoundingBox Bounds(SurfacePart surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return Bounds(surface.ExteriorRing);
    }

    // The whole turns (±360°, or 0) that take a step in longitude the short way
    // round. Adding a whole turn, rather than rebuilding the longitude from the
    // step, leaves longitudes that need no turn exactly as given.
    private static double Unwrap(double step) => step > 180 ? -360 : step < -180 ? 360 : 0;

    // A longitude difference taken the short way round, in [−180, 180].
    private static double Wrap(double degrees) =>
        degrees > 180 ? degrees - 360 : degrees < -180 ? degrees + 360 : degrees;
}

/// <summary>Which side of a directed line something is on.</summary>
public enum LineSide
{
    /// <summary>To the left, looking along the line from its start to its end.</summary>
    Left,

    /// <summary>To the right, looking along the line from its start to its end.</summary>
    Right,
}

/// <summary>Where a segment crosses a line, from <see cref="GeoGeometry.Crossing"/>.</summary>
/// <param name="Fraction">How far along the crossing segment the crossing is, from 0 at its start to 1 at its end.</param>
/// <param name="LineFraction">How far along the line crossed the crossing is, from 0 at its start to 1 at its end.</param>
/// <param name="From">The side of the line the crossing segment started on.</param>
public readonly record struct SegmentCrossing(double Fraction, double LineFraction, LineSide From);
