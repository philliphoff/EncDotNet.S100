using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Watch;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;

/// <summary>
/// The alerts over a real AIS layer on a fake clock: own ship sails north and
/// a vessel 4 NM ahead sails south, so they pass in 10 minutes, as far apart
/// as own ship is off the vessel's line.
/// </summary>
public sealed class TrafficAlertServiceTests : IAsyncDisposable
{
    private const uint Petrel = 366555001;
    private const uint Marrow = 366555002;
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly GeoPosition Start = new(47.60, -122.40);

    private readonly FakeTimeProvider _clock = new(T0);
    private readonly FakeSource _input = new();
    private readonly FakeInputs _inputs = new() { ReceivingCount = 1 };
    private readonly AggregatedAisFeatureSource _layer;
    private readonly VesselTrafficState _traffic = TestSettings.Traffic();
    private readonly AisLayerSession _session;
    private readonly WatchAreaState _areas = new(new ViewerSettings { IsReadOnly = true });
    private readonly WatchEncounterService _watch;
    private readonly WatchAnchorService _anchors;
    private readonly TrafficAlertService _alerts;
    private readonly List<uint> _vessels = [Petrel];
    private double _offset = 0.3;
    private bool _ownShipOn = true;

    public TrafficAlertServiceTests()
    {
        _layer = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "vhf", MessageSource = _input }],
            timeProvider: _clock);
        _session = new AisLayerSession(_traffic);
        _session.Attach(_layer);
        _watch = new WatchEncounterService(_session, _areas, _clock);
        _anchors = new WatchAnchorService(
            _session, _areas, () => EncDotNet.S100.Datasets.Pipelines.Watch.ChartWatchFeatureSource.FromDatasets([]), _clock, a => a(), a => a());
        _alerts = new TrafficAlertService(_session, _traffic, _inputs, _watch, _anchors, _clock, action => action());
    }

    public ValueTask DisposeAsync()
    {
        _alerts.Dispose();
        _anchors.Dispose();
        _watch.Dispose();
        _session.Dispose();
        return _layer.DisposeAsync();
    }

    [Fact]
    public void An_approach_within_limits_becomes_a_new_alert_after_five_seconds()
    {
        Sail(4);
        Assert.Empty(_alerts.Alerts);
        Assert.Equal(TrafficWatchState.Watching, _alerts.WatchState);

        Sail(6);

        var alert = Assert.Single(_alerts.Alerts);
        Assert.Equal(Petrel, alert.Mmsi);
        Assert.Equal("366555001", alert.Name);
        Assert.Equal(TrafficAlertResponse.New, alert.Response);
        Assert.Equal(0.3, alert.Assessment.Cpa.TotalNauticalMiles, 2);
        Assert.InRange(alert.Since, T0, _clock.GetUtcNow());
    }

    [Fact]
    public void The_alert_takes_the_vessels_name_once_its_known()
    {
        Alert();
        _input.Emit(new AisStaticVoyageData { Mmsi = Petrel, Timestamp = _clock.GetUtcNow(), VesselName = "NORTHERN PETREL" });
        Sail(2);

        Assert.Equal("NORTHERN PETREL", Only().Name);
    }

    [Fact]
    public void An_acknowledged_alert_stays_listed_until_it_clears_and_can_alert_again()
    {
        Alert();
        _alerts.Acknowledge(Petrel);
        Assert.Equal(TrafficAlertResponse.Acknowledged, Only().Response);

        Sail(30);
        Assert.Equal(TrafficAlertResponse.Acknowledged, Only().Response);

        _offset = 1.5;
        Sail(12);
        Assert.Empty(_alerts.Alerts);

        _offset = 0.3;
        Sail(12);
        Assert.Equal(TrafficAlertResponse.New, Only().Response);
        Assert.False(Only().IsCloserThanAcknowledged);
    }

    [Fact]
    public void An_acknowledged_alert_is_new_again_once_the_distance_has_halved_for_five_seconds()
    {
        _offset = 0.4;
        Alert();
        _alerts.Acknowledge(Petrel);

        _offset = 0.25;
        Sail(20);
        Assert.Equal(TrafficAlertResponse.Acknowledged, Only().Response);

        _offset = 0.15;
        Sail(3);
        _offset = 0.25;
        Sail(20);
        Assert.Equal(TrafficAlertResponse.Acknowledged, Only().Response);

        _offset = 0.15;
        Sail(12);
        Assert.Equal(TrafficAlertResponse.New, Only().Response);
        Assert.True(Only().IsCloserThanAcknowledged);
    }

    [Fact]
    public void Going_back_and_forth_doesnt_alert_again_without_halving_the_smallest_distance()
    {
        _offset = 0.4;
        Alert();
        _alerts.Acknowledge(Petrel);
        _offset = 0.15;
        Sail(12);
        _alerts.Acknowledge(Petrel);
        Assert.False(Only().IsCloserThanAcknowledged);

        _offset = 0.4;
        Sail(12);
        _alerts.Acknowledge(Petrel);
        _offset = 0.15;
        Sail(12);

        Assert.Equal(TrafficAlertResponse.Acknowledged, Only().Response);
    }

    [Fact]
    public void A_negligible_distance_cant_halve()
    {
        _offset = 0.04;
        Alert();
        _alerts.Acknowledge(Petrel);

        _offset = 0;
        Sail(30);

        Assert.Equal(TrafficAlertResponse.Acknowledged, Only().Response);
    }

    [Fact]
    public void Acknowledge_all_leaves_muted_alerts_muted_and_unacknowledged()
    {
        _vessels.Add(Marrow);
        Alert();
        Assert.Equal(2, _alerts.Alerts.Count);
        _alerts.Mute(Marrow, TimeSpan.FromMinutes(30));

        _alerts.AcknowledgeAll();
        Assert.Equal(TrafficAlertResponse.Acknowledged, Of(Petrel).Response);
        Assert.Equal(TrafficAlertResponse.Muted, Of(Marrow).Response);

        _alerts.Unmute(Marrow);
        Assert.Equal(TrafficAlertResponse.New, Of(Marrow).Response);
    }

    [Fact]
    public void A_mute_set_before_the_alert_applies_and_ends_by_itself()
    {
        _alerts.Mute(Petrel, TimeSpan.FromMinutes(1));
        Assert.Equal(T0.AddMinutes(1), _alerts.MutedUntil(Petrel));

        Alert();
        Assert.Equal(TrafficAlertResponse.Muted, Only().Response);
        Assert.Equal(T0.AddMinutes(1), Only().MutedUntil);

        Sail(60);
        Assert.Equal(TrafficAlertResponse.New, Only().Response);
        Assert.Null(Only().MutedUntil);
        Assert.Null(_alerts.MutedUntil(Petrel));
    }

    [Fact]
    public void A_mute_starting_and_ending_is_raised_without_an_alert()
    {
        var raised = 0;
        _alerts.Changed += (_, _) => raised++;

        _alerts.Mute(Marrow, TimeSpan.FromSeconds(10));
        Assert.Equal(1, raised);
        _clock.Advance(TimeSpan.FromSeconds(10));

        Assert.Null(_alerts.MutedUntil(Marrow));
        Assert.True(raised >= 2);
        Assert.Throws<ArgumentOutOfRangeException>(() => _alerts.Mute(Marrow, TimeSpan.Zero));
    }

    [Fact]
    public void A_vessel_that_goes_silent_keeps_its_alert_until_it_has_clearly_passed()
    {
        Alert();
        var since = Only().Since;
        _vessels.Clear();
        Sail(4 * 60);

        var lost = Only();
        Assert.True(lost.IsSignalLost);
        Assert.Equal(TrafficAlertResponse.New, lost.Response);
        Assert.Equal(since, lost.Since);
        var passes = lost.Assessment.EvaluatedAt + lost.Assessment.Tcpa;

        // The layer forgets the vessel; its last prediction stays.
        Sail((passes - _clock.GetUtcNow()).TotalSeconds + 120);
        Assert.False(_layer.Tracker.TryGetTarget(TargetId.ForMmsi(Petrel), out _));
        Assert.Equal(lost.Assessment, Only().Assessment);

        Sail(70);
        Assert.Empty(_alerts.Alerts);
    }

    [Fact]
    public void A_vessel_the_input_gives_up_on_is_lost_not_cleared()
    {
        Alert();
        _vessels.Clear();
        _input.Emit(new AisTargetLost { Mmsi = Petrel, Timestamp = _clock.GetUtcNow() });
        Sail(10);

        Assert.True(Only().IsSignalLost);
    }

    [Fact]
    public void Acknowledging_a_lost_vessel_ends_its_alert_for_good()
    {
        Alert();
        _vessels.Clear();
        Sail(4 * 60);
        Assert.True(Only().IsSignalLost);

        _alerts.Acknowledge(Petrel);
        Assert.Empty(_alerts.Alerts);

        Sail(60);
        Assert.Empty(_alerts.Alerts);
    }

    [Fact]
    public void A_vessel_heard_again_goes_on_with_the_same_alert()
    {
        Alert();
        _alerts.Acknowledge(Petrel);
        _vessels.Clear();
        Sail(200);
        Assert.True(Only().IsSignalLost);
        Assert.Equal(TrafficAlertResponse.Acknowledged, Only().Response);

        _vessels.Add(Petrel);
        Sail(10);

        Assert.False(Only().IsSignalLost);
        Assert.Equal(TrafficAlertResponse.Acknowledged, Only().Response);
    }

    [Fact]
    public void Removing_the_layer_drops_the_alerts_and_keeps_the_mutes()
    {
        Alert();
        _alerts.Mute(Marrow, TimeSpan.FromHours(1));

        _session.Detach(_layer);

        Assert.Empty(_alerts.Alerts);
        Assert.Equal(TrafficWatchState.NotAvailable, _alerts.WatchState);
        Assert.NotNull(_alerts.MutedUntil(Marrow));
    }

    [Fact]
    public void Turning_own_ship_off_drops_the_alerts_and_they_start_again()
    {
        Alert();
        _alerts.Acknowledge(Petrel);

        _ownShipOn = false;
        Sail(5);
        Assert.Empty(_alerts.Alerts);
        Assert.Equal(TrafficWatchState.OwnShipOff, _alerts.WatchState);

        _ownShipOn = true;
        Alert();
        Assert.Equal(TrafficAlertResponse.New, Only().Response);
    }

    [Fact]
    public void Turning_alerts_off_drops_them()
    {
        Alert();
        _traffic.Update(s => s with { AlertsEnabled = false });

        Assert.Empty(_alerts.Alerts);
        Assert.Equal(TrafficWatchState.AlertsOff, _alerts.WatchState);
    }

    [Fact]
    public void The_first_reason_for_not_watching_is_given()
    {
        Sail(1);
        _layer.UpdateArea(new BoundingBox(0, 0, 1, 1));
        Sail(1);
        Assert.Equal(TrafficWatchState.OwnShipOutsideArea, _alerts.WatchState);

        _layer.UpdateAreas([new BoundingBox(0, 0, 1, 1), new BoundingBox(47, -123, 48, -122)]);
        Sail(1);
        Assert.Equal(TrafficWatchState.Watching, _alerts.WatchState);

        _inputs.ReceivingCount = 0;
        _layer.UpdateArea(new BoundingBox(0, 0, 1, 1));
        Sail(1);
        Assert.Equal(TrafficWatchState.NoInputReceiving, _alerts.WatchState);

        _ownShipOn = false;
        Sail(1);
        Assert.Equal(TrafficWatchState.OwnShipOff, _alerts.WatchState);

        _traffic.Update(s => s with { AlertsEnabled = false });
        Assert.Equal(TrafficWatchState.AlertsOff, _alerts.WatchState);
    }

    [Fact]
    public void Changes_before_the_ui_thread_runs_are_one_refresh()
    {
        var posted = new Queue<Action>();
        using var alerts = new TrafficAlertService(_session, _traffic, _inputs, _watch, _anchors, _clock, posted.Enqueue);
        _traffic.Update(s => s with { AlertsEnabled = false });
        _inputs.RaiseChanged();
        _clock.Advance(TimeSpan.FromSeconds(3));

        Assert.Single(posted);
        posted.Dequeue()();
        Assert.Equal(TrafficWatchState.AlertsOff, alerts.WatchState);

        _inputs.RaiseChanged();
        Assert.Single(posted);
    }

    private TrafficAlert Only() => Assert.Single(_alerts.Alerts);

    private TrafficAlert Of(uint mmsi) => Assert.Single(_alerts.Alerts, a => a.Mmsi == mmsi);

    private void Alert()
    {
        Sail(10);
        Assert.NotEmpty(_alerts.Alerts);
    }

    /// <summary>Runs the clock a second at a time with own ship and every vessel reporting each second.</summary>
    private void Sail(double seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            var now = _clock.GetUtcNow();
            var sailed = Length.FromNauticalMiles(12 * (now - T0).TotalHours).TotalMetres;
            foreach (var mmsi in _vessels)
            {
                // The second vessel follows the first by 0.1 NM, so both alert.
                var ahead = Length.FromNauticalMiles(mmsi == Petrel ? 4 : 4.1).TotalMetres;
                var position = Move(Start, 0, ahead - sailed);
                _input.Emit(new AisPositionReport
                {
                    Mmsi = mmsi,
                    Timestamp = now,
                    Latitude = position.Latitude,
                    Longitude = position.Longitude,
                    CourseOverGround = Angle.FromDegrees(180),
                    Heading = Angle.FromDegrees(180),
                    SpeedOverGround = Speed.FromKnots(12),
                });
            }

            _layer.UpdateOwnShip(!_ownShipOn ? null : new EncounterParticipant
            {
                Id = TargetId.OwnShip,
                Position = Move(Move(Start, 0, sailed), 90, Length.FromNauticalMiles(_offset).TotalMetres),
                CourseOverGround = Angle.FromDegrees(0),
                Heading = Angle.FromDegrees(0),
                SpeedOverGround = Speed.FromKnots(12),
            });
            _layer.Sweep();
            _clock.Advance(TimeSpan.FromSeconds(1));
        }
    }

    private static GeoPosition Move(GeoPosition from, double bearing, double metres) => metres == 0
        ? from
        : Wgs84Geodesy.GeodesicDestination(from, metres < 0 ? bearing + 180 : bearing, Math.Abs(metres));

    private sealed class FakeInputs : IAisInputMonitor
    {
        public IReadOnlyList<AisProviderStatus> Inputs => [];

        public int ReceivingCount { get; set; }

        public AisProviderStatus? Failing => null;

        public event EventHandler? Changed;

        public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed class FakeSource : IAisMessageSource, IAisSubscription
    {
        public AisSourceMetadata Metadata { get; } = new() { DisplayName = "VHF", Kind = DynamicSourceKind.Live };

        public AisSubscriptionRequest ActiveRequest { get; private set; } = new();

        public AisConnectionStatus ConnectionStatus => AisConnectionStatus.Connected;

        public event EventHandler? ConnectionStatusChanged
        {
            add { }
            remove { }
        }

        public event EventHandler<AisPositionReport>? PositionReportReceived;

        public event EventHandler<AisStaticVoyageData>? StaticVoyageDataReceived;

        public event EventHandler<AisTargetLost>? TargetLost;

        public IAisSubscription Subscribe(AisSubscriptionRequest request)
        {
            ActiveRequest = request;
            return this;
        }

        public void Start()
        {
        }

        public bool TryUpdateAreas(IReadOnlyList<BoundingBox>? areas)
        {
            ActiveRequest = ActiveRequest with { Areas = areas };
            return true;
        }

        public void Emit(AisPositionReport report) => PositionReportReceived?.Invoke(this, report);

        public void Emit(AisStaticVoyageData data) => StaticVoyageDataReceived?.Invoke(this, data);

        public void Emit(AisTargetLost lost) => TargetLost?.Invoke(this, lost);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
