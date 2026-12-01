using EncDotNet.S100.DataModel;
using GeographicLib.Projections;

namespace EncDotNet.S100.Datasets.S102.Writing;

/// <summary>
/// A UTM zone the S-102 writer accepts (EPSG 326zz and 327zz on WGS 84,
/// 269zz on NAD83, 258zz on ETRS89), projected with GeographicLib on the
/// CRS's own ellipsoid. Positions are degrees on the CRS's geographic base.
/// </summary>
internal sealed class UtmZone
{
    private const double FalseEasting = 500_000;
    private const double FalseNorthingSouth = 10_000_000;

    // GRS 80, the NAD83 and ETRS89 ellipsoid.
    private static readonly TransverseMercator Grs80Utm = new(6_378_137, 1 / 298.257222101, 0.9996);

    private readonly TransverseMercator _projection;
    private readonly double _centralMeridian;
    private readonly double _falseNorthing;

    private UtmZone(int zone, bool north, TransverseMercator projection)
    {
        _projection = projection;
        _centralMeridian = (6 * zone) - 183;
        _falseNorthing = north ? 0 : FalseNorthingSouth;
    }

    /// <summary>The zone for an EPSG code, or <c>null</c> when it isn't one the writer accepts.</summary>
    public static UtmZone? TryFrom(int epsg) => epsg switch
    {
        >= 32601 and <= 32660 => new(epsg - 32600, north: true, TransverseMercator.UTM),
        >= 32701 and <= 32760 => new(epsg - 32700, north: false, TransverseMercator.UTM),
        >= 26901 and <= 26923 => new(epsg - 26900, north: true, Grs80Utm),
        >= 25828 and <= 25838 => new(epsg - 25800, north: true, Grs80Utm),
        _ => null,
    };

    /// <summary>Projects a position to easting and northing in metres.</summary>
    public (double Easting, double Northing) Forward(GeoPosition position)
    {
        var (x, y) = _projection.Forward(_centralMeridian, position.Latitude, position.Longitude);
        return (x + FalseEasting, y + _falseNorthing);
    }

    /// <summary>Projects an easting and northing in metres back to a position.</summary>
    public GeoPosition Reverse(double easting, double northing)
    {
        var (latitude, longitude) = _projection.Reverse(_centralMeridian, easting - FalseEasting, northing - _falseNorthing);
        return new GeoPosition(latitude, longitude);
    }
}
