using EncDotNet.S100.DataModel;
using GeographicLib.Projections;

namespace EncDotNet.S100.Datasets.S102.Writing;

/// <summary>
/// WGS 84 / UPS North (EPSG:5041) or South (EPSG:5042), both (E,N): polar
/// stereographic on WGS 84 with scale 0.994 at the pole and a false
/// easting and northing of 2,000,000 m (S-102 Ed 3.0.0 Table 5-1),
/// projected with GeographicLib.
/// </summary>
internal sealed class UpsZone : GridProjection
{
    private const double FalseOrigin = 2_000_000;

    // Grid points run from 0 to twice the false origin, with the pole in
    // the middle: out to about latitude 72° along the axes.
    private const double MaxCoordinate = 4_000_000;

    private readonly bool _north;

    private UpsZone(bool north)
    {
        _north = north;
    }

    /// <inheritdoc/>
    public override double MaxEasting => MaxCoordinate;

    /// <inheritdoc/>
    public override double MaxNorthing => MaxCoordinate;

    /// <inheritdoc/>
    public override (double Easting, double Northing, double Latitude)? Pole => (FalseOrigin, FalseOrigin, _north ? 90 : -90);

    /// <summary>The projection for an EPSG code, or <c>null</c> when it isn't EPSG:5041 or 5042.</summary>
    public static new UpsZone? TryFrom(int epsg) => epsg switch
    {
        S102HorizontalCrs.UpsNorth => new(north: true),
        S102HorizontalCrs.UpsSouth => new(north: false),
        _ => null,
    };

    /// <inheritdoc/>
    public override (double Easting, double Northing) Forward(GeoPosition position)
    {
        var (x, y) = PolarStereographic.UPS.Forward(_north, position.Latitude, position.Longitude);
        return (x + FalseOrigin, y + FalseOrigin);
    }

    /// <inheritdoc/>
    public override GeoPosition Reverse(double easting, double northing)
    {
        var (latitude, longitude) = PolarStereographic.UPS.Reverse(_north, easting - FalseOrigin, northing - FalseOrigin);
        return new GeoPosition(latitude, longitude);
    }
}
