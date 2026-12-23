using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.Pipelines.Navigation;

/// <summary>
/// Water level from loaded S-104 datasets: regular grids (dcf2) first, in
/// <see cref="WaterLevelPreference"/> order, then the nearest station of each
/// station series (dcf8) within
/// <see cref="RouteCheckSourceOptions.MaxStationDistanceMeters"/> by water
/// (<see cref="WaterReach"/>: the loaded charts' land blocks a station, tide
/// predictions design D19), nearest first. Grids win over stations as in
/// <c>sample</c>.
/// </summary>
/// <remarks>
/// A grid point is found as in <c>sample</c>: the nearest node is read, out
/// to half a spacing past the outer nodes, since each node stands for the
/// cell around it (S-104 Ed 2.0.0 §7.9.1). Swapped axis order, other geographic CRSs, projected CRSs
/// and the 0…360° longitude frame are absorbed at lookup by
/// <see cref="PassageGrid"/>. Heights are taken as metres above the vertical datum
/// (vertical CS 6499, height up; S-104 Ed 2.0.0 Table 5-1). The fill value
/// −9999 is NoData. A reading's uncertainty is the S-104 <c>uncertainty</c>
/// at the nearest step, or the larger of the two bracketing steps' when the
/// height is interpolated (S-104 Ed 2.0.0 §10.2.2.4). A dataset with several
/// vertical datums has a feature instance for each, over the same grid with
/// fill values outside its datum's area (§7.8), so each instance is a series
/// of its own, on its own datum.
/// </remarks>
internal sealed class CatalogWaterLevelSource : IWaterLevelSource
{
    private readonly List<GridCandidate> _grids = new();
    private readonly List<(string DatasetId, S104StationSeriesDataset Dataset)> _stations = new();
    private readonly double _maxStationDistance;
    private readonly WaterReach _reach;

    public CatalogWaterLevelSource(IReadOnlyList<LoadedDataset> datasets, ICrsTransformFactory transforms, RouteCheckSourceOptions options, WaterReach reach)
    {
        _maxStationDistance = options.MaxStationDistanceMeters;
        _reach = reach;
        foreach (var dataset in datasets)
        {
            switch (dataset.Data)
            {
                case S104CoverageData grid when grid.Source.Dataset is { DataCodingFormat: 2, Coverages.Count: > 0 } model:
                    _grids.AddRange(GridCandidate.Create(dataset.Id.Value, model, transforms));
                    break;
                case S104StationSeriesData stations:
                    _stations.Add((dataset.Id.Value, stations.Dataset));
                    break;
            }
        }

        _grids.Sort((a, b) => WaterLevelPreference.Compare(a.Spacing, a.Issued, a.DatasetId, b.Spacing, b.Issued, b.DatasetId));

        var listed = new List<WaterLevelSourceInfo>();
        var footprint = new List<CoverageArea>();
        foreach (var grid in _grids)
        {
            // Instances of one dataset on the same datum are one source.
            var info = new WaterLevelSourceInfo(grid.DatasetId, WaterLevelSourceKind.Grid, grid.VerticalDatum);
            if (!listed.Contains(info))
            {
                listed.Add(info);
            }

            footprint.Add(GridFootprint(grid.Grid));
        }

        foreach (var (datasetId, dataset) in _stations)
        {
            listed.Add(new WaterLevelSourceInfo(datasetId, WaterLevelSourceKind.Station, dataset.VerticalDatum));
            foreach (var station in dataset.Stations)
            {
                if (station.NumberOfTimes > 0)
                {
                    footprint.Add(StationFootprint(station, _maxStationDistance));
                }
            }
        }

        Datasets = listed;
        Footprint = footprint;
    }

    /// <inheritdoc />
    public IReadOnlyList<WaterLevelSourceInfo> Datasets { get; }

    /// <summary>
    /// Each grid's cells (half a spacing past its outer nodes) and a disc of
    /// <see cref="RouteCheckSourceOptions.MaxStationDistanceMeters"/> around
    /// each station: where <see cref="Locate"/> can return a series. Masked
    /// nodes aren't cut out, and overlapping station discs aren't split into
    /// cells.
    /// </summary>
    public IReadOnlyList<CoverageArea> Footprint { get; }

    private static CoverageArea GridFootprint(PassageGrid grid)
    {
        // Walk the outer cell edges, half a spacing past the outer nodes,
        // where Locate finds a node (PassageGrid.FindCell, #1849), in steps
        // so a projected grid's curved edges are kept.
        var cells = grid.CellExtent;
        const int steps = 16;
        var ring = new List<GeoPosition>(4 * steps + 1);
        for (var i = 0; i < steps; i++) ring.Add(Edge(cells.WestLongitude + ((cells.EastLongitude - cells.WestLongitude) * i / steps), cells.SouthLatitude));
        for (var i = 0; i < steps; i++) ring.Add(Edge(cells.EastLongitude, cells.SouthLatitude + ((cells.NorthLatitude - cells.SouthLatitude) * i / steps)));
        for (var i = 0; i < steps; i++) ring.Add(Edge(cells.EastLongitude - ((cells.EastLongitude - cells.WestLongitude) * i / steps), cells.NorthLatitude));
        for (var i = 0; i < steps; i++) ring.Add(Edge(cells.WestLongitude, cells.NorthLatitude - ((cells.NorthLatitude - cells.SouthLatitude) * i / steps)));
        ring.Add(ring[0]);
        return new CoverageArea { ExteriorRing = ring };

        GeoPosition Edge(double x, double y)
        {
            var position = grid.ToWgs84(x, y);
            return new GeoPosition(position.Latitude, PassageGrid.WrapNear(position.Longitude, 0));
        }
    }

    private static CoverageArea StationFootprint(WaterLevelStation station, double radiusMeters)
    {
        const int vertices = 36;
        const double earthRadius = 6_371_008.8;
        var lat = station.Latitude * Math.PI / 180;
        var ring = new List<GeoPosition>(vertices + 1);
        for (var i = 0; i < vertices; i++)
        {
            var bearing = 2 * Math.PI * i / vertices;
            var dLat = radiusMeters * Math.Cos(bearing) / earthRadius;
            var dLon = radiusMeters * Math.Sin(bearing) / (earthRadius * Math.Max(Math.Cos(lat), 1e-6));
            ring.Add(new GeoPosition(station.Latitude + (dLat * 180 / Math.PI), station.Longitude + (dLon * 180 / Math.PI)));
        }

        ring.Add(ring[0]);
        return new CoverageArea { ExteriorRing = ring };
    }

    public IReadOnlyList<IWaterLevelSeries> Locate(GeoPosition position)
    {
        var (latitude, longitude) = (position.Latitude, position.Longitude);
        var result = new List<IWaterLevelSeries>();
        foreach (var grid in _grids)
        {
            if (GridSeries.TryCreate(grid, latitude, longitude) is { } series)
            {
                result.Add(series);
            }
        }

        var stations = new List<StationSeries>();
        var here = new GeoPosition(latitude, longitude);
        foreach (var (datasetId, dataset) in _stations)
        {
            if (NearestStation(dataset.Stations, here) is ({ } nearest, var distance))
            {
                stations.Add(new StationSeries(datasetId, dataset.VerticalDatum, nearest, distance));
            }
        }

        stations.Sort((a, b) => a.Source.DistanceMeters!.Value.CompareTo(b.Source.DistanceMeters!.Value));
        result.AddRange(stations);
        return result;
    }

    // The flat-earth distance below is within 0.6 % of the WGS-84 geodesic at
    // the station reach (10 km), so a station is a candidate when its flat
    // distance is within this factor of the nearest one's or of the reach.
    private const double CandidateBand = 1.02;
    private const double EarthRadiusMeters = 6_371_008.8;

    // The nearest station with values within the reach, by water (the WGS-84
    // geodesic where no charted land is in the way), or none. A cheap
    // flat-earth distance ranks the stations first, so only the few near the
    // nearest one (and none beyond the reach) need the dearer distance: a
    // chart adjustment asks this at every sampled node. The distance by water
    // is never shorter than the straight one, so once a station's flat
    // distance is past the best found, none further can win.
    private (WaterLevelStation? Station, double Distance) NearestStation(IReadOnlyList<WaterLevelStation> stations, GeoPosition here)
    {
        var cosLat = Math.Cos(here.Latitude * Math.PI / 180);
        var bestFlat = double.PositiveInfinity;
        foreach (var station in stations)
        {
            if (station.NumberOfTimes > 0)
            {
                bestFlat = Math.Min(bestFlat, FlatDistance(here, station, cosLat));
            }
        }

        if (bestFlat > _maxStationDistance * CandidateBand)
        {
            return (null, double.PositiveInfinity);
        }

        var candidates = new List<(WaterLevelStation Station, double Flat)>();
        var limit = _reach.ByWater ? _maxStationDistance * CandidateBand : bestFlat * CandidateBand;
        foreach (var station in stations)
        {
            if (station.NumberOfTimes > 0 && FlatDistance(here, station, cosLat) is var flat && flat <= limit)
            {
                candidates.Add((station, flat));
            }
        }

        candidates.Sort((a, b) => a.Flat.CompareTo(b.Flat));
        WaterLevelStation? nearest = null;
        var best = double.PositiveInfinity;
        foreach (var (station, flat) in candidates)
        {
            if (flat > best * CandidateBand)
            {
                break;
            }

            if (_reach.DistanceMeters(new GeoPosition(station.Latitude, station.Longitude), here) is { } d && d < best)
            {
                best = d;
                nearest = station;
            }
        }

        return best <= _maxStationDistance ? (nearest, best) : (null, double.PositiveInfinity);
    }

    private static double FlatDistance(GeoPosition here, WaterLevelStation station, double cosLat)
    {
        var dLat = (station.Latitude - here.Latitude) * Math.PI / 180;
        var dLon = station.Longitude - here.Longitude;
        dLon = (dLon + 540) % 360 - 180;
        dLon *= Math.PI / 180 * cosLat;
        return EarthRadiusMeters * Math.Sqrt((dLat * dLat) + (dLon * dLon));
    }

    /// <summary>One feature instance of a gridded dataset: its time steps, on one vertical datum.</summary>
    /// <param name="DatasetId">The dataset.</param>
    /// <param name="Steps">The instance's coverages, one per time step.</param>
    /// <param name="VerticalDatum">The instance's vertical datum, its own or the dataset's.</param>
    /// <param name="Partial">Whether the dataset has other instances, so a node without values here can have them there.</param>
    /// <param name="Grid">The grid.</param>
    /// <param name="Spacing">The finer spacing, in native units.</param>
    /// <param name="Issued">When the dataset was issued.</param>
    private sealed record GridCandidate(
        string DatasetId, IReadOnlyList<WaterLevelCoverage> Steps, int? VerticalDatum, bool Partial,
        PassageGrid Grid, double Spacing, DateTime? Issued)
    {
        public static IEnumerable<GridCandidate> Create(string datasetId, S104Dataset model, ICrsTransformFactory transforms)
        {
            var instances = model.Coverages.GroupBy(c => c.GroupPath, StringComparer.Ordinal).Select(g => g.ToList()).ToList();
            return instances
                .Select(steps => TryCreate(datasetId, model, steps, instances.Count > 1, transforms))
                .OfType<GridCandidate>();
        }

        /// <summary>Whether the instance has a value at a node at any time.</summary>
        public bool HasValueAt(int index) => Steps.Any(s => IsValue(s.Values[index].Height));

        private static GridCandidate? TryCreate(
            string datasetId, S104Dataset model, List<WaterLevelCoverage> steps, bool partial, ICrsTransformFactory transforms)
        {
            var first = steps[0];
            try
            {
                var grid = PassageGrid.Create(
                    first.OriginLatitude, first.OriginLongitude,
                    first.SpacingLatitudinal, first.SpacingLongitudinal,
                    first.NumPointsLatitudinal, first.NumPointsLongitudinal,
                    model.HorizontalCRS,
                    model.AxisOrder,
                    transforms);
                return new GridCandidate(
                    datasetId,
                    steps,
                    model.GetVerticalDatum(first),
                    partial,
                    grid,
                    Math.Min(Math.Abs(first.SpacingLatitudinal), Math.Abs(first.SpacingLongitudinal)),
                    S100IssueTime.Parse(model.IssueDate, model.IssueTime));
            }
            catch (Exception ex) when (ex is NotSupportedException or FormatException or OverflowException or ArgumentException)
            {
                // A CRS the factory can't reproject can't be sampled.
                return null;
            }
        }
    }

    private sealed class GridSeries : IWaterLevelSeries
    {
        private readonly IReadOnlyList<WaterLevelCoverage> _steps;
        private readonly int _index;

        private GridSeries(GridCandidate grid, int row, int col, int index)
        {
            _steps = grid.Steps;
            _index = index;
            Source = new WaterLevelSourceInfo(
                grid.DatasetId,
                WaterLevelSourceKind.Grid,
                grid.VerticalDatum,
                GridCell: string.Create(CultureInfo.InvariantCulture, $"{row},{col}"));
            Start = DateTime.SpecifyKind(_steps[0].TimePoint, DateTimeKind.Utc);
            End = DateTime.SpecifyKind(_steps[^1].TimePoint, DateTimeKind.Utc);
        }

        public WaterLevelSourceInfo Source { get; }

        public DateTime Start { get; }

        public DateTime End { get; }

        public static GridSeries? TryCreate(GridCandidate candidate, double lat, double lon)
        {
            if (candidate.Grid.FindCell(lat, lon) is not (var row, var col))
            {
                return null;
            }

            // The node belongs to another instance's datum area when this one
            // has no value there.
            var index = (row * candidate.Grid.Columns) + col;
            return candidate.Partial && !candidate.HasValueAt(index)
                ? null
                : new GridSeries(candidate, row, col, index);
        }

        public WaterLevelReading? ValueAt(DateTime utc) =>
            Interpolate(_steps.Count, TimeAt, i => _steps[i].Values[_index].Height, i => _steps[i].UncertaintyAt(_index), utc);

        public IReadOnlyList<DateTime> StepsWithin(DateTime start, DateTime end) =>
            Steps(_steps.Count, TimeAt, start, end);

        private DateTime TimeAt(int i) => DateTime.SpecifyKind(_steps[i].TimePoint, DateTimeKind.Utc);
    }

    private sealed class StationSeries : IWaterLevelSeries
    {
        private readonly WaterLevelStation _station;

        public StationSeries(string datasetId, int? datum, WaterLevelStation station, double distance)
        {
            _station = station;
            Source = new WaterLevelSourceInfo(datasetId, WaterLevelSourceKind.Station, datum, station.Identifier, distance);
            Start = DateTime.SpecifyKind(station.TimeAt(0), DateTimeKind.Utc);
            End = DateTime.SpecifyKind(station.TimeAt(station.NumberOfTimes - 1), DateTimeKind.Utc);
        }

        public WaterLevelSourceInfo Source { get; }

        public DateTime Start { get; }

        public DateTime End { get; }

        public WaterLevelReading? ValueAt(DateTime utc) =>
            Interpolate(_station.NumberOfTimes, TimeAt, i => _station.Heights[i], _station.UncertaintyAt, utc);

        public IReadOnlyList<DateTime> StepsWithin(DateTime start, DateTime end) =>
            Steps(_station.NumberOfTimes, TimeAt, start, end);

        private DateTime TimeAt(int i) => DateTime.SpecifyKind(_station.TimeAt(i), DateTimeKind.Utc);
    }

    private static List<DateTime> Steps(int count, Func<int, DateTime> timeAt, DateTime start, DateTime end)
    {
        var result = new List<DateTime>();
        for (var i = 0; i < count; i++)
        {
            var t = timeAt(i);
            if (t >= start && t <= end)
            {
                result.Add(t);
            }
        }

        return result;
    }

    /// <summary>
    /// Linear interpolation between the steps either side of <paramref name="utc"/>.
    /// The nearest step must hold a value; when the other is NoData, the
    /// nearest value is used as is.
    /// </summary>
    private static WaterLevelReading? Interpolate(int count, Func<int, DateTime> timeAt, Func<int, float> heightAt, Func<int, double?> uncertaintyAt, DateTime utc)
    {
        if (count == 0)
        {
            return null;
        }

        int lo = 0, hi = count;
        while (lo < hi)
        {
            var mid = lo + ((hi - lo) / 2);
            if (timeAt(mid) < utc) lo = mid + 1;
            else hi = mid;
        }

        var after = Math.Min(lo, count - 1);
        var before = Math.Max(lo - 1, 0);
        var tBefore = timeAt(before);
        var tAfter = timeAt(after);
        var nearest = (utc - tBefore).Duration() <= (tAfter - utc).Duration() ? before : after;
        var hNearest = heightAt(nearest);
        if (!IsValue(hNearest))
        {
            return null;
        }

        var hBefore = heightAt(before);
        var hAfter = heightAt(after);
        if (before == after || !IsValue(hBefore) || !IsValue(hAfter) || tAfter <= tBefore)
        {
            return new WaterLevelReading(hNearest, timeAt(nearest)) { UncertaintyMeters = uncertaintyAt(nearest) };
        }

        var f = Math.Clamp((utc - tBefore).TotalSeconds / (tAfter - tBefore).TotalSeconds, 0, 1);
        var (uBefore, uAfter) = (uncertaintyAt(before), uncertaintyAt(after));
        return new WaterLevelReading(hBefore + f * (hAfter - hBefore), timeAt(nearest))
        {
            UncertaintyMeters = f is 0 or 1
                ? uncertaintyAt(nearest)
                : uBefore is { } a && uAfter is { } b ? Math.Max(a, b) : uBefore ?? uAfter,
        };
    }

    private static bool IsValue(float h) => h != S104CoverageSource.FillValue && float.IsFinite(h);
}
