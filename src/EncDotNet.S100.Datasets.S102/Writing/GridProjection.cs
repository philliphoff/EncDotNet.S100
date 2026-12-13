using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Datasets.S102.Writing;

/// <summary>
/// A projected CRS the S-102 writer and grid crop can project: a UTM zone
/// (<see cref="UtmZone"/>) or WGS 84 UPS (<see cref="UpsZone"/>).
/// Positions are degrees on the CRS's geographic base.
/// </summary>
internal abstract class GridProjection
{
    /// <summary>The largest easting a grid point may have, in metres; the smallest is 0.</summary>
    public abstract double MaxEasting { get; }

    /// <summary>The largest northing a grid point may have, in metres; the smallest is 0.</summary>
    public abstract double MaxNorthing { get; }

    /// <summary>
    /// The pole a polar projection is centred on, as its easting, northing
    /// and latitude, or <c>null</c> for a projection without one.
    /// </summary>
    public virtual (double Easting, double Northing, double Latitude)? Pole => null;

    /// <summary>
    /// The projection for an EPSG code: a UTM zone on WGS 84, NAD83 or
    /// ETRS89, or WGS 84 UPS North or South; <c>null</c> for any other code.
    /// </summary>
    public static GridProjection? TryFrom(int epsg) => (GridProjection?)UtmZone.TryFrom(epsg) ?? UpsZone.TryFrom(epsg);

    /// <summary>Projects a position to easting and northing in metres.</summary>
    public abstract (double Easting, double Northing) Forward(GeoPosition position);

    /// <summary>Projects an easting and northing in metres back to a position.</summary>
    public abstract GeoPosition Reverse(double easting, double northing);
}
