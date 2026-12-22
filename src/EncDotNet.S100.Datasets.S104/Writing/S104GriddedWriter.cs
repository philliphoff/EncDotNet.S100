using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Hdf5;

namespace EncDotNet.S100.Datasets.S104.Writing;

/// <summary>
/// Encodes a gridded S-104 dataset as data coding format 2 (regularly
/// gridded data at one or more times), in the S-104 Edition 2.0.0 HDF5
/// layout <see cref="S104DatasetReader"/> reads.
/// </summary>
/// <remarks>
/// <para>
/// The result is an HDF5 tree, independent of any HDF5 library; write it
/// with an HDF5 backend such as <c>PureHdfWriter.Write</c> from
/// <c>EncDotNet.S100.Hdf5.PureHdf</c>.
/// </para>
/// <para>
/// The file follows S-104 Ed 2.0.0 Table 10-2. The root carries the general
/// metadata (Table 12-1): the horizontal CRS (EPSG:4326), the bounding box of
/// the grid, and the vertical datum as an S-100 vertical datum code
/// (<c>verticalCoordinateBase</c> 2, <c>verticalDatumReference</c> 1).
/// <c>Group_F</c> describes the <c>WaterLevel</c> attributes (Table 10-3).
/// The <c>WaterLevel</c> feature container (Table 12-2) carries the
/// <c>axisNames</c> dataset and the grid's sequencing rule, and holds one
/// <c>WaterLevel.01</c> instance (Table 12-3) with the grid origin, spacing
/// and number of points. The instance has a <c>Group_NNN</c> per time step
/// (§10.2.2.5, Table 12-4), in time order, each with a <c>timePoint</c> and a
/// two-dimensional <c>values</c> compound of <c>waterLevelHeight</c> and
/// <c>waterLevelTrend</c> (and <c>uncertainty</c> when any time step has
/// it), <c>numPointsLatitudinal</c> rows by <c>numPointsLongitudinal</c>
/// columns, south row first.
/// </para>
/// <para>
/// The values sit at the grid points, the origin being the south-western
/// point, and each point is the sample point of a neighbourhood extending
/// half a cell each way: the convention S-104 Ed 2.0.0 §7.9.1 says grids
/// should generally use (after S-100 Part 8 §8-5.2.8). The root and instance
/// bounding boxes are therefore the outer cell edges, half a spacing outside
/// the outer grid points, rounded outward to single precision; this is the
/// extent <see cref="S104DatasetReader"/> reads back. The <c>WaterLevel</c>
/// container has no <c>dataOffsetCode</c>: §7.9.1 says it should not be
/// encoded under this convention, and Table 12-2 row 14 makes it optional
/// for data at the grid points. Code 5 (barycentre of cell) is for sample
/// points at the centres of the cells between grid points, so the
/// <c>values</c> array has one row and one column fewer than the grid points
/// (§10.2.2.7, Note). This writer's values are at the grid points, so
/// writing code 5 with a full <c>values</c> array would contradict that
/// rule.
/// </para>
/// </remarks>
public static class S104GriddedWriter
{
    /// <summary>The <c>productSpecification</c> written when the dataset doesn't declare one (S-104 Ed 2.0.0 Table 12-1).</summary>
    public const string ProductSpecification = S104Encoding.ProductSpecification;

    /// <summary>The S-104 fill value for <c>waterLevelHeight</c> (S-104 Ed 2.0.0 Table 10-3).</summary>
    public const float HeightFillValue = S104Encoding.HeightFillValue;

    private const string SpecReference = "S-104 Edition 2.0.0 §10.2";

    // S-104 Ed 2.0.0 §10.2.2.3: the EPSG:4326 axis names, X/longitude first
    // as S-100 Part 10c Table 10c-9 asks for row-major storage.
    internal static readonly string[] AxisNames = ["longitude", "latitude"];

    // S-100 Part 8 Table 8-12: linear sequencing along the first axis named,
    // so longitude varies fastest, matching the row-major values.
    private const string ScanDirection = "longitude,latitude";

    // S-104 Ed 2.0.0 Table 12-3: the scan starts at the lower-left (south-west) node.
    private const string StartSequence = "0,0";

    /// <summary>
    /// Encodes a dataset. All its coverages are time steps of one grid, in
    /// time order with a uniform step of whole seconds (at most 65,535).
    /// </summary>
    /// <param name="dataset">
    /// The dataset. <see cref="S104Dataset.DataCodingFormat"/> must be 2,
    /// <see cref="S104Dataset.VerticalDatum"/> an S-100 vertical datum code,
    /// <see cref="S104Dataset.IssueDate"/>, <see cref="S104Dataset.IssueTime"/>
    /// and <see cref="S104Dataset.WaterLevelTrendThreshold"/> (S-104 Ed 2.0.0
    /// Table 12-1) and <see cref="S104Dataset.DataDynamicity"/> (Table 12-3)
    /// set, and <see cref="S104Dataset.HorizontalCRS"/> 4326 or unset. Each coverage
    /// must have the same origin, spacing and number of points, a positive
    /// spacing, a <see cref="WaterLevelCoverage.StartSequence"/> of
    /// <c>0,0</c> or unset, as many values (and uncertainties, when given) as
    /// nodes, trend codes from 0 to 3 and heights within ±99.99 m or
    /// <see cref="HeightFillValue"/>. A height that isn't a finite number
    /// (such as NaN for land in model output) is written as
    /// <see cref="HeightFillValue"/>, and an uncertainty that isn't as
    /// <see cref="WaterLevelCoverage.UncertaintyFillValue"/>.
    /// <see cref="S104Dataset.AxisOrder"/> and
    /// <see cref="WaterLevelCoverage.GroupPath"/> are ignored.
    /// </param>
    /// <returns>The file's root group.</returns>
    /// <exception cref="ArgumentException">The dataset can't be encoded; the message says why.</exception>
    public static Hdf5WriteGroup Encode(S104Dataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        Validate(dataset);

        var coverages = dataset.Coverages;
        var grid = coverages[0];
        bool withUncertainty = coverages.Any(coverage => coverage.Uncertainties is not null);
        var (west, south, east, north) = S104Encoding.CellBounds(
            grid.OriginLatitude,
            grid.OriginLongitude,
            grid.SpacingLatitudinal,
            grid.SpacingLongitudinal,
            grid.NumPointsLatitudinal,
            grid.NumPointsLongitudinal);

        var root = new Hdf5WriteGroup()
            .SetAttribute("productSpecification", dataset.DeclaredProductSpecification ?? ProductSpecification)
            .SetAttribute("issueDate", dataset.IssueDate ?? string.Empty)
            .SetAttribute("horizontalCRS", 4326)
            .SetAttribute("verticalCS", S104Encoding.HeightVerticalCS)
            .SetEnumAttribute("verticalCoordinateBase", S104VerticalCoordinateBase.VerticalDatum)
            .SetEnumAttribute("verticalDatumReference", S104VerticalDatumReference.S100VerticalDatum)
            .SetAttribute("verticalDatum", dataset.VerticalDatum ?? 0)
            .SetAttribute("westBoundLongitude", west)
            .SetAttribute("eastBoundLongitude", east)
            .SetAttribute("southBoundLatitude", south)
            .SetAttribute("northBoundLatitude", north);
        S104Encoding.SetIfPresent(root, "issueTime", dataset.IssueTime);
        S104Encoding.SetIfPresent(root, "geographicIdentifier", dataset.GeographicIdentifier);
        S104Encoding.SetIfPresent(root, "epoch", dataset.Epoch);
        S104Encoding.SetIfPresent(root, "metadata", dataset.Metadata);
        if (dataset.WaterLevelTrendThreshold is { } threshold)
        {
            root.SetAttribute("waterLevelTrendThreshold", (float)threshold);
        }

        if (dataset.TrendInterval is { } trendInterval)
        {
            root.SetAttribute("trendInterval", (uint)trendInterval);
        }

        S104Encoding.WriteFeatureInformation(root.Group("Group_F"), withUncertainty);

        var (minHeight, maxHeight) = S104Encoding.HeightRange(
            coverages.SelectMany(coverage => coverage.Values.Select(value => value.Height)));
        var waterLevel = root.Group("WaterLevel")
            .SetEnumAttribute("dataCodingFormat", S104DataCodingFormat.RegularGrid)
            .SetAttribute("dimension", (byte)2)
            .SetEnumAttribute("commonPointRule", S104CommonPointRule.All)
            .SetAttribute("horizontalPositionUncertainty", -1.0f)
            .SetAttribute("verticalUncertainty", -1.0f)
            .SetAttribute("timeUncertainty", -1.0f)
            .SetAttribute("numInstances", 1u)
            .SetAttribute("minDatasetHeight", minHeight)
            .SetAttribute("maxDatasetHeight", maxHeight)
            .SetEnumAttribute("sequencingRule.type", S104SequenceType.Linear)
            .SetAttribute("sequencingRule.scanDirection", ScanDirection)
            .SetEnumAttribute("interpolationType", S104InterpolationType.NearestNeighbor)
            .SetDataset("axisNames", AxisNames);
        S104Encoding.SetIfPresent(waterLevel, "methodWaterLevelProduct", dataset.MethodWaterLevelProduct);

        var first = coverages[0].TimePoint;
        var last = coverages[^1].TimePoint;
        var instance = waterLevel.Group("WaterLevel.01")
            .SetAttribute("westBoundLongitude", west)
            .SetAttribute("eastBoundLongitude", east)
            .SetAttribute("southBoundLatitude", south)
            .SetAttribute("northBoundLatitude", north)
            .SetAttribute("numberOfTimes", (uint)coverages.Count);
        if (coverages.Count > 1)
        {
            instance.SetAttribute("timeRecordInterval", (ushort)(coverages[1].TimePoint - first).TotalSeconds);
        }

        instance
            .SetAttribute("dateTimeOfFirstRecord", S104Encoding.FormatDateTime(first))
            .SetAttribute("dateTimeOfLastRecord", S104Encoding.FormatDateTime(last))
            .SetAttribute("numGRP", (uint)coverages.Count);
        if (dataset.DataDynamicity is { } dynamicity)
        {
            instance.SetEnumAttribute("dataDynamicity", (S104DataDynamicity)dynamicity);
        }

        instance
            .SetAttribute("gridOriginLongitude", grid.OriginLongitude)
            .SetAttribute("gridOriginLatitude", grid.OriginLatitude)
            .SetAttribute("gridSpacingLongitudinal", grid.SpacingLongitudinal)
            .SetAttribute("gridSpacingLatitudinal", grid.SpacingLatitudinal)
            .SetAttribute("numPointsLongitudinal", (uint)grid.NumPointsLongitudinal)
            .SetAttribute("numPointsLatitudinal", (uint)grid.NumPointsLatitudinal)
            .SetAttribute("startSequence", StartSequence);

        // S-100 Part 10c §10c-9.7: the suffixes all have the same length, so
        // the groups sort in time order however many there are.
        string groupFormat = new('0', Math.Max(3, coverages.Count.ToString(CultureInfo.InvariantCulture).Length));
        for (int index = 0; index < coverages.Count; index++)
        {
            var coverage = coverages[index];
            var group = instance.Group($"Group_{(index + 1).ToString(groupFormat, CultureInfo.InvariantCulture)}")
                .SetAttribute("timePoint", S104Encoding.FormatDateTime(coverage.TimePoint));
            WriteValues(group, coverage, withUncertainty);
        }

        return root;
    }

    private static void Validate(S104Dataset dataset)
    {
        if (dataset.DataCodingFormat != 2)
        {
            throw Invalid($"Data coding format {dataset.DataCodingFormat} can't be written; only 2 (regular grid) can.");
        }

        if (dataset.VerticalDatum is not { } datum || !VerticalDatums.TryGetLabel(datum, out _))
        {
            throw Invalid(dataset.VerticalDatum is null
                ? "The dataset has no vertical datum; S-104 requires an S-100 vertical datum code."
                : $"Vertical datum {dataset.VerticalDatum} isn't an S-100 vertical datum code.");
        }

        if (dataset.HorizontalCRS is { } crs && crs != 4326)
        {
            throw Invalid($"Horizontal CRS EPSG:{crs} can't be written; the grid must be in WGS 84 (EPSG:4326).");
        }

        if (string.IsNullOrEmpty(dataset.IssueDate))
        {
            throw Invalid("The dataset has no issue date.");
        }

        if (S104Encoding.CheckMetadata(
                dataset.IssueTime, dataset.WaterLevelTrendThreshold, dataset.TrendInterval, dataset.DataDynamicity) is { } problem)
        {
            throw Invalid(problem);
        }

        if (dataset.Coverages.Count == 0)
        {
            throw Invalid("The dataset has no coverages.");
        }

        ValidateGrid(dataset.Coverages[0]);
        ValidateTimes(dataset.Coverages);
        foreach (var coverage in dataset.Coverages)
        {
            ValidateCoverage(coverage, dataset.Coverages[0]);
        }
    }

    private static void ValidateGrid(WaterLevelCoverage grid)
    {
        if (grid.NumPointsLatitudinal < 1 || grid.NumPointsLongitudinal < 1)
        {
            throw Invalid($"The grid has {grid.NumPointsLatitudinal} × {grid.NumPointsLongitudinal} points; it needs at least one each way.");
        }

        if (!double.IsFinite(grid.SpacingLatitudinal) || grid.SpacingLatitudinal <= 0 ||
            !double.IsFinite(grid.SpacingLongitudinal) || grid.SpacingLongitudinal <= 0)
        {
            throw Invalid($"The grid spacing ({grid.SpacingLatitudinal}, {grid.SpacingLongitudinal}) isn't positive; the origin is the south-west node.");
        }

        double northLatitude = grid.OriginLatitude + ((grid.NumPointsLatitudinal - 1) * grid.SpacingLatitudinal);
        double eastLongitude = grid.OriginLongitude + ((grid.NumPointsLongitudinal - 1) * grid.SpacingLongitudinal);
        if (!double.IsFinite(grid.OriginLatitude) || grid.OriginLatitude < -90 || northLatitude > 90 ||
            !double.IsFinite(grid.OriginLongitude) || grid.OriginLongitude < -180 || eastLongitude > 180)
        {
            throw Invalid(
                $"The grid from ({grid.OriginLatitude}, {grid.OriginLongitude}) to ({northLatitude}, {eastLongitude}) " +
                "isn't within latitudes -90 to 90 and longitudes -180 to 180.");
        }
    }

    private static void ValidateTimes(IReadOnlyList<WaterLevelCoverage> coverages)
    {
        if (coverages.Any(coverage => coverage.TimePoint.Kind == DateTimeKind.Local))
        {
            throw Invalid("A coverage has a local time; give the times in UTC.");
        }

        if (coverages.Count < 2)
        {
            return;
        }

        var interval = coverages[1].TimePoint - coverages[0].TimePoint;
        if (interval <= TimeSpan.Zero ||
            interval.Ticks % TimeSpan.TicksPerSecond != 0 ||
            interval.TotalSeconds > ushort.MaxValue)
        {
            throw Invalid($"The time step is {interval}; it needs to be a positive whole number of seconds, at most {ushort.MaxValue}.");
        }

        for (int index = 2; index < coverages.Count; index++)
        {
            if (coverages[index].TimePoint - coverages[index - 1].TimePoint != interval)
            {
                throw Invalid(
                    $"The coverage at {coverages[index].TimePoint:u} isn't {interval} after the one at " +
                    $"{coverages[index - 1].TimePoint:u}; the time step must be uniform.");
            }
        }
    }

    private static void ValidateCoverage(WaterLevelCoverage coverage, WaterLevelCoverage grid)
    {
        var time = coverage.TimePoint.ToString("u", CultureInfo.InvariantCulture);
        if (coverage.OriginLatitude != grid.OriginLatitude ||
            coverage.OriginLongitude != grid.OriginLongitude ||
            coverage.SpacingLatitudinal != grid.SpacingLatitudinal ||
            coverage.SpacingLongitudinal != grid.SpacingLongitudinal ||
            coverage.NumPointsLatitudinal != grid.NumPointsLatitudinal ||
            coverage.NumPointsLongitudinal != grid.NumPointsLongitudinal)
        {
            throw Invalid($"The coverage at {time} isn't on the same grid as the first; every time step shares one grid.");
        }

        if (coverage.StartSequence is { } startSequence && startSequence != StartSequence)
        {
            throw Invalid($"The coverage at {time} starts at '{startSequence}'; only '{StartSequence}' (south-west node first) can be written.");
        }

        long nodes = (long)coverage.NumPointsLatitudinal * coverage.NumPointsLongitudinal;
        if (coverage.Values.LongLength != nodes ||
            (coverage.Uncertainties is { } uncertainties && uncertainties.LongLength != nodes))
        {
            throw Invalid($"The coverage at {time} needs one value (and uncertainty, when given) for each of its {nodes} nodes.");
        }

        foreach (var value in coverage.Values)
        {
            if (value.Trend > 3)
            {
                throw Invalid($"The coverage at {time} has trend code {value.Trend}; the codes are 0 to 3.");
            }

            if (float.IsFinite(value.Height) && value.Height != HeightFillValue && Math.Abs(value.Height) > S104Encoding.HeightLimit)
            {
                throw Invalid($"The coverage at {time} has a height of {value.Height} m, outside ±{S104Encoding.HeightLimit} m.");
            }
        }
    }

    private static void WriteValues(Hdf5WriteGroup group, WaterLevelCoverage coverage, bool withUncertainty)
    {
        ulong rows = (ulong)coverage.NumPointsLatitudinal;
        ulong columns = (ulong)coverage.NumPointsLongitudinal;
        var values = coverage.Values;
        if (withUncertainty)
        {
            var records = new S104Encoding.ValueWithUncertainty[values.Length];
            for (int index = 0; index < values.Length; index++)
            {
                float uncertainty = coverage.Uncertainties?[index] ?? WaterLevelCoverage.UncertaintyFillValue;
                records[index] = new S104Encoding.ValueWithUncertainty
                {
                    WaterLevelHeight = Height(values[index]),
                    WaterLevelTrend = (S104WaterLevelTrend)values[index].Trend,
                    Uncertainty = float.IsFinite(uncertainty) ? uncertainty : WaterLevelCoverage.UncertaintyFillValue,
                };
            }

            group.SetDataset("values", records, rows, columns);
        }
        else
        {
            var records = new S104Encoding.Value[values.Length];
            for (int index = 0; index < values.Length; index++)
            {
                records[index] = new S104Encoding.Value
                {
                    WaterLevelHeight = Height(values[index]),
                    WaterLevelTrend = (S104WaterLevelTrend)values[index].Trend,
                };
            }

            group.SetDataset("values", records, rows, columns);
        }
    }

    private static float Height(WaterLevelValue value) => float.IsFinite(value.Height) ? value.Height : HeightFillValue;

    private static ArgumentException Invalid(string message) =>
        new($"{message} ({SpecReference})", "dataset");
}
