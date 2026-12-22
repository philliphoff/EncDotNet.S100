using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.Datasets.S102.Validation;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.S102.Tests.Grids;

/// <summary><see cref="LiveBathymetryRecorder"/>: what it keeps, and the S-102 it exports (#2137).</summary>
public sealed class LiveBathymetryRecorderTests : IDisposable
{
    private const int Mllw = 12;
    private const int Utm10N = 32610;

    private static readonly DateTimeOffset Start = new(2026, 6, 15, 23, 59, 50, TimeSpan.Zero);

    private readonly string _directory = Directory.CreateTempSubdirectory("live-recorder-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Export_InTheRecordedLattice_RoundTripsDepthsUncertaintyFillAndDatum()
    {
        var source = new GridSource();
        using var recorder = new LiveBathymetryRecorder(source);
        source.Ping(0, (0, 0, 12.5f, 0.2f), (2, 0, 11f, float.NaN), (0, 4, 9.25f, 0.3f));
        source.Ping(20, (2, 4, 9.5f, 0.4f));

        var export = recorder.Export(new LiveBathymetryExportOptions { VerticalDatum = Mllw });
        var read = RoundTrip(export);

        Assert.Equal(Utm10N, read.HorizontalCRS);
        Assert.Equal(Mllw, read.VerticalDatum);
        Assert.Equal("20260616", read.IssueDate);
        Assert.Equal("000010Z", read.IssueTime);
        var coverage = Assert.Single(read.Coverages);
        Assert.Equal((3, 2), (coverage.NumPointsLatitudinal, coverage.NumPointsLongitudinal));
        const float fill = S102DatasetWriter.FillValue;
        Assert.Equal(
            [new(12.5f, 0.2f), new(11f, fill), new(fill, fill), new(fill, fill), new(9.25f, 0.3f), new(9.5f, 0.4f)],
            coverage.Values);
        Assert.Equal(GridSource.OriginX, coverage.OriginLongitude, 6);
        Assert.Equal(GridSource.OriginY, coverage.OriginLatitude, 6);

        Assert.Equal(
            new LiveBathymetryProvenance("test", "Test sonar", Start, Start.AddSeconds(20), DynamicCoverageVerticalReferenceKind.VerticalDatum, Mllw, 4, 0),
            export.Provenance);
    }

    [Fact]
    public void Export_UnreducedDepths_DeclaresALocalDatum()
    {
        var source = new GridSource { Reference = DynamicCoverageVerticalReferenceKind.InstantaneousWaterline, Datum = null };
        using var recorder = new LiveBathymetryRecorder(source);
        source.Ping(0, (0, 0, 12f, 0.2f));

        Assert.Throws<InvalidOperationException>(() => recorder.Export(new LiveBathymetryExportOptions { VerticalDatum = Mllw }));
        var export = recorder.Export(new LiveBathymetryExportOptions { AllowUnreducedDepths = true });

        Assert.Equal(LiveBathymetryRecorder.UnreducedVerticalDatum, RoundTrip(export).VerticalDatum);
        Assert.Equal(DynamicCoverageVerticalReferenceKind.InstantaneousWaterline, export.Provenance.VerticalReference);
    }

    [Fact]
    public void Export_KeepsVerticalReferencesApart_WhenTheWaterLevelDropsOut()
    {
        var source = new GridSource();
        using var recorder = new LiveBathymetryRecorder(source);
        source.Ping(0, (0, 0, 10f, 0.2f), (2, 0, 10f, 0.2f));
        source.Reference = DynamicCoverageVerticalReferenceKind.Unreduced;
        source.Datum = null;
        source.Ping(1, (0, 0, 13f, 0.2f));

        var reduced = recorder.Export(new LiveBathymetryExportOptions { VerticalDatum = Mllw });
        var unreduced = recorder.Export(new LiveBathymetryExportOptions { AllowUnreducedDepths = true });

        Assert.Equal([10f, 10f], reduced.Grid.Depth);
        Assert.Equal((2, 1), (reduced.Provenance.ExportedCells, reduced.Provenance.OmittedCells));
        Assert.Equal([13f], unreduced.Grid.Depth);
        Assert.Equal((1, 2), (unreduced.Provenance.ExportedCells, unreduced.Provenance.OmittedCells));
    }

    [Fact]
    public void Recording_OutlivesEvictionAndReset_AndKeepsTheShoalerOfTwoVisits()
    {
        var source = new GridSource(maxTiles: 1);
        using var recorder = new LiveBathymetryRecorder(source);

        // Tiles are 16 m wide; each ping evicts the last one's tile.
        source.Ping(0, (0, 0, 10f, 0.2f));
        source.Ping(1, (16, 0, 11f, 0.2f));
        source.Ping(2, (0, 0, 14f, 0.2f), (2, 0, 9f, 0.2f));
        source.Reset();
        source.Ping(3, (2, 0, 8f, 0.1f));

        Assert.Equal(3, recorder.RecordedCells);
        var grid = recorder.Export(new LiveBathymetryExportOptions { VerticalDatum = Mllw }).Grid;
        Assert.Equal(9, grid.Columns);
        Assert.Equal([10f, 8f, 11f], [grid.Depth[0], grid.Depth[1], grid.Depth[8]]);
        Assert.All(grid.Depth[2..8], d => Assert.True(float.IsNaN(d)));
    }

    [Fact]
    public void Recording_StartsAndStopsWhenAsked()
    {
        var source = new GridSource();
        source.Ping(0, (0, 0, 10f, 0.2f));
        source.Ping(1, (2, 0, 10f, 0.2f));
        using var whole = new LiveBathymetryRecorder(source);
        using var later = new LiveBathymetryRecorder(source, Start.AddSeconds(1));
        source.Ping(2, (4, 0, 10f, 0.2f));
        whole.Stop();
        source.Ping(3, (6, 0, 10f, 0.2f));

        Assert.False(whole.IsRecording);
        Assert.True(later.IsRecording);
        Assert.Equal(3, whole.RecordedCells);
        Assert.Equal(3, later.RecordedCells);
        Assert.Equal(Start.AddSeconds(1), later.Export(new LiveBathymetryExportOptions { VerticalDatum = Mllw }).Provenance.FirstObservedUtc);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    [InlineData(5.0)]
    public void Export_FromWebMercator_LeavesNoHolesInAnObservedArea_AndNoShoalBehind(double cellSize)
    {
        // Web Mercator's lattice at 60°N is half the size on the ground and
        // turned against the UTM one, the case that leaves holes.
        var source = new GridSource(crs: "EPSG:3857", originX: 1_200_000, originY: 8_400_000);
        using var recorder = new LiveBathymetryRecorder(source);
        var returns = new List<(double, double, float, float)>();
        for (var y = 0; y < 60; y++)
        {
            for (var x = 0; x < 60; x++)
            {
                returns.Add((x * 2, y * 2, x == 31 && y == 17 ? 3f : 10f, 0.2f));
            }
        }

        source.Ping(0, [.. returns]);

        var grid = recorder.Export(new LiveBathymetryExportOptions { VerticalDatum = Mllw, CellSize = cellSize }).Grid;

        Assert.Equal(32632, grid.HorizontalCrs);
        Assert.Contains(3f, grid.Depth);

        // Only the slivers at the turned grid's edges may be empty.
        for (var row = 0; row < grid.Rows; row++)
        {
            var line = grid.Depth.AsSpan(row * grid.Columns, grid.Columns);
            var first = line.IndexOfAnyExcept(float.NaN);
            var last = line.LastIndexOfAnyExcept(float.NaN);
            if (first >= 0)
            {
                Assert.Equal(-1, line[first..(last + 1)].IndexOf(float.NaN));
            }
        }
    }

    [Fact]
    public void Export_RefusesOptionsThatDontChooseOneReference()
    {
        var source = new GridSource();
        using var recorder = new LiveBathymetryRecorder(source);
        Assert.Throws<InvalidOperationException>(() => recorder.Export(new LiveBathymetryExportOptions { VerticalDatum = Mllw }));
        source.Ping(0, (0, 0, 10f, 0.2f));

        Assert.Throws<ArgumentException>(() => recorder.Export(new LiveBathymetryExportOptions()));
        Assert.Throws<ArgumentException>(() => recorder.Export(new LiveBathymetryExportOptions { VerticalDatum = Mllw, AllowUnreducedDepths = true }));
        Assert.Throws<ArgumentException>(() => recorder.Export(new LiveBathymetryExportOptions { VerticalDatum = 99 }));
        Assert.Throws<ArgumentException>(() => recorder.Export(new LiveBathymetryExportOptions { VerticalDatum = Mllw, HorizontalCrs = 3857 }));
        Assert.Throws<ArgumentException>(() => recorder.Export(new LiveBathymetryExportOptions { VerticalDatum = Mllw, CellSize = 0 }));
    }

    private S102Dataset RoundTrip(LiveBathymetryExport export)
    {
        var path = Path.Combine(_directory, "102TEST.h5");
        PureHdfWriter.Write(S102DatasetWriter.Encode(export.Dataset), path);
        using var file = PureHdfFile.Open(path);
        var read = S102DatasetReader.Read(file);
        Assert.Empty(S102DatasetRules.Validate(read).Findings);
        return read;
    }

    /// <summary>A live grid as a source, with returns given in metres from its origin.</summary>
    private sealed class GridSource : IDynamicCoverageSource
    {
        public const double OriginX = 544_000;
        public const double OriginY = 5_264_000;

        private readonly LiveBathymetryGrid _grid;
        private readonly double _originX;
        private readonly double _originY;

        public GridSource(int maxTiles = 4096, string crs = "EPSG:32610", double originX = OriginX, double originY = OriginY)
        {
            _originX = originX;
            _originY = originY;
            _grid = new LiveBathymetryGrid(new LiveBathymetryGridOptions { CellSize = 2, TileSize = 8, MaxTiles = maxTiles, HorizontalCrs = crs });
            Metadata = new DynamicCoverageMetadata
            {
                DisplayName = "Test sonar",
                Plane = S98DisplayPlane.Bathymetry,
                HorizontalCrs = crs,
                CellSize = 2,
                TileSize = 8,
                VerticalReference = DynamicCoverageVerticalReferenceKind.VerticalDatum,
                ValueFields = [],
            };
        }

        public event EventHandler<DynamicCoverageChangedEventArgs>? Changed;

        public DynamicCoverageVerticalReferenceKind Reference { get; set; } = DynamicCoverageVerticalReferenceKind.VerticalDatum;

        public int? Datum { get; set; } = Mllw;

        public string Id => "test";

        public DynamicCoverageMetadata Metadata { get; }

        public IReadOnlyList<DynamicCoverageTileKey> ActiveTileKeys => _grid.GetActiveTileKeys();

        public BoundingBox? GeographicExtent => null;

        public DynamicCoverageTileSnapshot? GetTileSnapshot(DynamicCoverageTileKey key) => _grid.GetTileSnapshot(key);

        public DynamicCoverageCellSample? Sample(GeoPosition position) => null;

        public void Ping(int second, params (double X, double Y, float Depth, float Uncertainty)[] returns)
        {
            var result = _grid.Ingest(
                returns.Select(r => new LiveBathymetryObservation(_originX + r.X, _originY + r.Y, r.Depth, r.Uncertainty, 1f, Start.AddSeconds(second))).ToArray(),
                Reference,
                Datum);
            Changed?.Invoke(this, new DynamicCoverageChangedEventArgs(DynamicSourceChangeKind.Updated, result.DirtyTiles, result.EvictedTiles));
        }

        public void Reset() =>
            Changed?.Invoke(this, new DynamicCoverageChangedEventArgs(DynamicSourceChangeKind.Reset, [], _grid.Clear()));
    }
}
