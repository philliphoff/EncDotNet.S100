using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Tests.DynamicSources;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The Vessels panel over fakes, in en-US and UTC whatever the machine uses.
/// Nothing updates by itself: call <see cref="VesselListViewModel.Refresh"/>.
/// </summary>
internal sealed class VesselsPanelFixture : IDisposable
{
    public static readonly DateTimeOffset Start = new(2026, 12, 7, 14, 20, 0, TimeSpan.Zero);

    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public VesselsPanelFixture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public FakeTimeProvider Clock { get; } = new(Start);

    public FakeDynamicFeatureSource Ais { get; } =
        new("ais", new DynamicSourceMetadata { DisplayName = "AIS", RendererKey = "vessel.ais" });

    public FakeDynamicFeatureSource OwnShip { get; } =
        new(OwnShipSource.FeatureId, new DynamicSourceMetadata { DisplayName = "Own ship", RendererKey = OwnShipSource.FeatureKind });

    public FakeTrafficAlerts Alerts { get; } = new();

    public FakeInputs Inputs { get; } = new();

    public FakeHelm Helm { get; } = new();

    public SelectedVessel Selection { get; } = new();

    public VesselTrafficState Traffic { get; } = new(new ViewerSettings { IsReadOnly = true });

    /// <summary>The settings the tags are kept in, so a test can make a second state over them.</summary>
    public ViewerSettings TagSettings { get; } = new() { IsReadOnly = true };

    private VesselTagState? _tags;

    /// <summary>The tags, on <see cref="Clock"/> in UTC.</summary>
    public VesselTagState Tags => _tags ??= new VesselTagState(TagSettings, Clock, TimeZoneInfo.Utc);

    /// <summary>Optional managed fleet state attached to the panel.</summary>
    public FleetState? Fleets { get; set; }

    public Services.Voyages.VoyageBindingService? Voyages { get; set; }

    public Services.Voyages.VoyageRiskService? VoyageRisks { get; set; }

    public List<Routing.Route> ShownRoutes { get; } = [];

    public FakeMapHost Map { get; } = new();

    /// <summary>What the panel asked the app to do.</summary>
    public List<string> Requests { get; } = [];

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    /// <summary>Creates the panel with own ship at 0° N 0° E on 040° at 11 kn and the given vessels.</summary>
    public VesselListViewModel Create(params DynamicFeature[] vessels) => Create(hasAlerts: true, vessels);

    public VesselListViewModel Create(bool hasAlerts, params DynamicFeature[] vessels)
    {
        ShowOwnShip();
        Ais.SetFeatures(vessels);
        return new VesselListViewModel(
            [Ais, OwnShip],
            new MapCapabilityAccessor<IMapViewportController> { Current = Map },
            new VesselListServices
            {
                Alerts = hasAlerts ? Alerts : null,
                Inputs = Inputs,
                Traffic = Traffic,
                Tags = Tags,
                Fleets = Fleets,
                Voyages = Voyages,
                VoyageRisks = VoyageRisks,
                ShowRoute = ShownRoutes.Add,
                Selection = Selection,
                Helm = Helm,
                TimeFormat = new TestStationCharts.FixedTimeFormat(TimeFormat.Utc),
                Time = Clock,
                IsOwnShipSimulated = true,
                ShowOwnShip = () => Requests.Add("own ship"),
                ShowInputs = () => Requests.Add("inputs"),
                EditLimits = () => Requests.Add("limits"),
                ShowPanel = () => Requests.Add("panel"),
            });
    }

    public void ShowOwnShip() => OwnShip.SetFeatures(
    [
        new DynamicFeature
        {
            Id = OwnShipSource.FeatureId,
            Kind = OwnShipSource.FeatureKind,
            GeometryType = GeometryType.Point,
            Coordinates = [new GeoPosition(0, 0)],
            Motion = Motion(040, 11),
            LastUpdated = Start,
        },
    ]);

    public void HideOwnShip() => OwnShip.SetFeatures([]);

    /// <summary>Updates the panel after <paramref name="elapsed"/>.</summary>
    public void Refresh(VesselListViewModel panel, TimeSpan elapsed = default)
    {
        Clock.Advance(elapsed);
        panel.Refresh();
    }

    /// <summary>
    /// A vessel <paramref name="range"/> NM north of own ship. With
    /// <paramref name="closest"/> it approaches, to that many NM in
    /// <paramref name="minutes"/>; without, it moves away.
    /// </summary>
    public static DynamicFeature Vessel(
        uint mmsi,
        string? name,
        double range,
        double? closest = null,
        double minutes = 10,
        AisNavigationStatus status = AisNavigationStatus.UnderWayUsingEngine,
        AisShipTypeClass type = AisShipTypeClass.Cargo,
        TargetLifecycleState state = TargetLifecycleState.Active,
        double heardSecondsAgo = 4,
        ColregsEncounterKind kind = ColregsEncounterKind.CrossingGiveWay,
        IReadOnlyDictionary<string, object?>? more = null)
    {
        var isStationary = status is AisNavigationStatus.AtAnchor or AisNavigationStatus.Moored;
        var attributes = new Dictionary<string, object?>
        {
            [AisTargetAttributes.Mmsi] = mmsi,
            [AisTargetAttributes.NavigationStatus] = status,
            [AisTargetAttributes.IsStationary] = isStationary,
            [AisTargetAttributes.LifecycleState] = state,
            [AisTargetAttributes.CpaMetres] = (closest ?? range) * 1852,
            [AisTargetAttributes.TcpaSeconds] = closest is null ? 0 : minutes * 60,
            [AisTargetAttributes.IsApproaching] = closest is not null,
            [AisTargetAttributes.EncounterKind] = closest is null ? ColregsEncounterKind.None : kind,
            ["shipTypeClass"] = type,
        };
        if (name is not null)
            attributes["vesselName"] = name;
        foreach (var (key, value) in more ?? new Dictionary<string, object?>())
            attributes[key] = value;
        return new DynamicFeature
        {
            Id = AisDynamicFeatureSource.FeatureIdForMmsi(mmsi),
            Kind = "vessel.ais",
            GeometryType = GeometryType.Point,
            Coordinates = [new GeoPosition(range / 60, 0)],
            Motion = Motion(290, isStationary ? 0 : 13.8),
            Attributes = attributes,
            LastUpdated = Start.AddSeconds(-heardSecondsAgo),
        };
    }

    public static TrafficAlert Alert(
        uint mmsi,
        string name,
        TrafficAlertResponse response = TrafficAlertResponse.New,
        bool isSignalLost = false) => new()
        {
            Subject = mmsi,
            Name = name,
            Assessment = new EncounterAssessment
            {
                ReferenceId = TargetId.OwnShip,
                TargetId = new TargetId("mmsi:" + mmsi),
                EvaluatedAt = Start,
                CurrentRange = Length.FromNauticalMiles(2),
                TrueBearing = Angle.FromDegrees(0),
                Cpa = Length.FromNauticalMiles(0.2),
                Tcpa = TimeSpan.FromMinutes(8),
                IsApproaching = true,
                ReferencePositionAtCpa = default,
                TargetPositionAtCpa = default,
                ColregsKind = ColregsEncounterKind.CrossingGiveWay,
                IsDangerous = true,
            },
            Since = Start,
            Response = response,
            IsSignalLost = isSignalLost,
        };

    public static AisProviderStatus Input(string id, string name, AisConnectionStatus? connection = null) => new()
    {
        Kind = DynamicSourceKind.Live,
        ProviderId = id,
        DisplayName = name,
        Priority = 1,
        IsSubscribed = true,
        MessageCount = 1,
        MessagesInLastMinute = connection is null ? 1 : 0,
        Connection = connection ?? AisConnectionStatus.Connected,
    };

    private static DynamicMotion Motion(double course, double knots) => new()
    {
        CourseOverGround = Angle.FromDegrees(course),
        SpeedOverGround = Speed.FromKnots(knots),
    };

    /// <summary>Alerts a test sets, with the responses the panel gives.</summary>
    internal sealed class FakeTrafficAlerts : ITrafficAlertService
    {
        private readonly Dictionary<TrafficAlertSubject, DateTimeOffset> _muted = [];

        public IReadOnlyList<TrafficAlert> Alerts { get; private set; } = [];

        public TrafficWatchState WatchState { get; set; } = TrafficWatchState.Watching;

        public IReadOnlyList<TrafficAlert> OtherSectorAlerts { get; set; } = [];

        public IReadOnlyList<AnchorAlert> AnchorAlerts { get; set; } = [];

        public IReadOnlyList<AnchorAlert> OtherSectorAnchorAlerts { get; set; } = [];

        public IReadOnlyList<ComplianceAlert> ComplianceAlerts { get; set; } = [];

        public AreaWatchState AreaWatch { get; set; }

        public event EventHandler? Changed;

        public void Set(params TrafficAlert[] alerts)
        {
            Alerts = alerts;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Acknowledge(TrafficAlertSubject subject) => Respond(subject, TrafficAlertResponse.Acknowledged);

        public void AcknowledgeAll()
        {
        }

        public void Mute(TrafficAlertSubject subject, TimeSpan duration)
        {
            _muted[subject] = Start + duration;
            Respond(subject, TrafficAlertResponse.Muted);
        }

        public void Unmute(TrafficAlertSubject subject)
        {
            _muted.Remove(subject);
            Respond(subject, TrafficAlertResponse.New);
        }

        public DateTimeOffset? MutedUntil(TrafficAlertSubject subject) => _muted.TryGetValue(subject, out var until) ? until : null;

        private void Respond(TrafficAlertSubject subject, TrafficAlertResponse response) =>
            Set([.. Alerts.Select(a => a.Subject == subject ? a with { Response = response } : a)]);
    }

    internal sealed class FakeInputs : IAisInputMonitor
    {
        public IReadOnlyList<AisProviderStatus> Inputs { get; set; } =
            [Input("local", "Local receiver"), Input("aisstream", "aisstream.io")];

        public int ReceivingCount => Inputs.Count(i => i.MessagesInLastMinute > 0);

        public AisProviderStatus? Failing => Inputs.FirstOrDefault(i => i.Connection.Error is not null);

        public event EventHandler? Changed
        {
            add { }
            remove { }
        }
    }

    internal sealed class FakeHelm : IHelmStatusProvider
    {
        public bool IsActive => FollowedMmsi is not null;

        public uint? FollowedMmsi { get; set; }

        public DateTimeOffset? LastFixUtc { get; set; }

        public HelmVesselMode Mode { get; set; }

        public TimeSpan? LostFor { get; set; }

        public HelmVesselStatus? Status => FollowedMmsi is { } mmsi
            ? new HelmVesselStatus(mmsi, null, Mode, LastFixUtc, Mode == HelmVesselMode.Shadow ? LostFor : null)
            : null;
    }
}
