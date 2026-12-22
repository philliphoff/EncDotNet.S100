using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Watch;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.Tests.RouteTraffic;
using EncDotNet.S100.Viewer.ViewModels.Watch;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The shore watch over a real AIS layer on a fake clock, own ship off: a
/// harbour with a west and an east sector meeting at <see cref="Middle"/>.
/// </summary>
internal sealed class WatchRig : IAsyncDisposable
{
    public const uint Sprite = 11;
    public const uint Star = 12;
    public const double GateLongitude = -122.45;
    public static readonly GeoPosition Middle = new(47.60, -122.40);
    public static readonly GeoPosition AnchorSpot = new(47.60, -122.46);
    public static readonly TargetPair Pair = new(TargetId.ForMmsi(Sprite), TargetId.ForMmsi(Star));

    public WatchRig()
    {
        Areas = new WatchAreaState(new ViewerSettings { IsReadOnly = true });
        Watch = new WatchEncounterService(Fixture.Session, Areas, Fixture.Clock);
        AnchorWatch = new WatchAnchorService(Fixture.Session, Areas, () => Charts, Fixture.Clock, a => a(), a => a());
        Alerts = new TrafficAlertService(Fixture.Session, Fixture.Traffic, Fixture.Inputs, Watch, AnchorWatch, Fixture.Clock, a => a());
        Tags = new VesselTagState(new ViewerSettings { IsReadOnly = true }, Fixture.Clock, TimeZoneInfo.Utc);
        Reporting = new WatchReportingService(Fixture.Session, Areas, Fixture.Clock, a => a());
        var vessels = new WatchVessels(Fixture.Session, Tags);
        Encounters = new WatchEncountersViewModel(Alerts, Watch, Selection, new WatchEncountersServices
        {
            Vessels = vessels,
            TimeFormat = new RouteTrafficFixture.Utc(),
            Time = Fixture.Clock,
            Post = a => a(),
            CenterOn = Centred.Add,
        });
        Reports = new WatchReportsViewModel(Reporting, new WatchReportsServices
        {
            Areas = Areas,
            Alerts = Alerts,
            Vessels = vessels,
            Selection = SelectedVessel,
            TimeFormat = new RouteTrafficFixture.Utc(),
            Time = Fixture.Clock,
            CenterOn = Centred.Add,
            PickExportFile = name =>
            {
                SuggestedExport = name;
                return Task.FromResult(ExportFile);
            },
        });
        AnchorDrawing = new WatchAnchorDrawing(AnchorWatch, Areas, SelectedVessel);
        Anchored = new WatchAnchoredViewModel(Alerts, AnchorWatch, new WatchAnchoredServices
        {
            Areas = Areas,
            Vessels = vessels,
            Selection = SelectedVessel,
            TimeFormat = new RouteTrafficFixture.Utc(),
            Time = Fixture.Clock,
            CenterOn = Centred.Add,
        });
    }

    public RouteTrafficFixture Fixture { get; } = new();

    public WatchAreaState Areas { get; }

    public WatchEncounterService Watch { get; }

    public TrafficAlertService Alerts { get; }

    public VesselTagState Tags { get; }

    public SelectedEncounter Selection { get; } = new();

    public WatchEncountersViewModel Encounters { get; }

    public WatchReportingService Reporting { get; }

    public WatchReportsViewModel Reports { get; }

    /// <summary>The loaded charts' features.</summary>
    public ChartWatchFeatureSource Charts { get; set; } = ChartWatchFeatureSource.FromDatasets([]);

    public WatchAnchorService AnchorWatch { get; }

    public WatchAnchorDrawing AnchorDrawing { get; }

    public WatchAnchoredViewModel Anchored { get; }

    public SelectedVessel SelectedVessel { get; } = new();

    public string? ExportFile { get; set; }

    public string? SuggestedExport { get; private set; }

    public List<GeoPosition> Centred { get; } = [];

    public void PutHarbour(params string[] mySectors)
    {
        Areas.Put(
            new WatchArea("harbour", "Harbour", Box(-122.50, -122.30))
            {
                Sectors =
                [
                    new WatchSector("west", "West", Box(-122.50, -122.40)),
                    new WatchSector("east", "East", Box(-122.40, -122.30)),
                ],
            },
            WatchAreaColour.Indigo);
        foreach (var sector in mySectors)
            Areas.SetMine(new WatchSectorKey("harbour", sector), true);
    }

    /// <summary>Puts a north-south reporting line on the harbour, half way across its west sector.</summary>
    public void PutGate() => Areas.PutLine("harbour", Gate());

    /// <summary>The line of <see cref="PutGate"/>: inbound eastward, overdue after 2 minutes.</summary>
    public static ReportingLine Gate() => new("gate", "RP 1 Gull Point", [new(47.56, GateLongitude), new(47.64, GateLongitude)])
    {
        Directions = [Angle.FromDegrees(90)],
        TrafficFlow = TrafficFlow.Inbound,
        OverdueAfter = TimeSpan.FromMinutes(2),
        CommunicationChannels = ["VHF0012"],
        CallSign = "KESTREL VTS",
    };

    /// <summary>Sails a vessel over <see cref="PutGate"/>'s line in a minute, eastbound.</summary>
    public void CrossGate(uint mmsi = Sprite, string? name = "SEA SPRITE", double latitude = 47.60)
    {
        var gate = new GeoPosition(latitude, GateLongitude);
        Fixture.Report(mmsi, RouteTrafficFixture.At(gate, 270, 0.1), 90, 12, name);
        Run(60);
        Fixture.Report(mmsi, RouteTrafficFixture.At(gate, 90, 0.1), 90, 12, name);
        Run(1);
    }

    /// <summary>
    /// SEA SPRITE eastbound and NORDIC STAR northbound, both at 12 kn, pass
    /// near the meeting point in 5 minutes: 0.14 NM apart, and west of the
    /// line between the sectors.
    /// </summary>
    public void ReportCrossing(AisShipType starType = AisShipType.NotAvailable)
    {
        Fixture.Report(Sprite, RouteTrafficFixture.At(Middle, 270, 1.3), 90, 12, "SEA SPRITE");
        Fixture.Report(Star, RouteTrafficFixture.At(RouteTrafficFixture.At(Middle, 270, 0.2), 180, 0.9), 0, 12, "NORDIC STAR", shipType: starType);
    }

    /// <summary>A vessel reports At anchor, drifting at 0.1 kn unless told otherwise.</summary>
    public void Anchor(uint mmsi, GeoPosition position, string? name = null, double knots = 0.1)
    {
        Fixture.Report(mmsi, position, 128, knots, name, status: AisNavigationStatus.AtAnchor);
        Run(1);
    }

    /// <summary>SEA SPRITE anchors in the west sector and drags half a mile east, 0.4 NM outside its circle.</summary>
    public void Drag()
    {
        Anchor(Sprite, AnchorSpot, "SEA SPRITE");
        Run(59);
        Anchor(Sprite, RouteTrafficFixture.At(AnchorSpot, 90, 0.5), knots: 0.8);
        Run(59);
        Anchor(Sprite, RouteTrafficFixture.At(AnchorSpot, 90, 0.5), knots: 0.8);
    }

    /// <summary>Runs the clock a second at a time.</summary>
    public void Run(int seconds)
    {
        for (var i = 0; i < seconds; i++)
            Fixture.Clock.Advance(TimeSpan.FromSeconds(1));
    }

    public ValueTask DisposeAsync()
    {
        Reporting.Dispose();
        Alerts.Dispose();
        AnchorDrawing.Dispose();
        AnchorWatch.Dispose();
        Watch.Dispose();
        return Fixture.DisposeAsync();
    }

    private static GeoPosition[] Box(double west, double east) =>
        [new(47.55, west), new(47.65, west), new(47.65, east), new(47.55, east), new(47.55, west)];
}
