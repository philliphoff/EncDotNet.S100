using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.DynamicSources.Ais.Tests;

public sealed class AggregatedAisPinnedTargetsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly BoundingBox PugetSound = new(47.0, -123.0, 48.0, -122.0);

    [Fact]
    public async Task UpdatePinnedMmsis_opens_updates_in_place_and_tears_down_secondary_subscription()
    {
        var web = new FakeAisMessageSource { SupportsMmsiUpdate = true };
        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "web", MessageSource = web, AreaUse = AisAreaUse.Filter }],
            request: new AisSubscriptionRequest { Areas = [PugetSound] });

        var primary = Assert.Single(web.Subscriptions);
        Assert.Equal([PugetSound], primary.ActiveRequest.Areas);
        Assert.Null(primary.ActiveRequest.Mmsis);

        // Pinning opens a secondary MMSI-filtered subscription with Areas = null.
        source.UpdatePinnedMmsis([366000001u]);
        Assert.Equal(2, web.Subscriptions.Count);
        var pinned = web.Subscriptions[1];
        Assert.Null(pinned.ActiveRequest.Areas);
        Assert.Equal([366000001u], pinned.ActiveRequest.Mmsis);
        Assert.False(pinned.Disposed);
        Assert.True(source.Tracker.IsPinned(TargetId.ForMmsi(366000001u)));
        Assert.Equal(366000001u, Assert.Single(source.PinnedMmsis));

        // Updating pinned MMSIs updates the secondary subscription in place via TryUpdateMmsis.
        source.UpdatePinnedMmsis([366000001u, 366000002u]);
        Assert.Equal(2, web.Subscriptions.Count);
        Assert.False(pinned.Disposed);
        Assert.Single(pinned.MmsiUpdates);
        Assert.Equal(new HashSet<uint>([366000001u, 366000002u]), pinned.ActiveRequest.Mmsis?.ToHashSet());
        Assert.True(source.Tracker.IsPinned(TargetId.ForMmsi(366000002u)));

        // Clearing pinned MMSIs disposes the secondary subscription and leaves primary running.
        source.UpdatePinnedMmsis([]);
        Assert.True(pinned.Disposed);
        Assert.False(primary.Disposed);
        Assert.Empty(source.PinnedMmsis);
        Assert.False(source.Tracker.IsPinned(TargetId.ForMmsi(366000001u)));
    }

    [Fact]
    public async Task UpdatePinnedMmsis_resubscribes_when_provider_cannot_update_mmsis_in_place()
    {
        var web = new FakeAisMessageSource { SupportsMmsiUpdate = false };
        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "web", MessageSource = web, AreaUse = AisAreaUse.Filter }],
            request: new AisSubscriptionRequest { Areas = [PugetSound] });

        source.UpdatePinnedMmsis([366000001u]);
        Assert.Equal(2, web.Subscriptions.Count);
        var firstPinned = web.Subscriptions[1];

        source.UpdatePinnedMmsis([366000002u]);
        Assert.Equal(3, web.Subscriptions.Count);
        Assert.True(firstPinned.Disposed);
        var secondPinned = web.Subscriptions[2];
        Assert.False(secondPinned.Disposed);
        Assert.Null(secondPinned.ActiveRequest.Areas);
        Assert.Equal([366000002u], secondPinned.ActiveRequest.Mmsis);
    }

    [Fact]
    public async Task AreaUse_Ignore_provider_does_not_open_secondary_pinned_subscription()
    {
        var vhf = new FakeAisMessageSource();
        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "vhf", MessageSource = vhf, AreaUse = AisAreaUse.Ignore }]);

        Assert.Single(vhf.Subscriptions);

        source.UpdatePinnedMmsis([366000001u, 366000002u]);

        Assert.Single(vhf.Subscriptions);
        Assert.True(source.Tracker.IsPinned(TargetId.ForMmsi(366000001u)));
        Assert.True(source.Tracker.IsPinned(TargetId.ForMmsi(366000002u)));
    }

    [Fact]
    public async Task AreaUse_Required_keeps_pinned_stream_running_when_area_is_cleared()
    {
        var worldwide = new FakeAisMessageSource();
        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "aisstream", MessageSource = worldwide, AreaUse = AisAreaUse.Required }]);

        // Before any area is given, pinning still opens the lightweight MMSI stream.
        source.UpdatePinnedMmsis([366000001u]);
        var pinned = Assert.Single(worldwide.Subscriptions);
        Assert.Null(pinned.ActiveRequest.Areas);
        Assert.Equal([366000001u], pinned.ActiveRequest.Mmsis);
        Assert.True(Assert.Single(source.ProviderStatuses).IsSubscribed);
        Assert.Equal(AisConnectionState.Connected, Assert.Single(source.ProviderStatuses).Connection.State);

        // Giving an area opens the primary area stream alongside the pinned stream.
        source.UpdateArea(PugetSound);
        Assert.Equal(2, worldwide.Subscriptions.Count);
        var primary = worldwide.Subscriptions[1];
        Assert.Equal([PugetSound], primary.ActiveRequest.Areas);
        Assert.Null(primary.ActiveRequest.Mmsis);

        // Clearing the area pauses primary while keeping pinned running.
        source.UpdateArea(null);
        Assert.True(primary.Disposed);
        Assert.False(pinned.Disposed);
        Assert.True(Assert.Single(source.ProviderStatuses).IsSubscribed);
        Assert.Equal(AisConnectionState.Connected, Assert.Single(source.ProviderStatuses).Connection.State);

        // Pinned vessel reports still flow into the source.
        pinned.EmitPosition(new AisPositionReport
        {
            Mmsi = 366000001u,
            Timestamp = T0,
            Latitude = 37.80,
            Longitude = -122.40,
            CourseOverGround = Angle.FromDegrees(90),
            SpeedOverGround = Speed.FromKnots(10),
        });
        Assert.Single(source.CurrentFeatures);
        Assert.Equal("ais:366000001", source.CurrentFeatures[0].Id);
    }

    [Fact]
    public async Task Area_or_MMSI_delivery_and_deduplication_across_primary_and_pinned_streams()
    {
        var clock = new FakeTimeProvider(T0);
        var web = new FakeAisMessageSource();
        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "web", MessageSource = web, AreaUse = AisAreaUse.Filter }],
            request: new AisSubscriptionRequest { Areas = [PugetSound] },
            timeProvider: clock);

        source.UpdatePinnedMmsis([366000001u, 366000002u]);
        var primary = web.Subscriptions[0];
        var pinned = web.Subscriptions[1];

        var changeEvents = 0;
        source.Changed += (_, _) => changeEvents++;

        // Vessel 1 arrives on both primary (inside viewport) and pinned with same timestamp -> deduplicated.
        var inViewportReport = new AisPositionReport
        {
            Mmsi = 366000001u,
            Timestamp = T0,
            Latitude = 47.60,
            Longitude = -122.40,
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(12),
        };
        primary.EmitPosition(inViewportReport);
        pinned.EmitPosition(inViewportReport);
        Assert.Equal(1, changeEvents);

        // Vessel 2 is far outside the viewport and arrives only on the pinned stream.
        pinned.EmitPosition(new AisPositionReport
        {
            Mmsi = 366000002u,
            Timestamp = T0,
            Latitude = 35.00,
            Longitude = 139.70,
            CourseOverGround = Angle.FromDegrees(180),
            SpeedOverGround = Speed.FromKnots(14),
        });
        Assert.Equal(2, changeEvents);

        Assert.Equal(2, source.CurrentFeatures.Count);
        Assert.Contains(source.CurrentFeatures, f => f.Id == "ais:366000001");
        Assert.Contains(source.CurrentFeatures, f => f.Id == "ais:366000002");
    }

    [Fact]
    public async Task RemoveProviderAsync_and_DisposeAsync_dispose_both_primary_and_pinned_subscriptions()
    {
        var p1 = new FakeAisMessageSource();
        var p2 = new FakeAisMessageSource();
        var source = new AggregatedAisFeatureSource(
            "ais",
            [
                new AisProviderEntry { ProviderId = "p1", MessageSource = p1, AreaUse = AisAreaUse.Filter },
                new AisProviderEntry { ProviderId = "p2", MessageSource = p2, AreaUse = AisAreaUse.Filter },
            ],
            request: new AisSubscriptionRequest { Areas = [PugetSound] });

        source.UpdatePinnedMmsis([366000001u]);
        Assert.Equal(2, p1.Subscriptions.Count);
        Assert.Equal(2, p2.Subscriptions.Count);

        Assert.True(await source.RemoveProviderAsync("p1", forget: false));
        Assert.All(p1.Subscriptions, s => Assert.True(s.Disposed));
        Assert.All(p2.Subscriptions, s => Assert.False(s.Disposed));

        await source.DisposeAsync();
        Assert.All(p2.Subscriptions, s => Assert.True(s.Disposed));
    }

    [Fact]
    public async Task PinnedMmsis_returns_snapshot_copy_and_silent_pinned_targets_do_not_alert()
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
            [new AisProviderEntry { ProviderId = "vhf", MessageSource = vhf, AreaUse = AisAreaUse.Ignore }],
            trafficOptions: new AisTrafficOptions { Thresholds = thresholds },
            timeProvider: clock);

        source.UpdatePinnedMmsis([366555000u]);
        var snapshot = source.PinnedMmsis;
        Assert.Equal(366555000u, Assert.Single(snapshot));
        if (snapshot is HashSet<uint> mutableCopy)
        {
            mutableCopy.Clear();
        }
        Assert.Equal(366555000u, Assert.Single(source.PinnedMmsis));

        var ownPos = new GeoPosition(47.60, -122.40);
        var targetPos = Wgs84Geodesy.GeodesicDestination(ownPos, 0.0, Length.FromNauticalMiles(2.0).TotalMetres);
        vhf.Subscriptions.Single().EmitPosition(new AisPositionReport
        {
            Mmsi = 366555000u,
            Timestamp = T0,
            Latitude = targetPos.Latitude,
            Longitude = targetPos.Longitude,
            CourseOverGround = Angle.FromDegrees(180),
            Heading = Angle.FromDegrees(180),
            SpeedOverGround = Speed.FromKnots(12),
        });

        var ownShip = new EncounterParticipant
        {
            Id = TargetId.OwnShip,
            Position = ownPos,
            CourseOverGround = Angle.FromDegrees(0),
            Heading = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(12),
        };
        source.UpdateOwnShip(ownShip, T0);
        Assert.Single(source.ActiveEncounterAlerts);

        // Advance past MovingLostAfter + ExpireAfterLost so the pinned target transitions to Silent.
        clock.Advance(TimeSpan.FromMinutes(10));
        source.Sweep();

        var feature = Assert.Single(source.CurrentFeatures);
        Assert.Equal(TargetLifecycleState.Silent, feature.Attributes[AisTargetAttributes.LifecycleState]);
        Assert.Empty(source.ActiveEncounterAlerts);
        Assert.False(feature.Attributes.ContainsKey(AisTargetAttributes.CpaMetres));
    }

    [Fact]
    public async Task A_provider_that_needs_an_area_is_asked_only_for_the_pinned_vessels_without_one()
    {
        var web = new FakeAisMessageSource { SupportsMmsiUpdate = true };
        await using var source = new AggregatedAisFeatureSource(
            "ais",
            [new AisProviderEntry { ProviderId = "web", MessageSource = web, AreaUse = AisAreaUse.Required }],
            deferSubscription: true);
        source.Start();
        Assert.Empty(web.Subscriptions);

        source.UpdatePinnedMmsis([366000001u]);

        Assert.Equal([366000001u], Assert.Single(web.Subscriptions).ActiveRequest.Mmsis);
    }

    [Fact]
    public async Task Static_data_of_a_vessel_that_sent_no_position_is_listed()
    {
        var receiver = new FakeAisMessageSource();
        var source = new AggregatedAisFeatureSource(
            "ais", [new AisProviderEntry { ProviderId = "vhf", MessageSource = receiver, AreaUse = AisAreaUse.Ignore }]);
        Assert.Empty(source.GetStaticVoyageData());

        Assert.Single(receiver.Subscriptions).EmitStatic(new AisStaticVoyageData
        {
            Mmsi = 366000001,
            Timestamp = T0,
            ImoNumber = 9074729,
            VesselName = "MV AURORA",
            ShipType = AisShipType.Cargo,
            ShipTypeClass = AisShipTypeClass.Cargo,
        });

        var data = Assert.Single(source.GetStaticVoyageData());
        Assert.Equal((366000001u, 9074729u, "MV AURORA"), (data.Mmsi, data.ImoNumber, data.VesselName));
        await source.DisposeAsync();
        Assert.Empty(source.GetStaticVoyageData());
    }
}
