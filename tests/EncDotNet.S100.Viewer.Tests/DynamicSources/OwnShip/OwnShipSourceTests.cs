using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Position;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Renderers.Mapsui.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

public sealed class OwnShipSourceTests
{
    private static OwnShipPosition Fix(
        double lat = 50.8, double lon = -1.3,
        double? cog = 90.0, double? sogMs = 5.0, double? heading = null)
        => new(lat, lon,
            cog is { } c ? Angle.FromDegrees(c) : null,
            sogMs is { } s ? Speed.FromMetresPerSecond(s) : null,
            DateTimeOffset.UnixEpoch,
            heading is { } h ? Angle.FromDegrees(h) : null);

    [Fact]
    public void Project_MirrorsCourseToHeading_WhenHeadingNull()
    {
        var stub = new StubOwnShipPositionProvider();
        using var src = new OwnShipSource(stub);

        stub.Push(Fix(cog: 90.0, heading: null));

        var motion = src.CurrentFeatures[0].Motion;
        Assert.NotNull(motion);
        Assert.Equal(90.0, motion!.CourseOverGround?.TotalDegrees);
        Assert.Equal(90.0, motion.Heading?.TotalDegrees);
    }

    [Fact]
    public void Project_PublishesIndependentHeading_WhenProvided()
    {
        var stub = new StubOwnShipPositionProvider();
        using var src = new OwnShipSource(stub);

        stub.Push(Fix(cog: 90.0, heading: 75.0));

        var motion = src.CurrentFeatures[0].Motion;
        Assert.NotNull(motion);
        Assert.Equal(90.0, motion!.CourseOverGround?.TotalDegrees);
        Assert.Equal(75.0, motion.Heading?.TotalDegrees);
    }

    [Fact]
    public void Construction_NoFix_HasEmptyCurrentFeatures()
    {
        var stub = new StubOwnShipPositionProvider();
        using var src = new OwnShipSource(stub);

        Assert.Empty(src.CurrentFeatures);
    }

    [Fact]
    public void Construction_WhenProviderHasSeed_SnapshotIsPopulated_AndDoesNotRaise()
    {
        var stub = new StubOwnShipPositionProvider();
        stub.Push(Fix());

        var events = new List<DynamicFeaturesChanged>();
        using var src = new OwnShipSource(stub);
        src.Changed += (_, e) => events.Add(e);

        Assert.Single(src.CurrentFeatures);
        Assert.Empty(events);
    }

    [Fact]
    public void FirstUpdate_RaisesAdded_WithOwnShipId()
    {
        var stub = new StubOwnShipPositionProvider();
        using var src = new OwnShipSource(stub);
        DynamicFeaturesChanged? captured = null;
        src.Changed += (_, e) => captured = e;

        stub.Push(Fix());

        Assert.NotNull(captured);
        Assert.Equal(DynamicSourceChangeKind.Added, captured!.Kind);
        Assert.Equal(new[] { OwnShipSource.FeatureId }, captured.ChangedIds);
        Assert.Single(src.CurrentFeatures);
        Assert.Equal(OwnShipSource.FeatureId, src.CurrentFeatures[0].Id);
        Assert.Equal(OwnShipSource.FeatureKind, src.CurrentFeatures[0].Kind);
        Assert.Equal(GeometryType.Point, src.CurrentFeatures[0].GeometryType);
    }

    [Fact]
    public void SecondUpdate_RaisesUpdated()
    {
        var stub = new StubOwnShipPositionProvider();
        using var src = new OwnShipSource(stub);
        stub.Push(Fix());

        var events = new List<DynamicFeaturesChanged>();
        src.Changed += (_, e) => events.Add(e);
        stub.Push(Fix(lat: 50.81));

        Assert.Single(events);
        Assert.Equal(DynamicSourceChangeKind.Updated, events[0].Kind);
        Assert.Equal(new[] { OwnShipSource.FeatureId }, events[0].ChangedIds);
    }

    [Fact]
    public void Projection_PopulatesPositionAndMotion()
    {
        var stub = new StubOwnShipPositionProvider();
        using var src = new OwnShipSource(stub);
        stub.Push(Fix(lat: 50.5, lon: -1.0, cog: 123.4, sogMs: 5.144));

        var f = Assert.Single(src.CurrentFeatures);
        var pt = Assert.Single(f.Coordinates);
        Assert.Equal(50.5, pt.Latitude, 6);
        Assert.Equal(-1.0, pt.Longitude, 6);
        Assert.NotNull(f.Motion);
        Assert.Equal(123.4, f.Motion!.CourseOverGround?.TotalDegrees);
        Assert.Equal(123.4, f.Motion.Heading?.TotalDegrees);
        Assert.NotNull(f.Motion.SpeedOverGround);
        Assert.InRange(f.Motion.SpeedOverGround!.Value.TotalKnots, 9.99, 10.01);
    }

    [Fact]
    public void Projection_WithoutMotion_LeavesDynamicMotionNull()
    {
        var stub = new StubOwnShipPositionProvider();
        using var src = new OwnShipSource(stub);
        stub.Push(Fix(cog: null, sogMs: null));

        var f = Assert.Single(src.CurrentFeatures);
        Assert.Null(f.Motion);
    }

    [Fact]
    public void Disable_RaisesReset_AndEmptiesCurrentFeatures()
    {
        var stub = new StubOwnShipPositionProvider();
        using var src = new OwnShipSource(stub);
        stub.Push(Fix());

        var events = new List<DynamicFeaturesChanged>();
        src.Changed += (_, e) => events.Add(e);
        src.IsEnabled = false;

        Assert.Empty(src.CurrentFeatures);
        Assert.Single(events);
        Assert.Equal(DynamicSourceChangeKind.Reset, events[0].Kind);
    }

    [Fact]
    public void Reenable_AfterDisable_RaisesAdded_AndRepublishes()
    {
        var stub = new StubOwnShipPositionProvider();
        using var src = new OwnShipSource(stub);
        stub.Push(Fix());
        src.IsEnabled = false;

        var events = new List<DynamicFeaturesChanged>();
        src.Changed += (_, e) => events.Add(e);
        src.IsEnabled = true;

        Assert.Single(events);
        Assert.Equal(DynamicSourceChangeKind.Added, events[0].Kind);
        Assert.Single(src.CurrentFeatures);
    }

    [Fact]
    public void WhileDisabled_ProviderUpdatesAreIgnored()
    {
        var stub = new StubOwnShipPositionProvider();
        using var src = new OwnShipSource(stub);
        src.IsEnabled = false;

        var events = new List<DynamicFeaturesChanged>();
        src.Changed += (_, e) => events.Add(e);
        stub.Push(Fix());

        Assert.Empty(events);
        Assert.Empty(src.CurrentFeatures);
    }

    [Fact]
    public void InitiallyDisabled_SeededProvider_PublishesNothing()
    {
        var stub = new StubOwnShipPositionProvider();
        stub.Push(Fix());

        using var src = new OwnShipSource(stub, geometryProvider: null, initiallyEnabled: false);

        Assert.False(src.IsEnabled);
        Assert.Empty(src.CurrentFeatures);
    }

    [Fact]
    public void InitiallyDisabled_ProviderUpdatesIgnored_UntilEnabled()
    {
        var stub = new StubOwnShipPositionProvider();
        using var src = new OwnShipSource(stub, geometryProvider: null, initiallyEnabled: false);

        var events = new List<DynamicFeaturesChanged>();
        src.Changed += (_, e) => events.Add(e);

        stub.Push(Fix());
        Assert.Empty(events);
        Assert.Empty(src.CurrentFeatures);

        src.IsEnabled = true;
        Assert.Single(events);
        Assert.Equal(DynamicSourceChangeKind.Added, events[0].Kind);
        Assert.Single(src.CurrentFeatures);
    }

    [Fact]
    public void Metadata_HasExpectedShape()
    {
        var stub = new StubOwnShipPositionProvider();
        using var src = new OwnShipSource(stub);

        Assert.False(string.IsNullOrWhiteSpace(src.Metadata.DisplayName));
        Assert.Equal("ownship", src.Metadata.RendererKey);
        Assert.Equal("ownship", src.Id);
    }

    [Fact]
    public void Projection_PropagatesLiveFixMetadata_AndPickCreatesLiveOwnShipSection()
    {
        var receivedAt = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var provider = new LiveStubProvider();
        using var src = new OwnShipSource(provider);

        provider.Push(new OwnShipPosition(
            Latitude: 47.6062,
            Longitude: -122.3321,
            CourseOverGround: Angle.FromDegrees(185.0),
            SpeedOverGround: Speed.FromKnots(8.5),
            Timestamp: receivedAt.AddSeconds(-1),
            Heading: Angle.FromDegrees(182.0),
            Quality: PositionFixQuality.Differential,
            HorizontalAccuracy: Length.FromMetres(3.2),
            ProviderId: "nmea-pos",
            IsStale: true,
            SatellitesInUse: 11,
            Hdop: 0.8,
            RateOfTurnDegPerMin: -4.5,
            ReceivedAt: receivedAt,
            ProviderName: "Boat NMEA"));

        var feature = Assert.Single(src.CurrentFeatures);
        Assert.Equal(false, feature.Attributes["isSimulated"]);
        Assert.Equal("Differential", feature.Attributes["quality"]);
        Assert.Equal(3.2, (double)feature.Attributes["horizontalAccuracyMetres"]!, 6);
        Assert.Equal(true, feature.Attributes["isStale"]);
        Assert.Equal("nmea-pos", feature.Attributes["providerId"]);
        Assert.Equal("Boat NMEA", feature.Attributes["providerName"]);
        Assert.Equal(11, feature.Attributes["satellitesInUse"]);
        Assert.Equal(0.8, (double)feature.Attributes["hdop"]!, 6);
        Assert.Equal(receivedAt, feature.Attributes["receivedAtUtc"]);

        var hit = DynamicSourcePickService.ToPickHit(new DynamicSourceHit(src, feature, 0.0));
        var section = Assert.Single(hit.Sections.OfType<OwnShipSection>());
        Assert.False(section.IsSimulated);
        Assert.Equal("Boat NMEA", section.SourceName);
        Assert.Equal("Differential", section.FixQuality);
        Assert.Equal(3.2, section.HorizontalAccuracyMetres!.Value, 6);
        Assert.True(section.IsStale);
        Assert.Equal(11, section.SatellitesInUse);
        Assert.Equal(0.8, section.Hdop!.Value, 6);
        Assert.Equal(receivedAt, section.FixReceivedAtUtc);
    }

    private sealed class LiveStubProvider : IOwnShipPositionProvider
    {
        public OwnShipPosition? Current { get; private set; }

        public bool IsSimulated => false;

        public event EventHandler<OwnShipPosition>? Updated;

        public void Push(OwnShipPosition fix)
        {
            Current = fix;
            Updated?.Invoke(this, fix);
        }
    }
}
