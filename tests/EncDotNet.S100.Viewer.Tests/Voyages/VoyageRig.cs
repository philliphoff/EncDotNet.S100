using EncDotNet.S100.DataModel;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Voyages;
using EncDotNet.S100.Viewer.Tests.Notifications;
using EncDotNet.S100.Viewer.Tests.RouteTraffic;

namespace EncDotNet.S100.Viewer.Tests.Voyages;

/// <summary>
/// A <see cref="VoyageBindingService"/> over <see cref="RouteTrafficFixture"/>'s
/// routes and AIS layer, with one fleet holding MV AURORA (IMO 9074729, MMSI 5).
/// The route runs north from <see cref="RouteTrafficFixture.Start"/> for 5 NM,
/// then east for 10 NM.
/// </summary>
internal sealed class VoyageRig : IAsyncDisposable
{
    public const uint AuroraMmsi = 5;
    public static readonly ImoNumber AuroraImo = new(9074729);
    public static readonly VesselKey Aurora = VesselKey.ForImo(AuroraImo);

    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), $"s100-voyages-{Guid.NewGuid():N}.json");

    public VoyageRig(VoyageSettings? saved = null)
    {
        Traffic = new RouteTrafficFixture();
        Fleets = new FleetState(new ViewerSettings { SettingsFilePath = _settingsPath }, Traffic.Clock, lastKnownSaveDelayMs: 0);
        Fleet = Fleets.CreateFleet("Pacific Tankers", "PAC", VesselMarkColour.Blue);
        Fleets.AddOrUpdateVessel(Fleet.Id, new VesselProfile
        {
            Key = Aurora,
            Imo = AuroraImo,
            BoundMmsi = AuroraMmsi,
            Name = "MV AURORA",
        });
        Notifications = new NotificationService(new ImmediateUiDispatcher(), Traffic.Clock, new RecordingUrls());
        Saved = saved;
        Service = Create(saved);
    }

    public RouteTrafficFixture Traffic { get; }

    public FleetState Fleets { get; }

    public FleetDefinition Fleet { get; }

    public NotificationService Notifications { get; }

    public VoyageBindingService Service { get; private set; }

    /// <summary>How the service publishes to the UI thread; at once unless a test queues it.</summary>
    public Action<Action> Post { get; set; } = static action => action();

    /// <summary>What the service last saved.</summary>
    public VoyageSettings? Saved { get; private set; }

    public Route Route => Traffic.Route;

    /// <summary>A service over the same routes and fleets, as after a restart.</summary>
    public VoyageBindingService Create(VoyageSettings? saved) => new(
        Traffic.Routes,
        Fleets,
        () => Traffic.Layer.Tracker,
        saved,
        settings => Saved = settings,
        Traffic.Clock,
        action => Post(action),
        Notifications,
        start: false);

    /// <summary>Reports MV AURORA and evaluates the voyages.</summary>
    public void Report(GeoPosition position, double course, double knots = 12)
    {
        Traffic.Report(AuroraMmsi, position, course, knots, "MV AURORA");
        Service.EvaluateNow();
    }

    public async ValueTask DisposeAsync()
    {
        Service.Dispose();
        Fleets.Dispose();
        await Traffic.DisposeAsync();
        if (File.Exists(_settingsPath))
            File.Delete(_settingsPath);
    }
}
