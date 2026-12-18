using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// A charted place where vessels lie made fast, such as a berth or a mooring
/// area. A vessel that stops there isn't anchored unless it reports that it is.
/// </summary>
public sealed class AnchorBerth
{
    /// <summary>A berth.</summary>
    /// <param name="surfaces">Its surfaces; empty when it's charted as a line or a point.</param>
    /// <param name="lines">Its lines; a point is a line of one position. Empty when it's charted as an area.</param>
    public AnchorBerth(IReadOnlyList<SurfacePart> surfaces, IReadOnlyList<IReadOnlyList<GeoPosition>> lines)
    {
        ArgumentNullException.ThrowIfNull(surfaces);
        ArgumentNullException.ThrowIfNull(lines);
        Surfaces = surfaces.ToArray();
        Lines = lines.ToArray();
    }

    /// <summary>The berth's surfaces.</summary>
    public IReadOnlyList<SurfacePart> Surfaces { get; }

    /// <summary>The berth's lines; a point is a line of one position.</summary>
    public IReadOnlyList<IReadOnlyList<GeoPosition>> Lines { get; }

    /// <summary>Whether a position is in the berth, or within a distance of its edge, line or point.</summary>
    /// <param name="position">The position.</param>
    /// <param name="margin">The distance.</param>
    /// <returns><see langword="true"/> when it's that near.</returns>
    public bool IsNear(GeoPosition position, Length margin) =>
        Surfaces.Any(s => IsNear(s.ExteriorRing, position, margin.TotalMetres))
        || Lines.Any(l => IsNear(l, position, margin.TotalMetres))
        || GeoGeometry.Contains(Surfaces, position);

    // On a plane about the position: exact enough over a berth's margin.
    private static bool IsNear(IReadOnlyList<GeoPosition> line, GeoPosition position, double margin)
    {
        var (north, east) = Wgs84Geodesy.MetresPerDegree(position.Latitude);
        (double X, double Y)? previous = null;
        foreach (var vertex in line)
        {
            var longitude = Math.IEEERemainder(vertex.Longitude - position.Longitude, 360);
            var at = (X: longitude * east, Y: (vertex.Latitude - position.Latitude) * north);
            if (DistanceFromOrigin(previous ?? at, at) <= margin)
            {
                return true;
            }

            previous = at;
        }

        return false;
    }

    private static double DistanceFromOrigin((double X, double Y) a, (double X, double Y) b)
    {
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        var squared = (dx * dx) + (dy * dy);
        var t = squared > 0 ? Math.Clamp(-((a.X * dx) + (a.Y * dy)) / squared, 0, 1) : 0;
        return Math.Sqrt(Math.Pow(a.X + (t * dx), 2) + Math.Pow(a.Y + (t * dy), 2));
    }
}
