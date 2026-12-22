using EncDotNet.S100.DataModel;
using EncDotNet.S100.Hdf5;

namespace EncDotNet.S100.Datasets.S104.Writing;

/// <summary>
/// Encodes an S-104 station-series dataset as data coding format 8 (time
/// series at fixed stations, stationwise), in the S-104 Edition 2.0.0 HDF5
/// layout <see cref="S104DatasetReader"/> reads.
/// </summary>
/// <remarks>
/// <para>
/// The result is an HDF5 tree, independent of any HDF5 library; write it
/// with an HDF5 backend such as <c>PureHdfWriter.Write</c> from
/// <c>EncDotNet.S100.Hdf5.PureHdf</c>.
/// </para>
/// <para>
/// The file has one <c>WaterLevel.01</c> instance with a <c>Group_NNN</c>
/// per station, in the order given, and the station positions in the
/// instance's <c>Positioning/geometryValues</c>. The root carries the
/// vertical datum as an S-100 vertical datum code
/// (<c>verticalCoordinateBase</c> 2, <c>verticalDatumReference</c> 1) and
/// the bounding box of the stations.
/// </para>
/// </remarks>
public static class S104StationSeriesWriter
{
    /// <summary>The <c>productSpecification</c> written when the dataset doesn't declare one.</summary>
    public const string ProductSpecification = S104Encoding.ProductSpecification;

    /// <summary>The S-104 fill value for <c>waterLevelHeight</c>.</summary>
    public const float HeightFillValue = S104Encoding.HeightFillValue;

    private const string SpecReference = "S-104 Edition 2.0.0 §10.2";

    /// <summary>
    /// Encodes a dataset. Every station needs a uniform time step of whole
    /// seconds (at most 65,535) and as many heights and trends as times.
    /// </summary>
    /// <param name="dataset">
    /// The dataset. <see cref="S104StationSeriesDataset.DataCodingFormat"/>
    /// must be 8, <see cref="S104StationSeriesDataset.VerticalDatum"/> an
    /// S-100 vertical datum code, <see cref="S104StationSeriesDataset.IssueDate"/>,
    /// <see cref="S104StationSeriesDataset.IssueTime"/> and
    /// <see cref="S104StationSeriesDataset.WaterLevelTrendThreshold"/> (S-104
    /// Ed 2.0.0 Table 12-1) and <see cref="S104StationSeriesDataset.DataDynamicity"/>
    /// (Table 12-3) set, and <see cref="S104StationSeriesDataset.HorizontalCRS"/>
    /// 4326 or unset. <see cref="S104StationSeriesDataset.AxisOrder"/>,
    /// <see cref="S104StationSeriesDataset.MinTime"/> and
    /// <see cref="S104StationSeriesDataset.MaxTime"/> are ignored.
    /// </param>
    /// <returns>The file's root group.</returns>
    /// <exception cref="ArgumentException">The dataset can't be encoded; the message says why.</exception>
    public static Hdf5WriteGroup Encode(S104StationSeriesDataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        Validate(dataset);

        var stations = dataset.Stations;
        bool withUncertainty = stations.Any(station => station.Uncertainties is not null);
        var (south, west, north, east) = Bounds(stations);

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

        var (minHeight, maxHeight) = S104Encoding.HeightRange(stations.SelectMany(station => station.Heights));
        var waterLevel = root.Group("WaterLevel")
            .SetEnumAttribute("dataCodingFormat", S104DataCodingFormat.StationwiseFixed)
            .SetAttribute("dimension", (byte)2)
            .SetEnumAttribute("commonPointRule", S104CommonPointRule.All)
            .SetAttribute("horizontalPositionUncertainty", -1.0f)
            .SetAttribute("verticalUncertainty", -1.0f)
            .SetAttribute("timeUncertainty", -1.0f)
            .SetAttribute("numInstances", 1u)
            .SetAttribute("minDatasetHeight", minHeight)
            .SetAttribute("maxDatasetHeight", maxHeight)
            .SetDataset("axisNames", S104GriddedWriter.AxisNames);
        S104Encoding.SetIfPresent(waterLevel, "methodWaterLevelProduct", dataset.MethodWaterLevelProduct);

        var instance = waterLevel.Group("WaterLevel.01")
            .SetAttribute("numberOfStations", (uint)stations.Count)
            .SetAttribute("numGRP", (uint)stations.Count)
            .SetAttribute("numberOfTimes", (uint)stations.Max(station => station.NumberOfTimes))
            .SetAttribute("westBoundLongitude", west)
            .SetAttribute("eastBoundLongitude", east)
            .SetAttribute("southBoundLatitude", south)
            .SetAttribute("northBoundLatitude", north)
            .SetAttribute("dateTimeOfFirstRecord", FormatDateTime(stations.Min(station => station.StartTime)))
            .SetAttribute("dateTimeOfLastRecord", FormatDateTime(stations.Max(station => station.EndTime)));
        if (dataset.DataDynamicity is { } dynamicity)
        {
            instance.SetEnumAttribute("dataDynamicity", (S104DataDynamicity)dynamicity);
        }

        if (stations.Select(station => station.TimeRecordInterval).Distinct().ToList() is [var commonInterval]
            && commonInterval > TimeSpan.Zero)
        {
            instance.SetAttribute("timeRecordInterval", (ushort)commonInterval.TotalSeconds);
        }

        var positions = new GeometryValue[stations.Count];
        for (int index = 0; index < stations.Count; index++)
        {
            var station = stations[index];
            positions[index] = new GeometryValue { Latitude = station.Latitude, Longitude = station.Longitude };

            var group = instance.Group($"Group_{index + 1:000}")
                .SetAttribute("stationIdentification", station.Identifier)
                // 1: the times are at a uniform interval (S-100 Table 10c-19).
                .SetAttribute("timeIntervalIndex", (byte)1)
                .SetAttribute("startDateTime", FormatDateTime(station.StartTime))
                .SetAttribute("endDateTime", FormatDateTime(station.EndTime))
                .SetAttribute("numberOfTimes", (uint)station.NumberOfTimes);
            if (station.TimeRecordInterval > TimeSpan.Zero)
            {
                group.SetAttribute("timeRecordInterval", (ushort)station.TimeRecordInterval.TotalSeconds);
            }

            S104Encoding.SetIfPresent(group, "stationName", station.Name);
            WriteValues(group, station, withUncertainty);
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
    public static string FormatDateTime(DateTime utc) => S104Encoding.FormatDateTime(utc);

    private static void Validate(S104StationSeriesDataset dataset)
    {
        if (dataset.DataCodingFormat != 8)
        {
            throw Invalid($"Data coding format {dataset.DataCodingFormat} can't be written; only 8 (stationwise fixed stations) can.");
        }

        if (dataset.VerticalDatum is not { } datum || !VerticalDatums.TryGetLabel(datum, out _))
        {
            throw Invalid(dataset.VerticalDatum is null
                ? "The dataset has no vertical datum; S-104 requires an S-100 vertical datum code."
                : $"Vertical datum {dataset.VerticalDatum} isn't an S-100 vertical datum code.");
        }

        if (dataset.HorizontalCRS is { } crs && crs != 4326)
        {
            throw Invalid($"Horizontal CRS EPSG:{crs} can't be written; station positions are WGS 84 (EPSG:4326).");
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

        if (dataset.Stations.Count == 0)
        {
            throw Invalid("The dataset has no stations.");
        }

        foreach (var station in dataset.Stations)
        {
            ValidateStation(station);
        }
    }

    private static void ValidateStation(WaterLevelStation station)
    {
        var id = station.Identifier;
        if (station.NumberOfTimes < 1 ||
            station.Heights.Length != station.NumberOfTimes ||
            station.Trends.Length != station.NumberOfTimes ||
            (station.Uncertainties is { } uncertainties && uncertainties.Length != station.NumberOfTimes))
        {
            throw Invalid($"Station '{id}' needs as many heights, trends and uncertainties as its {station.NumberOfTimes} times.");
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

        if (station.Trends.Any(trend => trend > 3))
        {
            throw Invalid($"Station '{id}' has a trend code above 3.");
        }

        if (!double.IsFinite(station.Latitude) || Math.Abs(station.Latitude) > 90 ||
            !double.IsFinite(station.Longitude) || Math.Abs(station.Longitude) > 180)
        {
            throw Invalid($"Station '{id}' has no valid position.");
        }
    }

    private static void WriteValues(Hdf5WriteGroup group, WaterLevelStation station, bool withUncertainty)
    {
        int count = station.NumberOfTimes;
        if (withUncertainty)
        {
            var rows = new S104Encoding.ValueWithUncertainty[count];
            for (int index = 0; index < count; index++)
            {
                rows[index] = new S104Encoding.ValueWithUncertainty
                {
                    WaterLevelHeight = station.Heights[index],
                    WaterLevelTrend = (S104WaterLevelTrend)station.Trends[index],
                    Uncertainty = station.Uncertainties?[index] ?? WaterLevelCoverage.UncertaintyFillValue,
                };
            }

            group.SetDataset("values", rows);
        }
        else
        {
            var rows = new S104Encoding.Value[count];
            for (int index = 0; index < count; index++)
            {
                rows[index] = new S104Encoding.Value
                {
                    WaterLevelHeight = station.Heights[index],
                    WaterLevelTrend = (S104WaterLevelTrend)station.Trends[index],
                };
            }

            group.SetDataset("values", rows);
        }
    }

    // The bounds are single precision; round them outwards so every
    // station's double-precision position stays inside them.
    private static (float South, float West, float North, float East) Bounds(IReadOnlyList<WaterLevelStation> stations) => (
        S104Encoding.Down(stations.Min(station => station.Latitude)),
        S104Encoding.Down(stations.Min(station => station.Longitude)),
        S104Encoding.Up(stations.Max(station => station.Latitude)),
        S104Encoding.Up(stations.Max(station => station.Longitude)));

    private static ArgumentException Invalid(string message) =>
        new($"{message} ({SpecReference})", "dataset");

    private struct GeometryValue
    {
        [Hdf5Member("latitude")] public double Latitude;
        [Hdf5Member("longitude")] public double Longitude;
    }
}
