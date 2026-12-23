using EncDotNet.S100.DataModel;
using EncDotNet.S100.Hdf5;

namespace EncDotNet.S100.Datasets.S111.Writing;

/// <summary>
/// Encodes an S-111 station-series dataset as data coding format 8 (time
/// series at fixed stations, stationwise), in the S-111 Edition 2.0.0 HDF5
/// layout <see cref="S111DatasetReader"/> reads.
/// </summary>
/// <remarks>
/// <para>
/// The result is an HDF5 tree, independent of any HDF5 library; write it
/// with an HDF5 backend such as <c>PureHdfWriter.Write</c> from
/// <c>EncDotNet.S100.Hdf5.PureHdf</c>.
/// </para>
/// <para>
/// The file has one <c>SurfaceCurrent.01</c> instance with a
/// <c>Group_NNN</c> per station, in the order given, each with a
/// <c>values</c> table of <c>surfaceCurrentSpeed</c> (knots) and
/// <c>surfaceCurrentDirection</c> (degrees true, toward which the current
/// flows), and the station positions in the instance's
/// <c>Positioning/geometryValues</c>. <c>Group_F</c> describes speed and
/// direction as S-111 Ed 2.0.0 Table 10-3 does. When
/// <see cref="S111StationSeriesDataset.SurfaceCurrentDepth"/> is given, the
/// root carries it as a height relative to the sea surface (S-111 Ed 2.0.0
/// Table 12-1: <c>depthTypeIndex</c> 1, <c>verticalCoordinateBase</c> 2,
/// <c>verticalDatumReference</c> 1, <c>verticalDatum</c> 48 sea surface):
/// negative below the surface. When
/// <see cref="S111StationSeriesDataset.DataDynamicity"/> is given the
/// instance carries it (Table 12-3).
/// </para>
/// </remarks>
public static class S111StationSeriesWriter
{
    /// <summary>The <c>productSpecification</c> written when the dataset doesn't declare one.</summary>
    public const string ProductSpecification = S111Encoding.ProductSpecification;

    /// <summary>The S-111 fill value for <c>surfaceCurrentSpeed</c> and <c>surfaceCurrentDirection</c> (S-111 Ed 2.0.0 Table 10-3).</summary>
    public const float FillValue = S111Encoding.FillValue;

    private const string SpecReference = "S-111 Edition 2.0.0 §10.2";

    /// <summary>
    /// Encodes a dataset. Every station needs a uniform time step of whole
    /// seconds (at most 65,535) and as many speeds and directions as times.
    /// </summary>
    /// <param name="dataset">
    /// The dataset. <see cref="S111StationSeriesDataset.DataCodingFormat"/>
    /// must be 8, <see cref="S111StationSeriesDataset.IssueDate"/> set, and
    /// <see cref="S111StationSeriesDataset.HorizontalCRS"/> 4326 or unset.
    /// <see cref="S111StationSeriesDataset.AxisOrder"/>,
    /// <see cref="S111StationSeriesDataset.MinTime"/> and
    /// <see cref="S111StationSeriesDataset.MaxTime"/> are ignored, and so are
    /// stations' <see cref="SurfaceCurrentStation.SampleTimes"/>.
    /// </param>
    /// <returns>The file's root group.</returns>
    /// <exception cref="ArgumentException">The dataset can't be encoded; the message says why.</exception>
    public static Hdf5WriteGroup Encode(S111StationSeriesDataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        Validate(dataset);

        var stations = dataset.Stations;
        var (south, west, north, east) = Bounds(stations);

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
        if (dataset.SurfaceCurrentDepth is { } depth)
        {
            S111Encoding.WriteVerticalReference(root, S111DepthTypeIndex.HeightOrDepth, depth, (int)VerticalDatum.SeaSurface);
        }

        S111Encoding.WriteFeatureInformation(root.Group("Group_F"));

        var surfaceCurrent = S111Encoding.WriteFeatureType(
            root,
            S111DataCodingFormat.StationwiseFixed,
            S111CommonPointRule.All,
            S111Encoding.SpeedRange(stations.SelectMany(station => station.SpeedsKnots)),
            dataset.MethodCurrentsProduct);
        if (dataset.TypeOfCurrentData is { } type)
        {
            surfaceCurrent.SetEnumAttribute("typeOfCurrentData", (S111TypeOfCurrentData)type);
        }

        var instance = surfaceCurrent.Group("SurfaceCurrent.01")
            .SetAttribute("numberOfStations", (uint)stations.Count)
            .SetAttribute("numGRP", (uint)stations.Count)
            .SetAttribute("numberOfTimes", (uint)stations.Max(station => station.NumberOfTimes))
            .SetAttribute("westBoundLongitude", west)
            .SetAttribute("eastBoundLongitude", east)
            .SetAttribute("southBoundLatitude", south)
            .SetAttribute("northBoundLatitude", north)
            .SetAttribute("dateTimeOfFirstRecord", FormatDateTime(stations.Min(station => station.StartTime)))
            .SetAttribute("dateTimeOfLastRecord", FormatDateTime(stations.Max(station => station.EndTime)));
        if (stations.Select(station => station.TimeRecordInterval).Distinct().ToList() is [var commonInterval]
            && commonInterval > TimeSpan.Zero)
        {
            instance.SetAttribute("timeRecordInterval", (ushort)commonInterval.TotalSeconds);
        }

        if (dataset.DataDynamicity is { } dynamicity)
        {
            instance.SetEnumAttribute("dataDynamicity", (S111DataDynamicity)dynamicity);
        }

        var positions = new GeometryValue[stations.Count];
        for (int index = 0; index < stations.Count; index++)
        {
            var station = stations[index];
            positions[index] = new GeometryValue { Latitude = station.Latitude, Longitude = station.Longitude };

            var group = instance.Group($"Group_{index + 1:000}")
                .SetAttribute("stationIdentification", station.Identifier)
                // 1: the times are at a uniform interval (S-111 Table 12-4).
                .SetAttribute("timeIntervalIndex", (byte)1)
                .SetAttribute("startDateTime", FormatDateTime(station.StartTime))
                .SetAttribute("endDateTime", FormatDateTime(station.EndTime))
                .SetAttribute("numberOfTimes", (uint)station.NumberOfTimes);
            if (station.TimeRecordInterval > TimeSpan.Zero)
            {
                group.SetAttribute("timeRecordInterval", (ushort)station.TimeRecordInterval.TotalSeconds);
            }

            S111Encoding.SetIfPresent(group, "stationName", station.Name);

            var values = new S111Encoding.Value[station.NumberOfTimes];
            for (int time = 0; time < values.Length; time++)
            {
                values[time] = new S111Encoding.Value
                {
                    SurfaceCurrentSpeed = station.SpeedsKnots[time],
                    SurfaceCurrentDirection = station.DirectionsDegreesTrue[time],
                };
            }

            group.SetDataset("values", values);
        }

        instance.Group("Positioning").SetDataset("geometryValues", positions);
        return root;
    }

    /// <summary>
    /// Formats a time as S-100 writes date-times in HDF5 attributes:
    /// <c>yyyyMMddTHHmmssZ</c>, in UTC.
    /// </summary>
    /// <param name="utc">The time, in UTC.</param>
    /// <returns>The text, such as <c>20260115T063000Z</c>.</returns>
    public static string FormatDateTime(DateTime utc) => S111Encoding.FormatDateTime(utc);

    private static void Validate(S111StationSeriesDataset dataset)
    {
        if (dataset.DataCodingFormat != 8)
        {
            throw Invalid($"Data coding format {dataset.DataCodingFormat} can't be written; only 8 (stationwise fixed stations) can.");
        }

        if (dataset.HorizontalCRS is { } crs && crs != 4326)
        {
            throw Invalid($"Horizontal CRS EPSG:{crs} can't be written; station positions are WGS 84 (EPSG:4326).");
        }

        if (string.IsNullOrEmpty(dataset.IssueDate))
        {
            throw Invalid("The dataset has no issue date.");
        }

        if (dataset.TypeOfCurrentData is { } type && !Enum.IsDefined((S111TypeOfCurrentData)type))
        {
            throw Invalid($"Type of current data {type} isn't an S-111 value (1 to 6).");
        }

        if (dataset.SurfaceCurrentDepth is { } depth && !float.IsFinite(depth))
        {
            throw Invalid("The surface current depth isn't a finite number.");
        }

        if (dataset.DataDynamicity is { } dynamicity && S111Encoding.CheckDataDynamicity(dynamicity) is { } problem)
        {
            throw Invalid(problem);
        }

        if (dataset.Stations.Count == 0)
        {
            throw Invalid("The dataset has no stations.");
        }

        foreach (var station in dataset.Stations)
        {
            ValidateStation(station);
        }
    }

    private static void ValidateStation(SurfaceCurrentStation station)
    {
        var id = station.Identifier;
        if (station.NumberOfTimes < 1 ||
            station.SpeedsKnots.Length != station.NumberOfTimes ||
            station.DirectionsDegreesTrue.Length != station.NumberOfTimes)
        {
            throw Invalid($"Station '{id}' needs as many speeds and directions as its {station.NumberOfTimes} times.");
        }

        var interval = station.TimeRecordInterval;
        if (interval < TimeSpan.Zero ||
            interval.Ticks % TimeSpan.TicksPerSecond != 0 ||
            interval.TotalSeconds > ushort.MaxValue ||
            (interval == TimeSpan.Zero && station.NumberOfTimes > 1))
        {
            throw Invalid($"Station '{id}' has a time step of {interval}; it needs a positive whole number of seconds, at most {ushort.MaxValue}.");
        }

        if (station.StartTime.Kind == DateTimeKind.Local || station.EndTime.Kind == DateTimeKind.Local)
        {
            throw Invalid($"Station '{id}' has local times; give them in UTC.");
        }

        if (station.EndTime != station.StartTime + (interval * (station.NumberOfTimes - 1)))
        {
            throw Invalid($"Station '{id}' ends at {station.EndTime:u}, not one step per time after {station.StartTime:u}.");
        }

        for (int index = 0; index < station.NumberOfTimes; index++)
        {
            if (!S111Encoding.IsValidValue(station.SpeedsKnots[index], station.DirectionsDegreesTrue[index]))
            {
                throw Invalid($"Station '{id}' has a speed outside 0 to {S111Encoding.SpeedLimit} knots or a direction outside 0 to 360 degrees at time {index}.");
            }
        }

        if (!double.IsFinite(station.Latitude) || Math.Abs(station.Latitude) > 90 ||
            !double.IsFinite(station.Longitude) || Math.Abs(station.Longitude) > 180)
        {
            throw Invalid($"Station '{id}' has no valid position.");
        }
    }

    // The bounds are single precision; round them outwards so every
    // station's double-precision position stays inside them.
    private static (float South, float West, float North, float East) Bounds(IReadOnlyList<SurfaceCurrentStation> stations) => (
        S111Encoding.Down(stations.Min(station => station.Latitude)),
        S111Encoding.Down(stations.Min(station => station.Longitude)),
        S111Encoding.Up(stations.Max(station => station.Latitude)),
        S111Encoding.Up(stations.Max(station => station.Longitude)));

    private static ArgumentException Invalid(string message) =>
        new($"{message} ({SpecReference})", "dataset");

    private struct GeometryValue
    {
        [Hdf5Member("latitude")] public double Latitude;
        [Hdf5Member("longitude")] public double Longitude;
    }
}
