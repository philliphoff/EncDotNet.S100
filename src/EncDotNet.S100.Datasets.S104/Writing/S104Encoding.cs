using System.Globalization;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.S104.Writing;

/// <summary>
/// The parts of the S-104 Edition 2.0.0 HDF5 encoding that the station-series
/// and gridded writers share: the feature information group, the values
/// records, the fill values and the single-precision bounding box.
/// </summary>
internal static class S104Encoding
{
    /// <summary>The <c>productSpecification</c> of S-104 Edition 2.0.0 (S-104 Ed 2.0.0 Table 12-1).</summary>
    internal const string ProductSpecification = "INT.IHO.S-104.2.0";

    /// <summary>The <c>waterLevelHeight</c> fill value (S-104 Ed 2.0.0 Table 10-3).</summary>
    internal const float HeightFillValue = -9999.0f;

    /// <summary>
    /// The <c>waterLevelHeight</c> bounds, ±99.99 m (S-104 Ed 2.0.0 Table 10-3,
    /// <c>lower</c> and <c>upper</c>).
    /// </summary>
    internal const float HeightLimit = 99.99f;

    /// <summary>The EPSG code of the vertical coordinate system for heights, metres up (S-104 Ed 2.0.0 Table 12-1).</summary>
    internal const int HeightVerticalCS = 6499;

    /// <summary>
    /// Formats a time as S-100 writes date-times in HDF5 attributes:
    /// <c>yyyyMMddTHHmmssZ</c>, in UTC.
    /// </summary>
    internal static string FormatDateTime(DateTime utc) =>
        utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    /// <summary>
    /// Writes <c>Group_F</c>: the <c>featureCode</c> dataset and the
    /// <c>WaterLevel</c> feature information rows, with the values S-104
    /// Ed 2.0.0 Table 10-3 requires (§10.2.2.2).
    /// </summary>
    internal static void WriteFeatureInformation(Hdf5WriteGroup groupF, bool withUncertainty)
    {
        List<FeatureAttributeRow> rows =
        [
            new()
            {
                Code = "waterLevelHeight",
                Name = "Water Level Height",
                UnitOfMeasure = "metre",
                FillValue = HeightFillValue.ToString("0.00", CultureInfo.InvariantCulture),
                Datatype = "H5T_FLOAT",
                Lower = "-99.99",
                Upper = "99.99",
                Closure = "closedInterval",
            },
            new()
            {
                Code = "waterLevelTrend",
                Name = "Water Level Trend",
                UnitOfMeasure = string.Empty,
                FillValue = "0",
                Datatype = "H5T_ENUM",
                Lower = string.Empty,
                Upper = string.Empty,
                Closure = string.Empty,
            },
        ];
        if (withUncertainty)
        {
            rows.Add(new()
            {
                Code = "uncertainty",
                Name = "Uncertainty",
                UnitOfMeasure = "metre",
                FillValue = "-1.00",
                Datatype = "H5T_FLOAT",
                Lower = "0.00",
                Upper = "99.99",
                Closure = "closedInterval",
            });
        }

        groupF
            .SetDataset("featureCode", ["WaterLevel"])
            .SetDataset("WaterLevel", rows.ToArray());
    }

    /// <summary>
    /// Checks the metadata S-104 Ed 2.0.0 makes mandatory beyond the issue
    /// date and vertical datum: the root <c>issueTime</c> and
    /// <c>waterLevelTrendThreshold</c> (Table 12-1) and the instance
    /// <c>dataDynamicity</c> (Table 12-3), plus the ranges of the threshold
    /// and the optional <c>trendInterval</c>. Data dynamicity must be one of
    /// the Edition 2.0.0 values (Table 12-10): hindcast (4), which earlier
    /// editions defined, is refused, although the reader still accepts it.
    /// </summary>
    /// <returns>Why the metadata can't be written, or <c>null</c> when it can.</returns>
    internal static string? CheckMetadata(string? issueTime, double? waterLevelTrendThreshold, int? trendInterval, int? dataDynamicity)
    {
        if (string.IsNullOrEmpty(issueTime))
        {
            return "The dataset has no issue time; S-104 Table 12-1 requires issueTime.";
        }

        if (waterLevelTrendThreshold is not { } threshold)
        {
            return "The dataset has no water level trend threshold; S-104 Table 12-1 requires waterLevelTrendThreshold.";
        }

        if (!(double.IsFinite(threshold) && threshold >= 0))
        {
            return $"Water level trend threshold {threshold} isn't a rate of zero or more.";
        }

        if (trendInterval is { } interval && interval < 0)
        {
            return $"Trend interval {interval} isn't a number of minutes.";
        }

        if (dataDynamicity is not { } dynamicity)
        {
            return "The dataset has no data dynamicity; S-104 Table 12-3 requires dataDynamicity.";
        }

        if (dynamicity == (int)S104DataDynamicity.HydrodynamicHindcast)
        {
            return "Data dynamicity 4 (hydrodynamic hindcast) was dropped in Edition 2.0.0; S-104 Table 12-10 allows 1, 2, 3 and 5.";
        }

        if (!Enum.IsDefined((S104DataDynamicity)dynamicity))
        {
            return $"Data dynamicity {dynamicity} isn't an S-104 value; S-104 Table 12-10 allows 1, 2, 3 and 5.";
        }

        return null;
    }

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
    /// a cell each way (S-104 Ed 2.0.0 §7.9.1, after S-100 Part 8 §8-5.2.8), so the area the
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
    /// The smallest and largest heights other than the fill value, or the
    /// fill value twice when there are none (<c>minDatasetHeight</c> and
    /// <c>maxDatasetHeight</c>, S-104 Ed 2.0.0 Table 12-2).
    /// </summary>
    internal static (float Min, float Max) HeightRange(IEnumerable<float> heights)
    {
        float min = float.MaxValue;
        float max = float.MinValue;
        foreach (var height in heights)
        {
            if (height == HeightFillValue || !float.IsFinite(height))
            {
                continue;
            }

            min = Math.Min(min, height);
            max = Math.Max(max, height);
        }

        return min <= max ? (min, max) : (HeightFillValue, HeightFillValue);
    }

    /// <summary>A <c>values</c> record without uncertainty (S-104 Ed 2.0.0 §10.2.2.5).</summary>
    internal struct Value
    {
        [Hdf5Member("waterLevelHeight")] public float WaterLevelHeight;
        [Hdf5Member("waterLevelTrend")] public S104WaterLevelTrend WaterLevelTrend;
    }

    /// <summary>A <c>values</c> record with the optional uncertainty (S-104 Ed 2.0.0 §10.2.2.5, Table 10-3).</summary>
    internal struct ValueWithUncertainty
    {
        [Hdf5Member("waterLevelHeight")] public float WaterLevelHeight;
        [Hdf5Member("waterLevelTrend")] public S104WaterLevelTrend WaterLevelTrend;
        [Hdf5Member("uncertainty")] public float Uncertainty;
    }

    /// <summary>A row of the <c>Group_F/WaterLevel</c> dataset (S-104 Ed 2.0.0 Table 10-3).</summary>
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
