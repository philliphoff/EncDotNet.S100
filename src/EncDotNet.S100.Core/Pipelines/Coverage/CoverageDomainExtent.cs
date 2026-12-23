namespace EncDotNet.S100.Pipelines.Coverage;

/// <summary>
/// The polygon a gridded feature instance's data are valid in: the
/// <c>domainExtent.polygon</c> dataset of its instance group (S-100 Part 10c
/// Table 10c-11). A dataset with more than one vertical datum has an instance
/// for each datum, over the same grid, and each instance's polygon bounds the
/// area of its datum (S-102 Ed 3.0.0 §10.2.5, S-104 Ed 2.0.0 §7.8).
/// </summary>
/// <remarks>
/// The polygon is one closed ring without holes, in the dataset's horizontal
/// CRS. It doesn't have to follow the grid's cell boundaries.
/// </remarks>
public sealed class CoverageDomainExtent
{
    /// <summary>Creates a domain extent from its ring.</summary>
    /// <param name="ring">The vertices, in order. The ring closes itself when the last vertex isn't the first.</param>
    /// <exception cref="ArgumentException">The ring has fewer than three vertices.</exception>
    public CoverageDomainExtent(IReadOnlyList<CoverageCoordinate> ring)
    {
        ArgumentNullException.ThrowIfNull(ring);
        if (ring.Count < 3)
        {
            throw new ArgumentException($"A domain extent needs at least three vertices, not {ring.Count}.", nameof(ring));
        }

        Ring = ring;
        Bounds = new BoundingBox(ring.Min(p => p.Y), ring.Min(p => p.X), ring.Max(p => p.Y), ring.Max(p => p.X));
    }

    /// <summary>The ring's vertices, as the file gives them.</summary>
    public IReadOnlyList<CoverageCoordinate> Ring { get; }

    /// <summary>
    /// The ring's bounds in native units: northing and easting in metres for a projected CRS.
    /// </summary>
    public BoundingBox Bounds { get; }

    /// <summary>
    /// Whether a point is inside the polygon. A point on the boundary is
    /// inside (S-104 Ed 2.0.0 §7.8).
    /// </summary>
    /// <param name="x">The longitude or easting.</param>
    /// <param name="y">The latitude or northing.</param>
    /// <returns><see langword="true"/> when the point is inside or on the boundary.</returns>
    public bool Contains(double x, double y)
    {
        if (x < Bounds.WestLongitude || x > Bounds.EastLongitude || y < Bounds.SouthLatitude || y > Bounds.NorthLatitude)
        {
            return false;
        }

        var inside = false;
        for (int i = 0, j = Ring.Count - 1; i < Ring.Count; j = i++)
        {
            var (a, b) = (Ring[j], Ring[i]);
            var cross = ((b.X - a.X) * (y - a.Y)) - ((b.Y - a.Y) * (x - a.X));
            if (cross == 0
                && x >= Math.Min(a.X, b.X) && x <= Math.Max(a.X, b.X)
                && y >= Math.Min(a.Y, b.Y) && y <= Math.Max(a.Y, b.Y))
            {
                return true;
            }

            if ((a.Y > y) != (b.Y > y) && x < ((b.X - a.X) * (y - a.Y) / (b.Y - a.Y)) + a.X)
            {
                inside = !inside;
            }
        }

        return inside;
    }
}

/// <summary>A position in a coverage's horizontal CRS.</summary>
/// <param name="X">The longitude in degrees, or the easting in metres.</param>
/// <param name="Y">The latitude in degrees, or the northing in metres.</param>
public readonly record struct CoverageCoordinate(double X, double Y);
