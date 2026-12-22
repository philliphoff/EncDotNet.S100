using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Mcp.Tools.Sonar;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Mcp.Tools.Tests.Fakes;

/// <summary>
/// A live sonar defined by a function of position, judged by the real
/// <see cref="LookAheadEvaluator"/> for a vessel heading north at 10 knots.
/// </summary>
internal sealed class FakeLiveSonar : ILiveSonar
{
    private readonly LookAheadEvaluator _evaluator;
    private readonly DateTimeOffset _now;

    public FakeLiveSonar(Func<GeoPosition, DynamicCoverageCellSample?> cells, RouteCheckSources charts, GeoPosition vessel, DateTimeOffset now)
    {
        _now = now;
        Coverage = new Cells(cells);
        _evaluator = new LookAheadEvaluator(Coverage, charts.Depth, charts.WaterLevel, LookAheadOptions.Default);
        Report = _evaluator.Evaluate(
            new LookAheadVessel(vessel, Angle.Zero, Depth.FromMetres(5))
            {
                SpeedOverGround = Speed.FromKnots(10),
                Beam = Length.FromMetres(20),
                RequiredUkc = Depth.FromMetres(2),
            },
            now);
    }

    public LiveSonarStatus Status { get; set; } = LiveSonarStatus.Running;

    public LookAheadReport Report { get; }

    public LiveSonarSourceKind SourceKind { get; set; } = LiveSonarSourceKind.Simulated;

    public TimeSpan RecordingTimeOffset { get; set; }

    public WaterLevelAtPoint? WaterLevel { get; set; }

    private IDynamicCoverageSource Coverage { get; }

    public LiveDepthReading? ReadAt(GeoPosition position) => _evaluator.ReadAt(position, _now);

    public LiveSonarSnapshot Read() => new()
    {
        Time = _now,
        Status = Status,
        SourceKind = SourceKind,
        Inputs =
        [
            new("simulator", "Simulator", LiveSonarSourceKind.Simulated, LiveSonarInputState.Receiving, LastPing: _now),
            new("bow", "Bow sonar", LiveSonarSourceKind.Live, LiveSonarInputState.Failed, "Port in use"),
        ],
        RecordingTimeOffset = RecordingTimeOffset,
        Coverage = Coverage.Metadata,
        Extent = Coverage.GeographicExtent,
        LastPing = _now,
        WaterLevel = WaterLevel,
        Draught = Depth.FromMetres(5),
        RequiredUkc = Depth.FromMetres(2),
        Report = Status == LiveSonarStatus.Running ? Report : null,
    };

    /// <summary>A cell seen at <paramref name="at"/>; <paramref name="datum"/> makes it a depth already reduced to that datum.</summary>
    public static DynamicCoverageCellSample Cell(double depth, DateTimeOffset at, int? datum = null, bool confirmed = true) => new(
        (float)depth,
        0.3f,
        0.9f,
        at,
        confirmed ? 3 : 1,
        datum is null ? DynamicCoverageVerticalReferenceKind.InstantaneousWaterline : DynamicCoverageVerticalReferenceKind.VerticalDatum,
        datum,
        confirmed ? (float)depth : null);

    private sealed class Cells(Func<GeoPosition, DynamicCoverageCellSample?> sampleAt) : IDynamicCoverageSource
    {
        public string Id => "sonar.test";

        public DynamicCoverageMetadata Metadata { get; } = new()
        {
            DisplayName = "Test sonar",
            HorizontalCrs = "EPSG:3857",
            CellSize = 4,
            TileSize = 64,
            ConfirmationPings = 3,
        };

        public IReadOnlyList<DynamicCoverageTileKey> ActiveTileKeys => [];

        public BoundingBox? GeographicExtent => new(59, 0, 61, 1);

        public event EventHandler<DynamicCoverageChangedEventArgs>? Changed
        {
            add { }
            remove { }
        }

        public DynamicCoverageTileSnapshot? GetTileSnapshot(DynamicCoverageTileKey key) => null;

        public DynamicCoverageCellSample? Sample(GeoPosition position) => sampleAt(position);
    }
}
