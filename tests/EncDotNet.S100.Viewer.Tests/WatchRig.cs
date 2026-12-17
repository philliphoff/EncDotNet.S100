using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources.Ais;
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
    public static readonly GeoPosition Middle = new(47.60, -122.40);
    public static readonly TargetPair Pair = new(TargetId.ForMmsi(Sprite), TargetId.ForMmsi(Star));

    public WatchRig()
    {
        Areas = new WatchAreaState(new ViewerSettings { IsReadOnly = true });
        Watch = new WatchEncounterService(Fixture.Session, Areas, Fixture.Clock);
        Alerts = new TrafficAlertService(Fixture.Session, Fixture.Traffic, Fixture.Inputs, Watch, Fixture.Clock, a => a());
        Tags = new VesselTagState(new ViewerSettings { IsReadOnly = true }, Fixture.Clock, TimeZoneInfo.Utc);
        Encounters = new WatchEncountersViewModel(Alerts, Watch, Selection, new WatchEncountersServices
        {
            Session = Fixture.Session,
            Tags = Tags,
            TimeFormat = new RouteTrafficFixture.Utc(),
            Time = Fixture.Clock,
            Post = a => a(),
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

    /// <summary>Runs the clock a second at a time.</summary>
    public void Run(int seconds)
    {
        for (var i = 0; i < seconds; i++)
            Fixture.Clock.Advance(TimeSpan.FromSeconds(1));
    }

    public ValueTask DisposeAsync()
    {
        Alerts.Dispose();
        Watch.Dispose();
        return Fixture.DisposeAsync();
    }

    private static GeoPosition[] Box(double west, double east) =>
        [new(47.55, west), new(47.65, west), new(47.65, east), new(47.55, east), new(47.55, west)];
}
