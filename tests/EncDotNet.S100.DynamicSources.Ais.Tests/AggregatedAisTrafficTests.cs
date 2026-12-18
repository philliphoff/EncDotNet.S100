using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.DynamicSources.Ais.Tests;

/// <summary>What the viewer's alerts, inputs and vessel list rely on from the aggregated source.</summary>
public sealed class AggregatedAisTrafficTests : IAsyncDisposable
{
    private const uint Mmsi = 366555000;
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly GeoPosition Own = new(47.60, -122.40);

    private readonly FakeTimeProvider _clock = new(T0);
    private readonly FakeAisMessageSource _vhf = new();
    private readonly AggregatedAisFeatureSource _source;

    public AggregatedAisTrafficTests()
    {
        _source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "vhf", MessageSource = _vhf, Priority = 10 }],
            timeProvider: _clock);
    }

    public ValueTask DisposeAsync() => _source.DisposeAsync();

    [Fact]
    public void A_target_is_dangerous_only_once_the_alert_is_confirmed()
    {
        EmitHeadOn();
        SailNorth();
        Assert.False(IsDangerous());

        _clock.Advance(TimeSpan.FromSeconds(5));
        _source.Sweep();

        Assert.True(IsDangerous());
        Assert.Single(_source.ActiveEncounterAlerts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_moored_target_alerts_only_when_asked_for(bool include)
    {
        _source.TrafficOptions = new AisTrafficOptions { IncludeStationaryTargets = include };
        EmitHeadOn(status: AisNavigationStatus.Moored, knots: 0);
        SailNorth();
        _clock.Advance(TimeSpan.FromSeconds(5));
        _source.Sweep();

        Assert.Equal(include, IsDangerous());
        // Its closest approach is still predicted.
        Assert.True(Feature().Attributes.ContainsKey(AisTargetAttributes.CpaMetres));
    }

    [Fact]
    public void Turning_alerts_off_clears_them_at_once_and_keeps_the_prediction()
    {
        Alert();
        var resets = 0;
        _source.Changed += (_, _) => resets++;

        _source.TrafficOptions = _source.TrafficOptions with { AlertsEnabled = false };

        Assert.Equal(1, resets);
        Assert.False(IsDangerous());
        Assert.Empty(_source.ActiveEncounterAlerts);
        Assert.True(Feature().Attributes.ContainsKey(AisTargetAttributes.CpaMetres));
    }

    [Fact]
    public void New_limits_apply_to_current_targets()
    {
        // Passes 0.6 NM off: outside the default limit and inside the coastal one.
        EmitHeadOn(offsetNauticalMiles: 0.6);
        SailNorth();
        _clock.Advance(TimeSpan.FromSeconds(5));
        _source.Sweep();
        Assert.False(IsDangerous());

        _source.TrafficOptions = new AisTrafficOptions { Thresholds = EncounterThresholds.Coastal };
        _clock.Advance(TimeSpan.FromSeconds(5));
        _source.Sweep();

        Assert.True(IsDangerous());
    }

    [Fact]
    public void An_excluded_target_has_no_encounter_and_gets_it_back()
    {
        Alert();

        _source.SetEncounterExclusions([Mmsi]);
        Assert.Empty(_source.ActiveEncounterAlerts);
        Assert.False(Feature().Attributes.ContainsKey(AisTargetAttributes.CpaMetres));

        _source.SetEncounterExclusions([]);
        Assert.True(Feature().Attributes.ContainsKey(AisTargetAttributes.CpaMetres));
    }

    [Fact]
    public void Watch_vessels_are_projected_and_need_no_own_ship()
    {
        EmitHeadOn();
        _clock.Advance(TimeSpan.FromMinutes(1));

        var vessel = Assert.Single(_source.GetWatchVessels());

        Assert.Equal(TargetId.ForMmsi(Mmsi), vessel.Id);
        Assert.False(vessel.IsStationary);
        Assert.Null(vessel.ShipType);
        // 12 kn for a minute is 0.2 NM, of the 2 NM it started at.
        var range = Wgs84Geodesy.GeodesicDistanceMetres(Own, vessel.Participant.Position) / 1852;
        Assert.Equal(1.8, range, 2);
        Assert.Equal(
            2.0,
            Wgs84Geodesy.GeodesicDistanceMetres(Own, Assert.Single(_source.GetWatchVessels(T0)).Participant.Position) / 1852,
            2);
    }

    [Fact]
    public void Watch_vessels_leave_out_own_transponder_and_exclusions_and_mark_stationary_ones()
    {
        EmitHeadOn(status: AisNavigationStatus.Moored, knots: 0);
        Assert.True(Assert.Single(_source.GetWatchVessels()).IsStationary);

        _source.SetEncounterExclusions([Mmsi]);
        Assert.Empty(_source.GetWatchVessels());
        _source.SetEncounterExclusions([]);

        EmitHeadOn(ownVessel: true);
        Assert.Empty(_source.GetWatchVessels());
    }

    [Fact]
    public void Reported_vessels_are_where_they_last_reported_with_the_same_exclusions()
    {
        EmitHeadOn();
        _clock.Advance(TimeSpan.FromMinutes(1));

        var vessel = Assert.Single(_source.GetReportedVessels());

        Assert.Equal(TargetId.ForMmsi(Mmsi), vessel.Vessel.Id);
        Assert.Equal(T0, vessel.ReportedAt);
        Assert.Equal(2, Wgs84Geodesy.GeodesicDistanceMetres(Own, vessel.Position) / 1852, 2);

        _source.SetEncounterExclusions([Mmsi]);
        Assert.Empty(_source.GetReportedVessels());
        _source.SetEncounterExclusions([]);
        EmitHeadOn(ownVessel: true);
        Assert.Empty(_source.GetReportedVessels());
    }

    [Theory]
    [InlineData(AisNavigationStatus.AtAnchor, true, false)]
    [InlineData(AisNavigationStatus.Moored, false, true)]
    [InlineData(AisNavigationStatus.Aground, false, true)]
    [InlineData(AisNavigationStatus.UnderWayUsingEngine, false, false)]
    [InlineData(null, false, false)]
    public void A_reported_vessel_has_what_an_anchor_watch_asks_about(AisNavigationStatus? status, bool atAnchor, bool fast)
    {
        EmitHeadOn(status: status);

        var vessel = Assert.Single(_source.GetReportedVessels());
        var watched = vessel.ToAnchorWatchVessel();

        Assert.Equal(status, vessel.NavigationStatus);
        Assert.Equal((atAnchor, fast), (watched.ReportsAtAnchor, watched.ReportsFast));
        Assert.Equal((vessel.Vessel, vessel.Position, vessel.ReportedAt), (watched.Vessel, watched.Position, watched.ReportedAt));
        Assert.NotNull(watched.SpeedOverGround);
        Assert.Equal(vessel.SpeedOverGround, watched.SpeedOverGround);
        Assert.Equal(vessel.CourseOverGround, watched.CourseOverGround);
    }

    [Fact]
    public void Own_transponder_has_no_encounter()
    {
        EmitHeadOn(ownVessel: true);
        SailNorth();

        Assert.Equal(true, Feature().Attributes[AisTargetAttributes.IsOwnVessel]);
        Assert.False(Feature().Attributes.ContainsKey(AisTargetAttributes.CpaMetres));
    }

    [Fact]
    public void The_navigation_status_survives_a_report_without_one()
    {
        EmitHeadOn(status: AisNavigationStatus.EngagedInFishing);
        _clock.Advance(TimeSpan.FromSeconds(10));
        EmitHeadOn(status: null);

        Assert.Equal(AisNavigationStatus.EngagedInFishing, Feature().Attributes[AisTargetAttributes.NavigationStatus]);
    }

    [Fact]
    public void Course_vectors_and_past_tracks_follow_the_options()
    {
        for (var i = 0; i < 6; i++)
        {
            EmitHeadOn(rangeNauticalMiles: 4 - (i * 0.2));
            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.True(Feature().Attributes.ContainsKey(AisTargetAttributes.PredictedPath));
        var full = TrackPoints();

        _source.TrafficOptions = new AisTrafficOptions { PastTrackLength = TimeSpan.FromMinutes(2) };
        Assert.InRange(TrackPoints(), 2, full - 1);

        _source.TrafficOptions = new AisTrafficOptions { PredictionHorizon = TimeSpan.Zero, PastTrackLength = TimeSpan.Zero };
        Assert.False(Feature().Attributes.ContainsKey(AisTargetAttributes.PredictedPath));
        Assert.False(Feature().Attributes.ContainsKey(AisTargetAttributes.TrackSegments));
    }

    [Fact]
    public void Ranking_a_hot_added_provider_decides_whose_report_is_used()
    {
        var net = new FakeAisMessageSource();
        _source.AddProvider(new AisProviderEntry { ProviderId = "net", MessageSource = net, Priority = 5 });
        EmitHeadOn();
        _clock.Advance(TimeSpan.FromSeconds(1));
        Emit(net);
        var reports = SourceReports();
        Assert.Equal(["vhf", "net"], reports.Select(r => r.ProviderId));
        Assert.Equal([true, false], reports.Select(r => r.IsUsed));

        Assert.True(_source.SetProviderPriority("net", 20));
        _clock.Advance(TimeSpan.FromSeconds(1));
        Emit(net);

        Assert.Equal("net", Assert.Single(SourceReports(), r => r.IsUsed).ProviderId);
        Assert.Equal(20, Status("net").Priority);
        Assert.False(_source.SetProviderPriority("missing", 1));
    }

    [Fact]
    public void The_message_rate_counts_arrivals_in_the_last_minute()
    {
        EmitHeadOn();
        _clock.Advance(TimeSpan.FromSeconds(30));
        // A delayed report arrives now, whatever time it carries.
        EmitHeadOn(timestamp: T0 - TimeSpan.FromMinutes(1));
        Assert.Equal(2, Status("vhf").MessagesInLastMinute);
        Assert.Equal(T0 + TimeSpan.FromSeconds(30), Status("vhf").LastReceivedAt);

        _clock.Advance(TimeSpan.FromSeconds(40));
        Assert.Equal(1, Status("vhf").MessagesInLastMinute);

        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(0, Status("vhf").MessagesInLastMinute);
        Assert.Equal(2, Status("vhf").MessageCount);
    }

    [Fact]
    public void A_connection_change_is_reported_with_its_error()
    {
        var changes = 0;
        _source.ProviderStatusesChanged += (_, _) => changes++;

        _vhf.Subscriptions.Single().SetConnectionStatus(new AisConnectionStatus
        {
            State = AisConnectionState.WaitingToRetry,
            Error = "Connection refused",
        });

        Assert.Equal(1, changes);
        Assert.Equal("Connection refused", Status("vhf").Connection.Error);
    }

    private void Alert()
    {
        EmitHeadOn();
        SailNorth();
        _clock.Advance(TimeSpan.FromSeconds(5));
        _source.Sweep();
        Assert.True(IsDangerous());
    }

    private void SailNorth() => _source.UpdateOwnShip(new EncounterParticipant
    {
        Id = TargetId.OwnShip,
        Position = Own,
        CourseOverGround = Angle.FromDegrees(0),
        Heading = Angle.FromDegrees(0),
        SpeedOverGround = Speed.FromKnots(12),
    });

    private void EmitHeadOn(
        AisNavigationStatus? status = AisNavigationStatus.UnderWayUsingEngine,
        double knots = 12,
        double offsetNauticalMiles = 0,
        double rangeNauticalMiles = 2,
        bool ownVessel = false,
        DateTimeOffset? timestamp = null) =>
        Emit(_vhf, status, knots, offsetNauticalMiles, rangeNauticalMiles, ownVessel, timestamp);

    private void Emit(
        FakeAisMessageSource provider,
        AisNavigationStatus? status = AisNavigationStatus.UnderWayUsingEngine,
        double knots = 12,
        double offsetNauticalMiles = 0,
        double rangeNauticalMiles = 2,
        bool ownVessel = false,
        DateTimeOffset? timestamp = null)
    {
        var ahead = Wgs84Geodesy.GeodesicDestination(Own, 0, Length.FromNauticalMiles(rangeNauticalMiles).TotalMetres);
        var position = Wgs84Geodesy.GeodesicDestination(ahead, 90, Length.FromNauticalMiles(offsetNauticalMiles).TotalMetres);
        provider.Subscriptions.Single().EmitPosition(new AisPositionReport
        {
            Mmsi = Mmsi,
            Timestamp = timestamp ?? _clock.GetUtcNow(),
            Latitude = position.Latitude,
            Longitude = position.Longitude,
            CourseOverGround = Angle.FromDegrees(180),
            Heading = Angle.FromDegrees(180),
            SpeedOverGround = Speed.FromKnots(knots),
            NavigationStatus = status,
            IsOwnVessel = ownVessel,
        });
    }

    private DynamicFeature Feature() => Assert.Single(_source.CurrentFeatures);

    private bool IsDangerous() => Feature().Attributes[AisTargetAttributes.IsDangerous] is true;

    private int TrackPoints() =>
        ((IReadOnlyList<IReadOnlyList<GeoPosition>>)Feature().Attributes[AisTargetAttributes.TrackSegments]!).Sum(s => s.Count);

    private IReadOnlyList<AisTargetSourceReport> SourceReports() =>
        (IReadOnlyList<AisTargetSourceReport>)Feature().Attributes[AisTargetAttributes.SourceReports]!;

    private AisProviderStatus Status(string id) => _source.ProviderStatuses.Single(s => s.ProviderId == id);
}
