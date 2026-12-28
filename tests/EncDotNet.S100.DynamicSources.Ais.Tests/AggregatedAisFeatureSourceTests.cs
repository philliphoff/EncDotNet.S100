using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.DynamicSources.Ais.Tests;

public sealed class AggregatedAisFeatureSourceTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Provider_subscriptions_are_started_after_handlers_are_attached()
    {
        var vhf = new FakeAisMessageSource();

        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "vhf", MessageSource = vhf }],
            timeProvider: new FakeTimeProvider(T0));

        var sub = Assert.Single(vhf.Subscriptions);
        Assert.True(sub.Started);
        Assert.True(sub.HadPositionHandlerAtStart);
    }

    [Fact]
    public async Task Aggregates_multiple_providers_with_priority_deduplication_and_field_level_static_merge()
    {
        var clock = new FakeTimeProvider(T0);
        var vhf = new FakeAisMessageSource();
        var web = new FakeAisMessageSource();

        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [
                new AisProviderEntry { ProviderId = "vhf", MessageSource = vhf, Priority = 100 },
                new AisProviderEntry { ProviderId = "web", MessageSource = web, Priority = 10 },
            ],
            timeProvider: clock);

        var subVhf = Assert.Single(vhf.Subscriptions);
        var subWeb = Assert.Single(web.Subscriptions);

        // VHF supplies position + dimensions; web supplies duplicate nearby position + destination.
        subVhf.EmitStatic(new AisStaticVoyageData
        {
            Mmsi = 366999111,
            Timestamp = T0,
            VesselName = "PUGET EXPRESS",
            ShipType = AisShipType.Passenger,
            ShipTypeClass = AisShipTypeClass.Passenger,
            Dimensions = new AisDimensions { LengthMetres = 100, BeamMetres = 20, BowOffsetMetres = 40, PortOffsetMetres = 10 },
        });
        subWeb.EmitStatic(new AisStaticVoyageData
        {
            Mmsi = 366999111,
            Timestamp = T0 + TimeSpan.FromSeconds(1),
            Destination = "SEATTLE",
            ShipType = AisShipType.NotAvailable,
            ShipTypeClass = AisShipTypeClass.Unknown,
        });

        subVhf.EmitPosition(new AisPositionReport
        {
            Mmsi = 366999111,
            Timestamp = T0,
            Latitude = 47.6000,
            Longitude = -122.4000,
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(12),
        });
        // Lower-priority web duplicate 1s later is suppressed while provenance records both feeds.
        subWeb.EmitPosition(new AisPositionReport
        {
            Mmsi = 366999111,
            Timestamp = T0 + TimeSpan.FromSeconds(1),
            Latitude = 47.6005,
            Longitude = -122.4005,
            CourseOverGround = Angle.FromDegrees(25),
            SpeedOverGround = Speed.FromKnots(12),
        });

        var feature = Assert.Single(source.CurrentFeatures);
        Assert.Equal("ais:366999111", feature.Id);
        Assert.Equal("vessel.ais.passenger", feature.Kind);
        Assert.Equal(47.6000, feature.Coordinates[0].Latitude, 6);
        Assert.Equal("PUGET EXPRESS", feature.Attributes["vesselName"]);
        Assert.Equal("SEATTLE", feature.Attributes["destination"]);
        Assert.NotNull(feature.VesselGeometry);
        Assert.Equal("vhf", feature.Attributes["lastSource"]);
        var sources = Assert.IsAssignableFrom<IReadOnlyList<string>>(feature.Attributes["sources"]);
        Assert.Equal(["vhf", "web"], sources);
    }

    [Fact]
    public async Task A_live_maps_time_from_the_start_of_the_minute_draws_vessels_at_now()
    {
        var clock = new FakeTimeProvider(T0);
        var vhf = new FakeAisMessageSource();
        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "vhf", MessageSource = vhf }],
            timeProvider: clock);
        var sub = Assert.Single(vhf.Subscriptions);
        var p0 = new GeoPosition(47.60, -122.40);
        var p1 = Wgs84Geodesy.GeodesicDestination(p0, 0.0, Speed.FromKnots(12).DistanceOver(TimeSpan.FromSeconds(40)).TotalMetres);
        foreach (var (seconds, position) in new[] { (0, p0), (40, p1) })
        {
            clock.SetUtcNow(T0 + TimeSpan.FromSeconds(seconds));
            sub.EmitPosition(new AisPositionReport
            {
                Mmsi = 366111222,
                Timestamp = clock.GetUtcNow(),
                Latitude = position.Latitude,
                Longitude = position.Longitude,
                CourseOverGround = Angle.FromDegrees(0),
                SpeedOverGround = Speed.FromKnots(12),
            });
        }

        // A live map still at T0, the start of the minute, 40 s on.
        var live = Assert.Single(source.FeaturesAt(T0)).Coordinates[0];
        Assert.Equal(p1.Latitude, live.Latitude, 6);

        // Two minutes back is a time of its own.
        clock.Advance(TimeSpan.FromMinutes(2));
        var earlier = Assert.Single(source.FeaturesAt(T0)).Coordinates[0];
        Assert.Equal(p0.Latitude, earlier.Latitude, 4);
    }

    [Fact]
    public async Task FeaturesAt_dead_reckons_forward_and_includes_history_trails_and_predicted_path()
    {
        var clock = new FakeTimeProvider(T0);
        var vhf = new FakeAisMessageSource();

        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "vhf", MessageSource = vhf }],
            timeProvider: clock);

        var sub = Assert.Single(vhf.Subscriptions);
        var p0 = new GeoPosition(47.60, -122.40);
        var p1 = Wgs84Geodesy.GeodesicDestination(p0, 0.0, Speed.FromKnots(12).DistanceOver(TimeSpan.FromSeconds(30)).TotalMetres);

        sub.EmitPosition(new AisPositionReport
        {
            Mmsi = 366111222,
            Timestamp = T0,
            Latitude = p0.Latitude,
            Longitude = p0.Longitude,
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(12),
        });
        sub.EmitPosition(new AisPositionReport
        {
            Mmsi = 366111222,
            Timestamp = T0 + TimeSpan.FromSeconds(30),
            Latitude = p1.Latitude,
            Longitude = p1.Longitude,
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(12),
        });

        // Project 5 minutes past p1 via ITimeDependentDynamicSource.
        var future = source.FeaturesAt(T0 + TimeSpan.FromSeconds(30) + TimeSpan.FromMinutes(5));
        var feature = Assert.Single(future);
        Assert.Equal(true, feature.Attributes[AisTargetAttributes.IsPrediction]);
        Assert.True(feature.Coordinates[0].Latitude > p1.Latitude);

        var tracks = Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyList<GeoPosition>>>(feature.Attributes["trackSegments"]);
        Assert.Single(tracks);
        Assert.Equal(2, tracks[0].Count);

        var predictedPath = Assert.IsAssignableFrom<IReadOnlyList<GeoPosition>>(feature.Attributes["predictedPath"]);
        Assert.True(predictedPath.Count >= 2);
    }

    [Theory]
    [InlineData(10, 0, TargetLifecycleState.Active, false)] // a live map between two reports
    [InlineData(10, -50, TargetLifecycleState.Active, false)] // a live map's time, at the start of the minute
    [InlineData(60, 0, TargetLifecycleState.Coasting, false)] // silent
    [InlineData(10, 60, TargetLifecycleState.Coasting, false)] // still about now, but past the coasting limit
    [InlineData(10, 3600, TargetLifecycleState.Lost, true)] // a map set an hour ahead
    public async Task A_target_is_a_prediction_only_at_a_time_well_after_now(
        int reportAgeSeconds, int mapOffsetSeconds, TargetLifecycleState state, bool isPrediction)
    {
        var clock = new FakeTimeProvider(T0);
        var vhf = new FakeAisMessageSource();
        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "vhf", MessageSource = vhf }],
            timeProvider: clock);
        Assert.Single(vhf.Subscriptions).EmitPosition(new AisPositionReport
        {
            Mmsi = 366111222,
            Timestamp = T0,
            Latitude = 47.60,
            Longitude = -122.40,
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(12),
        });
        clock.Advance(TimeSpan.FromSeconds(reportAgeSeconds));

        var feature = Assert.Single(source.FeaturesAt(clock.GetUtcNow() + TimeSpan.FromSeconds(mapOffsetSeconds)));

        Assert.Equal(state, feature.Attributes[AisTargetAttributes.LifecycleState]);
        Assert.Equal(isPrediction, feature.Attributes[AisTargetAttributes.IsPrediction]);
    }

    [Fact]
    public async Task A_moored_target_is_a_prediction_on_a_map_set_ahead()
    {
        var clock = new FakeTimeProvider(T0);
        var vhf = new FakeAisMessageSource();
        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "vhf", MessageSource = vhf }],
            timeProvider: clock);
        Assert.Single(vhf.Subscriptions).EmitPosition(new AisPositionReport
        {
            Mmsi = 366111222,
            Timestamp = T0,
            Latitude = 47.60,
            Longitude = -122.40,
            SpeedOverGround = Speed.FromKnots(0),
        });

        // Two minutes' silence is normal for a moored vessel, so its state alone doesn't say so.
        var feature = Assert.Single(source.FeaturesAt(T0 + TimeSpan.FromMinutes(2)));

        Assert.Equal(TargetLifecycleState.Active, feature.Attributes[AisTargetAttributes.LifecycleState]);
        Assert.Equal(true, feature.Attributes[AisTargetAttributes.IsPrediction]);
    }

    [Fact]
    public async Task UpdateOwnShip_annotates_dangerous_crossing_targets_with_cpa_and_colregs()
    {
        var clock = new FakeTimeProvider(T0);
        var vhf = new FakeAisMessageSource();
        var thresholds = new EncounterThresholds
        {
            MaxCpa = Length.FromNauticalMiles(0.5),
            MaxTcpa = TimeSpan.FromMinutes(15),
            AlertDebounce = TimeSpan.Zero,
        };

        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "vhf", MessageSource = vhf }],
            trafficOptions: new AisTrafficOptions { Thresholds = thresholds },
            timeProvider: clock);

        var ownPos = new GeoPosition(47.60, -122.40);
        var targetPos = Wgs84Geodesy.GeodesicDestination(ownPos, 0.0, Length.FromNauticalMiles(2.0).TotalMetres);

        vhf.Subscriptions.Single().EmitPosition(new AisPositionReport
        {
            Mmsi = 366555000,
            Timestamp = T0,
            Latitude = targetPos.Latitude,
            Longitude = targetPos.Longitude,
            CourseOverGround = Angle.FromDegrees(180),
            Heading = Angle.FromDegrees(180),
            SpeedOverGround = Speed.FromKnots(12),
        });

        var assessments = source.UpdateOwnShip(
            new EncounterParticipant
            {
                Id = TargetId.OwnShip,
                Position = ownPos,
                CourseOverGround = Angle.FromDegrees(0),
                Heading = Angle.FromDegrees(0),
                SpeedOverGround = Speed.FromKnots(12),
            },
            T0);

        var encounter = Assert.Single(assessments);
        Assert.True(encounter.IsDangerous);
        Assert.Equal(ColregsEncounterKind.HeadOn, encounter.ColregsKind);

        var feature = Assert.Single(source.CurrentFeatures);
        Assert.True((bool)feature.Attributes["isDangerous"]!);
        Assert.Equal(ColregsEncounterKind.HeadOn, feature.Attributes["colregsKind"]);
        Assert.True(feature.Attributes.ContainsKey("cpaReferencePosition"));
        Assert.True(feature.Attributes.ContainsKey("cpaTargetPosition"));
        Assert.Single(source.ActiveEncounterAlerts);
    }

    [Fact]
    public async Task AddProvider_and_RemoveProviderAsync_manage_providers_dynamically()
    {
        var clock = new FakeTimeProvider(T0);
        var p1 = new FakeAisMessageSource();
        var p2 = new FakeAisMessageSource();

        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "p1", MessageSource = p1 }],
            timeProvider: clock);

        source.AddProvider(new AisProviderEntry { ProviderId = "p2", MessageSource = p2, Priority = 50 });
        Assert.Equal(2, source.ProviderStatuses.Count);
        Assert.Single(p2.Subscriptions);

        Assert.True(await source.RemoveProviderAsync("p2", forget: false));
        Assert.True(p2.Subscriptions.Single().Disposed);
        Assert.Single(source.ProviderStatuses);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_removed_provider_takes_its_vessels_along_only_when_asked(bool forget)
    {
        var real = new FakeAisMessageSource();
        var recording = new FakeAisMessageSource();
        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [
                new AisProviderEntry { ProviderId = "real", MessageSource = real, Priority = 10 },
                new AisProviderEntry { ProviderId = "recording", MessageSource = recording },
            ],
            timeProvider: new FakeTimeProvider(T0));
        real.Subscriptions[0].EmitPosition(Report(1));
        recording.Subscriptions[0].EmitPosition(Report(2));

        // Only its details have come so far, and they mustn't meet a real vessel of that number later.
        recording.Subscriptions[0].EmitStatic(new AisStaticVoyageData
        {
            Mmsi = 3,
            Timestamp = T0,
            VesselName = "MADE UP",
            ShipType = AisShipType.NotAvailable,
            ShipTypeClass = AisShipTypeClass.Unknown,
        });

        // Both report this one, so its track is a mix.
        real.Subscriptions[0].EmitPosition(Report(4));
        recording.Subscriptions[0].EmitPosition(Report(4, minutes: 1));
        Assert.Equal(3, source.CurrentFeatures.Count);

        var changes = new List<DynamicSourceChangeKind>();
        source.Changed += (_, change) => changes.Add(change.Kind);
        Assert.True(await source.RemoveProviderAsync("recording", forget));

        Assert.Equal(forget ? 1 : 3, source.CurrentFeatures.Count);
        Assert.Equal(forget ? [DynamicSourceChangeKind.Reset] : [], changes);
        real.Subscriptions[0].EmitPosition(Report(3, minutes: 2));
        real.Subscriptions[0].EmitPosition(Report(4, minutes: 2));
        Assert.Equal(forget ? 3 : 4, source.CurrentFeatures.Count);
        Assert.Equal(!forget, source.CurrentFeatures.Any(f => f.Attributes.Values.Contains("MADE UP")));

        source.ForgetVessels();
        Assert.Empty(source.CurrentFeatures);
        real.Subscriptions[0].EmitPosition(Report(1, minutes: 3));
        Assert.Single(source.CurrentFeatures);

        static AisPositionReport Report(uint mmsi, int minutes = 0) => new()
        {
            Mmsi = mmsi,
            Timestamp = T0.AddMinutes(minutes),
            Latitude = 47.6 + (mmsi * 0.01),
            Longitude = -122.4,
        };
    }

    [Fact]
    public async Task A_provider_that_needs_an_area_waits_for_one_and_pauses_when_cleared()
    {
        var area = new EncDotNet.S100.Pipelines.BoundingBox(47, -123, 48, -122);
        var nextArea = new EncDotNet.S100.Pipelines.BoundingBox(37, -123, 38, -122);
        var worldwide = new FakeAisMessageSource();
        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "worldwide", MessageSource = worldwide, AreaUse = AisAreaUse.Required }]);

        source.UpdateArea(null);
        Assert.Empty(worldwide.Subscriptions);
        Assert.Equal(AisConnectionState.NotStarted, Assert.Single(source.ProviderStatuses).Connection.State);

        source.UpdateArea(area);
        var first = Assert.Single(worldwide.Subscriptions);
        Assert.Equal([area], first.ActiveRequest.Areas);
        Assert.False(first.Disposed);

        source.UpdateArea(null);
        Assert.True(first.Disposed);
        Assert.Equal(AisConnectionState.NotStarted, Assert.Single(source.ProviderStatuses).Connection.State);

        source.UpdateArea(nextArea);
        Assert.Equal(2, worldwide.Subscriptions.Count);
        Assert.Equal([nextArea], worldwide.Subscriptions[1].ActiveRequest.Areas);
        Assert.False(worldwide.Subscriptions[1].Disposed);
    }

    [Fact]
    public async Task A_provider_that_ignores_the_area_is_always_asked_for_everything()
    {
        var receiver = new FakeAisMessageSource();
        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "receiver", MessageSource = receiver, AreaUse = AisAreaUse.Ignore }],
            new AisSubscriptionRequest { Areas = [new EncDotNet.S100.Pipelines.BoundingBox(1, 2, 3, 4)] });

        source.UpdateArea(new EncDotNet.S100.Pipelines.BoundingBox(47, -123, 48, -122));

        Assert.Null(Assert.Single(receiver.Subscriptions).ActiveRequest.Areas);
    }
}
