using EncDotNet.S100.Hdf5;

namespace EncDotNet.S100.Validation;

/// <summary>
/// The carrier metadata tables of S-100 Ed 5.2.1 Part 10c that apply to every
/// HDF5 product: Table 10c-6 (root), 10c-10 (feature container), 10c-12
/// (feature instance) and 10c-19 (values group). A product's
/// <see cref="Hdf5ProductProfile"/> adds to them.
/// </summary>
internal static class S100Part10cTables
{
    private const Hdf5TypeClass Text = Hdf5TypeClass.String;
    private const Hdf5TypeClass Integer = Hdf5TypeClass.Integer;
    private const Hdf5TypeClass Float = Hdf5TypeClass.Float;
    private const Hdf5TypeClass Enumeration = Hdf5TypeClass.Enumeration;

    /// <summary>
    /// The root attributes that define a user-defined horizontal CRS
    /// (Table 10c-6, rows 5 to 19), unused with an EPSG code.
    /// </summary>
    public static readonly IReadOnlyList<string> UserDefinedCrsAttributes =
    [
        "nameOfHorizontalCRS", "typeOfHorizontalCRS", "horizontalCS", "horizontalDatum", "nameOfHorizontalDatum",
        "primeMeridian", "spheroid", "projectionMethod", "projectionParameter1", "projectionParameter2",
        "projectionParameter3", "projectionParameter4", "projectionParameter5", "falseNorthing", "falseEasting",
    ];

    /// <summary>The EPSG codes of the projection methods S-100 supports (Table 10c-24).</summary>
    public static readonly IReadOnlyList<long> ProjectionMethods =
        [9805, 9807, 9815, 9812, 9801, 9802, 9809, 9810, 9819, 9818, 9822, 9820];

    /// <summary>The bounding box attributes: west, east, south, north.</summary>
    public static readonly IReadOnlyList<string> BoundingBox =
        ["westBoundLongitude", "eastBoundLongitude", "southBoundLatitude", "northBoundLatitude"];

    /// <summary>Table 10c-6: the root group.</summary>
    public static readonly IReadOnlyList<Hdf5AttributeRule> Root =
    [
        new("productSpecification", Text) { IsMandatory = true },
        new("issueTime", Text) { Format = Hdf5TextFormat.Time },
        new("issueDate", Text) { IsMandatory = true, Format = Hdf5TextFormat.Date },
        new("horizontalCRS", Integer) { IsMandatory = true },
        new("nameOfHorizontalCRS", Text) { IsMandatory = true, MandatoryWhen = IsUserDefinedCrs },
        new("typeOfHorizontalCRS", Enumeration) { IsMandatory = true, MandatoryWhen = IsUserDefinedCrs, AllowedValues = [1, 2] },
        new("horizontalCS", Integer) { IsMandatory = true, MandatoryWhen = IsUserDefinedCrs },
        new("horizontalDatum", Integer) { IsMandatory = true, MandatoryWhen = IsUserDefinedCrs },
        new("nameOfHorizontalDatum", Text) { IsMandatory = true, MandatoryWhen = IsUserDefinedDatum },
        new("primeMeridian", Integer) { IsMandatory = true, MandatoryWhen = IsUserDefinedDatum },
        new("spheroid", Integer) { IsMandatory = true, MandatoryWhen = IsUserDefinedDatum },
        new("projectionMethod", Integer) { IsMandatory = true, MandatoryWhen = g => IsUserDefinedCrs(g) && Read(g, "typeOfHorizontalCRS") == 2 },
        new("projectionParameter1", Float),
        new("projectionParameter2", Float),
        new("projectionParameter3", Float),
        new("projectionParameter4", Float),
        new("projectionParameter5", Float),
        new("falseNorthing", Float),
        new("falseEasting", Float),
        new("epoch", Text),
        new("westBoundLongitude", Float) { IsMandatory = true, Minimum = -180, Maximum = 180 },
        new("eastBoundLongitude", Float) { IsMandatory = true, Minimum = -180, Maximum = 180 },
        new("southBoundLatitude", Float) { IsMandatory = true, Minimum = -90, Maximum = 90 },
        new("northBoundLatitude", Float) { IsMandatory = true, Minimum = -90, Maximum = 90 },
        new("geographicIdentifier", Text),
        new("metadata", Text),
        new("verticalCS", Integer) { AllowedValues = [6498, 6499] },
        new("verticalCoordinateBase", Enumeration) { AllowedValues = [1, 2, 3] },
        new("verticalDatumReference", Enumeration) { AllowedValues = [1, 2] },
        new("verticalDatum", Integer),
        new("metaFeatures", Text),
    ];

    /// <summary>Table 10c-10: feature container groups.</summary>
    public static readonly IReadOnlyList<Hdf5AttributeRule> Container =
    [
        new("dataCodingFormat", Enumeration) { IsMandatory = true },
        new("dimension", Integer) { IsMandatory = true, Minimum = 1 },
        new("commonPointRule", Enumeration) { IsMandatory = true, AllowedValues = [1, 2, 3, 4] },
        new("horizontalPositionUncertainty", Float) { IsMandatory = true, Minimum = 0, UnknownValue = -1 },
        new("verticalUncertainty", Float) { IsMandatory = true, Minimum = 0, UnknownValue = -1 },
        new("timeUncertainty", Float) { Minimum = 0, UnknownValue = -1 },
        new("numInstances", Integer) { IsMandatory = true, Minimum = 1 },
        new("sequencingRule.type", Enumeration) { IsMandatory = true, MandatoryFormats = [2, 5, 6, 9] },
        new("sequencingRule.scanDirection", Text) { IsMandatory = true, MandatoryFormats = [2, 5, 6, 9] },
        new("interpolationType", Enumeration) { IsMandatory = true, MandatoryFormats = [2, 3, 5, 6, 7, 9] },
        new("dataOffsetCode", Enumeration) { AllowedValues = [1, 2, 3, 4, 5] },
        new("dataOffsetVector", Float),
    ];

    /// <summary>
    /// Table 10c-12: feature instance groups. The bounding box is checked
    /// apart, since a <c>domainExtent.polygon</c> dataset can replace it.
    /// </summary>
    public static readonly IReadOnlyList<Hdf5AttributeRule> Instance =
    [
        new("westBoundLongitude", Float),
        new("eastBoundLongitude", Float),
        new("southBoundLatitude", Float),
        new("northBoundLatitude", Float),
        new("numberOfTimes", Integer) { Minimum = 1 },
        new("timeRecordInterval", Integer),
        new("dateTimeOfFirstRecord", Text) { Format = Hdf5TextFormat.DateTime },
        new("dateTimeOfLastRecord", Text) { Format = Hdf5TextFormat.DateTime },
        new("verticalExtent.minimumZ", Float),
        new("verticalExtent.maximumZ", Float),
        new("numGRP", Integer) { IsMandatory = true, Minimum = 1 },
        new("numberOfStations", Integer) { IsMandatory = true, MandatoryFormats = [1, 4, 8], Minimum = 1 },
        new("gridOriginLongitude", Float) { IsMandatory = true, MandatoryFormats = [2, 5, 6, 9] },
        new("gridOriginLatitude", Float) { IsMandatory = true, MandatoryFormats = [2, 5, 6, 9] },
        new("gridOriginVertical", Float),
        new("gridSpacingLongitudinal", Float) { IsMandatory = true, MandatoryFormats = [2, 5, 6, 9] },
        new("gridSpacingLatitudinal", Float) { IsMandatory = true, MandatoryFormats = [2, 5, 6, 9] },
        new("gridSpacingVertical", Float),
        new("numPointsLongitudinal", Integer) { IsMandatory = true, MandatoryFormats = [2, 9] },
        new("numPointsLatitudinal", Integer) { IsMandatory = true, MandatoryFormats = [2, 9] },
        new("numPointsVertical", Integer),
        new("startSequence", Text) { IsMandatory = true, MandatoryFormats = [2, 5, 6, 9] },
        new("numberOfNodes", Integer) { IsMandatory = true, MandatoryFormats = [3, 5, 6, 7], Minimum = 1 },
        new("numberOfTriangles", Integer) { IsMandatory = true, MandatoryFormats = [7], Minimum = 1 },
    ];

    /// <summary>
    /// The root attributes an instance may override (§10c-9.7.1). The clause
    /// names both the "vertical datum reference" and <c>verticalDatum</c>.
    /// </summary>
    public static readonly IReadOnlyList<Hdf5AttributeRule> InstanceOverrides =
    [
        new("verticalDatumReference", Enumeration) { AllowedValues = [1, 2] },
        new("verticalDatum", Integer),
    ];

    /// <summary>Table 10c-19: values groups.</summary>
    public static readonly IReadOnlyList<Hdf5AttributeRule> ValuesGroup =
    [
        new("timePoint", Text) { Format = Hdf5TextFormat.DateTime },
        new("stationName", Text),
        new("stationIdentification", Text),
        new("numberOfTimes", Integer) { Minimum = 1 },
        new("timeIntervalIndex", Integer) { IsMandatory = true, MandatoryFormats = [8], AllowedValues = [0, 1] },
        new("timeRecordInterval", Integer),
        new("startDateTime", Text) { Format = Hdf5TextFormat.DateTime },
        new("endDateTime", Text) { Format = Hdf5TextFormat.DateTime },
    ];

    /// <summary>The generic rules with a product's own added, or replacing those of the same name.</summary>
    /// <param name="generic">The S-100 table.</param>
    /// <param name="product">The product's rules.</param>
    public static IReadOnlyDictionary<string, Hdf5AttributeRule> Merge(
        IEnumerable<Hdf5AttributeRule> generic, IEnumerable<Hdf5AttributeRule> product)
    {
        var merged = generic.ToDictionary(r => r.Name, StringComparer.Ordinal);
        foreach (var rule in product)
        {
            merged[rule.Name] = rule;
        }

        return merged;
    }

    private static bool IsUserDefinedCrs(IHdf5Group root) => Read(root, "horizontalCRS") == -1;

    private static bool IsUserDefinedDatum(IHdf5Group root) => IsUserDefinedCrs(root) && Read(root, "horizontalDatum") == -1;

    private static long? Read(IHdf5Group group, string name) =>
        group.TryGetAttributeType(name) is { Class: Hdf5TypeClass.Integer or Hdf5TypeClass.Enumeration }
            ? group.ReadInt64Attribute(name)
            : null;
}
