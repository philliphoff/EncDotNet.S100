using System.Globalization;
using EncDotNet.S100.Hdf5;

namespace EncDotNet.S100.Datasets.S111.Writing;

/// <summary>
/// Encodes a gridded S-111 dataset as data coding format 2 (regularly
/// gridded data at one or more times), in the S-111 Edition 2.0.0 HDF5
/// layout <see cref="S111DatasetReader"/> reads.
/// </summary>
/// <remarks>
/// <para>
/// The result is an HDF5 tree, independent of any HDF5 library; write it
/// with an HDF5 backend such as <c>PureHdfWriter.Write</c> from
/// <c>EncDotNet.S100.Hdf5.PureHdf</c>.
/// </para>
/// <para>
/// The file follows S-111 Ed 2.0.0 Table 10-2. The root carries the general
/// metadata (Table 12-1): the horizontal CRS (EPSG:4326), the bounding box of
/// the grid, the issue date and time, and where the current is in the water
/// column (<c>depthTypeIndex</c>, <c>surfaceCurrentDepth</c>,
/// <c>verticalCoordinateBase</c> 2 and, for a height or depth, the
/// <c>verticalCS</c> and the S-100 <c>verticalDatum</c> it is measured
/// from). <c>Group_F</c> describes speed and direction (Table 10-3). The
/// <c>SurfaceCurrent</c> feature container (Table 12-2) carries the
/// <c>axisNames</c> dataset and the grid's sequencing rule, and holds one
/// <c>SurfaceCurrent.01</c> instance (Table 12-3) with the
/// <c>dataDynamicity</c>, the grid origin, spacing and number of points.
/// The instance has a <c>Group_NNN</c> per time step (§10.2.2.5, Table 12-4),
/// in time order, each with a <c>timePoint</c> and a two-dimensional
/// <c>values</c> compound of <c>surfaceCurrentSpeed</c> (knots) and
/// <c>surfaceCurrentDirection</c> (degrees clockwise from true north, toward
/// which the current flows), <c>numPointsLatitudinal</c> rows by
/// <c>numPointsLongitudinal</c> columns, south row first.
/// </para>
/// <para>
/// The values sit at the grid points, the origin being the south-western
/// point, and each point is the sample point of a neighbourhood extending
/// half a cell each way: the convention S-111 Ed 2.0.0 §7.9 says grids
/// should generally use (after S-100 Part 8 §8-5.2.8). The root and instance
/// bounding boxes are therefore the outer cell edges, half a spacing outside
/// the outer grid points, rounded outward to single precision; this is the
/// extent <see cref="S111DatasetReader"/> reads back. The
/// <c>SurfaceCurrent</c> container has no <c>dataOffsetCode</c>: §7.9 says
/// it should not be encoded under this convention, and Table 12-2 row 14
/// makes it optional for data at the grid points. Code 5 (barycentre of
/// cell) is for sample points at the centres of the cells between grid
/// points, so the <c>values</c> array has one row and one column fewer than
/// the grid points (§7.9; S-104 Ed 2.0.0 §10.2.2.7, Note, states the same).
/// This writer's values are at the grid points, so writing code 5 with a
/// full <c>values</c> array would contradict that rule.
/// </para>
/// </remarks>
public static class S111GriddedWriter
{
    /// <summary>The <c>productSpecification</c> written when the dataset doesn't declare one (S-111 Ed 2.0.0 Table 12-1).</summary>
    public const string ProductSpecification = S111Encoding.ProductSpecification;

    /// <summary>The S-111 fill value for <c>surfaceCurrentSpeed</c> and <c>surfaceCurrentDirection</c> (S-111 Ed 2.0.0 Table 10-3).</summary>
    public const float FillValue = S111Encoding.FillValue;

    private const string SpecReference = "S-111 Edition 2.0.0 §10.2";

    // S-100 Part 8 Table 8-12: linear sequencing along the first axis named,
    // so longitude varies fastest, matching the row-major values (S-111
    // Ed 2.0.0 Table 12-2 row 12).
    private const string ScanDirection = "longitude,latitude";

    // S-111 Ed 2.0.0 Table 12-3 row 17: the scan starts at the lower-left (south-west) node.
    private const string StartSequence = "0,0";

    /// <summary>
    /// Encodes a dataset. All its coverages are time steps of one grid, in
    /// time order with a uniform step of whole seconds (at most 65,535).
    /// </summary>
    /// <param name="dataset">
    /// The dataset. <see cref="S111Dataset.DataCodingFormat"/> must be 2;
    /// <see cref="S111Dataset.IssueDate"/>, <see cref="S111Dataset.IssueTime"/>,
    /// <see cref="S111Dataset.DepthTypeIndex"/> (1 or 2) and
    /// <see cref="S111Dataset.SurfaceCurrentDepth"/> (S-111 Ed 2.0.0
    /// Table 12-1) and <see cref="S111Dataset.DataDynamicity"/> (1 to 10,
    /// Table 12-3) set; <see cref="S111Dataset.VerticalDatum"/> an S-100
    /// vertical datum code when the depth type is 1 (height or depth), and
    /// the depth a positive thickness when it is 2 (layer average); and
    /// <see cref="S111Dataset.HorizontalCRS"/> 4326 or unset. Each coverage
    /// must have the same origin, spacing and number of points, a positive
    /// spacing, a <see cref="SurfaceCurrentCoverage.StartSequence"/> of
    /// <c>0,0</c> or unset, and as many values as nodes. Each value is
    /// either missing in both speed and direction (the fill value, or NaN,
    /// which is written as <see cref="FillValue"/>), or has a speed from 0
    /// to 99 knots and a direction from 0 up to 360 degrees.
    /// <see cref="S111Dataset.TypeOfCurrentData"/> (an Edition 1.x
    /// attribute), <see cref="S111Dataset.AxisOrder"/> and
    /// <see cref="SurfaceCurrentCoverage.GroupPath"/> are ignored.
    /// </param>
    /// <returns>The file's root group.</returns>
    /// <exception cref="ArgumentException">The dataset can't be encoded; the message says why.</exception>
    public static Hdf5WriteGroup Encode(S111Dataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        Validate(dataset);

        var coverages = dataset.Coverages;
        var grid = coverages[0];
        var (west, south, east, north) = S111Encoding.CellBounds(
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
            .SetAttribute("westBoundLongitude", west)
            .SetAttribute("eastBoundLongitude", east)
            .SetAttribute("southBoundLatitude", south)
            .SetAttribute("northBoundLatitude", north);
        S111Encoding.SetIfPresent(root, "issueTime", dataset.IssueTime);
        S111Encoding.SetIfPresent(root, "geographicIdentifier", dataset.GeographicIdentifier);
        S111Encoding.SetIfPresent(root, "epoch", dataset.Epoch);
        S111Encoding.SetIfPresent(root, "metadata", dataset.Metadata);
        S111Encoding.WriteVerticalReference(
            root,
            (S111DepthTypeIndex)(dataset.DepthTypeIndex ?? 0),
            dataset.SurfaceCurrentDepth ?? 0,
            dataset.VerticalDatum ?? 0);

        S111Encoding.WriteFeatureInformation(root.Group("Group_F"));

        var surfaceCurrent = S111Encoding.WriteFeatureType(
                root,
                S111DataCodingFormat.RegularGrid,
                S111CommonPointRule.High,
                S111Encoding.SpeedRange(coverages.SelectMany(coverage => coverage.Values.Select(value => value.Speed))),
                dataset.MethodCurrentsProduct)
            .SetEnumAttribute("sequencingRule.type", S111SequenceType.Linear)
            .SetAttribute("sequencingRule.scanDirection", ScanDirection);

        var first = coverages[0].TimePoint;
        var last = coverages[^1].TimePoint;
        var instance = surfaceCurrent.Group("SurfaceCurrent.01")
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
            .SetAttribute("dateTimeOfFirstRecord", S111Encoding.FormatDateTime(first))
            .SetAttribute("dateTimeOfLastRecord", S111Encoding.FormatDateTime(last))
            .SetAttribute("numGRP", (uint)coverages.Count)
            .SetEnumAttribute("dataDynamicity", (S111DataDynamicity)(dataset.DataDynamicity ?? 0))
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
                .SetAttribute("timePoint", S111Encoding.FormatDateTime(coverage.TimePoint));
            WriteValues(group, coverage);
        }

        return root;
    }

    private static void Validate(S111Dataset dataset)
    {
        if (dataset.DataCodingFormat != 2)
        {
            throw Invalid($"Data coding format {dataset.DataCodingFormat} can't be written; only 2 (regular grid) can.");
        }

        if (dataset.HorizontalCRS is { } crs && crs != 4326)
        {
            throw Invalid($"Horizontal CRS EPSG:{crs} can't be written; the grid must be in WGS 84 (EPSG:4326).");
        }

        if (string.IsNullOrEmpty(dataset.IssueDate))
        {
            throw Invalid("The dataset has no issue date.");
        }

        if (string.IsNullOrEmpty(dataset.IssueTime))
        {
            throw Invalid("The dataset has no issue time; S-111 Table 12-1 requires issueTime.");
        }

        if (dataset.DepthTypeIndex is not { } depthType)
        {
            throw Invalid("The dataset has no depth type; S-111 Table 12-1 requires depthTypeIndex.");
        }

        if (dataset.SurfaceCurrentDepth is not { } depth)
        {
            throw Invalid("The dataset has no surface current depth; S-111 Table 12-1 requires surfaceCurrentDepth.");
        }

        if (S111Encoding.CheckVerticalReference(depthType, depth, dataset.VerticalDatum) is { } vertical)
        {
            throw Invalid(vertical);
        }

        if (dataset.DataDynamicity is not { } dynamicity)
        {
            throw Invalid("The dataset has no data dynamicity; S-111 Table 12-3 requires dataDynamicity.");
        }

        if (S111Encoding.CheckDataDynamicity(dynamicity) is { } problem)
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

    private static void ValidateGrid(SurfaceCurrentCoverage grid)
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

    private static void ValidateTimes(IReadOnlyList<SurfaceCurrentCoverage> coverages)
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

    private static void ValidateCoverage(SurfaceCurrentCoverage coverage, SurfaceCurrentCoverage grid)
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
        if (coverage.Values.LongLength != nodes)
        {
            throw Invalid($"The coverage at {time} needs one value for each of its {nodes} nodes.");
        }

        var values = coverage.Values;
        for (int index = 0; index < values.Length; index++)
        {
            var (speed, direction) = Encoded(values[index]);
            if (!S111Encoding.IsValidValue(speed, direction))
            {
                throw Invalid(
                    string.Create(CultureInfo.InvariantCulture,
                        $"The coverage at {time} has speed {values[index].Speed} kn and direction {values[index].Direction}° at node {index}; " +
                        $"a value needs a speed from 0 to {S111Encoding.SpeedLimit} knots and a direction from 0 up to 360 degrees, or neither."));
            }
        }
    }

    private static void WriteValues(Hdf5WriteGroup group, SurfaceCurrentCoverage coverage)
    {
        var values = coverage.Values;
        var records = new S111Encoding.Value[values.Length];
        for (int index = 0; index < values.Length; index++)
        {
            var (speed, direction) = Encoded(values[index]);
            records[index] = new S111Encoding.Value { SurfaceCurrentSpeed = speed, SurfaceCurrentDirection = direction };
        }

        group.SetDataset("values", records, (ulong)coverage.NumPointsLatitudinal, (ulong)coverage.NumPointsLongitudinal);
    }

    // A value missing in both speed and direction (NaN, as model output marks
    // land) is written as the fill value in both.
    private static (float Speed, float Direction) Encoded(SurfaceCurrentValue value) =>
        float.IsNaN(value.Speed) && float.IsNaN(value.Direction)
            ? (FillValue, FillValue)
            : (value.Speed, value.Direction);

    private static ArgumentException Invalid(string message) =>
        new($"{message} ({SpecReference})", "dataset");
}
