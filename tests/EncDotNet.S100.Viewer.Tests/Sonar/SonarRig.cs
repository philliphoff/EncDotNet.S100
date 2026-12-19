using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Sonar.Transport;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Sonar;
using EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests.Sonar;

/// <summary>
/// The sonar over a made-up sea: charted 20 m on MLLW (or what the test sets)
/// with 2 m of water on top, and own ship heading north at 10 knots.
/// </summary>
internal sealed class SonarRig : IDisposable
{
    public const int Mllw = 12;

    public static readonly GeoPosition Start = new(0.01, 0.01);

    public static readonly DateTimeOffset T0 = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    public SonarRig(Func<SonarConfiguration, SonarConfiguration>? setUp = null)
    {
        Charts = new RouteCheckSources { Depth = new Seabed(() => Charted), WaterLevel = new Tide() };
        State = new SonarState(Settings);
        Service = new SonarService(State, new SonarInputs
        {
            Position = Position,
            Geometry = new Hull(),
            IsOwnShipOn = () => IsOwnShipOn,
            Charts = () => Charts,
            ApplyUndeclaredDatum = () => false,
            OpenPort = port => OpenPort(port),
            Time = Time,
            Logger = NullLogger<SonarService>.Instance,
        });
        if (setUp is not null)
            State.Update(setUp);
    }

    public ViewerSettings Settings { get; } = new() { IsReadOnly = true };

    public FakeTimeProvider Time { get; } = new(T0);

    public StubOwnShipPositionProvider Position { get; } = new();

    public bool IsOwnShipOn { get; set; } = true;

    public ChartedDepth? Charted { get; set; } = new(20, ChartedDepthKind.Bathymetry, VerticalDatum: Mllw, DatasetId: "102TEST");

    public RouteCheckSources Charts { get; set; }

    public Func<int, ISonarPingTransport> OpenPort { get; set; } = _ => throw new InvalidOperationException("No port.");

    public Mariner MarinerSettings { get; } = new();

    public SonarState State { get; }

    public SonarService Service { get; }

    public SonarPanelViewModel Panel(Action<GeoPosition>? centreOn = null) =>
        new(State, Service, MarinerSettings, centreOn ?? (static _ => { }), static a => a());

    public void ReportPosition(GeoPosition? position = null, bool isStale = false)
    {
        var at = position ?? Start;
        Position.Push(new OwnShipPosition(
            at.Latitude, at.Longitude, Angle.Zero, Speed.FromKnots(10), Time.GetUtcNow(), Angle.Zero, IsStale: isStale));
    }

    /// <summary>Lets the sonar look this many times, a second apart.</summary>
    public void Run(int looks)
    {
        for (var i = 0; i < looks; i++)
            Time.Advance(SonarService.Interval);
    }

    /// <summary>A rig with the simulator on and the water ahead confirmed.</summary>
    public static SonarRig Running(Func<SonarConfiguration, SonarConfiguration>? setUp = null)
    {
        var rig = new SonarRig(c => (setUp ?? (static x => x))(c with { IsOn = true }));
        rig.ReportPosition();
        rig.Run(5);
        return rig;
    }

    public void Dispose() => Service.Dispose();

    internal sealed class Mariner : IMarinerSettingsProvider
    {
        public MarinerSettings Current => EncDotNet.S100.Pipelines.MarinerSettings.Default;

        public event Action<MarinerSettings>? Changed { add { } remove { } }
    }

    private sealed class Hull : IOwnShipVesselGeometryProvider
    {
        public DynamicVesselGeometry? Current { get; } = new() { LengthMetres = 40, BeamMetres = 10, BowOffsetMetres = 20, PortOffsetMetres = 5 };

        public event EventHandler? Changed { add { } remove { } }
    }

    private sealed class Seabed(Func<ChartedDepth?> depth) : IChartedDepthSource
    {
        public double? FinestGridSpacingMeters(BoundingBox extent) => 4;

        public ChartedDepth? Sample(GeoPosition position) => depth();

        public ChartedDepth? SampleBathymetry(GeoPosition position) => depth() is { Kind: ChartedDepthKind.Bathymetry } d ? d : null;
    }

    private sealed class Tide : IWaterLevelSource
    {
        public IReadOnlyList<IWaterLevelSeries> Locate(GeoPosition position) => [new Series()];

        private sealed class Series : IWaterLevelSeries
        {
            public WaterLevelSourceInfo Source { get; } = new("104TEST", WaterLevelSourceKind.Grid, Mllw);

            public DateTime Start => T0.UtcDateTime.AddDays(-1);

            public DateTime End => T0.UtcDateTime.AddDays(1);

            public WaterLevelReading? ValueAt(DateTime utc) => new WaterLevelReading(2, utc);

            public IReadOnlyList<DateTime> StepsWithin(DateTime start, DateTime end) =>
                [.. Enumerable.Range(0, 49).Select(h => Start.AddHours(h)).Where(t => t >= start && t <= end)];
        }
    }
}
