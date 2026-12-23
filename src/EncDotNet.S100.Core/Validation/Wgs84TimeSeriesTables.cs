using EncDotNet.S100.Hdf5;

namespace EncDotNet.S100.Validation;

/// <summary>
/// The parts of the carrier metadata that S-104 (water level) and S-111
/// (surface currents) Ed 2.0.0 specify alike in their Tables 12-1 to 12-3,
/// for their <see cref="Hdf5ProductProfile"/>s.
/// </summary>
public static class Wgs84TimeSeriesTables
{
    /// <summary>
    /// The root attributes of Table 12-1 both products restrict or add: the
    /// S-100 ones with their sizes, a mandatory <c>issueTime</c> and
    /// <c>verticalCoordinateBase</c> 2, and <c>datasetDeliveryInterval</c>.
    /// </summary>
    public static IReadOnlyList<Hdf5AttributeRule> RootAttributes { get; } =
    [
        new("issueTime", Hdf5TypeClass.String) { IsMandatory = true, Format = Hdf5TextFormat.Time },
        new("horizontalCRS", Hdf5TypeClass.Integer) { Size = 4, IsMandatory = true },
        new("westBoundLongitude", Hdf5TypeClass.Float) { Size = 4, IsMandatory = true, Minimum = -180, Maximum = 180 },
        new("eastBoundLongitude", Hdf5TypeClass.Float) { Size = 4, IsMandatory = true, Minimum = -180, Maximum = 180 },
        new("southBoundLatitude", Hdf5TypeClass.Float) { Size = 4, IsMandatory = true, Minimum = -90, Maximum = 90 },
        new("northBoundLatitude", Hdf5TypeClass.Float) { Size = 4, IsMandatory = true, Minimum = -90, Maximum = 90 },
        new("verticalCoordinateBase", Hdf5TypeClass.Enumeration) { IsMandatory = true, AllowedValues = [2] },
        new("datasetDeliveryInterval", Hdf5TypeClass.String) { Format = Hdf5TextFormat.Duration },
    ];

    /// <summary>The feature container attributes of Table 12-2 whose sizes both products give.</summary>
    public static IReadOnlyList<Hdf5AttributeRule> ContainerAttributes { get; } =
    [
        new("dimension", Hdf5TypeClass.Integer) { Size = 1, IsSigned = false, IsMandatory = true, AllowedValues = [2] },
        new("horizontalPositionUncertainty", Hdf5TypeClass.Float) { Size = 4, IsMandatory = true, Minimum = 0, UnknownValue = -1 },
        new("verticalUncertainty", Hdf5TypeClass.Float) { Size = 4, IsMandatory = true, Minimum = 0, UnknownValue = -1 },
        new("timeUncertainty", Hdf5TypeClass.Float) { Size = 4, Minimum = 0, UnknownValue = -1 },
        new("numInstances", Hdf5TypeClass.Integer) { Size = 4, IsSigned = false, IsMandatory = true, Minimum = 1 },
        // 1: the point is at the cell's lower-left corner, 5: at its centre; no other corner.
        new("dataOffsetCode", Hdf5TypeClass.Enumeration) { AllowedValues = [1, 5] },
    ];

    /// <summary>The feature instance attributes of Table 12-3 whose sizes both products give.</summary>
    public static IReadOnlyList<Hdf5AttributeRule> InstanceAttributes { get; } =
    [
        new("westBoundLongitude", Hdf5TypeClass.Float) { Size = 4 },
        new("eastBoundLongitude", Hdf5TypeClass.Float) { Size = 4 },
        new("southBoundLatitude", Hdf5TypeClass.Float) { Size = 4 },
        new("northBoundLatitude", Hdf5TypeClass.Float) { Size = 4 },
        new("numberOfTimes", Hdf5TypeClass.Integer) { Size = 4, IsSigned = false, Minimum = 1 },
        new("timeRecordInterval", Hdf5TypeClass.Integer) { Size = 2, IsSigned = false },
        new("numGRP", Hdf5TypeClass.Integer) { Size = 4, IsSigned = false, IsMandatory = true, Minimum = 1 },
        new("gridOriginLongitude", Hdf5TypeClass.Float) { Size = 8, IsMandatory = true, MandatoryFormats = [2] },
        new("gridOriginLatitude", Hdf5TypeClass.Float) { Size = 8, IsMandatory = true, MandatoryFormats = [2] },
        new("gridSpacingLongitudinal", Hdf5TypeClass.Float) { Size = 8, IsMandatory = true, MandatoryFormats = [2] },
        new("gridSpacingLatitudinal", Hdf5TypeClass.Float) { Size = 8, IsMandatory = true, MandatoryFormats = [2] },
        new("numPointsLongitudinal", Hdf5TypeClass.Integer) { Size = 4, IsSigned = false, IsMandatory = true, MandatoryFormats = [2] },
        new("numPointsLatitudinal", Hdf5TypeClass.Integer) { Size = 4, IsSigned = false, IsMandatory = true, MandatoryFormats = [2] },
    ];

    /// <summary>The CRSs of §5.1, as text for messages.</summary>
    public const string AllowedHorizontalCrs =
        "WGS 84 (EPSG:4326, 9055, 9056, 9057, 9755 or 10606), its UTM zones (EPSG:32601-32660, 32701-32760) and UPS (EPSG:5041, 5042), or -1 for a user-defined CRS";

    /// <summary>
    /// Whether §5.1 lists a horizontal CRS, or it is −1, user defined
    /// (Table 12-1).
    /// </summary>
    /// <param name="epsg">The EPSG code, or −1.</param>
    /// <returns><see langword="true"/> when the products allow it.</returns>
    public static bool IsHorizontalCrsAllowed(int epsg) => epsg
        is -1 or 4326 or 9055 or 9056 or 9057 or 9755 or 10606 or 5041 or 5042
        or (>= 32601 and <= 32660) or (>= 32701 and <= 32760);
}
