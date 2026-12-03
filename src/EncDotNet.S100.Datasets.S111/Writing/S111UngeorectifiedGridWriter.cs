using System.Globalization;
using EncDotNet.S100.Hdf5;

namespace EncDotNet.S100.Datasets.S111.Writing;

/// <summary>
/// Encodes the nodes of a curvilinear grid or an unstructured mesh as S-111
/// data coding format 3 (ungeorectified gridded data or point set data at one
/// or more times), in the S-111 Edition 2.0.0 HDF5 layout
/// <see cref="S111DatasetReader"/> reads.
/// </summary>
/// <remarks>
/// <para>
/// The result is an HDF5 tree, independent of any HDF5 library; write it
/// with an HDF5 backend such as <c>PureHdfWriter.Write</c> from
/// <c>EncDotNet.S100.Hdf5.PureHdf</c>.
/// </para>
/// <para>
/// S-111 Ed 2.0.0 Table 10-1 and Table 4-1 type (c) cover "ungeorectified
/// gridded data or point set data", and the ungeorectified grid of clause 3
/// "includes triangular and curvilinear coordinate grids whose node positions
/// cannot be calculated from the positions of other nodes". Each node keeps
/// its own position: no value is interpolated.
/// </para>
/// <para>
/// The root carries the general metadata as <see cref="S111GriddedWriter"/>
/// writes it (Table 12-1), with the bounding box of the nodes. The
/// <c>SurfaceCurrent</c> feature container (Table 12-2) has
/// <c>dataCodingFormat</c> 3, <c>commonPointRule</c> 3 (high, as Table 12-2
/// recommends), <c>interpolationType</c> 10 (discrete, row 11 for format 3)
/// and the <c>axisNames</c> dataset, and holds one <c>SurfaceCurrent.01</c>
/// instance (Table 12-3) with <c>numberOfNodes</c> (row 11 for format 3),
/// the times and <c>dataDynamicity</c>. The instance's
/// <c>Positioning/geometryValues</c> (§10.2.2.6, Table 10-4; S-100 Part 10c
/// Table 10c-16) lists the node positions, its components named as
/// <c>axisNames</c> (longitude, latitude). Each <c>Group_NNN</c> is one time
/// step (§10.2.2.5, Table 12-4), in time order, with a <c>timePoint</c> and a
/// one-dimensional <c>values</c> compound of <c>surfaceCurrentSpeed</c>
/// (knots) and <c>surfaceCurrentDirection</c> (degrees true, toward which the
/// current flows), one record per node in the order of the positions
/// (Table 10-5: numROWS = numberOfNodes, numCOLS = 1).
/// </para>
/// </remarks>
public static class S111UngeorectifiedGridWriter
{
    /// <summary>The <c>productSpecification</c> written when the dataset doesn't declare one (S-111 Ed 2.0.0 Table 12-1).</summary>
    public const string ProductSpecification = S111Encoding.ProductSpecification;

    /// <summary>The S-111 fill value for <c>surfaceCurrentSpeed</c> and <c>surfaceCurrentDirection</c> (S-111 Ed 2.0.0 Table 10-3).</summary>
    public const float FillValue = S111Encoding.FillValue;

    private const string SpecReference = "S-111 Edition 2.0.0 §10.2";

    /// <summary>
    /// Encodes a dataset whose stations are the nodes of one ungeorectified
    /// grid or point set, all sampled at the same times.
    /// </summary>
    /// <param name="dataset">
    /// The dataset. <see cref="S111StationSeriesDataset.DataCodingFormat"/>
    /// must be 3; <see cref="S111StationSeriesDataset.IssueDate"/>,
    /// <see cref="S111StationSeriesDataset.IssueTime"/>,
    /// <see cref="S111StationSeriesDataset.DepthTypeIndex"/> (1 or 2) and
    /// <see cref="S111StationSeriesDataset.SurfaceCurrentDepth"/> (S-111
    /// Ed 2.0.0 Table 12-1) and
    /// <see cref="S111StationSeriesDataset.DataDynamicity"/> (1 to 10,
    /// Table 12-3) set; <see cref="S111StationSeriesDataset.VerticalDatum"/>
    /// an S-100 vertical datum code when the depth type is 1; and
    /// <see cref="S111StationSeriesDataset.HorizontalCRS"/> 4326 or unset.
    /// Every station is a node with a position in WGS 84 and the same times
    /// (<see cref="SurfaceCurrentStation.TimeAt"/>), in increasing order and
    /// in UTC, each a whole second. Each value is either missing in both
    /// speed and direction (the fill value, or NaN, which is written as
    /// <see cref="FillValue"/>), or has a speed from 0 to 99 knots and a
    /// direction from 0 up to 360 degrees. Station identifiers and names,
    /// <see cref="S111StationSeriesDataset.TypeOfCurrentData"/>,
    /// <see cref="S111StationSeriesDataset.AxisOrder"/>,
    /// <see cref="S111StationSeriesDataset.MinTime"/> and
    /// <see cref="S111StationSeriesDataset.MaxTime"/> are ignored: format 3
    /// identifies a node by its position in <c>geometryValues</c>.
    /// </param>
    /// <returns>The file's root group.</returns>
    /// <exception cref="ArgumentException">The dataset can't be encoded; the message says why.</exception>
    public static Hdf5WriteGroup Encode(S111StationSeriesDataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        var times = Validate(dataset);

        var nodes = dataset.Stations;
        float west = S111Encoding.Down(nodes.Min(node => node.Longitude));
        float south = S111Encoding.Down(nodes.Min(node => node.Latitude));
        float east = S111Encoding.Up(nodes.Max(node => node.Longitude));
        float north = S111Encoding.Up(nodes.Max(node => node.Latitude));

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
            S111DataCodingFormat.UngeorectifiedGrid,
            S111CommonPointRule.High,
            S111Encoding.SpeedRange(nodes.SelectMany(node => node.SpeedsKnots)),
            dataset.MethodCurrentsProduct);

        var instance = surfaceCurrent.Group("SurfaceCurrent.01")
            .SetAttribute("westBoundLongitude", west)
            .SetAttribute("eastBoundLongitude", east)
            .SetAttribute("southBoundLatitude", south)
            .SetAttribute("northBoundLatitude", north)
            .SetAttribute("numberOfTimes", (uint)times.Count);
        if (UniformInterval(times) is { } interval)
        {
            instance.SetAttribute("timeRecordInterval", (ushort)interval.TotalSeconds);
        }

        instance
            .SetAttribute("dateTimeOfFirstRecord", S111Encoding.FormatDateTime(times[0]))
            .SetAttribute("dateTimeOfLastRecord", S111Encoding.FormatDateTime(times[^1]))
            .SetAttribute("numGRP", (uint)times.Count)
            .SetEnumAttribute("dataDynamicity", (S111DataDynamicity)(dataset.DataDynamicity ?? 0))
            .SetAttribute("numberOfNodes", (uint)nodes.Count);

        var positions = new GeometryValue[nodes.Count];
        for (int index = 0; index < nodes.Count; index++)
        {
            positions[index] = new GeometryValue { Longitude = nodes[index].Longitude, Latitude = nodes[index].Latitude };
        }

        instance.Group("Positioning").SetDataset("geometryValues", positions);

        // S-100 Part 10c §10c-9.7: the suffixes all have the same length, so
        // the groups sort in time order however many there are.
        string groupFormat = new('0', Math.Max(3, times.Count.ToString(CultureInfo.InvariantCulture).Length));
        for (int time = 0; time < times.Count; time++)
        {
            var records = new S111Encoding.Value[nodes.Count];
            for (int node = 0; node < nodes.Count; node++)
            {
                var (speed, direction) = Encoded(nodes[node].SpeedsKnots[time], nodes[node].DirectionsDegreesTrue[time]);
                records[node] = new S111Encoding.Value { SurfaceCurrentSpeed = speed, SurfaceCurrentDirection = direction };
            }

            instance.Group($"Group_{(time + 1).ToString(groupFormat, CultureInfo.InvariantCulture)}")
                .SetAttribute("timePoint", S111Encoding.FormatDateTime(times[time]))
                .SetDataset("values", records);
        }

        return root;
    }

    private static IReadOnlyList<DateTime> Validate(S111StationSeriesDataset dataset)
    {
        if (dataset.DataCodingFormat != 3)
        {
            throw Invalid($"Data coding format {dataset.DataCodingFormat} can't be written; only 3 (ungeorectified grid) can.");
        }

        if (dataset.HorizontalCRS is { } crs && crs != 4326)
        {
            throw Invalid($"Horizontal CRS EPSG:{crs} can't be written; node positions must be in WGS 84 (EPSG:4326).");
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

        if (dataset.Stations.Count == 0)
        {
            throw Invalid("The dataset has no nodes.");
        }

        var first = dataset.Stations[0];
        if (first.NumberOfTimes < 1)
        {
            throw Invalid("The nodes have no times.");
        }

        var times = Enumerable.Range(0, first.NumberOfTimes).Select(first.TimeAt).ToArray();
        ValidateTimes(times);
        for (int index = 0; index < dataset.Stations.Count; index++)
        {
            ValidateNode(dataset.Stations[index], index, times);
        }

        return times;
    }

    private static void ValidateTimes(DateTime[] times)
    {
        if (times.Any(time => time.Kind == DateTimeKind.Local))
        {
            throw Invalid("A time is local; give the times in UTC.");
        }

        if (times.Any(time => time.Ticks % TimeSpan.TicksPerSecond != 0))
        {
            throw Invalid("A time has a fraction of a second; timePoint holds whole seconds.");
        }

        for (int index = 1; index < times.Length; index++)
        {
            if (times[index] <= times[index - 1])
            {
                throw Invalid($"The time {times[index]:u} doesn't follow {times[index - 1]:u}; the times must increase.");
            }
        }
    }

    private static void ValidateNode(SurfaceCurrentStation node, int index, DateTime[] times)
    {
        if (node.NumberOfTimes != times.Length ||
            node.SpeedsKnots.Length != times.Length ||
            node.DirectionsDegreesTrue.Length != times.Length)
        {
            throw Invalid($"Node {index} needs a speed and a direction at each of the {times.Length} times.");
        }

        for (int time = 0; time < times.Length; time++)
        {
            if (node.TimeAt(time) != times[time])
            {
                throw Invalid($"Node {index} has time {node.TimeAt(time):u} where the first node has {times[time]:u}; every node shares the times.");
            }

            var (speed, direction) = Encoded(node.SpeedsKnots[time], node.DirectionsDegreesTrue[time]);
            if (!S111Encoding.IsValidValue(speed, direction))
            {
                throw Invalid(
                    string.Create(CultureInfo.InvariantCulture,
                        $"Node {index} has speed {node.SpeedsKnots[time]} kn and direction {node.DirectionsDegreesTrue[time]}° at {times[time]:u}; " +
                        $"a value needs a speed from 0 to {S111Encoding.SpeedLimit} knots and a direction from 0 up to 360 degrees, or neither."));
            }
        }

        if (!double.IsFinite(node.Latitude) || Math.Abs(node.Latitude) > 90 ||
            !double.IsFinite(node.Longitude) || Math.Abs(node.Longitude) > 180)
        {
            throw Invalid(
                string.Create(CultureInfo.InvariantCulture,
                    $"Node {index} is at ({node.Latitude}, {node.Longitude}), not within latitudes -90 to 90 and longitudes -180 to 180."));
        }
    }

    // The interval when the times are evenly spaced and S-100 can store it
    // (S-111 Ed 2.0.0 Table 12-3 row 6, optional: each Group_NNN has its own timePoint).
    private static TimeSpan? UniformInterval(IReadOnlyList<DateTime> times)
    {
        if (times.Count < 2)
        {
            return null;
        }

        var interval = times[1] - times[0];
        if (interval.TotalSeconds > ushort.MaxValue)
        {
            return null;
        }

        for (int index = 2; index < times.Count; index++)
        {
            if (times[index] - times[index - 1] != interval)
            {
                return null;
            }
        }

        return interval;
    }

    // A value missing in both speed and direction (NaN, as model output marks
    // land) is written as the fill value in both.
    private static (float Speed, float Direction) Encoded(float speed, float direction) =>
        float.IsNaN(speed) && float.IsNaN(direction)
            ? (FillValue, FillValue)
            : (speed, direction);

    private static ArgumentException Invalid(string message) =>
        new($"{message} ({SpecReference})", "dataset");

    // S-100 Part 10c Table 10c-16: the components are named as axisNames, in its order.
    private struct GeometryValue
    {
        [Hdf5Member("longitude")] public double Longitude;
        [Hdf5Member("latitude")] public double Latitude;
    }
}
