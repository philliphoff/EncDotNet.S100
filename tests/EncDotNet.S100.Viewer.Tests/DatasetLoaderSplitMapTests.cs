using EncDotNet.S100.Collections.Indexing;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Features;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.TestSupport;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// <see cref="DatasetLoaderService"/> over two maps (split map, #1731): a load,
/// the order, the time, a presentation change and a removal reach both maps'
/// sessions; a map added after a load catches up; a removed map's session is
/// released while the processor stays registered.
/// </summary>
[Collection(nameof(ProductRegistryDefaultCollection))]
public sealed class DatasetLoaderSplitMapTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("split-map-loader-").FullName;
    private readonly DatasetProcessorOwner _owner = new();
    private readonly TestTime _time = new();
    private readonly NotificationService _notifications = Notifications.TestNotifications.Create();
    private readonly CollectionLibrary _library;
    private readonly DatasetLoaderService _loader;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The maps MapTimes follows, so each map has its own time (split map step 3).
    private MapViews _views => _time.Views;

    private static readonly DateTime Oct15 = new(2026, 10, 15, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Oct27 = new(2026, 10, 27, 12, 0, 0, DateTimeKind.Utc);

    public DatasetLoaderSplitMapTests()
    {
        var settings = new ViewerSettings { SettingsFilePath = Path.Combine(_dir, "settings.json") };
        var portrayals = new PortrayalCatalogueManager();
        _library = new CollectionLibrary(
            new CollectionIndexer([]),
            new CollectionLibraryOptions(Path.Combine(_dir, "collections.json"), Path.Combine(_dir, "index-cache")));
        _loader = new DatasetLoaderService(
            settings,
            portrayals,
            TestCatalogues.Registry(settings, portrayals),
            new DatasetPipelineFactory(
                portrayals,
                TestLuaEngine.Create(),
                new ProjNetCrsTransformFactory(),
                new FeatureCatalogueManager(),
                new DisplayPlaneAuthorityProvider()),
            new StubRecentFilesService(),
            _library,
            MapPresentationState.Default,
            _time,
            _notifications,
            _owner,
            renderActivityMonitor: null,
            timeProgress: null,
            cellScenes: null);
    }

    public void Dispose()
    {
        _owner.Dispose();
        _library.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private DatasetEntry CapEntry(string name) =>
        new(CapFixtures.CopyFixture(CapFixtures.GaleWarning, Path.Combine(_dir, name + ".xml")), "CAP");

    // Starts the view time (as open-ended predictions would) and pins every
    // map, linked, at that time.
    private void PinAll(DateTime time)
    {
        _time.Range.SetOpenEndedTime(true);
        _time.Times.SetTime(null, time);
    }

    [Fact]
    public async Task Load_order_time_presentation_and_removal_reach_both_maps()
    {
        var first = new MapViewsTests.FakeMapView("map-1");
        var second = new MapViewsTests.FakeMapView("map-2");
        _views.Add(first);
        _views.Add(second);
        _loader.Initialize(_views, options: null);
        var entry = CapEntry("gale");

        await _loader.LoadAsync(entry, Ct);

        Assert.True(entry.IsLoaded);
        Assert.Contains(entry.Id, first.Session.Drawn);
        Assert.Contains(entry.Id, second.Session.Drawn);

        _loader.SetEntryOrder([entry]);
        var time = new DateTime(2026, 9, 14, 0, 0, 0, DateTimeKind.Utc);
        PinAll(time);
        var presentation = MapPresentationState.Default.WithMariner(
            MapPresentationState.Default.Mariner with { SafetyContour = Depth.FromMetres(12) });
        await _loader.SetPresentationAsync(presentation, Ct);

        foreach (var session in new[] { first.Session, second.Session })
        {
            Assert.Contains($"SetOrder({entry.Id.Value})", session.Calls);
            Assert.Equal(time, session.CurrentTime);
            Assert.Contains("RefreshTime", session.Calls);
            Assert.Contains("Refresh", session.Calls);
            Assert.Same(presentation.Mariner, session.Mariner);
        }

        _loader.RemoveEntry(entry);

        Assert.Empty(first.Session.Order);
        Assert.Empty(second.Session.Order);
        // Each map removes the dataset; the loader retires the processor once.
        Assert.Contains($"RemoveDatasets({entry.Id.Value}, preserve=False, processor=False)", first.Session.Calls);
        Assert.Contains($"RemoveDatasets({entry.Id.Value}, preserve=False, processor=False)", second.Session.Calls);
        Assert.False(_owner.TryAcquire(entry.Id, out _));
    }

    [Fact]
    public async Task Opening_a_file_says_so_by_its_name_in_place_of_the_loading_message()
    {
        _views.Add(new MapViewsTests.FakeMapView("map-1"));
        _loader.Initialize(_views, options: null);
        var entry = CapEntry("gale");

        await _loader.LoadAsync(entry, Ct);

        var notification = Assert.Single(_notifications.Active);
        Assert.Equal((NotificationSeverity.Success, "Opened gale.xml"), (notification.Severity, notification.Title));
        Assert.False(notification.HasMessage);
        Assert.True(notification.ShowsWholeMessage);
    }

    [Fact]
    public async Task A_load_checks_the_dataset_and_then_records_the_result()
    {
        _views.Add(new MapViewsTests.FakeMapView("map-1"));
        _loader.Initialize(_views, options: null);
        var entry = CapEntry("gale");
        var states = new List<DatasetValidationState>();
        entry.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DatasetEntry.ValidationState))
                states.Add(entry.ValidationState);
        };

        await _loader.LoadAsync(entry, Ct);

        Assert.Equal(2, states.Count);
        Assert.Equal(DatasetValidationState.Checking, states[0]);
        Assert.Equal(entry.Validation is null ? DatasetValidationState.NoRulePack : DatasetValidationState.Ready, states[1]);
    }

    [Fact]
    public async Task A_dataset_loaded_while_split_is_shown_in_every_map()
    {
        // Split map step 2, Q1: whichever pane is active.
        var first = new MapViewsTests.FakeMapView("map-1");
        var second = new MapViewsTests.FakeMapView("map-2");
        _views.Add(first);
        _views.Add(second);
        _views.Activate(second);
        _loader.Initialize(_views, options: null);
        var entry = CapEntry("gale");

        await _loader.LoadAsync(entry, Ct);

        Assert.True(entry.IsVisibleIn(first.Id));
        Assert.True(entry.IsVisibleIn(second.Id));
    }

    [Fact]
    public async Task A_gridded_S104_surface_loads_hidden_in_every_map()
    {
        // A load policy hides in every map (split map step 2 §2.3), and in a
        // map opened after it too.
        var first = new MapViewsTests.FakeMapView("map-1");
        var second = new MapViewsTests.FakeMapView("map-2");
        _views.Add(first);
        _views.Add(second);
        _loader.Initialize(_views, options: null);
        var path = Path.Combine(_dir, "104XX00_gridded.h5");
        EncDotNet.S100.Testing.Scenarios.Hdf5.S104FixtureBuilder.WriteFile(
            path,
            [new EncDotNet.S100.Testing.Scenarios.Hdf5.S104FixtureBuilder.SpecRow { WaterLevelHeight = 1.5f, WaterLevelTrend = 2 }],
            1,
            1,
            useF64GridAttrs: false,
            useUnsignedCounts: false,
            productSpecification: "INT.IHO.S-104.2.0");
        var entry = new DatasetEntry(path, "S-104");

        await _loader.LoadAsync(entry, Ct);

        Assert.True(entry.IsLoaded);
        Assert.False(entry.IsVisibleIn(first.Id));
        Assert.False(entry.IsVisibleIn(second.Id));
        Assert.False(entry.IsVisibleIn(new MapViewId("map-3")));
        Assert.False(entry.IsVisibleAnywhere);
    }

    [Fact]
    public async Task A_map_added_after_a_load_catches_up_and_a_removed_map_is_released()
    {
        var first = new MapViewsTests.FakeMapView("map-1");
        _views.Add(first);
        _loader.Initialize(_views, options: null);
        var entry = CapEntry("gale");
        await _loader.LoadAsync(entry, Ct);
        var time = new DateTime(2026, 9, 14, 0, 0, 0, DateTimeKind.Utc);
        PinAll(time);

        var second = new MapViewsTests.FakeMapView("map-2");
        _views.Add(second);

        Assert.Contains(entry.Id, second.Session.Drawn);
        Assert.Equal(time, second.Session.CurrentTime);
        Assert.Same(_time.Clock, second.Session.Clock);

        _views.Remove(second);

        Assert.False(second.Session.HasSubscribers);
        Assert.Empty(second.Session.Order);
        Assert.Contains($"RemoveDatasets({entry.Id.Value}, preserve=False, processor=False)", second.Session.Calls);
        // The first map still shows it, and its processor is still registered.
        Assert.Contains(entry.Id, first.Session.Drawn);
        Assert.True(_owner.TryAcquire(entry.Id, out var lease));
        lease.Dispose();
        var calls = second.Session.Calls.Count;
        _time.Times.SetTime(null, time.AddHours(1));
        Assert.Equal(calls, second.Session.Calls.Count);
    }

    [Fact]
    public async Task Hiding_a_dataset_in_one_map_hides_it_in_that_maps_session_only()
    {
        // Split map step 2 §2.2: each session gets the entry's state with its
        // own map's visibility, and a change in one map re-sets that map only.
        var first = new MapViewsTests.FakeMapView("map-1");
        var second = new MapViewsTests.FakeMapView("map-2");
        _views.Add(first);
        _views.Add(second);
        _loader.Initialize(_views, options: null);
        var entry = CapEntry("gale");
        await _loader.LoadAsync(entry, Ct);
        var firstSets = first.Session.SetDatasets.Count;

        entry.SetVisibleIn(second.Id, false);

        Assert.True(first.Session.GetDataset(entry.Id)?.Dataset.IsVisible);
        Assert.False(second.Session.GetDataset(entry.Id)?.Dataset.IsVisible);
        Assert.Equal(firstSets, first.Session.SetDatasets.Count);
        // Still held, so the Layer stack can switch it back on there.
        Assert.Contains(entry.Id, second.Session.Order);

        entry.SetVisible(true);

        Assert.True(first.Session.GetDataset(entry.Id)?.Dataset.IsVisible);
        Assert.True(second.Session.GetDataset(entry.Id)?.Dataset.IsVisible);

        // The display hide (an AML band) still hides it in every map.
        entry.IsHiddenByDisplay = true;

        Assert.False(first.Session.GetDataset(entry.Id)?.Dataset.IsVisible);
        Assert.False(second.Session.GetDataset(entry.Id)?.Dataset.IsVisible);
    }

    [Fact]
    public async Task A_pane_opened_from_a_pane_that_hides_a_dataset_never_shows_it()
    {
        // Step 2 §2.1–§2.2: the new map's visibility is seeded from the active
        // map before the set catches its session up, and the catch-up asks
        // the entry, so the session never gets the dataset visible.
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        using var visibility = new MapDatasetVisibility(_views, datasets);
        var first = new MapViewsTests.FakeMapView("map-1");
        var second = new MapViewsTests.FakeMapView("map-2");
        _views.Add(first);
        _views.Add(second);
        _loader.Initialize(_views, options: null);
        var entry = CapEntry("gale");
        datasets.Entries.Add(entry);
        await _loader.LoadAsync(entry, Ct);
        entry.SetVisibleIn(second.Id, false);
        _views.Activate(second);

        var third = new MapViewsTests.FakeMapView("map-3");
        _views.Add(third);

        Assert.False(entry.IsVisibleIn(third.Id));
        var sets = third.Session.SetDatasets.Where(d => d.Id == entry.Id).ToArray();
        Assert.NotEmpty(sets);
        Assert.All(sets, d => Assert.False(d.IsVisible));
        Assert.True(first.Session.GetDataset(entry.Id)?.Dataset.IsVisible);

        // Showing it in the new pane re-sets that pane alone.
        entry.SetVisibleIn(third.Id, true);

        Assert.True(third.Session.GetDataset(entry.Id)?.Dataset.IsVisible);
        Assert.False(second.Session.GetDataset(entry.Id)?.Dataset.IsVisible);
    }

    [Fact]
    public void The_loader_is_ready_only_while_there_is_a_map()
    {
        var map = new MapViewsTests.FakeMapView("map-1");
        _loader.Initialize(_views, options: null);
        Assert.False(_loader.IsInitialized);

        _views.Add(map);
        Assert.True(_loader.IsInitialized);

        _views.Remove(map);
        Assert.False(_loader.IsInitialized);
    }

    // S-124 parts of navwarn_drawing_parts.gml: part 1 is in force 10–20 Oct,
    // part 2 1–5 Oct, part 3 25–30 Oct.
    private static readonly string WarningsFixture = Path.Combine("TestData", "S124", "navwarn_drawing_parts.gml");
    private static readonly string ChartFixture = Path.Combine("TestData", "S101", "DATASET_FILES", "101AA00DS0003.000");

    private sealed class Drawing : IDisposable
    {
        public Drawing(DatasetLoaderService loader, MapTimes times)
        {
            Service = new NavigationalWarningsService(
                loader,
                datasets: null,
                sources: null,
                seen: new NavigationalWarningSeenStore(null),
                clock: TimeProvider.System,
                ownShip: null,
                activeRoute: null,
                classifications: new NavigationalWarningClassificationStore(null));
            Warnings = new NavigationalWarningDrawingService(
                Service, times, settings: null, loader, time: null, dispatch: action => action(), display: new EcdisDisplayState());
            Dated = new DateDependentDrawingService(loader, times, timeFormat: null, TimeProvider.System, dispatch: null);
        }

        public NavigationalWarningsService Service { get; }

        public NavigationalWarningDrawingService Warnings { get; }

        public DateDependentDrawingService Dated { get; }

        public void Dispose()
        {
            Warnings.Dispose();
            Dated.Dispose();
        }
    }

    private static HashSet<string> PartIds(params int[] parts) =>
        [.. parts.Select(part => $"ZZ.S124.NAVAREAX.120.26.{part}")];

    private static HashSet<string> Hidden(FakeMapDatasetSession session, DatasetEntry entry) =>
        [.. session.GetDataset(entry.Id)?.Dataset.HiddenFeatures ?? new HashSet<string>()];

    [Fact]
    public async Task Two_maps_at_two_times_each_draw_their_own_clock_portrayal_time_and_warnings()
    {
        // Split map step 3 §2.2 (#1798): each session gets its own map's
        // clock, S-101 portrayal time (S-98 §12.8.1) and S-124 parts not in
        // force (S-98 §12.12).
        Assert.SkipUnless(File.Exists(WarningsFixture) && File.Exists(ChartFixture), "Missing the S-124 or S-101 fixture");
        var first = new MapViewsTests.FakeMapView("map-1");
        var second = new MapViewsTests.FakeMapView("map-2");
        _views.Add(first);
        _views.Add(second);
        _loader.Initialize(_views, options: null);
        using var drawing = new Drawing(_loader, _time.Times);
        _time.Range.SetOpenEndedTime(true);
        _time.Times.SetLinked(false);
        _time.Times.SetTime(first.Id, Oct15);
        _time.Times.SetTime(second.Id, Oct27);
        var warnings = new DatasetEntry(WarningsFixture, "S-124");
        var chart = new DatasetEntry(ChartFixture, "S-101");

        await _loader.LoadAsync(warnings, Ct);
        await _loader.LoadAsync(chart, Ct);

        Assert.Equal(Oct15, first.Session.CurrentTime);
        Assert.Equal(Oct27, second.Session.CurrentTime);
        Assert.Equal(PartIds(2, 3), Hidden(first.Session, warnings));
        Assert.Equal(PartIds(1, 2), Hidden(second.Session, warnings));
        Assert.Equal(drawing.Dated.CurrentIn(first.Id), first.Session.GetDataset(chart.Id)?.Dataset.PortrayalTime);
        Assert.Equal(drawing.Dated.CurrentIn(second.Id), second.Session.GetDataset(chart.Id)?.Dataset.PortrayalTime);
        Assert.NotEqual(drawing.Dated.CurrentIn(first.Id), drawing.Dated.CurrentIn(second.Id));
        // The panel and cards ask per map too.
        var part1 = drawing.Service.Find(warnings.DisplayName, "ZZ.S124.NAVAREAX.120.26.1");
        Assert.NotNull(part1);
        Assert.True(drawing.Warnings.IsDrawn(part1, first.Id));
        Assert.False(drawing.Warnings.IsDrawn(part1, second.Id));

        // Moving one map moves only its own state.
        var firstSets = first.Session.SetDatasets.Count;
        _time.Times.SetTime(second.Id, new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc));

        Assert.Equal(Oct15, first.Session.CurrentTime);
        Assert.Equal(PartIds(1, 3), Hidden(second.Session, warnings));
        Assert.Equal(PartIds(2, 3), Hidden(first.Session, warnings));
        Assert.Equal(firstSets, first.Session.SetDatasets.Count);
        Assert.Equal(PartIds(2, 3), [.. warnings.HiddenFeaturesIn(first.Id) ?? new HashSet<string>()]);
    }

    [Fact]
    public async Task An_open_warning_card_keeps_its_part_drawn_only_in_the_map_it_was_picked_in()
    {
        // Split map step 3 §2.8 (#1802): a card belongs to the picked map, so
        // another map at a time the part isn't in force still hides it and
        // ghosts the pick "Not in force at …" (D10).
        Assert.SkipUnless(File.Exists(WarningsFixture), $"Missing fixture {WarningsFixture}");
        var first = new MapViewsTests.FakeMapView("map-1");
        var second = new MapViewsTests.FakeMapView("map-2");
        _views.Add(first);
        _views.Add(second);
        _loader.Initialize(_views, options: null);
        using var drawing = new Drawing(_loader, _time.Times);
        _time.Range.SetOpenEndedTime(true);
        _time.Times.SetLinked(false);
        _time.Times.SetTime(first.Id, Oct15);
        _time.Times.SetTime(second.Id, Oct27);
        var warnings = new DatasetEntry(WarningsFixture, "S-124");
        await _loader.LoadAsync(warnings, Ct);
        var part1 = drawing.Service.Find(warnings.DisplayName, "ZZ.S124.NAVAREAX.120.26.1");
        Assert.NotNull(part1);
        Assert.False(drawing.Warnings.IsDrawn(part1, second.Id));

        // Picked in map 2: drawn there for the card, map 1 unchanged.
        drawing.Warnings.SetOpenWarning(warnings.DisplayName, part1.FeatureRef, second.Id);

        Assert.True(drawing.Warnings.IsDrawn(part1, second.Id));
        Assert.True(drawing.Warnings.IsDrawnForCard(part1, second.Id));
        Assert.Equal(PartIds(2), Hidden(second.Session, warnings));
        Assert.Equal(PartIds(2, 3), Hidden(first.Session, warnings));

        // Picked in map 1, where it's in force: map 2 hides it again.
        drawing.Warnings.SetOpenWarning(warnings.DisplayName, part1.FeatureRef, first.Id);

        Assert.False(drawing.Warnings.IsDrawn(part1, second.Id));
        Assert.Equal(PartIds(1, 2), Hidden(second.Session, warnings));

        // A card opened from no map draws it everywhere, as with one map.
        drawing.Warnings.SetOpenWarning(warnings.DisplayName, part1.FeatureRef, map: null);

        Assert.True(drawing.Warnings.IsDrawn(part1, second.Id));
    }

    [Fact]
    public async Task A_pick_runs_on_the_session_of_the_map_it_was_made_in()
    {
        // Split map step 3 §2.8: an MCP pick with a map that isn't active
        // sees that map's hidden warnings and samples, not the active map's.
        var first = new MapViewsTests.FakeMapView("map-1");
        var second = new MapViewsTests.FakeMapView("map-2");
        _views.Add(first);
        _views.Add(second);
        _loader.Initialize(_views, options: null);
        _views.Activate(first);
        var query = new GeographicPickQuery { Latitude = 47.6, Longitude = -122.4 };

        await _loader.PickAsync(query, second.Id, Ct);

        Assert.Empty(first.Session.Picks);
        Assert.Same(query, Assert.Single(second.Session.Picks));

        // No map, or one that isn't open: the active map's.
        await _loader.PickAsync(query, map: null, Ct);
        await _loader.PickAsync(query, new MapViewId("map-9"), Ct);

        Assert.Equal(2, first.Session.Picks.Count);
        Assert.Single(second.Session.Picks);
    }

    [Fact]
    public async Task A_pane_opened_from_a_pane_at_another_time_draws_only_at_its_own()
    {
        // Split map step 3 §2.1–§2.2: MapTimes seeds the new map from the
        // active one before the loader catches its session up, and the
        // drawing services judge it at that time, so its session never sees
        // the other map's clock or warnings.
        Assert.SkipUnless(File.Exists(WarningsFixture), $"Missing fixture {WarningsFixture}");
        var first = new MapViewsTests.FakeMapView("map-1");
        var second = new MapViewsTests.FakeMapView("map-2");
        _views.Add(first);
        _views.Add(second);
        _loader.Initialize(_views, options: null);
        using var drawing = new Drawing(_loader, _time.Times);
        var warnings = new DatasetEntry(WarningsFixture, "S-124");
        await _loader.LoadAsync(warnings, Ct);
        _time.Range.SetOpenEndedTime(true);
        _time.Times.SetLinked(false);
        _time.Times.SetTime(first.Id, Oct15);
        _time.Times.SetTime(second.Id, Oct27);
        _views.Activate(second);

        var third = new MapViewsTests.FakeMapView("map-3");
        _views.Add(third);

        Assert.Equal(Oct27, third.Session.CurrentTime);
        Assert.All(
            third.Session.Calls.Where(call => call.StartsWith("SetCurrentTime", StringComparison.Ordinal)),
            call => Assert.Equal($"SetCurrentTime({Oct27:O})", call));
        var sets = third.Session.SetDatasets.Where(d => d.Id == warnings.Id).ToArray();
        Assert.NotEmpty(sets);
        Assert.All(sets, d => Assert.Equal(PartIds(1, 2), [.. d.HiddenFeatures ?? new HashSet<string>()]));
        Assert.Equal(Oct15, first.Session.CurrentTime);
        Assert.Equal(PartIds(2, 3), Hidden(first.Session, warnings));
    }

    [Fact]
    public async Task Scrubbing_one_unlinked_pane_leaves_the_other_alone()
    {
        Assert.SkipUnless(File.Exists(WarningsFixture), $"Missing fixture {WarningsFixture}");
        var first = new MapViewsTests.FakeMapView("map-1");
        var second = new MapViewsTests.FakeMapView("map-2");
        _views.Add(first);
        _views.Add(second);
        _loader.Initialize(_views, options: null);
        using var drawing = new Drawing(_loader, _time.Times);
        var warnings = new DatasetEntry(WarningsFixture, "S-124");
        await _loader.LoadAsync(warnings, Ct);
        PinAll(Oct15);
        _time.Times.SetLinked(false);
        var firstCalls = first.Session.Calls.Count;
        var firstSets = first.Session.SetDatasets.Count;

        // Across the 20 Oct end of part 1, so the second map re-renders S-124 too.
        foreach (var day in new[] { 18, 21, 24, 27 })
            _time.Times.SetTime(second.Id, new DateTime(2026, 10, day, 12, 0, 0, DateTimeKind.Utc));

        Assert.Equal(firstCalls, first.Session.Calls.Count);
        Assert.Equal(firstSets, first.Session.SetDatasets.Count);
        Assert.Equal(Oct15, first.Session.CurrentTime);
        Assert.Equal(Oct27, second.Session.CurrentTime);
        Assert.Contains("RefreshTime", second.Session.Calls);
        Assert.Equal(PartIds(1, 2), Hidden(second.Session, warnings));

        // Linked again, a scrub moves both.
        _time.Times.SetLinked(true);
        _time.Times.SetTime(second.Id, Oct27.AddHours(1));

        Assert.Equal(Oct15.AddHours(1), first.Session.CurrentTime);
    }

    [Fact]
    public async Task Two_maps_at_two_times_each_draw_their_own_water_level_adjustment()
    {
        // Split map step 3 §2.5 (#1799, D26): one setting, each map's depths
        // adjusted at its own time, and DEPTHS reports the active map's (D6).
        var first = new MapViewsTests.FakeMapView("map-1");
        var second = new MapViewsTests.FakeMapView("map-2");
        _views.Add(first);
        _views.Add(second);
        _loader.Initialize(_views, options: null);
        var low = ChartWaterLevelAdjustmentServiceTests.T0.AddHours(1);
        var high = ChartWaterLevelAdjustmentServiceTests.T0.AddHours(7);
        _time.Range.SetOpenEndedTime(true);
        _time.Times.SetLinked(false);
        _time.Times.SetTime(first.Id, low);
        _time.Times.SetTime(second.Id, high);

        var setting = new ChartWaterLevelAdjustmentServiceTests.Settings();
        using var adjustment = new EncDotNet.S100.Viewer.Services.Depth.ChartWaterLevelAdjustmentService(
            setting, _time.Times, new ChartWaterLevelAdjustmentServiceTests.Catalog());
        var viewerSettings = new ViewerSettingsService(
            new ViewerSettings { SettingsFilePath = Path.Combine(_dir, "coordinator.json") });
        var ecdis = new EcdisDisplayState();
        var mariner = new ViewerPresentationCoordinatorTests.StubMarinerSettingsProvider();
        var clb = new FakeAmlClbPresence();
        using var coordinator = new ViewerPresentationCoordinator(
            viewerSettings,
            ecdis,
            mariner,
            new MapPresentationStateProjection(viewerSettings, ecdis, mariner, TimeProvider.System, clb),
            _loader,
            adjustment,
            clb);

        setting.Set(EncDotNet.S100.Viewer.Services.Depth.WaterLevelAdjustmentMode.AtViewTime);
        var entry = CapEntry("gale");
        await _loader.LoadAsync(entry, Ct);

        var lowWater = adjustment.Requested(first.Id);
        var highWater = adjustment.Requested(second.Id);
        Assert.Equal(low, Assert.IsType<EncDotNet.S100.Datasets.Pipelines.Navigation.WaterLevelDepthAdjustment>(lowWater).Field.Basis.Start);
        Assert.Equal(high, Assert.IsType<EncDotNet.S100.Datasets.Pipelines.Navigation.WaterLevelDepthAdjustment>(highWater).Field.Basis.Start);
        // Each session re-drew its depths and rendered the load with its own map's water level.
        Assert.Contains(("RefreshDepthAdjusted", lowWater), first.Session.Adjustments);
        Assert.Contains(("RefreshDepthAdjusted", highWater), second.Session.Adjustments);
        Assert.Contains(($"Render({entry.Id.Value})", lowWater), first.Session.Adjustments);
        Assert.Contains(($"Render({entry.Id.Value})", highWater), second.Session.Adjustments);
        Assert.DoesNotContain(first.Session.Adjustments, a => ReferenceEquals(a.Adjustment, highWater));
        Assert.DoesNotContain(second.Session.Adjustments, a => ReferenceEquals(a.Adjustment, lowWater));

        // DEPTHS switches with the active pane.
        Assert.Equal(low, adjustment.Current?.AppliedTime);
        _views.Activate(second);
        Assert.Equal(high, adjustment.Current?.AppliedTime);
        _views.Activate(first);
        Assert.Equal(low, adjustment.Current?.AppliedTime);

        // Moving one map re-draws only its depths.
        first.Session.Adjustments.Clear();
        second.Session.Adjustments.Clear();
        _time.Times.SetTime(second.Id, high.AddHours(1));

        Assert.DoesNotContain(first.Session.Adjustments, a => a.Call == "RefreshDepthAdjusted");
        var later = adjustment.Requested(second.Id);
        Assert.Contains(("RefreshDepthAdjusted", later), second.Session.Adjustments);
        Assert.Equal(high.AddHours(1), adjustment.CurrentIn(second.Id)?.AppliedTime);
        Assert.Equal(low, adjustment.CurrentIn(first.Id)?.AppliedTime);
    }
}
