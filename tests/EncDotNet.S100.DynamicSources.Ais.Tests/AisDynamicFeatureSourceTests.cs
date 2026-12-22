using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.DynamicSources.Ais.Tests;

public class AisDynamicFeatureSourceTests
{
    private static AisPositionReport Pos(uint mmsi, double lat, double lon,
        DateTimeOffset? timestamp = null,
        double? cog = null, double? hdg = null, double? sog = null,
        AisNavigationStatus? nav = null) =>
        new()
        {
            Mmsi = mmsi,
            Timestamp = timestamp ?? DateTimeOffset.UnixEpoch,
            Latitude = lat,
            Longitude = lon,
            CourseOverGround = cog is { } c ? Angle.FromDegrees(c) : null,
            Heading = hdg is { } h ? Angle.FromDegrees(h) : null,
            SpeedOverGround = sog is { } s ? Speed.FromKnots(s) : null,
            NavigationStatus = nav,
        };

    private static AisStaticVoyageData Static(uint mmsi,
        AisShipType shipType = AisShipType.Cargo,
        AisDimensions? dims = null,
        string? name = null) =>
        new()
        {
            Mmsi = mmsi,
            Timestamp = DateTimeOffset.UnixEpoch,
            ShipType = shipType,
            ShipTypeClass = AisShipTypeClassExtensions.ToClass(shipType),
            Dimensions = dims,
            VesselName = name,
        };

    [Fact]
    public void Initial_state_is_empty_with_renderer_key_set()
    {
        var fake = new FakeAisMessageSource();
        using var source = new AisDynamicFeatureSource("ais", fake).AsSyncDisposable();

        Assert.Equal("ais", source.Inner.Id);
        Assert.Equal("vessel.ais", source.Inner.Metadata.RendererKey);
        Assert.Empty(source.Inner.CurrentFeatures);
        Assert.Single(fake.Subscriptions);
    }

    [Fact]
    public void Subscription_is_started_after_handlers_are_attached()
    {
        var fake = new FakeAisMessageSource();
        using var source = new AisDynamicFeatureSource("ais", fake).AsSyncDisposable();

        var sub = Assert.Single(fake.Subscriptions);
        Assert.True(sub.Started);
        Assert.True(sub.HadPositionHandlerAtStart);
    }

    [Fact]
    public void Deferred_subscription_is_not_started_until_Start()
    {
        var fake = new FakeAisMessageSource();
        using var source = new AisDynamicFeatureSource("ais", fake, deferSubscription: true).AsSyncDisposable();
        Assert.Empty(fake.Subscriptions);

        source.Inner.Start();

        var sub = Assert.Single(fake.Subscriptions);
        Assert.True(sub.Started);
        Assert.True(sub.HadPositionHandlerAtStart);
    }

    [Fact]
    public void First_position_report_is_added()
    {
        var fake = new FakeAisMessageSource();
        using var source = new AisDynamicFeatureSource("ais", fake).AsSyncDisposable();
        var changes = new List<DynamicFeaturesChanged>();
        source.Inner.Changed += (_, e) => changes.Add(e);

        fake.Subscriptions[0].EmitPosition(Pos(123, 47.6, -122.3, DateTimeOffset.UnixEpoch, cog: 90, sog: 12));

        var feature = Assert.Single(source.Inner.CurrentFeatures);
        Assert.Equal("ais:123", feature.Id);
        Assert.Equal("vessel.ais.unknown", feature.Kind);
        Assert.Equal(GeometryType.Point, feature.GeometryType);
        Assert.Equal(47.6, feature.Coordinates[0].Latitude);
        Assert.Equal(-122.3, feature.Coordinates[0].Longitude);
        Assert.Equal(90.0, feature.Motion?.CourseOverGround?.TotalDegrees);
        Assert.Equal(12.0, feature.Motion?.SpeedOverGround?.TotalKnots);
        Assert.Null(feature.VesselGeometry);
        Assert.Equal(123u, feature.Attributes["mmsi"]);
        var change = Assert.Single(changes);
        Assert.Equal(DynamicSourceChangeKind.Added, change.Kind);
    }

    [Fact]
    public void Static_voyage_data_merges_into_subsequent_position()
    {
        var fake = new FakeAisMessageSource();
        using var source = new AisDynamicFeatureSource("ais", fake).AsSyncDisposable();

        var dims = new AisDimensions
        {
            LengthMetres = 200,
            BeamMetres = 30,
            BowOffsetMetres = 50,
            PortOffsetMetres = 15,
        };
        fake.Subscriptions[0].EmitStatic(Static(7, AisShipType.Tanker, dims, "TANKER ONE"));
        fake.Subscriptions[0].EmitPosition(Pos(7, 0, 0));

        var feature = Assert.Single(source.Inner.CurrentFeatures);
        Assert.Equal("vessel.ais.tanker", feature.Kind);
        Assert.NotNull(feature.VesselGeometry);
        Assert.Equal(200, feature.VesselGeometry!.LengthMetres);
        Assert.Equal(30, feature.VesselGeometry.BeamMetres);
        Assert.Equal(50, feature.VesselGeometry.BowOffsetMetres);
        Assert.Equal(15, feature.VesselGeometry.PortOffsetMetres);
        Assert.Equal("TANKER ONE", feature.Attributes["vesselName"]);
    }

    [Fact]
    public void Late_static_data_re_projects_existing_feature()
    {
        var fake = new FakeAisMessageSource();
        using var source = new AisDynamicFeatureSource("ais", fake).AsSyncDisposable();

        fake.Subscriptions[0].EmitPosition(Pos(42, 1, 2, DateTimeOffset.UnixEpoch, cog: 45, hdg: 50, sog: 5));
        var before = Assert.Single(source.Inner.CurrentFeatures);
        Assert.Equal("vessel.ais.unknown", before.Kind);
        Assert.Null(before.VesselGeometry);

        var dims = new AisDimensions
        {
            LengthMetres = 50,
            BeamMetres = 10,
            BowOffsetMetres = 25,
            PortOffsetMetres = 5,
        };
        fake.Subscriptions[0].EmitStatic(Static(42, AisShipType.Cargo, dims, "CARGO 42"));

        var after = Assert.Single(source.Inner.CurrentFeatures);
        Assert.Equal("vessel.ais.cargo", after.Kind);
        Assert.Equal("CARGO 42", after.Attributes["vesselName"]);
        Assert.NotNull(after.VesselGeometry);
        // Position / motion preserved across re-projection.
        Assert.Equal(1, after.Coordinates[0].Latitude);
        Assert.Equal(45.0, after.Motion?.CourseOverGround?.TotalDegrees);
        Assert.Equal(50.0, after.Motion?.Heading?.TotalDegrees);
        Assert.Equal(5.0, after.Motion?.SpeedOverGround?.TotalKnots);
    }

    [Fact]
    public void Static_data_with_no_position_is_cached_silently()
    {
        var fake = new FakeAisMessageSource();
        using var source = new AisDynamicFeatureSource("ais", fake).AsSyncDisposable();
        var changes = new List<DynamicFeaturesChanged>();
        source.Inner.Changed += (_, e) => changes.Add(e);

        fake.Subscriptions[0].EmitStatic(Static(99, AisShipType.PilotVessel));

        Assert.Empty(source.Inner.CurrentFeatures);
        Assert.Empty(changes);
    }

    [Fact]
    public void Sentinel_collapse_is_a_driver_concern_so_nulls_round_trip_to_motion()
    {
        var fake = new FakeAisMessageSource();
        using var source = new AisDynamicFeatureSource("ais", fake).AsSyncDisposable();

        fake.Subscriptions[0].EmitPosition(Pos(1, 0, 0,
            cog: null, hdg: null, sog: null));

        var feature = Assert.Single(source.Inner.CurrentFeatures);
        Assert.Null(feature.Motion?.CourseOverGround);
        Assert.Null(feature.Motion?.Heading);
        Assert.Null(feature.Motion?.SpeedOverGround);
    }

    [Fact]
    public void Sweep_removes_targets_older_than_retention_window()
    {
        var fake = new FakeAisMessageSource();
        var retain = TimeSpan.FromMinutes(2);
        using var source = new AisDynamicFeatureSource("ais", fake, retain: retain).AsSyncDisposable();

        var t0 = DateTimeOffset.UnixEpoch;
        fake.Subscriptions[0].EmitPosition(Pos(1, 0, 0, t0));
        fake.Subscriptions[0].EmitPosition(Pos(2, 0, 0, t0 + TimeSpan.FromMinutes(1)));
        Assert.Equal(2, source.Inner.CurrentFeatures.Count);

        var changes = new List<DynamicFeaturesChanged>();
        source.Inner.Changed += (_, e) => changes.Add(e);
        source.Inner.Sweep(t0 + TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(30));

        // MMSI 1 (age 2:30) is past retain (2 min); MMSI 2 (age 1:30) is not.
        var feature = Assert.Single(source.Inner.CurrentFeatures);
        Assert.Equal("ais:2", feature.Id);
        var change = Assert.Single(changes);
        Assert.Equal(DynamicSourceChangeKind.Removed, change.Kind);
        Assert.Contains("ais:1", change.ChangedIds);
    }

    [Fact]
    public void Default_retention_window_is_six_minutes()
        => Assert.Equal(TimeSpan.FromMinutes(6), AisDynamicFeatureSource.DefaultRetainWindow);

    [Fact]
    public void Target_lost_event_removes_feature_and_static_cache()
    {
        var fake = new FakeAisMessageSource();
        using var source = new AisDynamicFeatureSource("ais", fake).AsSyncDisposable();
        fake.Subscriptions[0].EmitStatic(Static(5, AisShipType.Cargo,
            new AisDimensions { LengthMetres = 1, BeamMetres = 1, BowOffsetMetres = 0, PortOffsetMetres = 0 }));
        fake.Subscriptions[0].EmitPosition(Pos(5, 0, 0));
        Assert.Single(source.Inner.CurrentFeatures);

        fake.Subscriptions[0].EmitTargetLost(new AisTargetLost
        {
            Mmsi = 5,
            Timestamp = DateTimeOffset.UnixEpoch,
        });

        Assert.Empty(source.Inner.CurrentFeatures);

        // After loss, a fresh position with no static yet should map to unknown class.
        fake.Subscriptions[0].EmitPosition(Pos(5, 1, 1));
        var feature = Assert.Single(source.Inner.CurrentFeatures);
        Assert.Equal("vessel.ais.unknown", feature.Kind);
    }

    [Fact]
    public void UpdateAreas_delegates_to_subscription()
    {
        var fake = new FakeAisMessageSource();
        using var source = new AisDynamicFeatureSource("ais", fake).AsSyncDisposable();

        var bbox = new BoundingBox(40, -120, 50, -110);
        Assert.True(source.Inner.UpdateAreas([bbox]));
        var update = Assert.Single(fake.Subscriptions[0].AreaUpdates);
        Assert.NotNull(update);
        Assert.Same(bbox, Assert.Single(update));
    }

    [Fact]
    public void UpdateAreas_propagates_driver_inability()
    {
        var fake = new FakeAisMessageSource();
        using var source = new AisDynamicFeatureSource("ais", fake).AsSyncDisposable();
        fake.Subscriptions[0].SupportsAreaUpdate = false;

        Assert.False(source.Inner.UpdateAreas([new BoundingBox(1, 2, 3, 4)]));
    }

    [Fact]
    public async Task DisposeAsync_disposes_subscription_and_blocks_further_use()
    {
        var fake = new FakeAisMessageSource();
        var source = new AisDynamicFeatureSource("ais", fake);
        await source.DisposeAsync();

        Assert.True(fake.Subscriptions[0].Disposed);
        Assert.Throws<ObjectDisposedException>(() => source.UpdateAreas(null));
    }

    [Fact]
    public void Constructor_rejects_null_or_empty_id()
    {
        var fake = new FakeAisMessageSource();
        Assert.Throws<ArgumentNullException>(() => new AisDynamicFeatureSource(null!, fake));
        Assert.Throws<ArgumentException>(() => new AisDynamicFeatureSource("", fake));
    }

    [Fact]
    public void FeatureIdForMmsi_is_stable()
        => Assert.Equal("ais:123456789", AisDynamicFeatureSource.FeatureIdForMmsi(123456789));

    [Fact]
    public void ShipTypes_filter_admits_known_class_and_drops_disallowed_class()
    {
        var fake = new FakeAisMessageSource();
        var request = new AisSubscriptionRequest
        {
            ShipTypes = new[] { AisShipTypeClass.Tanker },
        };
        using var source = new AisDynamicFeatureSource("ais", fake, request).AsSyncDisposable();

        // Pre-classify both vessels via static data.
        fake.Subscriptions[0].EmitStatic(Static(1, AisShipType.Tanker));
        fake.Subscriptions[0].EmitStatic(Static(2, AisShipType.Cargo));

        fake.Subscriptions[0].EmitPosition(Pos(1, 10, 10));
        fake.Subscriptions[0].EmitPosition(Pos(2, 11, 11));

        var feature = Assert.Single(source.Inner.CurrentFeatures);
        Assert.Equal("ais:1", feature.Id);
    }

    [Fact]
    public void ShipTypes_filter_evicts_when_static_data_reveals_disallowed_class()
    {
        var fake = new FakeAisMessageSource();
        var request = new AisSubscriptionRequest
        {
            ShipTypes = new[] { AisShipTypeClass.Tanker },
        };
        using var source = new AisDynamicFeatureSource("ais", fake, request).AsSyncDisposable();
        var changes = new List<DynamicFeaturesChanged>();
        source.Inner.Changed += (_, e) => changes.Add(e);

        // No static yet → admitted optimistically.
        fake.Subscriptions[0].EmitPosition(Pos(7, 20, 20));
        Assert.Single(source.Inner.CurrentFeatures);

        // Static reveals Cargo (not in allow-list) → feature evicted.
        fake.Subscriptions[0].EmitStatic(Static(7, AisShipType.Cargo));

        Assert.Empty(source.Inner.CurrentFeatures);
        Assert.Equal(DynamicSourceChangeKind.Removed, changes[^1].Kind);
        Assert.Contains("ais:7", changes[^1].ChangedIds);
    }

    [Fact]
    public async Task A_deferred_source_subscribes_on_Start_with_the_area_set_before()
    {
        var driver = new FakeAisMessageSource();
        await using var source = new AisDynamicFeatureSource("ais", driver, deferSubscription: true);
        var area = new BoundingBox(41.5, -71.5, 43.0, -69.5);

        ((IAreaFilteredDynamicSource)source).UpdateArea(area);
        Assert.Empty(driver.Subscriptions);
        Assert.False(source.IsStarted);

        source.Start();
        source.Start();

        var subscription = Assert.Single(driver.Subscriptions);
        Assert.Equal([area], subscription.ActiveRequest.Areas);
        Assert.True(source.IsStarted);
    }

    [Fact]
    public async Task An_area_the_driver_cant_take_in_place_subscribes_again()
    {
        var driver = new FakeAisMessageSource();
        await using var source = new AisDynamicFeatureSource("ais", driver, deferSubscription: true);
        source.Start();
        driver.Subscriptions[0].SupportsAreaUpdate = false;
        var area = new BoundingBox(41.5, -71.5, 43.0, -69.5);

        ((IAreaFilteredDynamicSource)source).UpdateArea(area);

        Assert.Equal(2, driver.Subscriptions.Count);
        Assert.Equal([area], driver.Subscriptions[1].ActiveRequest.Areas);
    }

    [Fact]
    public async Task Several_areas_reach_the_driver_separately()
    {
        var driver = new FakeAisMessageSource();
        await using var source = new AisDynamicFeatureSource("ais", driver);
        BoundingBox[] areas = [new(41.5, -71.5, 43.0, -69.5), new(50.0, -2.0, 51.0, -1.0)];

        ((IMultiAreaDynamicSource)source).UpdateAreas(areas);

        Assert.Equal(areas, driver.Subscriptions[0].ActiveRequest.Areas);
    }
}

internal static class AsyncDisposableExtensions
{
    /// <summary>
    /// Wraps an <see cref="IAsyncDisposable"/> so that test
    /// <c>using</c> blocks dispose synchronously without polluting
    /// every test signature with <c>async</c>.
    /// </summary>
    public static SyncWrapper<T> AsSyncDisposable<T>(this T inner) where T : IAsyncDisposable
        => new(inner);
}

internal readonly struct SyncWrapper<T>(T inner) : IDisposable where T : IAsyncDisposable
{
    public T Inner { get; } = inner;

    public void Dispose() => Inner.DisposeAsync().AsTask().GetAwaiter().GetResult();
}
