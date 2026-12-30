using System.Text.RegularExpressions;
using EncDotNet.S100.Collections;
using EncDotNet.S100.Collections.KnownSources;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using Mapsui.Layers;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests.UiAutomation;

/// <summary>
/// The live half of <see cref="AccessibilityGuardTests"/> (#784): the guard
/// reads XAML, so it cannot see a list row or tree item whose automation peer
/// falls back to its view model's type name. These show views with populated
/// rows and walk them through <see cref="ViewerUiAutomation"/>, as the
/// <c>ui_tree</c> tool and a screen reader see them.
/// </summary>
public sealed partial class LiveAccessibleNameTests
{
    private static readonly DateTime Run = new(2026, 10, 2, 0, 0, 0, DateTimeKind.Utc);

    [AvaloniaFact]
    public async Task Library_rows_and_tree_items_have_real_names()
    {
        using var context = new LibraryTestContext();
        using var library = context.CreateService();
        library.Initialize();
        library.AddCollection("Charts", [new ExchangeSetSource(Guid.NewGuid(), null, context.CreateS57ExchangeSet("Charts"))]);
        await library.WhenIdle();
        using var panel = TestLibrary.Panel(
            library, new RecordingLibraryImporter(), new FakeLibraryLoader(), new FakeLibraryDownloader(), action => action(), coalesce: action => action(), time: TimeProvider.System,
            feedHealth: null,
            notifications: null,
            viewTime: null,
            timeFormat: null,
            sync: null);
        using var host = ViewHost.Show(new LibraryPanelView { DataContext = panel }, width: 420, height: 900);
        Assert.NotEmpty(panel.List.Items);
        host.Click(host.Find<Avalonia.Controls.ListBoxItem>(r => ReferenceEquals(r.DataContext, panel.List.Items[0])));

        await AssertRealNamesAsync(host, minimumRows: panel.List.Items.Count + 2);
    }

    [AvaloniaFact]
    public async Task Dataset_rows_have_real_names()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        datasets.Add("/data/US5OTHER.000", "S-57");
        datasets.SelectDataset(datasets.Add("/data/US5SEAFL.000", "S-57"));
        using var host = ViewHost.Show(new DatasetsView { DataContext = datasets }, width: 420, height: 900);
        host.Click(host.Find<Avalonia.Controls.TabItem>("Datasets.DatasetsTab"));

        await AssertRealNamesAsync(host, minimumRows: 2);
    }

    [AvaloniaFact]
    public async Task Vessel_rows_have_real_names()
    {
        using var fixture = new VesselsPanelFixture();
        fixture.Alerts.Set(VesselsPanelFixture.Alert(1, "ONE"));
        var panel = fixture.Create(
            VesselsPanelFixture.Vessel(1, "ONE", 1, closest: 0.2), VesselsPanelFixture.Vessel(2, null, 2));
        using var host = ViewHost.Show(new VesselListView { DataContext = panel }, width: 320, height: 800);
        host.Click(host.Find<Avalonia.Controls.ListBoxItem>(r => ReferenceEquals(r.DataContext, panel.Vessels[0])));

        await AssertRealNamesAsync(host, minimumRows: 2);

        host.Click(host.Find<Avalonia.Controls.Button>("Vessels.Display"));
        await AssertRealNamesAsync(host, minimumRows: 2);
    }

    [AvaloniaFact]
    public async Task Vessel_tag_editor_and_filter_have_real_names()
    {
        using var fixture = new VesselsPanelFixture();
        fixture.Tags.SetVessel(1, [EncDotNet.S100.Viewer.Services.DynamicSources.Ais.VesselTagSnapshot.Watch], [], "note", VesselTagExpiry.Never);
        var panel = fixture.Create(VesselsPanelFixture.Vessel(1, "ONE", 1), VesselsPanelFixture.Vessel(2, "TWO", 2));
        using var host = ViewHost.Show(new VesselListView { DataContext = panel }, width: 340, height: 900);
        host.Click(host.Find<Avalonia.Controls.ListBoxItem>(r => ReferenceEquals(r.DataContext, panel.Vessels[0])));

        host.Click(host.Find<Avalonia.Controls.Button>("Vessels.EditTags"));
        await AssertRealNamesAsync(host, minimumRows: 2);
        host.Click(host.Find<Avalonia.Controls.Button>("Tags.Editor.Cancel"));

        host.Click(host.Find<Avalonia.Controls.Button>("Tags.Filter"));
        await AssertRealNamesAsync(host, minimumRows: 2);
    }

    [AvaloniaFact]
    public async Task Fleet_controls_and_rows_have_real_names()
    {
        using var fixture = new VesselsPanelFixture();
        using var fleets = new EncDotNet.S100.Viewer.Services.DynamicSources.Ais.FleetState(
            new ViewerSettings { IsReadOnly = true }, fixture.Clock, lastKnownSaveDelayMs: 0);
        fixture.Fleets = fleets;
        var fleet = fleets.CreateFleet("Pacific Tankers", "PAC", EncDotNet.S100.Portrayals.Application.VesselMarkColour.Blue);
        fleets.AddOrUpdateVessel(fleet.Id, new EncDotNet.S100.Tracking.Fleet.VesselProfile
        {
            Key = EncDotNet.S100.Tracking.Fleet.VesselKey.ForMmsi(1),
            BoundMmsi = 1,
            Name = "ONE",
        });
        fleets.AddOrUpdateVessel(fleet.Id, new EncDotNet.S100.Tracking.Fleet.VesselProfile
        {
            Key = EncDotNet.S100.Tracking.Fleet.VesselKey.ForMmsi(2),
            BoundMmsi = 2,
            Name = "SILENT TWO",
        });
        fleets.RecordLastKnown(new EncDotNet.S100.Tracking.Fleet.VesselLastKnownState
        {
            Key = EncDotNet.S100.Tracking.Fleet.VesselKey.ForMmsi(2),
            BoundMmsi = 2,
            Position = new GeoPosition(47.61, -122.34),
            ObservedAt = VesselsPanelFixture.Start.AddHours(-1),
        });
        fleets.ActiveScopeFleetId = fleet.Id;

        var panel = fixture.Create(VesselsPanelFixture.Vessel(1, "ONE", 1));
        using var host = ViewHost.Show(new VesselListView { DataContext = panel }, width: 360, height: 900);
        host.Click(host.Find<Avalonia.Controls.ListBoxItem>(r => ReferenceEquals(r.DataContext, panel.Vessels[0])));

        await AssertRealNamesAsync(host, minimumRows: 2);

        host.Click(host.Find<Avalonia.Controls.Button>("Vessels.Fleet.Scope"));
        await AssertRealNamesAsync(host, minimumRows: 2);
        host.Click(host.Find<Avalonia.Controls.Button>("Vessels.Fleet.New"));
        await AssertRealNamesAsync(host, minimumRows: 2);
        host.Click(host.Find<Avalonia.Controls.Button>("Vessels.Fleet.Editor.Cancel"));

        host.Click(host.Find<Avalonia.Controls.Button>("Vessels.Fleet.AddVessel"));
        await AssertRealNamesAsync(host, minimumRows: 2);
        host.Click(host.Find<Avalonia.Controls.Button>("Vessels.Fleet.AddVessel.Cancel"));

        host.Click(host.Find<Avalonia.Controls.Button>("Vessels.EditFleetProfile"));
        await AssertRealNamesAsync(host, minimumRows: 2);
        host.Click(host.Find<Avalonia.Controls.Button>("Fleet.Profile.Cancel"));
    }

    [AvaloniaFact]
    public async Task Voyage_card_and_route_choices_have_real_names()
    {
        await using var rig = new Voyages.VoyageRig();
        using var fixture = new VesselsPanelFixture { Fleets = rig.Fleets, Voyages = rig.Service };
        var panel = fixture.Create(VesselsPanelFixture.Vessel(Voyages.VoyageRig.AuroraMmsi, "MV AURORA", 1));
        using var host = ViewHost.Show(new VesselListView { DataContext = panel }, width: 360, height: 900);
        host.Click(host.Find<Avalonia.Controls.ListBoxItem>(r => ReferenceEquals(r.DataContext, panel.Vessels[0])));

        host.Click(host.Find<Avalonia.Controls.Button>("Vessels.Voyage.AssignRoute"));
        await AssertRealNamesAsync(host, minimumRows: 1);
        host.Click(host.Find<Avalonia.Controls.Button>("Vessels.Voyage.RouteChoice"));
        await AssertRealNamesAsync(host, minimumRows: 1);
    }

    [AvaloniaFact]
    public async Task Exchange_set_tree_items_have_real_names()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        datasets.Add("/data/ENC_ROOT/US5SEAFL.000", "S-57");
        datasets.RegisterExchangeSetHeader(new EmptyAssetSource(), "/data/ENC_ROOT", "ACME", "2026-10-01", 1, _ => { });
        using var host = ViewHost.Show(new DatasetsView { DataContext = datasets }, width: 420, height: 900);

        await AssertRealNamesAsync(host, minimumRows: 1);
    }

    [AvaloniaFact]
    public async Task Layer_stack_rows_have_real_names()
    {
        var loader = new LayerStackViewModelTests.ControllableLoader();
        loader.SetEntries(
            StackEntry("US5SEAFL.000", S98DisplayPlane.BaseChartUnder, 10),
            StackEntry("102US00_BATHY.h5", S98DisplayPlane.Bathymetry, 20),
            LayerStackLegendTests.FillEntry("gfswave-20261025.grib2", [new SwatchLegendEntry("#F3EEFF", "0–0.5 m"), new SwatchLegendEntry("#E5DFFC", "0.5–1 m")]));
        var stack = new LayerStackViewModel(loader, dynamicSources: null, timeFormat: null, displayCombinations: null, datasets: null, legend: null);
        using var host = ViewHost.Show(new LayerStackView { DataContext = stack }, width: 420, height: 700);

        await AssertRealNamesAsync(host, minimumRows: 0);
    }

    [AvaloniaFact]
    public async Task Route_rows_have_real_names()
    {
        var service = new RoutesService(new EncDotNet.S100.Viewer.Services.ClockViewTime(TimeProvider.System));
        var routes = TestRoutesPanel.Create(service);
        var route = service.Routes.CreateRoute("R1");
        route.AppendWaypoint(new GeoPosition(0, 0));
        route.AppendWaypoint(new GeoPosition(0, 1));
        service.Routes.CreateRoute("R2");
        using var host = ViewHost.Show(new RoutesView { DataContext = routes }, width: 420, height: 800);

        await AssertRealNamesAsync(host, minimumRows: 2);
    }

    [AvaloniaFact]
    public async Task Timeline_lanes_have_real_names()
    {
        var service = new TestTime();
        var timeline = new TimelineViewModel(
            service.WithClock(new FakeTimeProvider(new DateTimeOffset(Run.AddHours(5)))), null, action => action(),
            refresher: null,
            progress: null,
            scope: null,
            library: null);
        var samples = Enumerable.Range(0, 49).Select(h => Run.AddHours(h)).ToArray();
        service.ApplySnapshot(new MapsuiMapTimeSnapshot
        {
            Minimum = samples[0],
            Maximum = samples[^1],
            Current = samples[0],
            Samples = samples,
            CoverageSegments = [new MapsuiMapTimeSegment(samples[0], samples[^1])],
            Datasets =
            [
                new MapsuiMapTimedDataset("104US004SC1BO_20261002T00Z", samples[0], samples[^1]) { ProductSpec = "S-104", Samples = samples },
                new MapsuiMapTimedDataset("111US00_CBOFS_20261002T00Z_US4MD1DD", samples[0], samples[^1]) { ProductSpec = "S-111", Samples = samples },
            ],
        });
        using var host = ViewHost.Show(new TimelineView { DataContext = timeline }, width: 900, height: 400);

        await AssertRealNamesAsync(host, minimumRows: 0);
    }

    [AvaloniaFact]
    public async Task Catalogue_rows_have_real_names()
    {
        using var context = new LibraryTestContext();
        using var library = context.CreateService();
        library.Initialize();
        var wizard = new AddOnlineCatalogueWizardViewModel(
            TestCatalogueDirectory.Create(KnownCatalogueSources.All),
            () => new AddToLibraryDialogViewModel(library, readers: new EncDotNet.S100.Collections.Library.LibraryCatalogueReaders(), timeProvider: TimeProvider.System),
            openKeys: null,
            connectionFactory: null);
        wizard.Start(null);
        using var host = ViewHost.Show(new AddOnlineCatalogueWizardView { DataContext = wizard }, width: 640, height: 760);

        await AssertRealNamesAsync(host, minimumRows: 2);
    }

    [AvaloniaFact]
    public async Task Catalogues_rows_have_real_names()
    {
        var settings = new ViewerSettings { SettingsFilePath = Path.Combine(Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json") };
        var registry = TestCatalogues.Registry(settings);
        registry.Initialize(null, null);
        var catalogues = TestCatalogues.ViewModel(registry, settings);
        using var host = ViewHost.Show(new CataloguesView { DataContext = catalogues }, width: 420, height: 2400);

        await AssertRealNamesAsync(host, minimumRows: 3);
    }

    [AvaloniaFact]
    public async Task Catalogues_details_with_the_edition_group_have_real_names()
    {
        // S-101 is bundled at several editions, so its details show the Edition
        // group (catalogue-versions-ux.md D2), here pinned so Use latest shows.
        var settings = new ViewerSettings { SettingsFilePath = Path.Combine(Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json") };
        settings.CatalogueEditions["S-101"] = "2.0.0";
        var registry = TestCatalogues.Registry(settings);
        registry.Initialize(null, null);
        var catalogues = TestCatalogues.ViewModel(registry, settings);
        catalogues.ShowProduct("S-101");
        using var host = ViewHost.Show(new CataloguesView { DataContext = catalogues }, width: 420, height: 2400);

        Assert.True(host.IsShown("Catalogues.Details.Edition"));
        Assert.True(host.IsShown("Catalogues.Details.UseLatest"));
        await AssertRealNamesAsync(host, minimumRows: 3);
    }

    /// <summary>
    /// Fails on any element whose name is a type name, and on any element a
    /// user acts on (a row, a button, a tree item) that has no name at all:
    /// <see cref="ViewerUiAutomation"/> drops a type-name name, reporting the
    /// visible text or tooltip instead, so a missing name is how a row named
    /// after its view model shows up there.
    /// </summary>
    [AvaloniaFact]
    public async Task Preferred_language_rows_have_real_names()
    {
        var settings = new ViewerSettingsService(new ViewerSettings { SettingsFilePath = Path.Combine(Path.GetTempPath(), $"languages-{Guid.NewGuid():N}.json") });
        settings.PreferredLanguageCodes = ["fra", ViewerSettingsService.SystemLanguage, "eng"];
        var page = new ChartSettingsPageViewModel(settings, new TideStationListViewModel(TideTestLists.Missing()));
        using var host = ViewHost.Show(new Views.Settings.ChartSettingsPage { DataContext = page }, width: 700, height: 2600);

        await AssertRealNamesAsync(host, minimumRows: 3);
    }

    [AvaloniaFact]
    public async Task Ais_input_rows_have_real_names()
    {
        await using var context = new AisInputsTestContext();
        context.SetInputs(AisInputsTestContext.Receiver("Masthead"), AisInputsTestContext.Receiver("Bridge"));
        context.Start();
        using var list = context.CreateList();
        using var host = ViewHost.Show(new AisInputsView { DataContext = list }, width: 340, height: 800);
        host.Click(host.Find<Avalonia.Controls.ListBox>("AisInputs.List").ContainerFromIndex(0)!);

        await AssertRealNamesAsync(host, minimumRows: 2);
    }

    [AvaloniaFact]
    public async Task Permit_datasets_have_real_names()
    {
        using var data = new Keys.ProtectedDataTestSupport();
        await data.InstallAsync(await data.PermitAsync());
        using var tab = data.Tab();
        await tab.Refreshed;
        Assert.Single(tab.PermitRows).Actions.Single(a => a.Id == "View").Command.Execute(null);
        var dialog = Assert.IsType<EncDotNet.S100.Viewer.ViewModels.Keys.PermitDetailsDialogViewModel>(Assert.Single(data.Keys.Dialogs.Shown));
        using var host = ViewHost.Show(new PermitDetailsDialogView { DataContext = dialog });

        await AssertRealNamesAsync(host, minimumRows: 1);
    }

    private static async Task AssertRealNamesAsync(ViewHost host, int minimumRows)
    {
        var automation = new ViewerUiAutomation(() => [host.Window]);
        var tree = await automation.GetTreeAsync(new UiTreeQuery(null, Depth: 64, InteractiveOnly: true, MaxNodes: 5000));
        Assert.False(tree.Truncated);

        var elements = tree.Roots.SelectMany(r => Flatten(r.Element)).ToList();
        var rows = elements.Count(e => e.Role is "listItem" or "treeItem");
        Assert.True(rows >= minimumRows, $"Expected at least {minimumRows} rows, found {rows}.");

        var bad = elements
            .Where(e => e.Name is { } name ? LooksLikeTypeName(name) : HasAction(e))
            .Select(e => $"{e.Role} ({e.ClassName}) id={e.Id ?? "-"} name={e.Name ?? "(none)"} text={e.Text ?? "-"}")
            .ToList();

        Assert.True(bad.Count == 0,
            "These elements have no real accessible name (a row's or item's peer falls back to its view model's type name); "
            + "set AutomationProperties.Name, for rows on the item container style from the row's display name:\n"
            + string.Join('\n', bad));
    }

    /// <summary>
    /// Every element under <paramref name="element"/>, but not the parts of a
    /// scroll bar or slider: their line and track buttons are the theme's,
    /// unnamed in every Avalonia app, and a screen reader moves them through
    /// the control's own range value pattern. The slider itself is checked.
    /// </summary>
    private static IEnumerable<UiElementSnapshot> Flatten(UiElementSnapshot element)
        => element.Role == "scrollBar"
            ? []
            : element.Children is { } children && element.Role != "slider"
                ? children.SelectMany(Flatten).Prepend(element)
                : [element];

    private static bool HasAction(UiElementSnapshot element)
        => element.Patterns.Any(p => p is "invoke" or "toggle" or "selectionItem" or "expandCollapse");

    private static bool LooksLikeTypeName(string name)
        => name.EndsWith("ViewModel", StringComparison.Ordinal)
            || name.Contains("FluentIcons.Avalonia.FluentIcon", StringComparison.Ordinal)
            || NamespacedName().IsMatch(name);

    /// <summary>A dotted identifier such as <c>EncDotNet.S100.Viewer.ViewModels.Foo</c>.</summary>
    [GeneratedRegex(@"^[A-Za-z_]\w*(\.[A-Za-z_][\w`]*){2,}$")]
    private static partial Regex NamespacedName();

    private sealed class EmptyAssetSource : IAssetSource
    {
        public Task<Stream> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
            => Task.FromResult<Stream>(new MemoryStream());

        public void Dispose() { }
    }

    private static LayerStackEntry StackEntry(string id, S98DisplayPlane plane, int priority)
        => new(new MemoryLayer(id), new SubLayerStackItem(new SyntheticStackPayload(id), plane, priority, id));
}
