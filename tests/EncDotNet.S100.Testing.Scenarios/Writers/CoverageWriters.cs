using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Testing.Scenarios.Quirks;
using EncDotNet.S100.Testing.Scenarios.World;

namespace EncDotNet.S100.Testing.Scenarios.Writers;

/// <summary>A regular geographic grid laid over a local rectangle.</summary>
/// <param name="OriginLatitude">Latitude of the south-west node.</param>
/// <param name="OriginLongitude">Longitude of the south-west node.</param>
/// <param name="SpacingLatitudinal">Node spacing in degrees of latitude.</param>
/// <param name="SpacingLongitudinal">Node spacing in degrees of longitude.</param>
/// <param name="Rows">Nodes north–south.</param>
/// <param name="Columns">Nodes east–west.</param>
public sealed record GeoGrid(double OriginLatitude, double OriginLongitude, double SpacingLatitudinal, double SpacingLongitudinal, int Rows, int Columns)
{
    /// <summary>
    /// The grid whose south-west node is the rectangle's south-west corner,
    /// with nodes <paramref name="spacing"/> metres apart as far as the
    /// rectangle reaches.
    /// </summary>
    /// <param name="frame">The world frame.</param>
    /// <param name="extent">The rectangle.</param>
    /// <param name="spacing">The node spacing in metres.</param>
    /// <returns>The grid.</returns>
    public static GeoGrid Over(WorldFrame frame, LocalRect extent, double spacing)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var origin = frame.ToGeo(extent.West, extent.South);
        return new GeoGrid(
            origin.Latitude,
            origin.Longitude,
            spacing / WorldFrame.MetresPerDegreeLatitude,
            spacing / frame.MetresPerDegreeLongitude,
            (int)Math.Floor(extent.Height / spacing) + 1,
            (int)Math.Floor(extent.Width / spacing) + 1);
    }

    /// <summary>The position of a node.</summary>
    /// <param name="row">Row (south to north).</param>
    /// <param name="column">Column (west to east).</param>
    /// <returns>The position.</returns>
    public GeoPosition Node(int row, int column) =>
        new(OriginLatitude + row * SpacingLatitudinal, OriginLongitude + column * SpacingLongitudinal);

    /// <summary>The northern node row's latitude.</summary>
    public double NorthLatitude => OriginLatitude + (Rows - 1) * SpacingLatitudinal;

    /// <summary>The eastern node column's longitude.</summary>
    public double EastLongitude => OriginLongitude + (Columns - 1) * SpacingLongitudinal;
}

/// <summary>An S-102 bathymetric surface.</summary>
/// <param name="DatasetName">The file name without extension.</param>
/// <param name="Extent">The rectangle the grid covers.</param>
/// <param name="Spacing">The node spacing in metres.</param>
/// <param name="DeclareVerticalDatum">
/// Whether the root carries <c>verticalDatum</c>. S-102 Ed 3.0.0 requires
/// it; leaving it out reproduces producers that don't (#939).
/// </param>
public sealed record S102SurfaceSpec(string DatasetName, LocalRect Extent, double Spacing, bool DeclareVerticalDatum = true)
{
    /// <summary>The file name, with the <c>.h5</c> extension.</summary>
    public string FileName => DatasetName + ".h5";
}

/// <summary>S-104 station series (dcf8) at the world's tide stations.</summary>
/// <param name="DatasetName">The file name without extension.</param>
/// <param name="Interval">The time between records.</param>
public sealed record S104StationsSpec(string DatasetName, TimeSpan Interval)
{
    /// <summary>The file name, with the <c>.h5</c> extension.</summary>
    public string FileName => DatasetName + ".h5";
}

/// <summary>An S-104 regular grid (dcf2).</summary>
/// <param name="DatasetName">The file name without extension.</param>
/// <param name="Extent">The rectangle the grid covers.</param>
/// <param name="Spacing">The node spacing in metres.</param>
/// <param name="Interval">The time between steps.</param>
public sealed record S104GridSpec(string DatasetName, LocalRect Extent, double Spacing, TimeSpan Interval)
{
    /// <summary>The file name, with the <c>.h5</c> extension.</summary>
    public string FileName => DatasetName + ".h5";
}

/// <summary>An S-111 regular grid (dcf2) of surface currents.</summary>
/// <param name="DatasetName">The file name without extension.</param>
/// <param name="Extent">The rectangle the grid covers.</param>
/// <param name="Spacing">The node spacing in metres.</param>
/// <param name="Interval">The time between steps.</param>
public sealed record S111GridSpec(string DatasetName, LocalRect Extent, double Spacing, TimeSpan Interval)
{
    /// <summary>The file name, with the <c>.h5</c> extension.</summary>
    public string FileName => DatasetName + ".h5";
}

/// <summary>S-111 station series (dcf8) of surface currents at the world's tide stations.</summary>
/// <param name="DatasetName">The file name without extension.</param>
/// <param name="Interval">The time between records.</param>
public sealed record S111StationsSpec(string DatasetName, TimeSpan Interval)
{
    /// <summary>The file name, with the <c>.h5</c> extension.</summary>
    public string FileName => DatasetName + ".h5";
}

/// <summary>Samples the world into S-102, S-104 and S-111 HDF5 files.</summary>
/// <remarks>
/// <para>
/// S-102 node values are the true depth at the node (as <c>float</c>), with an
/// uncertainty of 0,25 m + 1 % of depth; nodes on land are the fill value.
/// </para>
/// <para>
/// S-104 values are the true water level at the station or node at each
/// record time (as <c>float</c>), with the trend from the tide's rate of
/// change against the dataset's <c>waterLevelTrendThreshold</c>.
/// </para>
/// <para>
/// S-111 values are the world's current (<see cref="SyntheticWorld.Currents"/>)
/// at the station or node at each record time, speed in knots and direction
/// towards in degrees (as <c>float</c>); nodes on land are the fill value.
/// </para>
/// </remarks>
public static class CoverageWriters
{
    /// <summary>The S-104 trend threshold written to each dataset, in metres per hour.</summary>
    public const double TrendThreshold = 0.2;

    /// <summary>The S-102 grid for a surface.</summary>
    /// <param name="world">The world.</param>
    /// <param name="spec">The surface.</param>
    /// <returns>The grid.</returns>
    public static GeoGrid Grid(SyntheticWorld world, S102SurfaceSpec spec) => GeoGrid.Over(world.Frame, spec.Extent, spec.Spacing);

    /// <summary>The S-104 grid for a water-level grid.</summary>
    /// <param name="world">The world.</param>
    /// <param name="spec">The water-level grid.</param>
    /// <returns>The grid.</returns>
    public static GeoGrid Grid(SyntheticWorld world, S104GridSpec spec) => GeoGrid.Over(world.Frame, spec.Extent, spec.Spacing);

    /// <summary>The value written at an S-102 node: the true depth, or the fill value on land.</summary>
    /// <param name="world">The world.</param>
    /// <param name="node">The node's position.</param>
    /// <returns>The depth.</returns>
    public static float S102Depth(SyntheticWorld world, GeoPosition node)
    {
        var depth = world.DepthAt(node);
        return depth <= -world.HighWaterHeight ? S102DatasetWriter.FillValue : (float)depth;
    }

    /// <summary>Writes an S-102 surface.</summary>
    /// <param name="world">The world.</param>
    /// <param name="spec">The surface.</param>
    /// <param name="path">The file to write.</param>
    /// <param name="issued">The issue time (UTC).</param>
    /// <param name="quirks">The dataset's producer quirks, or <c>null</c> for none.</param>
    /// <remarks>
    /// The library's <see cref="S102DatasetWriter"/> encodes the true grid,
    /// and only conforming data. A missing vertical datum
    /// (<see cref="S102SurfaceSpec.DeclareVerticalDatum"/>) and the quirks
    /// (a declared CRS or datum, the 0…360° longitude frame, swapped axes)
    /// are then applied to the encoded file, as a producer that writes them
    /// would.
    /// </remarks>
    public static void WriteS102(SyntheticWorld world, S102SurfaceSpec spec, string path, DateTime issued, DatasetQuirks? quirks = null)
    {
        quirks ??= DatasetQuirks.None;
        var grid = Grid(world, spec);
        var values = new BathymetryValue[grid.Rows * grid.Columns];
        for (var row = 0; row < grid.Rows; row++)
        {
            for (var col = 0; col < grid.Columns; col++)
            {
                var node = grid.Node(row, col);
                var (x, y) = world.Frame.ToLocal(node.Latitude, node.Longitude);
                var depth = quirks.IsNoData(x, y) ? S102DatasetWriter.FillValue : S102Depth(world, node);
                var uncertainty = depth == S102DatasetWriter.FillValue ? S102DatasetWriter.FillValue : (float)Math.Round(0.25 + 0.01 * Math.Abs(depth), 2);
                values[row * grid.Columns + col] = new BathymetryValue(depth, uncertainty);
            }
        }

        var dataset = new S102Dataset
        {
            HorizontalCRS = 4326,
            VerticalDatum = world.Datums.ChartDatum,
            IssueDate = IssueDate(issued),
            IssueTime = IssueTime(issued),
            Coverages =
            [
                new BathymetryCoverage
                {
                    OriginLatitude = grid.OriginLatitude,
                    OriginLongitude = grid.OriginLongitude,
                    SpacingLatitudinal = grid.SpacingLatitudinal,
                    SpacingLongitudinal = grid.SpacingLongitudinal,
                    NumPointsLatitudinal = grid.Rows,
                    NumPointsLongitudinal = grid.Columns,
                    Values = values,
                },
            ],
        };

        var root = S102DatasetWriter.Encode(dataset);
        if (!spec.DeclareVerticalDatum)
        {
            root.RemoveAttribute("verticalDatum");
        }

        quirks.ApplyToHdf5Root(root);

        WriteGridQuirks(root.Group("BathymetryCoverage").Group("BathymetryCoverage.01"), grid, quirks);
        PureHdfWriter.Write(root, path);
    }

    /// <summary>The record times from <paramref name="start"/> to <paramref name="end"/> inclusive.</summary>
    /// <param name="start">The first record (UTC).</param>
    /// <param name="end">The last record (UTC).</param>
    /// <param name="interval">The time between records.</param>
    /// <returns>The times.</returns>
    public static IReadOnlyList<DateTime> Times(DateTime start, DateTime end, TimeSpan interval)
    {
        var times = new List<DateTime>();
        for (var t = start; t <= end; t += interval)
        {
            times.Add(t);
        }

        return times;
    }

    /// <summary>Writes the S-104 station series.</summary>
    /// <param name="world">The world.</param>
    /// <param name="spec">The station dataset.</param>
    /// <param name="path">The file to write.</param>
    /// <param name="issued">The issue time (UTC).</param>
    /// <param name="start">The first record (UTC).</param>
    /// <param name="end">The last record (UTC).</param>
    /// <param name="quirks">The dataset's producer quirks, or <c>null</c> for none.</param>
    /// <remarks>
    /// The library's <see cref="S104StationSeriesWriter"/> encodes the true
    /// stations; records in a <see cref="RecordGap"/> are the fill value. The
    /// quirks (a declared CRS or datum, the 0…360° longitude frame, swapped
    /// axes) are then applied to the encoded file.
    /// </remarks>
    public static void WriteS104Stations(SyntheticWorld world, S104StationsSpec spec, string path, DateTime issued, DateTime start, DateTime end, DatasetQuirks? quirks = null)
    {
        quirks ??= DatasetQuirks.None;
        end = quirks.LastRecord(end);
        var times = Times(start, end, spec.Interval);
        var stations = new List<WaterLevelStation>();
        foreach (var station in world.Tide.Stations)
        {
            var position = world.Frame.ToGeo(station.X, station.Y);
            var heights = new float[times.Count];
            var trends = new byte[times.Count];
            for (var i = 0; i < times.Count; i++)
            {
                if (quirks.IsInGap(times[i]))
                {
                    heights[i] = S104FillValue;
                    continue;
                }

                heights[i] = (float)world.Tide.HeightAt(station.X, station.Y, times[i]);
                trends[i] = Trend(world.Tide.RateAt(station.X, station.Y, times[i]));
            }

            stations.Add(new WaterLevelStation
            {
                Identifier = station.Identifier,
                Latitude = position.Latitude,
                Longitude = position.Longitude,
                StartTime = start,
                EndTime = times[^1],
                TimeRecordInterval = spec.Interval,
                NumberOfTimes = times.Count,
                Heights = heights,
                Trends = trends,
            });
        }

        var root = S104StationSeriesWriter.Encode(new S104StationSeriesDataset
        {
            HorizontalCRS = 4326,
            VerticalDatum = world.Datums.WaterLevelDatum,
            IssueDate = IssueDate(issued),
            IssueTime = IssueTime(issued),
            GeographicIdentifier = GeographicIdentifier(world),
            MethodWaterLevelProduct = "astronomical prediction",
            WaterLevelTrendThreshold = TrendThreshold,
            DataDynamicity = AstronomicalPrediction,
            Stations = stations,
        });
        quirks.ApplyToHdf5Root(root);

        // S-104 Ed 2.0.0 §10.2.3: the station positions, in station order.
        var instance = root.Group("WaterLevel").Group("WaterLevel.01");
        quirks.ApplyLongitudeFrame(instance);
        instance.Group("Positioning").SetDataset(
            "geometryValues",
            stations.Select(s => StationPosition.Written(quirks, s.Latitude, s.Longitude)).ToArray());

        PureHdfWriter.Write(root, path);
    }

    /// <summary>Writes an S-104 grid.</summary>
    /// <param name="world">The world.</param>
    /// <param name="spec">The grid dataset.</param>
    /// <param name="path">The file to write.</param>
    /// <param name="issued">The issue time (UTC).</param>
    /// <param name="start">The first step (UTC).</param>
    /// <param name="end">The last step (UTC).</param>
    /// <param name="quirks">The dataset's producer quirks, or <c>null</c> for none.</param>
    /// <remarks>
    /// The library's <see cref="S104GriddedWriter"/> encodes every step from
    /// <paramref name="start"/> to the last record, a regular series. The
    /// quirks (a declared CRS or datum, the 0…360° longitude frame, swapped
    /// axes) are then applied to the encoded file, and the steps in a
    /// <see cref="RecordGap"/> are taken out of it: the instance keeps its
    /// declared interval and first and last record times, as a producer that
    /// drops steps would write.
    /// </remarks>
    public static void WriteS104Grid(SyntheticWorld world, S104GridSpec spec, string path, DateTime issued, DateTime start, DateTime end, DatasetQuirks? quirks = null)
    {
        quirks ??= DatasetQuirks.None;
        end = quirks.LastRecord(end);
        var grid = Grid(world, spec);
        var times = Times(start, end, spec.Interval);
        var coverages = new List<WaterLevelCoverage>();
        foreach (var t in times)
        {
            var values = new WaterLevelValue[grid.Rows * grid.Columns];
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var col = 0; col < grid.Columns; col++)
                {
                    var node = grid.Node(row, col);
                    var (x, y) = world.Frame.ToLocal(node.Latitude, node.Longitude);
                    values[row * grid.Columns + col] = new WaterLevelValue(
                        (float)world.Tide.HeightAt(x, y, t),
                        Trend(world.Tide.RateAt(x, y, t)));
                }
            }

            coverages.Add(new WaterLevelCoverage
            {
                OriginLatitude = grid.OriginLatitude,
                OriginLongitude = grid.OriginLongitude,
                SpacingLatitudinal = grid.SpacingLatitudinal,
                SpacingLongitudinal = grid.SpacingLongitudinal,
                NumPointsLatitudinal = grid.Rows,
                NumPointsLongitudinal = grid.Columns,
                TimePoint = t,
                Values = values,
            });
        }

        var root = S104GriddedWriter.Encode(new S104Dataset
        {
            HorizontalCRS = 4326,
            VerticalDatum = world.Datums.WaterLevelDatum,
            IssueDate = IssueDate(issued),
            IssueTime = IssueTime(issued),
            GeographicIdentifier = GeographicIdentifier(world),
            MethodWaterLevelProduct = "Synthetic harmonic prediction (M2, S2)",
            WaterLevelTrendThreshold = TrendThreshold,
            DataDynamicity = AstronomicalPrediction,
            Coverages = coverages,
        });
        quirks.ApplyToHdf5Root(root);
        var instance = root.Group("WaterLevel").Group("WaterLevel.01");
        WriteGridQuirks(instance, grid, quirks);
        RemoveGapSteps(instance, times, quirks);
        PureHdfWriter.Write(root, path);
    }

    /// <summary>The S-111 grid for a current grid.</summary>
    /// <param name="world">The world.</param>
    /// <param name="spec">The current grid.</param>
    /// <returns>The grid.</returns>
    public static GeoGrid Grid(SyntheticWorld world, S111GridSpec spec) => GeoGrid.Over(world.Frame, spec.Extent, spec.Spacing);

    /// <summary>The value written at an S-111 node or station: the model's current, or the fill value on land.</summary>
    /// <param name="world">The world.</param>
    /// <param name="x">Metres east.</param>
    /// <param name="y">Metres north.</param>
    /// <param name="utc">The time (UTC).</param>
    /// <returns>Speed (knots) and direction (degrees), as written.</returns>
    public static (float Speed, float Direction) S111Value(SyntheticWorld world, double x, double y, DateTime utc) =>
        world.Currents.At(world, x, y, utc) is { } current
            ? ((float)Math.Round(current.SpeedKnots, 3), (float)current.DirectionDegrees)
            : (S111FillValue, S111FillValue);

    /// <summary>The S-104 fill value for water level height.</summary>
    public const float S104FillValue = -9999f;

    /// <summary>The S-111 fill value for speed and direction.</summary>
    public const float S111FillValue = -9999f;

    /// <summary>Writes an S-111 grid of surface currents.</summary>
    /// <param name="world">The world.</param>
    /// <param name="spec">The grid dataset.</param>
    /// <param name="path">The file to write.</param>
    /// <param name="issued">The issue time (UTC).</param>
    /// <param name="start">The first step (UTC).</param>
    /// <param name="end">The last step (UTC).</param>
    /// <param name="quirks">The dataset's producer quirks, or <c>null</c> for none.</param>
    /// <remarks>
    /// The library's <see cref="S111GriddedWriter"/> encodes the true grid;
    /// the quirks (a declared CRS or datum, the 0…360° longitude frame,
    /// swapped axes) are then applied to the encoded file.
    /// </remarks>
    public static void WriteS111Grid(SyntheticWorld world, S111GridSpec spec, string path, DateTime issued, DateTime start, DateTime end, DatasetQuirks? quirks = null)
    {
        quirks ??= DatasetQuirks.None;
        var grid = Grid(world, spec);
        var coverages = new List<SurfaceCurrentCoverage>();
        foreach (var t in Times(start, end, spec.Interval))
        {
            var values = new SurfaceCurrentValue[grid.Rows * grid.Columns];
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var col = 0; col < grid.Columns; col++)
                {
                    var node = grid.Node(row, col);
                    var (x, y) = world.Frame.ToLocal(node.Latitude, node.Longitude);
                    var (speed, direction) = S111Value(world, x, y, t);
                    values[row * grid.Columns + col] = new SurfaceCurrentValue(speed, direction);
                }
            }

            coverages.Add(new SurfaceCurrentCoverage
            {
                OriginLatitude = grid.OriginLatitude,
                OriginLongitude = grid.OriginLongitude,
                SpacingLatitudinal = grid.SpacingLatitudinal,
                SpacingLongitudinal = grid.SpacingLongitudinal,
                NumPointsLatitudinal = grid.Rows,
                NumPointsLongitudinal = grid.Columns,
                TimePoint = t,
                Values = values,
            });
        }

        var root = S111GriddedWriter.Encode(new S111Dataset
        {
            HorizontalCRS = 4326,
            IssueDate = IssueDate(issued),
            IssueTime = IssueTime(issued),
            GeographicIdentifier = GeographicIdentifier(world),
            DepthTypeIndex = HeightOrDepth,
            SurfaceCurrentDepth = 0,
            VerticalDatum = (int)VerticalDatum.SeaSurface,
            DataDynamicity = AstronomicalPrediction,
            MethodCurrentsProduct = "Synthetic tidal streams from the harmonic prediction (M2, S2)",
            Coverages = coverages,
        });
        quirks.ApplyToHdf5Root(root);
        WriteGridQuirks(root.Group("SurfaceCurrent").Group("SurfaceCurrent.01"), grid, quirks);
        PureHdfWriter.Write(root, path);
    }

    /// <summary>Writes S-111 station series of surface currents at the world's tide stations.</summary>
    /// <param name="world">The world.</param>
    /// <param name="spec">The station dataset.</param>
    /// <param name="path">The file to write.</param>
    /// <param name="issued">The issue time (UTC).</param>
    /// <param name="start">The first record (UTC).</param>
    /// <param name="end">The last record (UTC).</param>
    /// <remarks>The library's <see cref="S111StationSeriesWriter"/> encodes the stations.</remarks>
    public static void WriteS111Stations(SyntheticWorld world, S111StationsSpec spec, string path, DateTime issued, DateTime start, DateTime end)
    {
        var times = Times(start, end, spec.Interval);
        var stations = new List<SurfaceCurrentStation>();
        foreach (var station in world.Tide.Stations)
        {
            var position = world.Frame.ToGeo(station.X, station.Y);
            var speeds = new float[times.Count];
            var directions = new float[times.Count];
            for (var i = 0; i < times.Count; i++)
            {
                (speeds[i], directions[i]) = S111Value(world, station.X, station.Y, times[i]);
            }

            stations.Add(new SurfaceCurrentStation
            {
                Identifier = station.Identifier,
                Latitude = position.Latitude,
                Longitude = position.Longitude,
                StartTime = start,
                EndTime = times[^1],
                TimeRecordInterval = spec.Interval,
                NumberOfTimes = times.Count,
                SpeedsKnots = speeds,
                DirectionsDegreesTrue = directions,
            });
        }

        var root = S111StationSeriesWriter.Encode(new S111StationSeriesDataset
        {
            HorizontalCRS = 4326,
            IssueDate = IssueDate(issued),
            IssueTime = IssueTime(issued),
            GeographicIdentifier = GeographicIdentifier(world),
            SurfaceCurrentDepth = 0,
            DataDynamicity = AstronomicalPrediction,
            Stations = stations,
        });
        PureHdfWriter.Write(root, path);
    }

    /// <summary>The S-104 time format, such as <c>20260301T000000Z</c>.</summary>
    /// <param name="utc">The time (UTC).</param>
    /// <returns>The text.</returns>
    public static string TimePoint(DateTime utc) => utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    // S-104 Ed 2.0.0 waterLevelTrend: 1 decreasing, 2 increasing, 3 steady.
    private static byte Trend(double metresPerHour) =>
        metresPerHour > TrendThreshold ? (byte)2 : metresPerHour < -TrendThreshold ? (byte)1 : (byte)3;

    // S-104 Ed 2.0.0 Table 12-10 and S-111 Ed 2.0.0 Table 12-3 dataDynamicity:
    // 2, astronomical prediction (the world's tide is harmonic).
    private const int AstronomicalPrediction = 2;

    // S-111 Ed 2.0.0 Table 12-11 depthTypeIndex: 1, a height or depth (here
    // 0 m from the sea surface, the surface current).
    private const int HeightOrDepth = 1;

    private static string IssueDate(DateTime issued) => issued.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static string IssueTime(DateTime issued) => issued.ToString("HHmmss'Z'", CultureInfo.InvariantCulture);

    private static string GeographicIdentifier(SyntheticWorld world) => $"{world.Name} (fictitious, synthetic test data)";

    // S-102 Ed 3.0.0 Table 10-6, S-104 and S-111 Ed 2.0.0 Table 12-3: the
    // instance's grid georeferencing as the quirks write it (longitude
    // frame, axis order), and its bounding box in their longitude frame.
    private static void WriteGridQuirks(Hdf5WriteGroup instance, GeoGrid grid, DatasetQuirks quirks)
    {
        var written = quirks.Grid((grid.OriginLatitude, grid.OriginLongitude, grid.SpacingLatitudinal, grid.SpacingLongitudinal, grid.Rows, grid.Columns));
        instance
            .SetAttribute("gridOriginLatitude", written.OriginLatitude)
            .SetAttribute("gridOriginLongitude", written.OriginLongitude)
            .SetAttribute("gridSpacingLatitudinal", written.SpacingLatitudinal)
            .SetAttribute("gridSpacingLongitudinal", written.SpacingLongitudinal)
            .SetAttribute("numPointsLatitudinal", (uint)written.Rows)
            .SetAttribute("numPointsLongitudinal", (uint)written.Columns);
        quirks.ApplyLongitudeFrame(instance);
    }

    // Takes the steps in a record gap out of an encoded regular series and
    // numbers the rest from Group_001 again, with suffixes of one length
    // (S-100 Part 10c §10c-9.7). The instance keeps its declared
    // timeRecordInterval and first and last record times.
    private static void RemoveGapSteps(Hdf5WriteGroup instance, IReadOnlyList<DateTime> times, DatasetQuirks quirks)
    {
        var steps = instance.Groups.Keys.Where(name => name.StartsWith("Group_", StringComparison.Ordinal)).ToList();
        var kept = new List<string>();
        for (var i = 0; i < steps.Count; i++)
        {
            if (quirks.IsInGap(times[i]))
            {
                instance.RemoveGroup(steps[i]);
            }
            else
            {
                kept.Add(steps[i]);
            }
        }

        if (kept.Count == steps.Count)
        {
            return;
        }

        var format = new string('0', Math.Max(3, kept.Count.ToString(CultureInfo.InvariantCulture).Length));
        for (var i = 0; i < kept.Count; i++)
        {
            instance.RenameGroup(kept[i], $"Group_{(i + 1).ToString(format, CultureInfo.InvariantCulture)}");
        }

        instance
            .SetAttribute("numberOfTimes", (uint)kept.Count)
            .SetAttribute("numGRP", (uint)kept.Count);
    }

    // An S-104 Positioning/geometryValues record (S-104 Ed 2.0.0 §10.2.3).
    private struct StationPosition
    {
        [Hdf5Member("latitude")] public double Latitude;
        [Hdf5Member("longitude")] public double Longitude;

        public static StationPosition Written(DatasetQuirks quirks, double latitude, double longitude)
        {
            var (writtenLatitude, writtenLongitude) = quirks.Position(latitude, longitude);
            return new StationPosition { Latitude = writtenLatitude, Longitude = writtenLongitude };
        }
    }
}
