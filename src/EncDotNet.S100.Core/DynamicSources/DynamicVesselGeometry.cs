using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.DynamicSources;

/// <summary>
/// Optional vessel-geometry sidecar for a moving point feature
/// (own-ship, AIS target). Lets renderers draw a true-scale hull
/// outline when the viewport is zoomed in far enough for the vessel
/// to be visually distinguishable.
/// </summary>
/// <remarks>
/// <para>
/// All lengths are in metres. The four offsets together describe
/// the position of the GPS / reference point ("CCRP" per IEC 62388)
/// relative to the hull rectangle:
/// </para>
/// <list type="bullet">
///   <item><description><see cref="LengthMetres"/> — bow-to-stern length.</description></item>
///   <item><description><see cref="BeamMetres"/> — port-to-starboard width.</description></item>
///   <item><description><see cref="BowOffsetMetres"/> — distance aft of bow to the antenna.</description></item>
///   <item><description><see cref="PortOffsetMetres"/> — distance starboard of port side to the antenna.</description></item>
/// </list>
/// <para>
/// The shape mirrors the AIS Type 5 reference-point payload
/// (dimA/dimB/dimC/dimD) so AIS adapters map cleanly:
/// <c>LengthMetres = dimA + dimB</c>,
/// <c>BeamMetres = dimC + dimD</c>,
/// <c>BowOffsetMetres = dimA</c>, <c>PortOffsetMetres = dimC</c>.
/// </para>
/// <para>
/// Validation (positive lengths, bow/port offsets within the hull)
/// is documented but not enforced by the record — the type tolerates
/// partial / out-of-range data the same way <see cref="DynamicMotion"/>
/// does. Producers (e.g. settings UIs) are expected to guard input.
/// </para>
/// </remarks>
public sealed record DynamicVesselGeometry
{
    /// <summary>Bow-to-stern length in metres. Must be &gt; 0.</summary>
    public required double LengthMetres { get; init; }

    /// <summary>Port-to-starboard beam in metres. Must be &gt; 0.</summary>
    public required double BeamMetres { get; init; }

    /// <summary>Distance aft of bow to the GPS antenna in metres
    /// (0 ≤ x ≤ <see cref="LengthMetres"/>).</summary>
    public required double BowOffsetMetres { get; init; }

    /// <summary>Distance starboard of port side to the GPS antenna in
    /// metres (0 ≤ x ≤ <see cref="BeamMetres"/>).</summary>
    public required double PortOffsetMetres { get; init; }

    /// <summary>The fraction of the hull length from the stern to where the bow starts to taper.</summary>
    public const double BowTaperRatio = 0.7;

    /// <summary>
    /// The hull outline as a closed ring around the antenna (the CCRP): a
    /// square stern, straight sides to <see cref="BowTaperRatio"/> of the
    /// length, and a point at the bow, turned to
    /// <paramref name="headingDegrees"/>. Renderers draw this ring and hit
    /// tests use it, so a pick inside the drawn hull finds the vessel.
    /// </summary>
    /// <param name="antenna">The antenna position, in WGS-84 degrees.</param>
    /// <param name="headingDegrees">The heading, in degrees clockwise from true north.</param>
    /// <returns>Six positions, the last equal to the first; empty when the length or beam isn't positive.</returns>
    public IReadOnlyList<GeoPosition> Outline(GeoPosition antenna, double headingDegrees)
    {
        if (!(LengthMetres > 0) || !(BeamMetres > 0))
            return [];

        var antennaX = -BeamMetres / 2.0 + PortOffsetMetres;
        var antennaY = LengthMetres - BowOffsetMetres;
        var halfBeam = BeamMetres / 2.0;
        var taper = LengthMetres * BowTaperRatio;
        ReadOnlySpan<(double X, double Y)> local =
        [
            (0, LengthMetres),
            (halfBeam, taper),
            (halfBeam, 0),
            (-halfBeam, 0),
            (-halfBeam, taper),
        ];

        const double metresPerDegree = 111_320.0;
        var (sin, cos) = Math.SinCos(headingDegrees * Math.PI / 180.0);
        var cosLatitude = Math.Cos(antenna.Latitude * Math.PI / 180.0);
        var ring = new GeoPosition[local.Length + 1];
        for (var i = 0; i < local.Length; i++)
        {
            var dx = local[i].X - antennaX;
            var dy = local[i].Y - antennaY;
            var east = dx * cos + dy * sin;
            var north = -dx * sin + dy * cos;
            ring[i] = new GeoPosition(
                antenna.Latitude + north / metresPerDegree,
                antenna.Longitude + (cosLatitude == 0 ? 0.0 : east / (metresPerDegree * cosLatitude)));
        }

        ring[^1] = ring[0];
        return ring;
    }

    /// <summary>
    /// Whether <paramref name="position"/> lies inside the
    /// <see cref="Outline"/> of a vessel at <paramref name="antenna"/>
    /// heading <paramref name="headingDegrees"/>.
    /// </summary>
    /// <param name="position">The position to test, in WGS-84 degrees.</param>
    /// <param name="antenna">The antenna position, in WGS-84 degrees.</param>
    /// <param name="headingDegrees">The heading, in degrees clockwise from true north.</param>
    /// <returns><see langword="true"/> when the position is inside the hull.</returns>
    public bool Contains(GeoPosition position, GeoPosition antenna, double headingDegrees)
    {
        var ring = Outline(antenna, headingDegrees);
        var inside = false;
        // The hull is metres long, so a ray cast in degrees is exact enough.
        for (int i = 0, j = ring.Count - 2; i < ring.Count - 1; j = i++)
        {
            var (yi, xi) = (ring[i].Latitude, ring[i].Longitude);
            var (yj, xj) = (ring[j].Latitude, ring[j].Longitude);
            if ((yi > position.Latitude) != (yj > position.Latitude)
                && position.Longitude < (xj - xi) * (position.Latitude - yi) / (yj - yi) + xi)
            {
                inside = !inside;
            }
        }

        return inside;
    }
}
