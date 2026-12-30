using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;
using EncDotNet.S100.Mcp.Tools.Watch;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.McpTools.Groups;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>The shore watch tools (#2051) over SoundCharts' Watch services.</summary>
public sealed class WatchMcpToolsTests : IAsyncDisposable
{
    private readonly WatchRig _rig = new();
    private readonly ViewerShoreWatch _watch;

    public WatchMcpToolsTests() => _watch = Watch(new EmptyCatalog());

    private ViewerShoreWatch Watch(IDatasetCatalog catalog)
    {
        var features = new ChartWatchFeatures(catalog);
        return new ViewerShoreWatch(
            new ViewerShoreWatchServices
            {
                Areas = _rig.Areas,
                Workflow = new WatchAreaWorkflow(_rig.Areas, () => features.Current),
                Features = features,
                Encounters = _rig.Watch,
                Reports = _rig.Reporting,
                Anchors = _rig.AnchorWatch,
                Ais = _rig.Fixture.Session,
                Time = _rig.Fixture.Clock,
            },
            Run);
    }

    public ValueTask DisposeAsync() => _rig.DisposeAsync();

    [Fact]
    public void List_watch_areas_reads_the_operators_areas_and_sectors()
    {
        _rig.PutHarbour("west");
        _rig.PutGate();

        var result = Value(new ListWatchAreasTool(_watch).Invoke(null));

        var area = Assert.Single(result.Areas);
        Assert.Equal(("harbour", "Harbour", true), (area.Id, area.Name, area.HasMySectors));
        Assert.Equal([("west", true), ("east", false)], area.Sectors.Select(s => (s.Id, s.Mine)));
        Assert.Equal("RP 1 Gull Point", Assert.Single(area.ReportingLines).Name);
    }

    [Fact]
    public async Task Add_watch_area_from_a_polygon_puts_a_saved_area_with_its_limits()
    {
        GeoPosition[] ring = [new(47.5, -122.5), new(47.5, -122.4), new(47.6, -122.4)];

        var result = Value(await new AddWatchAreaTool(_watch).InvokeAsync(null, null, null, ring, "Elliott Bay", "harbour", TestContext.Current.CancellationToken));

        var entry = Assert.Single(_rig.Areas.Current.Entries);
        Assert.Equal((result.Area.Id, "Elliott Bay", WatchLimitsPreset.Harbour), (entry.Area.Id, entry.Area.Name, entry.Area.Limits.Preset));
    }

    [Fact]
    public async Task Add_watch_area_reads_the_charts_in_it_and_names_those_it_cannot()
    {
        GeoPosition[] ring = [new(47.5, -122.5), new(47.5, -122.4), new(47.6, -122.4)];
        var catalog = new LazyDatasetCatalog([Chart("US5IN", -122.5), Chart("US5BAD", -122.45), Chart("US5FAR", -100)], unreadable: ["US5BAD"]);

        var result = Value(await new AddWatchAreaTool(Watch(catalog)).InvokeAsync(null, null, null, ring, null, null, TestContext.Current.CancellationToken));

        Assert.Equal(["US5IN"], catalog.Datasets.Select(d => d.Id.Value));
        Assert.Equal(["US5BAD"], result.DatasetsNotRead?.Names);

        static LoadedDataset Chart(string id, double west) => new(
            new DatasetId(id),
            new SpecRef("S-101", new SpecVersion(2, 0, 0)),
            new EncDotNet.S100.Pipelines.BoundingBox(47.5, west, 47.6, west + 0.1),
            null,
            new S101DatasetData(S101AreaSynth.Cell([S101AreaSynth.DataCoverage(S101AreaSynth.Box(47.5, west, 47.6, west + 0.1))])));
    }

    [Fact]
    public async Task Add_watch_area_from_a_feature_no_chart_has_fails()
    {
        var result = await new AddWatchAreaTool(_watch).InvokeAsync("123", null, null, null, null, null, TestContext.Current.CancellationToken);

        Assert.True(result.TryGetError(out var error));
        Assert.Equal("watch_feature_not_found", error.Code);
        Assert.Empty(_rig.Areas.Current.Entries);
    }

    [Fact]
    public async Task An_overdue_report_is_listed_and_answered_into_the_log()
    {
        _rig.PutHarbour("west");
        _rig.PutGate();
        _rig.CrossGate();
        _rig.Run(180);

        var listed = Value(new ListReportsTool(_watch).Invoke("overdue", null));
        var report = Assert.Single(listed.Reports);
        Assert.Equal(("SEA SPRITE", WatchRig.Sprite, true, "West"), (report.Vessel.Name, report.Vessel.Mmsi, report.Mine, report.Place));
        Assert.Equal(1, listed.OverdueInMySectors);

        var answered = Value(await new AnswerReportTool(_watch).InvokeAsync(report.Id, "reported", TestContext.Current.CancellationToken));

        Assert.Equal("reported", answered.Report.State);
        Assert.Contains(_rig.Reporting.Log.Entries, e => e.Kind == TrafficLogEntryKind.ReportAnswered);
        Assert.Equal(0, Value(new ListReportsTool(_watch).Invoke(null, null)).OverdueInMySectors);
    }

    [Fact]
    public void A_close_pair_in_my_sector_is_listed_as_an_encounter()
    {
        _rig.PutHarbour("west");
        _rig.ReportCrossing();
        _rig.Run(8);

        var result = Value(new ListEncountersTool(_watch).Invoke(null, null));

        Assert.True(result.Watching);
        var encounter = Assert.Single(result.Encounters);
        Assert.Equal([WatchRig.Sprite, WatchRig.Star], encounter.Vessels.Select(v => v.Mmsi!.Value).Order());
        Assert.Contains("SEA SPRITE", encounter.Vessels.Select(v => v.Name));
        Assert.True(encounter.Alerting);
        Assert.Equal(1, result.AlertingInMySectors);
    }

    [Fact]
    public void A_dragging_vessel_is_listed_as_anchored()
    {
        _rig.PutHarbour("west");
        _rig.Drag();

        var result = Value(new ListAnchoredTool(_watch).Invoke(null));

        var vessel = Assert.Single(result.Vessels);
        Assert.Equal((WatchRig.Sprite, true, true, "west"), (vessel.Vessel.Mmsi, vessel.Dragging, vessel.Mine, vessel.SectorId));
        Assert.Equal(1, result.AlertingInMySectors);
    }

    [Fact]
    public async Task Tag_vessel_saves_tags_a_new_tag_and_a_note()
    {
        var tool = new TagVesselTool(new ViewerVesselTagging(_rig.Tags, Run));

        var result = Value(await tool.InvokeAsync(WatchRig.Sprite, ["watch", "Late caller"], "Called at 0910", "never", null, TestContext.Current.CancellationToken));

        var entry = _rig.Tags.Entry(WatchRig.Sprite);
        Assert.NotNull(entry);
        Assert.Equal(result.Tags.Select(t => t.Id), entry.Tags);
        Assert.Equal("watch", entry.Tags[0]);
        Assert.Equal(("Late caller", true), (result.Created.Single().Name, result.Created.Single().IsCustom));
        Assert.Equal(("Called at 0910", VesselTagExpiry.Never), (entry.Note, entry.Expiry));

        var cleared = Value(await tool.InvokeAsync(WatchRig.Sprite, null, null, null, true, TestContext.Current.CancellationToken));
        Assert.Empty(cleared.Tags);
        Assert.Null(_rig.Tags.Entry(WatchRig.Sprite));
    }

    [Fact]
    public async Task Watch_group_exposes_compliance_tools_and_viewer_host_updates_rules()
    {
        using var fleets = new FleetState(new ViewerSettings(), _rig.Fixture.Clock);
        var compliance = new ViewerComplianceHost(new EmptyCatalog(), _rig.Fixture.Session, fleets, _rig.Areas, _rig.Fixture.Clock);
        var group = new WatchMcpToolGroup(_watch, new ViewerVesselTagging(_rig.Tags, Run), compliance);

        var tools = group.CreateTools().ToList();
        Assert.Contains(tools, t => t.ProtocolTool.Name == "get_compliance_violations" && McpToolsets.Of(t) == McpToolsets.Watch);
        Assert.Contains(tools, t => t.ProtocolTool.Name == "list_compliance_zones" && McpToolsets.Of(t) == McpToolsets.Watch);
        Assert.Contains(tools, t => t.ProtocolTool.Name == "set_compliance_rules" && McpToolsets.Of(t) == McpToolsets.Watch);

        var ct = TestContext.Current.CancellationToken;
        var zones = Value(await new ListComplianceZonesTool(compliance).InvokeAsync(ct: ct));
        Assert.Empty(zones.Zones);

        var updated = Value(await new SetComplianceRulesTool(compliance).InvokeAsync(
            new SetComplianceRulesRequest { EntryRestricted = true, SpeedLimitMarginKnots = 1.0 }, ct));
        Assert.True(updated.EntryRestricted);
        Assert.Equal(1.0, updated.SpeedLimitMarginKnots, 3);

        var violations = Value(await new GetComplianceViolationsTool(compliance).InvokeAsync(ct: ct));
        Assert.Empty(violations.Violations);
        Assert.True(violations.Rules.EntryRestricted);
    }

    private static Task Run(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    private static T Value<T>(ToolResult<T> result)
    {
        Assert.True(result.TryGetValue(out var value), result.TryGetError(out var error) ? error.Message : "no value");
        return value;
    }

    private sealed class EmptyCatalog : IDatasetCatalog
    {
        public IReadOnlyList<LoadedDataset> Datasets => [];

        public event EventHandler<DatasetCatalogChangedEventArgs>? Changed { add { } remove { } }
    }
}
