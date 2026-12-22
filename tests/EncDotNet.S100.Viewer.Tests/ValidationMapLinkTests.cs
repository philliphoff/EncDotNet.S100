using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Validation;
using EncDotNet.S100.Viewer.McpTools;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.LazyLoading;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Validation;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Projections;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Validation findings slice 3 (validation-findings-ux.md): selecting a
/// finding from its map marker (D20), Zoom to stopping at the cell's
/// compilation scale (D21) and the <c>get_validation_groups</c> MCP tool (D22).
/// </summary>
public sealed class ValidationMapLinkTests
{
    private sealed class FakeMap : IMapLayerCollection, IMapViewportController
    {
        public List<ILayer> Overlays { get; } = [];
        public List<MRect> Zooms { get; } = [];
        public (MPoint Centre, double Resolution)? Set { get; private set; }

        /// <summary>The resolution the map lands at after <see cref="ZoomToExtent"/>.</summary>
        public double ResolutionAfterZoom { get; set; } = 1;

        public void SetBasemapLayer(ILayer? layer) { }
        public void AddToolLayer(ILayer layer) { }
        public void RemoveToolLayer(ILayer layer) { }
        public void AddOverlayLayer(ILayer layer) => Overlays.Add(layer);
        public void RemoveOverlayLayer(ILayer layer) => Overlays.Remove(layer);
        public void AddRouteLayer(ILayer layer) { }
        public void RemoveRouteLayer(ILayer layer) { }
        public void ZoomToExtent(MRect extent) => Zooms.Add(extent);
        public void SetViewportToExtent(MRect mercatorExtent) { }
        public void SetViewportToCenterAndResolution(MPoint mercatorCenter, double resolution) => Set = (mercatorCenter, resolution);
        public void SetRotation(double degrees) { }
        public void CenterOn(double latitudeWgs84, double longitudeWgs84, long durationMs = 300) { }
        public GeoPosition? TryGetViewportCenterWgs84() => null;
        public double? TryGetViewportResolution() => Set?.Resolution ?? ResolutionAfterZoom;
    }

    private static ValidationFinding Finding(
        string rule,
        ValidationSeverity severity,
        string message,
        string? featureType = null,
        GeoPosition? point = null,
        BoundingBox? box = null,
        string? feature = null) => new()
        {
            RuleId = rule,
            Severity = severity,
            Message = message,
            FeatureType = featureType,
            RelatedFeatureId = feature,
            Point = point,
            BoundingBox = box,
        };

    private static readonly ValidationFinding Land1 = Finding("S58-507", ValidationSeverity.Error, "LNDRGN 1", "LNDRGN", new GeoPosition(40, -70), feature: "F1");
    private static readonly ValidationFinding Land2 = Finding("S58-507", ValidationSeverity.Error, "LNDRGN 2", "LNDRGN", new GeoPosition(40.5, -70.5), feature: "F2");
    private static readonly ValidationFinding Edge = Finding("S58-1806", ValidationSeverity.Warning, "CTNARE shares an edge", point: new GeoPosition(40, -70));
    private static readonly ValidationFinding Area = Finding("S58-571", ValidationSeverity.Warning, "Vertices too close",
        box: new BoundingBox(southLatitude: 41, westLongitude: -72, northLatitude: 42, eastLongitude: -71));
    private static readonly ValidationFinding NoPlace = Finding("S58-26b", ValidationSeverity.Error, "SCAMIN isn't an integer", "DAMCON");

    private static ValidationReport Report() =>
        new([Land1, Land2, Edge, Area, NoPlace], RulesEvaluated: 10, RulesWithFindings: 4)
        {
            Rules =
            [
                new ValidationRuleInfo("S58-507", "Mandatory attributes are present",
                    new ValidationCheckReference("S-58", "8.0.0", "507", "S-57 Appendix B.1")),
            ],
        };

    private static (DatasetsViewModel Datasets, DatasetEntry Entry, ValidationViewModel Tab) Setup()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var entry = datasets.Add("/data/US5WA31M.000", "S-57");
        entry.IsLoaded = true;
        entry.SetValidationReport(Report());
        var tab = new ValidationViewModel(datasets);
        datasets.SelectDataset(entry);
        return (datasets, entry, tab);
    }

    private static MapTap TapAt(GeoPosition position, double resolution = 10, double tapSize = 4)
    {
        var (x, y) = SphericalMercator.FromLonLat(position.Longitude, position.Latitude);
        return new MapTap(position, 0, 0, x, y, resolution, tapSize);
    }

    // ── D20: select a finding from its marker ────────────────────────

    [Fact]
    public void Select_finding_opens_its_group_and_selects_its_row()
    {
        var (_, _, tab) = Setup();
        var group = tab.Rows.OfType<ValidationGroupRowViewModel>().Single(g => g.RuleId == "S58-507");
        Assert.False(group.IsExpanded);

        Assert.True(tab.SelectFinding(Land2));

        Assert.True(group.IsExpanded);
        var row = Assert.IsType<ValidationFindingRowViewModel>(tab.SelectedRow);
        Assert.Same(Land2, row.Finding.Finding);
        Assert.Same(Land2, tab.SelectedFinding);
        Assert.Contains(row, tab.Rows);
    }

    [Fact]
    public void Select_finding_selects_a_group_of_one_and_clears_filters_that_hide_it()
    {
        var (_, _, tab) = Setup();
        tab.SearchText = "rule:S58-507";
        Assert.DoesNotContain(tab.Rows.OfType<ValidationGroupRowViewModel>(), g => g.RuleId == "S58-571");

        Assert.True(tab.SelectFinding(Area));

        Assert.Equal(string.Empty, tab.SearchText);
        Assert.False(tab.IsFiltered);
        var group = Assert.IsType<ValidationGroupRowViewModel>(tab.SelectedRow);
        Assert.Equal("S58-571", group.RuleId);
        Assert.Same(Area, tab.SelectedFinding);
    }

    [Fact]
    public void Select_finding_is_false_for_another_datasets_finding()
    {
        var (_, _, tab) = Setup();
        Assert.False(tab.SelectFinding(Finding("S58-1", ValidationSeverity.Error, "elsewhere")));
        Assert.Null(tab.SelectedRow);
    }

    [Fact]
    public void Findings_at_a_tap_are_markers_nearest_first_then_boxes_by_size_and_severity_breaks_ties()
    {
        // Land1 and Edge share a point: the error comes before the warning.
        var at = ValidationOverlayService.FindingsAt([Edge, Land1, Land2, Area, NoPlace], TapAt(new GeoPosition(40, -70)), selected: null);
        Assert.Equal([Land1, Edge], at);

        // Inside the box, far from every marker.
        var inBox = ValidationOverlayService.FindingsAt([Edge, Land1, Area], TapAt(new GeoPosition(41.5, -71.5)), selected: null);
        Assert.Equal([Area], inBox);

        Assert.Empty(ValidationOverlayService.FindingsAt([Edge, Land1, Area], TapAt(new GeoPosition(30, -60)), selected: null));
    }

    [Fact]
    public void A_tap_hits_a_marker_within_its_drawn_radius_plus_the_tap_size()
    {
        // Mapsui draws the ellipse 32 px across at scale 1; the default marker is
        // 0.7 of that plus a 2 px halo: 13.2 px, and the tap adds 4.
        const double resolution = 10;
        var (x, y) = SphericalMercator.FromLonLat(-70, 40);
        MapTap Off(double pixels) => new(new GeoPosition(40, -70), 0, 0, x + pixels * resolution, y, resolution, 4);

        Assert.Equal([Land1], ValidationOverlayService.FindingsAt([Land1], Off(17), selected: null));
        Assert.Empty(ValidationOverlayService.FindingsAt([Land1], Off(18), selected: null));
        // The selected marker is drawn larger (1.1): 19.6 + 4.
        Assert.Equal([Land1], ValidationOverlayService.FindingsAt([Land1], Off(23), selected: Land1));
    }

    [Fact]
    public void A_marker_click_opens_the_tab_selects_the_finding_and_a_repeat_steps_to_the_next_under_it()
    {
        var (datasets, _, tab) = Setup();
        var opened = 0;
        datasets.AttachValidation(() => { opened++; tab.IsTabShown = true; }, () => true);
        var map = new FakeMap();
        using var overlay = new ValidationOverlayService(map, datasets, tab);

        Assert.True(overlay.HandleTap(TapAt(new GeoPosition(40, -70))));
        Assert.Equal(1, opened);
        Assert.Same(Land1, tab.SelectedFinding);

        Assert.True(overlay.HandleTap(TapAt(new GeoPosition(40, -70))));
        Assert.Same(Edge, tab.SelectedFinding);

        Assert.Empty(map.Zooms);
        Assert.False(overlay.HandleTap(TapAt(new GeoPosition(30, -60))));
        Assert.Same(Edge, tab.SelectedFinding);
    }

    [Fact]
    public void A_marker_click_in_a_narrow_window_still_selects_the_finding()
    {
        var (datasets, _, tab) = Setup();
        var opened = 0;
        datasets.AttachValidation(() => opened++, () => false);
        using var overlay = new ValidationOverlayService(new FakeMap(), datasets, tab);

        Assert.True(overlay.HandleTap(TapAt(new GeoPosition(40.5, -70.5))));

        Assert.Equal(0, opened);
        Assert.Same(Land2, tab.SelectedFinding);
    }

    // ── D21: Zoom to stops at the compilation scale ──────────────────

    [Fact]
    public void Zoom_to_goes_through_the_finding_zoom_with_the_followed_dataset()
    {
        var (datasets, entry, tab) = Setup();
        List<(MRect, DatasetEntry)> zooms = [];
        datasets.FindingZoomDispatcher = (extent, e) => zooms.Add((extent, e));
        tab.SelectFinding(Land1);

        tab.ZoomSelectedCommand.Execute(null);

        var (_, zoomed) = Assert.Single(zooms);
        Assert.Same(entry, zoomed);
    }

    [Fact]
    public void Scale_limited_zoom_backs_out_to_the_compilation_scale_around_the_extent()
    {
        var (x, y) = SphericalMercator.FromLonLat(-122.5, 48.37);
        var extent = new MRect(x - 250, y - 250, x + 250, y + 250);
        var map = new FakeMap { ResolutionAfterZoom = 0.5 };

        ScaleLimitedZoom.Zoom(map, extent, compilationScale: 25_000);

        Assert.Single(map.Zooms);
        var (centre, resolution) = Assert.IsType<(MPoint, double)>(map.Set);
        Assert.Equal(x, centre.X, 6);
        Assert.Equal(y, centre.Y, 6);
        Assert.Equal(25_000, LazyCellGate.ScaleDenominator(resolution, 48.37), 3);
    }

    [Fact]
    public void Scale_limited_zoom_leaves_a_coarser_view_and_an_unknown_scale_alone()
    {
        var extent = new MRect(0, 0, 100_000, 100_000);
        var coarse = new FakeMap { ResolutionAfterZoom = 500 };
        ScaleLimitedZoom.Zoom(coarse, extent, compilationScale: 25_000);
        Assert.Null(coarse.Set);

        var unknown = new FakeMap { ResolutionAfterZoom = 0.5 };
        ScaleLimitedZoom.Zoom(unknown, extent, compilationScale: null);
        Assert.Null(unknown.Set);
        Assert.Single(unknown.Zooms);
    }

    // ── D22: get_validation_groups ────────────────────────────────────

    private static Task Immediate(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    private static GetValidationGroupsTool Tool(DatasetsViewModel datasets) =>
        new(new ViewerDatasetStateController(datasets, new MapSplitControllerAccessor(), Immediate));

    [Fact]
    public async Task Get_validation_groups_returns_the_tabs_groups_for_the_selected_dataset()
    {
        var (datasets, _, _) = Setup();

        var result = await Tool(datasets).InvokeAsync(new GetValidationGroupsRequest(null, null, null, false, null), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetValue(out var groups));
        Assert.Equal("US5WA31M.000", groups!.DatasetId);
        Assert.Equal("ready", groups.State);
        Assert.Equal(5, groups.Total);
        Assert.Equal(5, groups.Shown);
        Assert.Equal(4, groups.TotalGroups);
        Assert.Equal(["S58-507", "S58-26b", "S58-1806", "S58-571"], groups.Groups.Select(g => g.RuleId));
        var land = groups.Groups[0];
        Assert.Equal("error", land.Severity);
        Assert.Equal("LNDRGN", land.FeatureType);
        Assert.Equal("Mandatory attributes are present", land.Title);
        Assert.Equal("S-58 Ed 8.0.0 check 507, S-57 Appendix B.1", land.Check);
        Assert.Equal(2, land.Count);
        Assert.Equal(2, land.Located);
        Assert.Null(land.Findings);
    }

    [Fact]
    public async Task Get_validation_groups_filters_like_the_tab_and_lists_findings_up_to_the_limit()
    {
        var (datasets, _, _) = Setup();

        var result = await Tool(datasets).InvokeAsync(
            new GetValidationGroupsRequest("US5WA31M.000", "-rule:S58-26b", ["Error"], true, 1),
            TestContext.Current.CancellationToken);

        Assert.True(result.TryGetValue(out var groups));
        Assert.Equal(2, groups!.Shown);
        var land = Assert.Single(groups.Groups);
        var finding = Assert.Single(land.Findings!);
        Assert.Equal("LNDRGN 1", finding.Message);
        Assert.Equal("F1", finding.FeatureId);
        Assert.Equal(40, finding.Latitude);
        Assert.Equal(-70, finding.Longitude);
    }

    [Fact]
    public async Task Get_validation_groups_rejects_bad_arguments_and_unknown_datasets()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var tool = Tool(datasets);
        var ct = TestContext.Current.CancellationToken;

        Assert.True((await tool.InvokeAsync(new GetValidationGroupsRequest(null, null, null, false, null), ct)).TryGetError(out var none));
        Assert.Equal("invalid_argument", none!.Code);
        Assert.True((await tool.InvokeAsync(new GetValidationGroupsRequest("NOPE", null, null, false, null), ct)).TryGetError(out var missing));
        Assert.Equal("dataset_not_found", missing!.Code);
        Assert.True((await tool.InvokeAsync(new GetValidationGroupsRequest(null, null, ["severe"], false, null), ct)).TryGetError(out var severity));
        Assert.Equal("invalid_argument", severity!.Code);
        Assert.True((await tool.InvokeAsync(new GetValidationGroupsRequest(null, null, null, true, 0), ct)).TryGetError(out var limit));
        Assert.Equal("invalid_argument", limit!.Code);
    }
}
