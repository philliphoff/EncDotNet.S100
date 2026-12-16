using System.Collections;
using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Datasets.S101;

/// <summary>
/// Read-only views that scale ISO 8211 integer coordinates to decimal degrees
/// (and depths) on access, with the dataset's coordinate multiplication
/// factors (S-100 Part 10a §10a-6.1.2.2), so a spatial record copies nothing.
/// </summary>
internal static class S101ScaledCoordinates
{
    /// <summary>2-D coordinates (<c>C2IL</c>) as positions.</summary>
    internal sealed class Positions(IReadOnlyList<(int Y, int X)> source, double cmfy, double cmfx) : IReadOnlyList<GeoPosition>
    {
        public int Count => source.Count;

        public GeoPosition this[int index]
        {
            get
            {
                var (y, x) = source[index];
                return new GeoPosition(y / cmfy, x / cmfx);
            }
        }

        public IEnumerator<GeoPosition> GetEnumerator()
        {
            for (var i = 0; i < source.Count; i++)
                yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>3-D coordinates (<c>C3IL</c>) as positions.</summary>
    internal sealed class Positions3(IReadOnlyList<(int Y, int X, int Z)> source, double cmfy, double cmfx) : IReadOnlyList<GeoPosition>
    {
        public int Count => source.Count;

        public GeoPosition this[int index]
        {
            get
            {
                var (y, x, _) = source[index];
                return new GeoPosition(y / cmfy, x / cmfx);
            }
        }

        public IEnumerator<GeoPosition> GetEnumerator()
        {
            for (var i = 0; i < source.Count; i++)
                yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>The third coordinate of 3-D coordinates (<c>C3IL</c>), scaled by <c>SOMF</c>.</summary>
    internal sealed class Depths(IReadOnlyList<(int Y, int X, int Z)> source, double cmfz) : IReadOnlyList<double>
    {
        public int Count => source.Count;

        public double this[int index] => source[index].Z / cmfz;

        public IEnumerator<double> GetEnumerator()
        {
            for (var i = 0; i < source.Count; i++)
                yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
