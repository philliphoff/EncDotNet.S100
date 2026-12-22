using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S104.Validation;

/// <summary>
/// What S-104 Ed 2.0.0 §10.2 and §12.3 say about the HDF5 encoding, for the
/// generic S-158:100 Part 10c checks (<see cref="S158Part100Hdf5Rules"/>).
/// </summary>
public static class S104Hdf5Profile
{
    private const Hdf5TypeClass Text = Hdf5TypeClass.String;
    private const Hdf5TypeClass Integer = Hdf5TypeClass.Integer;
    private const Hdf5TypeClass Float = Hdf5TypeClass.Float;
    private const Hdf5TypeClass Enumeration = Hdf5TypeClass.Enumeration;

    /// <summary>The profile of S-104 Ed 2.0.0.</summary>
    public static Hdf5ProductProfile Default { get; } = new()
    {
        Product = "S-104",
        Edition = new Version(2, 0),
        // Table 12-1.
        RootAttributes =
        [
            .. Wgs84TimeSeriesTables.RootAttributes,
            new("verticalCS", Integer) { Size = 4, IsMandatory = true, AllowedValues = [6498, 6499] },
            new("verticalDatumReference", Enumeration) { IsMandatory = true, AllowedValues = [1, 2] },
            new("verticalDatum", Integer) { Size = 4, IsMandatory = true },
            new("waterLevelTrendThreshold", Float) { Size = 4, IsMandatory = true, Minimum = 0 },
            new("trendInterval", Integer) { Size = 4, IsSigned = false },
            new("verticalDatumEpoch", Text),
        ],
        IsHorizontalCrsAllowed = Wgs84TimeSeriesTables.IsHorizontalCrsAllowed,
        AllowedHorizontalCrs = Wgs84TimeSeriesTables.AllowedHorizontalCrs,
        // Table 12-8.
        VerticalDatums = [.. Enumerable.Range(1, 30).Select(d => (long)d), 44, 46],
        // Table 12-1: "accurate only to two decimal places".
        RootBoundsTolerance = 0.01,
        Features =
        [
            new()
            {
                Code = "WaterLevel",
                // Table 12-2 row 1: only the regular grid.
                DataCodingFormats = [2],
                // Table 10-3.
                Attributes =
                [
                    new("waterLevelHeight", Float, IsMandatory: true) { FillValue = -9999, Lower = -99.99, Upper = 99.99 },
                    new("waterLevelTrend", Enumeration, IsMandatory: true) { FillValue = 0, Lower = 1, Upper = 3 },
                    new("uncertainty", Float, IsMandatory: false) { FillValue = -1, Lower = 0, Upper = 99.99 },
                ],
                // Table 12-2.
                ContainerAttributes =
                [
                    .. Wgs84TimeSeriesTables.ContainerAttributes,
                    new("methodWaterLevelProduct", Text),
                    new("minDatasetHeight", Float) { Size = 4, IsMandatory = true },
                    new("maxDatasetHeight", Float) { Size = 4, IsMandatory = true },
                    new("sequencingRule.type", Enumeration) { IsMandatory = true, MandatoryFormats = [2], AllowedValues = [1] },
                    new("interpolationType", Enumeration) { IsMandatory = true, MandatoryFormats = [2], AllowedValues = [1] },
                ],
                // Table 12-3.
                InstanceAttributes =
                [
                    .. Wgs84TimeSeriesTables.InstanceAttributes,
                    new("numberOfTimes", Integer) { Size = 4, IsSigned = false, IsMandatory = true, Minimum = 1 },
                    new("dateTimeOfFirstRecord", Text) { IsMandatory = true, Format = Hdf5TextFormat.DateTime },
                    new("dateTimeOfLastRecord", Text) { IsMandatory = true, Format = Hdf5TextFormat.DateTime },
                    new("dataDynamicity", Enumeration) { IsMandatory = true, AllowedValues = [1, 2, 3, 5] },
                    new("verticalDatumEpoch", Text),
                    new("verticalDatum", Integer) { Size = 4 },
                ],
                // Table 12-4.
                ValuesGroupAttributes =
                [
                    new("timePoint", Text) { IsMandatory = true, MandatoryFormats = [1, 2, 3, 4, 5, 6, 7], Format = Hdf5TextFormat.DateTime },
                    new("waterLevelTrendThreshold", Float) { Size = 4, Minimum = 0 },
                    new("trendInterval", Integer) { Size = 4, IsSigned = false },
                ],
                OrderedAttributes = [("minDatasetHeight", "maxDatasetHeight")],
                InstanceMayUseDatasetBounds = true,
            },
        ],
    };
}
