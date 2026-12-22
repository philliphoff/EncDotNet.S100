using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S111.Validation;

/// <summary>
/// What S-111 Ed 2.0.0 §10.2 and §12.3 say about the HDF5 encoding, for the
/// generic S-158:100 Part 10c checks (<see cref="S158Part100Hdf5Rules"/>).
/// </summary>
public static class S111Hdf5Profile
{
    private const Hdf5TypeClass Text = Hdf5TypeClass.String;
    private const Hdf5TypeClass Integer = Hdf5TypeClass.Integer;
    private const Hdf5TypeClass Float = Hdf5TypeClass.Float;
    private const Hdf5TypeClass Enumeration = Hdf5TypeClass.Enumeration;

    private const double FillValue = -9999;

    /// <summary>The profile of S-111 Ed 2.0.0.</summary>
    public static Hdf5ProductProfile Default { get; } = new()
    {
        Product = "S-111",
        Edition = new Version(2, 0),
        // Table 12-1. The vertical reference is mandatory "if and only if
        // depthTypeIndex = 1", a height or depth.
        RootAttributes =
        [
            .. Wgs84TimeSeriesTables.RootAttributes,
            new("depthTypeIndex", Enumeration) { IsMandatory = true, AllowedValues = [1, 2] },
            new("surfaceCurrentDepth", Float) { Size = 4, IsMandatory = true },
            new("verticalCS", Integer) { Size = 4, IsMandatory = true, MandatoryWhen = IsHeightOrDepth, AllowedValues = [6498, 6499] },
            new("verticalDatumReference", Enumeration) { IsMandatory = true, MandatoryWhen = IsHeightOrDepth, AllowedValues = [1, 2] },
            new("verticalDatum", Integer) { Size = 4, IsMandatory = true, MandatoryWhen = IsHeightOrDepth },
        ],
        IsHorizontalCrsAllowed = Wgs84TimeSeriesTables.IsHorizontalCrsAllowed,
        AllowedHorizontalCrs = Wgs84TimeSeriesTables.AllowedHorizontalCrs,
        // Table 12-8.
        VerticalDatums = [.. Enumerable.Range(1, 30).Select(d => (long)d), 44, 46, 47, 48],
        // Table 12-1: "accurate only to two decimal places".
        RootBoundsTolerance = 0.01,
        Features =
        [
            new()
            {
                Code = "SurfaceCurrent",
                DataCodingFormats = [1, 2, 3, 4, 8],
                // Table 10-3. The direction's upper bound is 359.9 at the
                // table's one decimal place; any direction below 360 is valid.
                Attributes =
                [
                    new("surfaceCurrentSpeed", Float, IsMandatory: true) { FillValue = FillValue, Lower = 0 },
                    new("surfaceCurrentDirection", Float, IsMandatory: true) { FillValue = FillValue, Lower = 0, Upper = 360, UpperIsExclusive = true },
                    new("surfaceCurrentTime", Text, IsMandatory: false),
                    new("speedUncertainty", Float, IsMandatory: false) { FillValue = -1, Lower = 0 },
                    new("directionUncertainty", Float, IsMandatory: false) { FillValue = -1, Lower = 0 },
                ],
                // Table 12-2.
                ContainerAttributes =
                [
                    .. Wgs84TimeSeriesTables.ContainerAttributes,
                    new("methodCurrentsProduct", Text),
                    new("minDatasetCurrentSpeed", Float) { Size = 8, IsMandatory = true, Minimum = 0, UnknownValue = -1 },
                    new("maxDatasetCurrentSpeed", Float) { Size = 8, IsMandatory = true, Minimum = 0, UnknownValue = -1 },
                    new("sequencingRule.type", Enumeration) { IsMandatory = true, MandatoryFormats = [2] },
                    new("interpolationType", Enumeration) { IsMandatory = true, MandatoryFormats = [2, 3], AllowedValues = [10] },
                ],
                // Table 12-3.
                InstanceAttributes =
                [
                    .. Wgs84TimeSeriesTables.InstanceAttributes,
                    new("dataDynamicity", Enumeration) { IsMandatory = true, AllowedValues = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10] },
                    new("numberOfStations", Integer) { Size = 4, IsSigned = false, IsMandatory = true, MandatoryFormats = [1, 4, 8], Minimum = 1 },
                    new("numberOfNodes", Integer) { Size = 4, IsSigned = false, IsMandatory = true, MandatoryFormats = [3], Minimum = 1 },
                    new("verticalDatum", Integer) { Size = 4 },
                ],
                // Table 12-4.
                ValuesGroupAttributes =
                [
                    new("timePoint", Text) { IsMandatory = true, MandatoryFormats = [1, 2, 3, 4], Format = Hdf5TextFormat.DateTime },
                    new("timeIntervalIndex", Integer) { Size = 1, IsSigned = false, IsMandatory = true, MandatoryFormats = [4, 8], AllowedValues = [0, 1] },
                    new("timeRecordInterval", Integer) { Size = 2, IsSigned = false },
                    new("numberOfTimes", Integer)
                    {
                        Size = 4,
                        IsSigned = false,
                        IsMandatory = true,
                        MandatoryFormats = [8],
                        MandatoryWhen = g => g.AttributeExists("timeIntervalIndex") && g.ReadInt64Attribute("timeIntervalIndex") == 1,
                        Minimum = 1,
                    },
                    new("startDateTime", Text) { IsMandatory = true, MandatoryFormats = [4, 8], Format = Hdf5TextFormat.DateTime },
                    new("endDateTime", Text) { IsMandatory = true, MandatoryFormats = [4, 8], Format = Hdf5TextFormat.DateTime },
                    new("locationMRN", Text),
                    new("stationURL", Text) { Format = Hdf5TextFormat.HttpUrl },
                ],
                OrderedAttributes = [("minDatasetCurrentSpeed", "maxDatasetCurrentSpeed")],
            },
        ],
    };

    private static bool IsHeightOrDepth(IHdf5Group root) =>
        root.AttributeExists("depthTypeIndex") && root.ReadInt64Attribute("depthTypeIndex") == 1;
}
