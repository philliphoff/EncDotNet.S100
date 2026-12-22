using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Secrets;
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

    private SonarAddinFolder? _noAddins;

    public SonarRig(Func<SonarConfiguration, SonarConfiguration>? setUp = null)
    {
        Charts = new RouteCheckSources { Depth = new Seabed(() => Charted), WaterLevel = new Tide() };
        State = new SonarState(Settings);
        Service = new SonarService(State, new SonarEnvironment
        {
            Position = Position,
            Geometry = new Hull(),
            IsOwnShipOn = () => IsOwnShipOn,
            Charts = () => Charts,
            ApplyUndeclaredDatum = () => false,
            OpenSource = input => OpenSource(input),
            SourceVersion = input => SourceVersion(input),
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

    /// <summary>Makes a live input's source; none is understood until a test sets it.</summary>
    public Func<SonarInput, ISonarSource?> OpenSource { get; set; } = static _ => null;

    /// <summary>What says that a live input must be opened again.</summary>
    public Func<SonarInput, object?> SourceVersion { get; set; } = static _ => null;

    public Queue<string?> Picks { get; } = new();

    public int ListsShown { get; private set; }

    public Mariner MarinerSettings { get; } = new();

    public SonarState State { get; }

    public SonarService Service { get; }

    public SonarInputsViewModel List() =>
        List(_noAddins ??= new SonarAddinFolder(this), new InMemorySecretStore());

    /// <summary>The list, with the add-ins of a folder.</summary>
    public SonarInputsViewModel List(SonarAddinFolder folder, ISecretStore secrets) =>
        new(State, Service, folder.Open(secrets), folder, () => Task.FromResult(Picks.Dequeue()), () => ListsShown++, static a => a());

    public SonarPanelViewModel Panel(SonarInputsViewModel list, Action<GeoPosition>? centreOn = null) =>
        new(State, Service, MarinerSettings, list, centreOn ?? (static _ => { }), static a => a());

    /// <summary>A live sonar on the network, switched on.</summary>
    public static SonarInput Sonar(string id) => new() { Id = id, Kind = SonarInputKind.PingFrames, Address = "udp:" + id, IsOn = true };

    /// <summary>Looks until <paramref name="done"/>, for what happens on other threads.</summary>
    public async Task LookUntil(Func<bool> done, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!done() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10, cancellationToken);
            Time.Advance(TimeSpan.FromMilliseconds(100));
        }

        Assert.True(done());
    }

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

    public void Dispose()
    {
        Service.Dispose();
        _noAddins?.Dispose();
    }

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

    /// <summary>Two metres of water now, and five a week earlier.</summary>
    private sealed class Tide : IWaterLevelSource
    {
        public IReadOnlyList<IWaterLevelSeries> Locate(GeoPosition position) => [new Series()];

        private sealed class Series : IWaterLevelSeries
        {
            public WaterLevelSourceInfo Source { get; } = new("104TEST", WaterLevelSourceKind.Grid, Mllw);

            public DateTime Start => T0.UtcDateTime.AddDays(-8);

            public DateTime End => T0.UtcDateTime.AddDays(1);

            public WaterLevelReading? ValueAt(DateTime utc) => new WaterLevelReading(utc < T0.UtcDateTime.AddDays(-1) ? 5 : 2, utc);

            public IReadOnlyList<DateTime> StepsWithin(DateTime start, DateTime end) =>
                [.. Enumerable.Range(0, 9 * 24 + 1).Select(h => Start.AddHours(h)).Where(t => t >= start && t <= end)];
        }
    }
}
