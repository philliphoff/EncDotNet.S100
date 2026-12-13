using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.S111.Writing;

/// <summary>
/// The parts of the S-111 Edition 2.0.0 HDF5 encoding that the station-series
/// and gridded writers share: the feature information group, the vertical
/// reference of the current, the values records, the speed range and the
/// single-precision bounding box.
/// </summary>
internal static class S111Encoding
{
    /// <summary>The <c>productSpecification</c> of S-111 Edition 2.0.0 (S-111 Ed 2.0.0 Table 12-1).</summary>
    internal const string ProductSpecification = "INT.IHO.S-111.2.0";

    /// <summary>
    /// The <c>surfaceCurrentSpeed</c> and <c>surfaceCurrentDirection</c>
    /// fill value (S-111 Ed 2.0.0 Table 10-3).
    /// </summary>
    internal const float FillValue = -9999.0f;

    /// <summary>The largest <c>surfaceCurrentSpeed</c>, in knots (S-111 Ed 2.0.0 Table 10-3, <c>upper</c>).</summary>
    internal const float SpeedLimit = 99.0f;

    /// <summary>
    /// The <c>minDatasetCurrentSpeed</c> and <c>maxDatasetCurrentSpeed</c> of
    /// an unknown speed (S-111 Ed 2.0.0 Table 12-2).
    /// </summary>
    internal const double UnknownSpeed = -1.0;

    /// <summary>The EPSG code of the vertical coordinate system for heights, metres up (S-111 Ed 2.0.0 Table 12-1).</summary>
    internal const int HeightVerticalCS = 6499;

    /// <summary>The axis names of EPSG:4326 as S-111 stores them (S-111 Ed 2.0.0 §10.2.2.3).</summary>
    internal static readonly string[] AxisNames = ["longitude", "latitude"];

    /// <summary>
    /// Formats a time as S-100 writes date-times in HDF5 attributes:
    /// <c>yyyyMMddTHHmmssZ</c>, in UTC.
    /// </summary>
    internal static string FormatDateTime(DateTime utc) =>
        utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    /// <summary>
    /// Writes <c>Group_F</c>: the <c>featureCode</c> dataset and the
    /// <c>SurfaceCurrent</c> feature information rows for speed and
    /// direction, with the values S-111 Ed 2.0.0 Table 10-3 gives
    /// (§10.2.2.2).
    /// </summary>
    internal static void WriteFeatureInformation(Hdf5WriteGroup groupF)
    {
        FeatureAttributeRow[] rows =
        [
            new()
            {
                Code = "surfaceCurrentSpeed",
                Name = "Surface Current Speed",
                UnitOfMeasure = "knot",
                FillValue = FillValue.ToString("0.00", CultureInfo.InvariantCulture),
                Datatype = "H5T_FLOAT",
                Lower = "0.00",
                Upper = "99.00",
                Closure = "geSemiInterval",
            },
            new()
            {
                Code = "surfaceCurrentDirection",
                Name = "Surface Current Direction",
                UnitOfMeasure = "degree",
                FillValue = FillValue.ToString("0.0", CultureInfo.InvariantCulture),
                Datatype = "H5T_FLOAT",
                Lower = "0.0",
                Upper = "359.9",
                Closure = "closedInterval",
            },
        ];

        groupF
            .SetDataset("featureCode", ["SurfaceCurrent"])
            .SetDataset("SurfaceCurrent", rows);
    }

    /// <summary>
    /// Writes the root attributes that place the current in the water column
    /// (S-111 Ed 2.0.0 Table 12-1, rows 26 to 32): <c>depthTypeIndex</c>,
    /// <c>surfaceCurrentDepth</c> and <c>verticalCoordinateBase</c>
    /// (<c>verticalDatum</c>, the only value S-111 allows), and for a height
    /// or depth (<c>depthTypeIndex</c> 1) the <c>verticalCS</c> (6499, metres
    /// up), <c>verticalDatumReference</c> 1 (S-100 vertical datum) and the
    /// <c>verticalDatum</c> the depth is measured from.
    /// </summary>
    internal static void WriteVerticalReference(Hdf5WriteGroup root, S111DepthTypeIndex depthType, float depth, int verticalDatum)
    {
        root.SetEnumAttribute("depthTypeIndex", depthType)
            .SetAttribute("surfaceCurrentDepth", depth);
        if (depthType == S111DepthTypeIndex.HeightOrDepth)
        {
            root.SetAttribute("verticalCS", HeightVerticalCS);
        }

        root.SetEnumAttribute("verticalCoordinateBase", S111VerticalCoordinateBase.VerticalDatum);
        if (depthType == S111DepthTypeIndex.HeightOrDepth)
        {
            root.SetEnumAttribute("verticalDatumReference", S111VerticalDatumReference.S100VerticalDatum)
                .SetAttribute("verticalDatum", verticalDatum);
        }
    }

    /// <summary>
    /// Writes the feature type metadata every data coding format shares
    /// (S-111 Ed 2.0.0 Table 12-2, rows 1 to 10, and row 13), and the
    /// <c>axisNames</c> dataset (§10.2.2.3).
    /// </summary>
    internal static Hdf5WriteGroup WriteFeatureType(
        Hdf5WriteGroup root,
        S111DataCodingFormat dataCodingFormat,
        S111CommonPointRule commonPointRule,
        (double Min, double Max) speedRange,
        string? methodCurrentsProduct)
    {
        var surfaceCurrent = root.Group("SurfaceCurrent")
            .SetEnumAttribute("dataCodingFormat", dataCodingFormat)
            .SetAttribute("dimension", (byte)2)
            .SetEnumAttribute("commonPointRule", commonPointRule)
            .SetEnumAttribute("interpolationType", S111InterpolationType.Discrete)
            .SetAttribute("horizontalPositionUncertainty", -1.0f)
            .SetAttribute("verticalUncertainty", -1.0f)
            .SetAttribute("timeUncertainty", -1.0f)
            .SetAttribute("numInstances", 1u)
            .SetAttribute("minDatasetCurrentSpeed", speedRange.Min)
            .SetAttribute("maxDatasetCurrentSpeed", speedRange.Max)
            .SetDataset("axisNames", AxisNames);
        SetIfPresent(surfaceCurrent, "methodCurrentsProduct", methodCurrentsProduct);
        return surfaceCurrent;
    }

    /// <summary>
    /// Checks the data dynamicity: one of the S-111 Edition 2.0.0 values
    /// (Table 12-10, <c>S104_DataDynamicity</c>, 1 to 10).
    /// </summary>
    /// <returns>Why the value can't be written, or <c>null</c> when it can.</returns>
    internal static string? CheckDataDynamicity(int dynamicity) =>
        Enum.IsDefined((S111DataDynamicity)dynamicity)
            ? null
            : $"Data dynamicity {dynamicity} isn't an S-111 value; S-111 Table 12-10 allows 1 to 10.";

    /// <summary>
    /// Checks the vertical reference of the current (S-111 Ed 2.0.0 Table 12-1
    /// rows 26 to 32, Table 12-11): a depth type of 1 (height or depth, on an
    /// axis directed up from an S-100 vertical datum) or 2 (layer average, a
    /// positive thickness), and a finite depth.
    /// </summary>
    /// <returns>Why the reference can't be written, or <c>null</c> when it can.</returns>
    internal static string? CheckVerticalReference(int depthTypeIndex, float depth, int? verticalDatum)
    {
        if (!Enum.IsDefined((S111DepthTypeIndex)depthTypeIndex))
        {
            return $"Depth type index {depthTypeIndex} isn't an S-111 value; S-111 Table 12-11 allows 1 (height or depth) and 2 (layer average).";
        }

        if (!float.IsFinite(depth))
        {
            return "The surface current depth isn't a finite number.";
        }

        if ((S111DepthTypeIndex)depthTypeIndex == S111DepthTypeIndex.LayerAverage)
        {
            return depth > 0
                ? null
                : $"A layer average needs a positive layer thickness, not {depth.ToString(CultureInfo.InvariantCulture)} m (S-111 Table 12-11).";
        }

        if (verticalDatum is not { } datum)
        {
            return "The dataset has no vertical datum for its height or depth; S-111 Table 12-1 requires verticalDatum when depthTypeIndex is 1.";
        }

        return VerticalDatums.TryGetLabel(datum, out _)
            ? null
            : $"Vertical datum {datum} isn't an S-100 vertical datum code.";
    }

    /// <summary>
    /// Checks one speed and direction: both the fill value, or a speed from 0
    /// to 99 knots and a direction from 0 up to 360 degrees (S-111 Ed 2.0.0
    /// Table 10-3; Annex A: a speed needs a direction and a direction a speed).
    /// </summary>
    internal static bool IsValidValue(float speed, float direction) =>
        (speed == FillValue && direction == FillValue) ||
        (float.IsFinite(speed) && speed >= 0 && speed <= SpeedLimit &&
            float.IsFinite(direction) && direction >= 0 && direction < 360);

    /// <summary>Sets a string attribute when the value isn't null or empty.</summary>
    internal static void SetIfPresent(Hdf5WriteGroup group, string name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            group.SetAttribute(name, value);
        }
    }

    /// <summary>Rounds a bound down to single precision, so the bound stays at or below the value.</summary>
    internal static float Down(double value) => (float)value > value ? MathF.BitDecrement((float)value) : (float)value;

    /// <summary>Rounds a bound up to single precision, so the bound stays at or above the value.</summary>
    internal static float Up(double value) => (float)value < value ? MathF.BitIncrement((float)value) : (float)value;

    /// <summary>
    /// The bounding box of a regular grid in single precision: the outer
    /// cell edges, half a spacing outside the outer grid points, rounded
    /// outward and kept within latitudes −90 to 90 and longitudes −180 to
    /// 180.
    /// </summary>
    /// <remarks>
    /// Each grid point is the sample point of a neighbourhood extending half
    /// a cell each way (S-111 Ed 2.0.0 §7.9, after S-100 Part 8 §8-5.2.8), so the area the
    /// grid covers is its cell extent
    /// (<see cref="GridMetadata.GetCellExtent"/>), the extent the reader
    /// reports, not the box of the grid points.
    /// </remarks>
    /// <param name="originLatitude">The latitude of the south-west grid point.</param>
    /// <param name="originLongitude">The longitude of the south-west grid point.</param>
    /// <param name="spacingLatitudinal">The distance between rows, in degrees.</param>
    /// <param name="spacingLongitudinal">The distance between columns, in degrees.</param>
    /// <param name="numPointsLatitudinal">The number of rows.</param>
    /// <param name="numPointsLongitudinal">The number of columns.</param>
    /// <returns>The west, south, east and north bounds.</returns>
    internal static (float West, float South, float East, float North) CellBounds(
        double originLatitude,
        double originLongitude,
        double spacingLatitudinal,
        double spacingLongitudinal,
        int numPointsLatitudinal,
        int numPointsLongitudinal)
    {
        var cells = GridMetadata.GetCellExtent(
            originLatitude, originLongitude, spacingLatitudinal, spacingLongitudinal, numPointsLatitudinal, numPointsLongitudinal);
        return (
            Math.Max(Down(cells.WestLongitude), -180f),
            Math.Max(Down(cells.SouthLatitude), -90f),
            Math.Min(Up(cells.EastLongitude), 180f),
            Math.Min(Up(cells.NorthLatitude), 90f));
    }

    /// <summary>
    /// The smallest and largest speeds other than the fill value
    /// (<c>minDatasetCurrentSpeed</c> and <c>maxDatasetCurrentSpeed</c>,
    /// S-111 Ed 2.0.0 Table 12-2), in the precision of the values. Either is
    /// −1 (unknown) when there are no speeds; the maximum is also unknown
    /// when it isn't greater than the minimum, as Table 12-2 requires of two
    /// known values.
    /// </summary>
    internal static (double Min, double Max) SpeedRange(IEnumerable<float> speeds)
    {
        float min = float.MaxValue;
        float max = float.MinValue;
        foreach (var speed in speeds)
        {
            if (speed == FillValue || !float.IsFinite(speed))
            {
                continue;
            }

            min = Math.Min(min, speed);
            max = Math.Max(max, speed);
        }

        if (min > max)
        {
            return (UnknownSpeed, UnknownSpeed);
        }

        return (min, max > min ? max : UnknownSpeed);
    }

    /// <summary>A <c>values</c> record (S-111 Ed 2.0.0 §10.2.2.5).</summary>
    internal struct Value
    {
        [Hdf5Member("surfaceCurrentSpeed")] public float SurfaceCurrentSpeed;
        [Hdf5Member("surfaceCurrentDirection")] public float SurfaceCurrentDirection;
    }

    /// <summary>A row of the <c>Group_F/SurfaceCurrent</c> dataset (S-111 Ed 2.0.0 Table 10-3).</summary>
    private struct FeatureAttributeRow
    {
        [Hdf5Member("code")] public string Code;
        [Hdf5Member("name")] public string Name;
        [Hdf5Member("uom.name")] public string UnitOfMeasure;
        [Hdf5Member("fillValue")] public string FillValue;
        [Hdf5Member("datatype")] public string Datatype;
        [Hdf5Member("lower")] public string Lower;
        [Hdf5Member("upper")] public string Upper;
        [Hdf5Member("closure")] public string Closure;
    }
}
