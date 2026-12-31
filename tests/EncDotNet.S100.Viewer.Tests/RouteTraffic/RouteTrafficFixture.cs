using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.RouteTraffic;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests.RouteTraffic;

/// <summary>
/// A <see cref="RouteTrafficService"/> over a real AIS layer with a fake input:
/// a route north from <see cref="Start"/> for 5 NM then east for 10 NM, and own
/// ship on it 1 NM short of the turn at 12 kn, so it turns after 5 minutes.
/// </summary>
internal sealed class RouteTrafficFixture : IAsyncDisposable
{
    public static readonly DateTimeOffset T0 = new(2026, 6, 1, 14, 0, 0, TimeSpan.Zero);
    public static readonly GeoPosition Start = new(47.60, -122.40);
    public static readonly GeoPosition Turn = At(Start, 0, 5);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"s100-route-traffic-{Guid.NewGuid():N}");
    private readonly Input _input = new();

    public RouteTrafficFixture(bool simulated = true, bool layerAdded = true)
    {
        Directory.CreateDirectory(_directory);
        Clock = new FakeTimeProvider(T0);
        Routes = new RoutesService(new ClockViewTime(Clock));
        Traffic = new VesselTrafficState(new ViewerSettings { SettingsFilePath = Path.Combine(_directory, "settings.json") });
        Session = new AisLayerSession(Traffic);
        Layer = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "input", MessageSource = _input, Priority = 1 }],
            timeProvider: Clock);
        if (layerAdded)
            Session.Attach(Layer);
        OwnShip = simulated ? new SimulatedShip() : new Ship();
        OwnShipLayer = new OwnShipSource(OwnShip);
        Route = Routes.Routes.CreateRoute("Outer passage");
        Route.AppendWaypoint(Start);
        Route.AppendWaypoint(Turn);
        Route.AppendWaypoint(At(Turn, 90, 10));
        Sail(At(Turn, 180, 1), 0);
        Service = new RouteTrafficService(
            Routes, Session, Inputs, Traffic, OwnShip, OwnShipLayer, () => Followed, Clock, action => action());
    }

    public FakeTimeProvider Clock { get; }

    public RoutesService Routes { get; }

    public Route Route { get; }

    public VesselTrafficState Traffic { get; }

    public AisLayerSession Session { get; }

    public AggregatedAisFeatureSource Layer { get; }

    public Monitor Inputs { get; } = new();

    public Ship OwnShip { get; }

    public OwnShipSource OwnShipLayer { get; }

    public uint? Followed { get; set; }

    public RouteTrafficService Service { get; }

    public RouteTrafficSnapshot Current => Service.Current;

    public static GeoPosition At(GeoPosition from, double bearing, double nauticalMiles) =>
        Wgs84Geodesy.RhumbDestination(from, bearing, nauticalMiles * 1852);

    /// <summary>Runs the next evaluation.</summary>
    public RouteTrafficSnapshot Next()
    {
        Clock.Advance(RouteTrafficService.Interval);
        return Service.Current;
    }

    public void Sail(GeoPosition position, double course, double knots = 12) => OwnShip.Current = new OwnShipPosition(
        position.Latitude, position.Longitude, Angle.FromDegrees(course), Speed.FromKnots(knots), Clock.GetUtcNow());

    public void Report(
        uint mmsi,
        GeoPosition position,
        double course,
        double knots,
        string? name = null,
        bool isOwnVessel = false,
        AisNavigationStatus? status = null,
        AisShipType shipType = AisShipType.NotAvailable,
        double? draughtMetres = null)
    {
        _input.Subscription.Emit(new AisPositionReport
        {
            Mmsi = mmsi,
            Timestamp = Clock.GetUtcNow(),
            Latitude = position.Latitude,
            Longitude = position.Longitude,
            CourseOverGround = Angle.FromDegrees(course),
            SpeedOverGround = Speed.FromKnots(knots),
            NavigationStatus = status,
            IsOwnVessel = isOwnVessel,
        });
        if (name is not null || draughtMetres is not null)
        {
            _input.Subscription.Emit(new AisStaticVoyageData
            {
                Mmsi = mmsi,
                Timestamp = Clock.GetUtcNow(),
                VesselName = name,
                DraughtMetres = draughtMetres,
                ShipType = shipType,
                ShipTypeClass = AisShipTypeClass.Cargo,
            });
        }
    }

    /// <summary>A vessel from the north that reaches a point 1 NM after the turn when own ship does, in 10 minutes.</summary>
    public void ReportCrossing(uint mmsi = 2, string? name = "GREY LANTERN", bool isOwnVessel = false) =>
        Report(mmsi, At(At(Turn, 90, 1), 0, 2), 180, 12, name, isOwnVessel);

    /// <summary>A vessel from the south that does so 3 NM after the turn, in 20 minutes.</summary>
    public void ReportLaterCrossing(uint mmsi = 3, string? name = "HOLM PASSAGE") =>
        Report(mmsi, At(At(Turn, 90, 3), 180, 4), 0, 12, name);

    public RouteTrafficViewModel ViewModel(
        IMapViewportController? viewport = null, Action? showOwnShip = null, Action? showInputs = null) => new(
            Service,
            TestRoutesPanel.Formatting(new Utc()),
            new StaticCapabilityAccessor<IMapViewportController>(viewport ?? new RouteFindingsTests.RecordingViewport()),
            showOwnShip ?? (() => { }),
            showInputs ?? (() => { }));

    public async ValueTask DisposeAsync()
    {
        Service.Dispose();
        OwnShipLayer.Dispose();
        Session.Dispose();
        await Layer.DisposeAsync();
        Directory.Delete(_directory, recursive: true);
    }

    internal sealed class Utc : ITimeFormatProvider
    {
        public TimeFormat Current => TimeFormat.Utc;

        public event Action<TimeFormat>? TimeFormatChanged { add { } remove { } }
    }

    internal class Ship : IOwnShipPositionProvider
    {
        private OwnShipPosition? _current;

        public OwnShipPosition? Current
        {
            get => _current;
            set
            {
                _current = value;
                if (value is not null)
                    Updated?.Invoke(this, value);
            }
        }

        public event EventHandler<OwnShipPosition>? Updated;
    }

    private sealed class SimulatedShip : Ship, IOwnShipHelm
    {
        public void SetState(
            double latitude,
            double longitude,
            double? courseOverGroundDeg = null,
            double? speedOverGroundMs = null,
            double? headingDeg = null)
        {
        }

        public void SetCourse(double courseDeg)
        {
        }

        public void NudgeCourse(double deltaDeg)
        {
        }

        public void SetSpeed(double speedMs)
        {
        }

        public void NudgeSpeed(double deltaMs)
        {
        }

        public void SetTurnRate(double degreesPerSecond)
        {
        }

        public void SteerToward(double latitude, double longitude)
        {
        }

        public void Hold()
        {
        }

        public void Resume()
        {
        }

        public void FollowTrack(OwnShipTrack track, OwnShipTrackJoin join)
        {
        }

        public void FollowTrackHeld(OwnShipTrack track)
        {
        }

        public void UpdateTrack(OwnShipTrack track)
        {
        }

        public void SteerByHeading()
        {
        }

        public void SetEngineOrder(EngineOrder order)
        {
        }

        public void StepEngineOrder(int detents)
        {
        }

        public void TrimSpeed(double deltaKnots)
        {
        }

        public void SetEngineOrderSpeeds(EngineOrderSpeeds speeds)
        {
        }
    }

    internal sealed class Monitor : IAisInputMonitor
    {
        public IReadOnlyList<AisProviderStatus> Inputs { get; set; } = [];

        public int ReceivingCount { get; set; } = 1;

        public AisProviderStatus? Failing => null;

        public event EventHandler? Changed { add { } remove { } }

        public void Silence(DateTimeOffset lastReceivedAt)
        {
            ReceivingCount = 0;
            Inputs =
            [
                new AisProviderStatus
                {
                    Kind = DynamicSourceKind.Live,
                    ProviderId = "input",
                    DisplayName = "Input",
                    Priority = 1,
                    IsSubscribed = true,
                    MessageCount = 1,
                    MessagesInLastMinute = 0,
                    LastReceivedAt = lastReceivedAt,
                    Connection = AisConnectionStatus.Connected,
                },
            ];
        }
    }

    private sealed class Input : IAisMessageSource
    {
        private InputSubscription? _subscription;

        public AisSourceMetadata Metadata { get; } = new() { DisplayName = "Input", Kind = DynamicSourceKind.Live };

        public InputSubscription Subscription => _subscription ?? throw new InvalidOperationException("Not subscribed.");

        public IAisSubscription Subscribe(AisSubscriptionRequest request) => _subscription = new InputSubscription(request);
    }

    private sealed class InputSubscription(AisSubscriptionRequest request) : IAisSubscription
    {
        public AisSubscriptionRequest ActiveRequest { get; } = request;

        public AisConnectionStatus ConnectionStatus => AisConnectionStatus.Connected;

        public event EventHandler? ConnectionStatusChanged { add { } remove { } }

        public event EventHandler<AisPositionReport>? PositionReportReceived;

        public event EventHandler<AisStaticVoyageData>? StaticVoyageDataReceived;

        public event EventHandler<AisTargetLost>? TargetLost { add { } remove { } }

        public void Start()
        {
        }

        public bool TryUpdateAreas(IReadOnlyList<BoundingBox>? areas) => true;

        public void Emit(AisPositionReport report) => PositionReportReceived?.Invoke(this, report);

        public void Emit(AisStaticVoyageData data) => StaticVoyageDataReceived?.Invoke(this, data);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
