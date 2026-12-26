using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.DynamicSources;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Renderers.Mapsui;
using Mapsui;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// <see cref="DynamicSourceProcessor"/> with a source that has no describer,
/// and drawn live by the map session.
/// </summary>
public sealed class DynamicSourceProcessorTests
{
    private static readonly SpecRef Spec = new(SpecName.Ndbc, default);

    [Fact]
    public void Without_a_describer_a_pick_lists_the_motion_and_attributes()
    {
        var source = new TrackerSource();
        source.Publish(Point("t1", 42, -70, new Dictionary<string, object?> { ["name"] = "Test target" }) with
        {
            Motion = new DynamicMotion { SpeedOverGround = Speed.FromKnots(6.5) },
        });
        using var processor = new DynamicSourceProcessor(source, new StubPortrayal(), Spec);

        var info = processor.GetFeatureInfo("t1");

        Assert.NotNull(info);
        Assert.Equal("Test source", info!.FeatureTypeName);
        Assert.Equal("6.5 kn", info.Attributes.Single(a => a.Code == "speedOverGround").RawValue);
        Assert.Equal("Test target", info.Attributes.Single(a => a.Code == "name").RawValue);
        Assert.Null(processor.GetFeatureInfo("unknown"));
    }

    [Fact]
    public void A_vessel_gets_a_vessel_section_instead_of_motion_rows()
    {
        var source = new TrackerSource();
        source.Publish(Point("ais:366000001", 42, -70, new Dictionary<string, object?> { ["mmsi"] = 366000001u, ["vesselName"] = "SEA STAR " }) with
        {
            Motion = new DynamicMotion { SpeedOverGround = Speed.FromKnots(11.5) },
            VesselGeometry = new DynamicVesselGeometry { LengthMetres = 180, BeamMetres = 30, BowOffsetMetres = 150, PortOffsetMetres = 15 },
        });
        using var processor = new DynamicSourceProcessor(source, new StubPortrayal(), Spec);

        var info = processor.GetFeatureInfo("ais:366000001")!;

        var vessel = Assert.IsType<VesselSection>(Assert.Single(info.Sections));
        Assert.Equal("366000001", vessel.Mmsi);
        Assert.Equal("SEA STAR", vessel.Name);
        Assert.Equal(11.5, vessel.SpeedOverGroundKnots);
        Assert.Equal(180, vessel.LengthMetres);
        Assert.DoesNotContain(info.Attributes, a => a.Code == "speedOverGround");
    }

    [Fact]
    public void A_describers_sections_reach_the_pick()
    {
        var source = new DescribedSource();
        source.Publish(Point("s1", 42, -70, new Dictionary<string, object?>()));
        using var processor = new DynamicSourceProcessor(source, new StubPortrayal(), Spec);

        var info = processor.GetFeatureInfo("s1")!;

        Assert.Equal("Station s1", info.FeatureTypeName);
        var section = Assert.IsType<IceEggCodeSection>(Assert.Single(info.Sections));
        Assert.Same(DescribedSource.Section, section);
    }

    [Fact]
    public void A_live_source_projects_to_a_catalog_entry_that_reads_its_current_features()
    {
        var source = new TrackerSource();
        source.Publish(Point("t1", 42, -70, new Dictionary<string, object?> { ["name"] = "First" }));
        using var processor = new DynamicSourceProcessor(source, new StubPortrayal(), Spec);

        var dataset = EncDotNet.S100.Datasets.Pipelines.Catalog.LoadedDatasetProjector.Project(new EncDotNet.S100.Datasets.Pipelines.Catalog.DatasetId("live"), processor)!;

        Assert.Equal(SpecName.Ndbc, dataset.Spec.Name);
        Assert.IsType<EncDotNet.S100.Datasets.Pipelines.Catalog.LiveSourceDatasetData>(dataset.Data);
        Assert.Equal(180, dataset.Bounds.EastLongitude); // No extent of its own: the world.
        Assert.Equal(["t1"], EncDotNet.S100.Datasets.Pipelines.Spec.FeatureAccessor.GetFeatures(dataset, null, null)!.Select(f => f.Id));

        // A later query sees what the source delivered since.
        source.Publish(Point("t2", 10, 10, new Dictionary<string, object?>()));
        Assert.Equal(["t1", "t2"], EncDotNet.S100.Datasets.Pipelines.Spec.FeatureAccessor.GetFeatures(dataset, null, null)!.Select(f => f.Id).Order());
        var nearBoston = new BoundingBox(southLatitude: 41, westLongitude: -71, northLatitude: 43, eastLongitude: -69);
        Assert.Equal(["t1"], EncDotNet.S100.Datasets.Pipelines.Spec.FeatureAccessor.GetFeatures(dataset, nearBoston, null)!.Select(f => f.Id));
    }

    [Fact]
    public void An_empty_source_has_no_extent_and_no_features()
    {
        using var processor = new DynamicSourceProcessor(new TrackerSource(), new StubPortrayal(), Spec);

        Assert.Null(processor.Metadata.Extent);
        Assert.Empty(processor.EnumerateFeatures());
        Assert.Empty(processor.HitTestFeatures(0, 0, 1000));
    }

    [Fact]
    public void A_pick_anywhere_in_a_vessel_hull_hits_it_not_only_near_the_antenna()
    {
        var source = new TrackerSource();
        // Antenna near the bow of a 200 m ship steering west by its course (no heading).
        source.Publish(Point("ship", 47.6, -122.4) with
        {
            Motion = new DynamicMotion { CourseOverGround = Angle.FromDegrees(270), SpeedOverGround = Speed.FromKnots(10) },
            VesselGeometry = new DynamicVesselGeometry
            {
                LengthMetres = 200,
                BeamMetres = 30,
                BowOffsetMetres = 20,
                PortOffsetMetres = 15,
            },
        });
        using var processor = new DynamicSourceProcessor(source, new StubPortrayal(), Spec);
        // 150 m east of the antenna, near the stern: well outside a 10 m pick radius.
        var nearStern = -122.4 + 150 / (111_320.0 * Math.Cos(47.6 * Math.PI / 180.0));
        // 150 m north of the antenna: off the hull.
        var abeam = 47.6 + 150 / 111_320.0;

        var hit = Assert.Single(processor.HitTestFeatures(47.6, nearStern, radiusMeters: 10));
        Assert.Equal("ship", hit.FeatureRef);
        Assert.True(hit.Inside);
        Assert.Equal(0.0, hit.DistanceMeters);
        Assert.Empty(processor.HitTestFeatures(abeam, -122.4, radiusMeters: 10));
    }

    [Fact]
    public void LastUpdated_is_the_last_change_and_LastError_comes_from_the_source()
    {
        var time = new ManualClock(new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero));
        var source = new TrackerSource();
        using var processor = new DynamicSourceProcessor(source, new StubPortrayal(), Spec, timeProvider: time);
        IHostedDatasetProcessor hosted = processor;

        Assert.Null(hosted.LastUpdated);
        time.Advance(TimeSpan.FromMinutes(2));
        source.Publish(Point("t1", 42, -70));

        Assert.Equal(time.GetUtcNow(), hosted.LastUpdated);
        Assert.Null(hosted.LastError);
        source.Error = new InvalidOperationException("down");
        Assert.Same(source.Error, hosted.LastError);
    }

    [Fact]
    public async Task A_time_dependent_source_draws_at_the_render_contexts_portrayal_time()
    {
        var source = new TimedSource();
        using var processor = new DynamicSourceProcessor(source, new StubPortrayal(), Spec);
        var morning = new DateTimeOffset(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);
        var evening = morning.AddHours(10);

        Assert.True(processor.IsTimeDependent);
        Assert.False(new DynamicSourceProcessor(new TrackerSource(), new StubPortrayal(), Spec).IsTimeDependent);

        // Without a portrayal time: the source's own features.
        var own = await processor.BuildVectorPortrayalAsync(new RenderContext(), TestContext.Current.CancellationToken);
        Assert.Equal(["now"], FeatureRefs(own));

        // Each map's portrayal time draws the features at that time (split map step 3 §2.7).
        var atMorning = await processor.BuildVectorPortrayalAsync(new RenderContext { PortrayalTime = PortrayalTime.At(morning) }, TestContext.Current.CancellationToken);
        var atEvening = await processor.BuildVectorPortrayalAsync(new RenderContext { PortrayalTime = PortrayalTime.At(evening) }, TestContext.Current.CancellationToken);
        Assert.Equal(["at 08:00"], FeatureRefs(atMorning));
        Assert.Equal(["at 18:00"], FeatureRefs(atEvening));
        Assert.Equal([(morning, (string?)null), (evening, (string?)null)], source.Asked);
    }

    [Fact]
    public async Task A_time_dependent_source_is_asked_for_the_render_contexts_map()
    {
        var source = new TimedSource();
        using var processor = new DynamicSourceProcessor(source, new StubPortrayal(), Spec);
        var time = new DateTimeOffset(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);

        // Each map draws the features in its own view (#1836).
        var presentation = MapPresentationState.Default.WithMapId("map-2");
        var context = presentation.ApplyTo(new RenderContext { PortrayalTime = PortrayalTime.At(time) }, Spec);
        await processor.BuildVectorPortrayalAsync(context, TestContext.Current.CancellationToken);

        Assert.Equal("map-2", context.MapId);
        Assert.Equal([(time, (string?)"map-2")], source.Asked);
    }

    private static string[] FeatureRefs(EncDotNet.S100.Datasets.Pipelines.Portrayal.VectorPortrayalResult result) =>
        [.. result.SubLayers.SelectMany(l => l.Instructions).Select(i => i.FeatureReference)];

    [Fact]
    public async Task The_map_session_draws_the_source_again_when_it_changes()
    {
        var source = new TrackerSource();
        source.Publish(Point("t1", 42, -70));
        var processor = new DynamicSourceProcessor(source, new StubPortrayal(), Spec);
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = new MapsuiDatasetLayerSession(
            new MapsuiLayerBands(map),
            owner,
            new MapsuiDatasetRenderer(new IdentityCrsTransformFactory()),
            new InteroperabilityAuthorityProvider(new InteroperabilityAuthority()));
        var id = new MapDatasetId("test");
        Assert.True(owner.TryRegister(id, processor));
        session.SetDataset(new MapDataset(id, "Test source", new DatasetMetadata { Spec = Spec }, isVisible: true, isActive: true));
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        var refreshed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.DatasetRenderCompleted += (_, e) =>
        {
            if (e.Kind == MapSessionRenderKind.LiveRefresh)
                refreshed.TrySetResult();
        };
        session.DatasetRenderFailed += (_, e) => refreshed.TrySetException(e.Exception);

        source.Publish(Point("t2", 43, -69));

        await refreshed.Task.WaitAsync(MapsuiLiveDatasetTests.Timeout, TestContext.Current.CancellationToken);
        Assert.Equal(["t1", "t2"], processor.EnumerateFeatures().Select(f => f.FeatureRef).Order());
    }

    [Fact]
    public async Task A_render_is_picked_where_it_drew_the_features_not_at_their_last_report()
    {
        // Reported at 42°N, estimated 0.01° (about 1.1 km) north at the map's time.
        var source = new MovingSource();
        using var processor = new DynamicSourceProcessor(source, new StubPortrayal(), Spec);
        var result = await processor.BuildVectorPortrayalAsync(
            new RenderContext { PortrayalTime = PortrayalTime.At(DateTime.UtcNow.AddHours(1)) },
            TestContext.Current.CancellationToken);
        var drawn = result.DrawnFeatures;
        Assert.NotNull(drawn);

        var atDrawn = Assert.Single(drawn.HitTestFeatures(42.01, -70, 50));
        Assert.Empty(drawn.HitTestFeatures(42, -70, 50));
        Assert.Equal("vessel", atDrawn.FeatureRef);
        Assert.Equal("vessel", drawn.GetFeatureInfoAt(atDrawn.Ordinal)?.FeatureRef);
        Assert.NotNull(drawn.GetFeatureInfo("vessel"));
        // The processor itself still answers at the last report.
        Assert.Single(processor.HitTestFeatures(42, -70, 50));
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(20, 0, true)] // On the stem, which points east.
    [InlineData(20, 4, true)]
    [InlineData(-14, 0, false)] // Behind it.
    [InlineData(0, 20, false)]
    [InlineData(40, 0, false)]
    public async Task A_session_pick_hits_a_feature_anywhere_on_its_glyph(double pixelsEast, double pixelsNorth, bool hit)
    {
        const double latitude = 60;
        const double resolution = 40; // Web Mercator m/px: 20 m on the ground at 60°N.
        var source = new TrackerSource();
        source.Publish(Point("s1", latitude, -70));
        var processor = new DynamicSourceProcessor(
            source, new StubPortrayal { PickArea = new DynamicFeaturePickArea(2, 8, StemDirectionDegrees: 90) }, Spec);
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = new MapsuiDatasetLayerSession(
            new MapsuiLayerBands(map),
            owner,
            new MapsuiDatasetRenderer(new IdentityCrsTransformFactory()),
            new InteroperabilityAuthorityProvider(new InteroperabilityAuthority()));
        var id = new MapDatasetId("test");
        Assert.True(owner.TryRegister(id, processor));
        session.SetDataset(new MapDataset(id, "Test source", new DatasetMetadata { Spec = Spec }, isVisible: true, isActive: true));
        await session.RenderAsync(id, MapPresentationState.Default, TestContext.Current.CancellationToken);
        var (x, y) = Mapsui.Projections.SphericalMercator.FromLonLat(-70, latitude);
        var (longitude, pickLatitude) = Mapsui.Projections.SphericalMercator.ToLonLat(
            x + (pixelsEast * resolution), y + (pixelsNorth * resolution));
        var query = new GeographicPickQuery { Latitude = pickLatitude, Longitude = longitude, RadiusMeters = 6 * 20, Resolution = resolution };

        var picks = await session.PickAsync(query, TestContext.Current.CancellationToken);

        Assert.Equal(hit ? ["s1"] : [], picks.Select(p => p.Info.FeatureRef));
        // Without a zoom, only the position is hit.
        var unscaled = await session.PickAsync(query with { Resolution = null }, TestContext.Current.CancellationToken);
        Assert.Equal(pixelsEast == 0 && pixelsNorth == 0 ? 1 : 0, unscaled.Count);
    }

    [Fact]
    public async Task A_glyphs_pick_area_grows_with_the_symbol_scale()
    {
        var source = new TrackerSource();
        source.Publish(Point("s1", 0, 0));
        using var processor = new DynamicSourceProcessor(source, new StubPortrayal { PickArea = new DynamicFeaturePickArea(4) }, Spec);
        var normal = await processor.BuildVectorPortrayalAsync(new RenderContext(), TestContext.Current.CancellationToken);
        var doubled = await processor.BuildVectorPortrayalAsync(new RenderContext { SymbolScale = 2 }, TestContext.Current.CancellationToken);
        var north = 14 / 111_320.0; // 14 px at 1 m/px; the area is 9 px, or 18 px at twice the size.

        Assert.Empty(normal.DrawnFeatures!.HitTestFeatures(north, 0, 0, metersPerPixel: 1));
        Assert.Single(doubled.DrawnFeatures!.HitTestFeatures(north, 0, 0, metersPerPixel: 1));
    }

    [Fact]
    public async Task Identify_at_a_time_finds_a_vessel_where_the_map_draws_it()
    {
        var source = new MovingSource();
        using var processor = new DynamicSourceProcessor(source, new StubPortrayal(), Spec);
        var dataset = EncDotNet.S100.Datasets.Pipelines.Catalog.LoadedDatasetProjector.Project(
            new EncDotNet.S100.Datasets.Pipelines.Catalog.DatasetId("moving"), processor)!;
        var identify = new EncDotNet.S100.Datasets.Pipelines.Query.IdentifyFeaturesService(new SingleCatalog(dataset));
        var later = DateTimeOffset.UtcNow.AddHours(1);

        var atDrawn = await identify.InvokeAsync(
            new EncDotNet.S100.Datasets.Pipelines.Query.IdentifyFeaturesRequest(42.01, -70, RadiusMeters: 50, Time: later),
            TestContext.Current.CancellationToken);
        var atReport = await identify.InvokeAsync(
            new EncDotNet.S100.Datasets.Pipelines.Query.IdentifyFeaturesRequest(42, -70, RadiusMeters: 50, Time: later),
            TestContext.Current.CancellationToken);

        Assert.True(atDrawn.TryGetValue(out var hit));
        Assert.Equal("vessel", Assert.Single(hit!.Features).FeatureId);
        Assert.True(atReport.TryGetValue(out var miss));
        Assert.Empty(miss!.Features);
    }

    [Fact]
    public async Task Identify_finds_a_vessel_anywhere_in_its_hull()
    {
        var source = new TrackerSource();
        // A 300 m ship heading south, its antenna 50 m aft of the bow.
        source.Publish(Point("ship", 47.587, -122.346) with
        {
            Kind = "vessel.ais.cargo",
            Motion = new DynamicMotion { Heading = Angle.FromDegrees(180) },
            VesselGeometry = new DynamicVesselGeometry
            {
                LengthMetres = 300,
                BeamMetres = 40,
                BowOffsetMetres = 50,
                PortOffsetMetres = 20,
            },
        });
        using var processor = new DynamicSourceProcessor(source, VesselPortrayal.Ais, Spec);
        var dataset = EncDotNet.S100.Datasets.Pipelines.Catalog.LoadedDatasetProjector.Project(
            new EncDotNet.S100.Datasets.Pipelines.Catalog.DatasetId("AIS targets"), processor)!;
        var identify = new EncDotNet.S100.Datasets.Pipelines.Query.IdentifyFeaturesService(new SingleCatalog(dataset));
        var nearStern = 47.587 + 200 / 111_320.0; // inside the hull, 200 m from the antenna
        var abeam = -122.346 + 200 / (111_320.0 * Math.Cos(47.587 * Math.PI / 180.0)); // 200 m east: off the hull

        var inside = await identify.InvokeAsync(
            new EncDotNet.S100.Datasets.Pipelines.Query.IdentifyFeaturesRequest(nearStern, -122.346, RadiusMeters: 50),
            TestContext.Current.CancellationToken);
        var outside = await identify.InvokeAsync(
            new EncDotNet.S100.Datasets.Pipelines.Query.IdentifyFeaturesRequest(47.587, abeam, RadiusMeters: 50),
            TestContext.Current.CancellationToken);

        Assert.True(inside.TryGetValue(out var hit));
        var match = Assert.Single(hit!.Features);
        Assert.Equal("ship", match.FeatureId);
        Assert.Equal("inside", match.Containment);
        Assert.True(outside.TryGetValue(out var miss));
        Assert.Empty(miss!.Features);
    }

    [Fact]
    public async Task Identify_follows_the_time_the_map_drew_a_live_source_at_with_no_time_step()
    {
        var source = new MovingSource();
        using var processor = new DynamicSourceProcessor(source, new StubPortrayal(), Spec);
        var dataset = EncDotNet.S100.Datasets.Pipelines.Catalog.LoadedDatasetProjector.Project(
            new EncDotNet.S100.Datasets.Pipelines.Catalog.DatasetId("moving"), processor)!;
        // No Timeline time, but the map drew the live source at its current time.
        var identify = new EncDotNet.S100.Datasets.Pipelines.Query.IdentifyFeaturesService(
            new SingleCatalog(dataset), new DrawnLiveAt(DateTimeOffset.UtcNow.AddMinutes(5)));

        var result = await identify.InvokeAsync(
            new EncDotNet.S100.Datasets.Pipelines.Query.IdentifyFeaturesRequest(42.01, -70, RadiusMeters: 50),
            TestContext.Current.CancellationToken);

        Assert.True(result.TryGetValue(out var hit));
        Assert.Equal("vessel", Assert.Single(hit!.Features).FeatureId);
    }

    private sealed class DrawnLiveAt(DateTimeOffset drawn) : EncDotNet.S100.Datasets.Pipelines.Query.IMapDrawState
    {
        public DateTimeOffset? Time => null;

        public IReadOnlySet<string>? HiddenFeatures(EncDotNet.S100.Datasets.Pipelines.Catalog.LoadedDataset dataset) => null;

        public DateTimeOffset? TimeOf(EncDotNet.S100.Datasets.Pipelines.Catalog.LoadedDataset dataset) => drawn;
    }

    private sealed class SingleCatalog(EncDotNet.S100.Datasets.Pipelines.Catalog.LoadedDataset dataset)
        : EncDotNet.S100.Datasets.Pipelines.Catalog.IDatasetCatalog
    {
        public IReadOnlyList<EncDotNet.S100.Datasets.Pipelines.Catalog.LoadedDataset> Datasets => [dataset];

        public event EventHandler<EncDotNet.S100.Datasets.Pipelines.Catalog.DatasetCatalogChangedEventArgs>? Changed
        {
            add { }
            remove { }
        }
    }

    [Fact]
    public async Task A_map_pick_finds_a_vessel_where_the_map_drew_it_at_its_time()
    {
        // Reported at 42°N; the map draws it 0.01° (about 1.1 km) north at its time.
        var processor = new DynamicSourceProcessor(new MovingSource(), new StubPortrayal(), Spec);
        using var map = new Map();
        using var s100 = map.AddS100(new S100MapsuiOptions { CrsTransformFactory = new IdentityCrsTransformFactory() });
        Assert.True(await s100.AddDatasetAsync(
            new MapDataset(new MapDatasetId("ais"), "AIS targets", processor.Metadata,
                portrayalTime: PortrayalTime.At(DateTime.UtcNow.AddMinutes(5))),
            processor,
            cancellationToken: TestContext.Current.CancellationToken));

        var atDrawn = await s100.Query.PickAsync(
            new GeographicPickQuery { Latitude = 42.01, Longitude = -70, RadiusMeters = 50 },
            TestContext.Current.CancellationToken);
        var atReport = await s100.Query.PickAsync(
            new GeographicPickQuery { Latitude = 42, Longitude = -70, RadiusMeters = 50 },
            TestContext.Current.CancellationToken);

        Assert.Equal("vessel", Assert.Single(atDrawn).Info.FeatureRef);
        Assert.Empty(atReport);
    }

    [Fact]
    public async Task A_map_pick_inside_a_drawn_hull_finds_the_vessel()
    {
        var source = new TrackerSource();
        // A 300 m ship heading south, its antenna 50 m aft of the bow.
        source.Publish(Point("ship", 47.587, -122.346) with
        {
            Kind = "vessel.ais.cargo",
            Motion = new DynamicMotion { Heading = Angle.FromDegrees(180) },
            VesselGeometry = new DynamicVesselGeometry
            {
                LengthMetres = 300,
                BeamMetres = 40,
                BowOffsetMetres = 50,
                PortOffsetMetres = 20,
            },
        });
        var processor = new DynamicSourceProcessor(source, VesselPortrayal.Ais, Spec);
        using var map = new Map();
        using var s100 = map.AddS100(new S100MapsuiOptions { CrsTransformFactory = new IdentityCrsTransformFactory() });
        Assert.True(await s100.AddDatasetAsync(
            new MapDataset(new MapDatasetId("ais"), "AIS targets", processor.Metadata),
            processor,
            cancellationToken: TestContext.Current.CancellationToken));

        // 200 m north of the antenna, towards the stern: four times the 50 m pick radius.
        var pick = Assert.Single(await s100.Query.PickAsync(
            new GeographicPickQuery { Latitude = 47.587 + 200 / 111_320.0, Longitude = -122.346 },
            TestContext.Current.CancellationToken));

        Assert.Equal("ship", pick.Info.FeatureRef);
        Assert.True(pick.Inside);
    }

    private static DynamicFeature Point(string id, double latitude, double longitude, Dictionary<string, object?>? attributes = null) => new()
    {
        Id = id,
        Kind = "test",
        GeometryType = GeometryType.Point,
        Coordinates = [new GeoPosition(latitude, longitude)],
        Attributes = attributes ?? new Dictionary<string, object?>(),
        LastUpdated = new DateTimeOffset(2026, 11, 13, 12, 0, 0, TimeSpan.Zero),
    };

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class TrackerSource : IDynamicSourceHealth
    {
        public Exception? Error { get; set; }

        public Exception? LastError => Error;

        private readonly DynamicFeatureTracker<DynamicFeature> _tracker = new(f => f);

        public string Id => "test";

        public DynamicSourceMetadata Metadata { get; } = new()
        {
            DisplayName = "Test source",
            Plane = S98DisplayPlane.OtherChartOverlays,
            WithinPlanePriority = 5,
        };

        public IReadOnlyList<DynamicFeature> CurrentFeatures => _tracker.Current;

        public event EventHandler<DynamicFeaturesChanged>? Changed;

        public void Publish(DynamicFeature feature)
        {
            var change = _tracker.Apply(feature);
            Changed?.Invoke(this, change);
        }
    }

    private sealed class DescribedSource : IDynamicFeatureSource, IDynamicFeatureDescriber
    {
        public static readonly IceEggCodeSection Section = new(IceEggCodeBuilder.Build("1", null, null, null)!);

        private readonly TrackerSource _inner = new();

        public string Id => _inner.Id;

        public DynamicSourceMetadata Metadata => _inner.Metadata;

        public IReadOnlyList<DynamicFeature> CurrentFeatures => _inner.CurrentFeatures;

        public event EventHandler<DynamicFeaturesChanged>? Changed
        {
            add => _inner.Changed += value;
            remove => _inner.Changed -= value;
        }

        public void Publish(DynamicFeature feature) => _inner.Publish(feature);

        public DynamicFeatureDescription? Describe(DynamicFeature feature, IFormatProvider? formatProvider = null) =>
            new("Station " + feature.Id, []) { Sections = [Section] };
    }

    // A source whose one feature is named after the time it's drawn at.
    private sealed class TimedSource : ITimeDependentDynamicSource
    {
        public List<(DateTimeOffset Time, string? MapId)> Asked { get; } = [];

        public string Id => "timed";

        public DynamicSourceMetadata Metadata { get; } = new() { DisplayName = "Timed", RendererKey = "timed" };

        public IReadOnlyList<DynamicFeature> CurrentFeatures => [Point("now", 42, -70)];

        public event EventHandler<DynamicFeaturesChanged>? Changed { add { } remove { } }

        public IReadOnlyList<DynamicFeature> FeaturesAt(DateTimeOffset time, string? mapId)
        {
            Asked.Add((time, mapId));
            return [Point(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"at {time:HH:mm}"), 42, -70)];
        }
    }

    // A source whose one vessel is drawn north of where it last reported.
    private sealed class MovingSource : ITimeDependentDynamicSource
    {
        public string Id => "moving";

        public DynamicSourceMetadata Metadata { get; } = new() { DisplayName = "Moving" };

        public IReadOnlyList<DynamicFeature> CurrentFeatures => [Point("vessel", 42, -70)];

        public event EventHandler<DynamicFeaturesChanged>? Changed { add { } remove { } }

        public IReadOnlyList<DynamicFeature> FeaturesAt(DateTimeOffset time, string? mapId) =>
            [Point("vessel", 42.01, -70)];
    }

    private sealed class StubPortrayal : IDynamicFeaturePortrayal
    {
        public ApplicationPalette Palette { get; } = new("test", new Dictionary<string, PaletteColors>
        {
            ["CHBLK"] = PaletteColors.FromHex("#000000", "#000000", "#000000"),
        });

        public Func<string, string?> SymbolProvider { get; } = _ => null;

        public bool CanPortray(DynamicFeature feature) => true;

        public IReadOnlyList<DrawingInstruction> Portray(DynamicFeature feature) =>
            [new InstructionBuilder().Point(feature.Id, "TEST01")];

        public DynamicFeaturePickArea? PickArea { get; init; }

        public DynamicFeaturePickArea? GetPickArea(DynamicFeature feature) => PickArea;
    }
}
