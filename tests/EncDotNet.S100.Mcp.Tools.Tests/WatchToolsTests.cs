using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;
using EncDotNet.S100.Mcp.Tools.Watch;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Mcp.Tools.Tests;

/// <summary>The shore watch tools (#2051, shore watch design note P8) over the <c>Tracking.Watch</c> types.</summary>
public class WatchToolsTests
{
    [Fact]
    public void List_watch_areas_returns_sectors_lines_limits_and_the_charted_source()
    {
        var result = Value(new ListWatchAreasTool(new FakeShoreWatch()).Invoke(includeGeometry: null));

        Assert.True(result.Watching);
        var area = Assert.Single(result.Areas);
        Assert.Equal(("area-1", "Harbour"), (area.Id, area.Name));
        Assert.Equal(new WatchFeatureDto("chart-1", "7", "VesselTrafficServiceArea"), area.Source);
        Assert.Equal("harbour", area.Limits.Preset);
        Assert.Equal(WatchLimits.Harbour.Thresholds.MaxCpa.TotalMetres, area.Limits.MaxCpaMetres);
        Assert.Null(area.Outlines);
        Assert.True(area.HasMySectors);
        var sector = Assert.Single(area.Sectors);
        Assert.True(sector.Mine);
        var line = Assert.Single(area.ReportingLines);
        Assert.Equal("inbound", line.TrafficFlow);
        Assert.Equal([0.0], line.Directions);
        Assert.Equal(["VHF 12"], line.Channels);
        Assert.Equal([50.05, -1.0], line.Positions[0]);
    }

    [Fact]
    public void List_watch_areas_returns_outlines_when_asked()
    {
        var result = Value(new ListWatchAreasTool(new FakeShoreWatch()).Invoke(includeGeometry: true));

        var outline = Assert.Single(Assert.Single(result.Areas).Outlines!);
        Assert.Equal([50.0, -1.0], outline[0]);
    }

    [Fact]
    public async Task Add_watch_area_from_a_feature_passes_the_feature_and_limits_through()
    {
        var watch = new FakeShoreWatch();
        var tool = new AddWatchAreaTool(watch);

        var result = Value(await tool.InvokeAsync(" 8 ", "chart-1", null, null, null, "Harbor", TestContext.Current.CancellationToken));

        Assert.True(result.Added);
        Assert.Equal("Anchorage A", result.Area.Name);
        Assert.Equal("harbour", result.Area.Limits.Preset);
        Assert.NotNull(result.Area.Outlines);
        Assert.Equal(("chart-1", "8", (string?)null, (WatchLimitsPreset?)WatchLimitsPreset.Harbour), Assert.Single(watch.Watched));
    }

    [Fact]
    public async Task Add_watch_area_from_a_feature_already_watched_is_not_added()
    {
        var result = Value(await new AddWatchAreaTool(new FakeShoreWatch()).InvokeAsync("7", null, null, null, null, null, TestContext.Current.CancellationToken));

        Assert.False(result.Added);
        Assert.Equal("area-1", result.Area.Id);
    }

    [Fact]
    public async Task Add_watch_area_from_an_unknown_feature_fails()
    {
        var error = Error(await new AddWatchAreaTool(new FakeShoreWatch()).InvokeAsync("99", null, null, null, null, null, TestContext.Current.CancellationToken));

        Assert.Equal("watch_feature_not_found", error.Code);
    }

    [Fact]
    public async Task Add_watch_area_from_a_polygon_drops_a_closing_corner()
    {
        GeoPosition[] ring = [new(51, 1), new(51, 1.1), new(51.1, 1.1), new(51, 1)];

        var watch = new FakeShoreWatch();

        var result = Value(await new AddWatchAreaTool(watch).InvokeAsync(null, null, null, ring, "Approach", null, TestContext.Current.CancellationToken));

        Assert.True(result.Added);
        Assert.Equal("Approach", result.Area.Name);
        Assert.Equal("coastal", result.Area.Limits.Preset);
        Assert.Equal(ring[..3], watch.LastRing);
        Assert.NotEmpty(Assert.Single(result.Area.Outlines!));
    }

    [Theory]
    [InlineData("7", true, null, "polygon")]
    [InlineData(null, false, null, "featureId")]
    [InlineData("7", false, "tight", "limits")]
    public async Task Add_watch_area_refuses_bad_arguments(string? featureId, bool polygon, string? limits, string parameter)
    {
        IReadOnlyList<GeoPosition>? ring = polygon ? [new(51, 1), new(51, 1.1), new(51.1, 1.1)] : null;

        var error = Assert.IsType<InvalidArgument>(Error(await new AddWatchAreaTool(new FakeShoreWatch()).InvokeAsync(featureId, null, null, ring, null, limits, TestContext.Current.CancellationToken)));

        Assert.Equal(parameter, error.Parameter);
    }

    [Fact]
    public async Task Add_watch_area_refuses_a_polygon_of_two_corners()
    {
        var error = Assert.IsType<InvalidArgument>(Error(await new AddWatchAreaTool(new FakeShoreWatch())
            .InvokeAsync(null, null, null, [new(51, 1), new(51, 1.1)], null, null, TestContext.Current.CancellationToken)));

        Assert.Equal("polygon", error.Parameter);
    }

    [Fact]
    public void List_encounters_leaves_out_quiet_pairs_and_counts_mine()
    {
        var result = Value(new ListEncountersTool(new FakeShoreWatch()).Invoke(includeQuiet: null, mineOnly: null));

        Assert.True(result.Watching);
        Assert.Equal(1, result.AlertingInMySectors);
        var encounter = Assert.Single(result.Encounters);
        Assert.Equal(["ALPHA", "BRAVO"], encounter.Vessels.Select(v => v.Name));
        Assert.Equal(235000001u, encounter.Vessels[0].Mmsi);
        Assert.Equal(("alerting", "none", true), (encounter.State, encounter.Quiet, encounter.Mine));
        Assert.Equal(("sector-1", "North"), (encounter.SectorId, encounter.SectorName));
        Assert.Equal(150, encounter.CpaMetres);
        Assert.Equal(4, encounter.TcpaMinutes);
        Assert.Equal("harbour", encounter.Limits.Preset);
        var ignored = Assert.Single(result.Ignored);
        Assert.Equal("area-1", ignored.AreaId);
    }

    [Fact]
    public void List_encounters_lists_quiet_pairs_when_asked_and_mineOnly_keeps_the_sector()
    {
        var tool = new ListEncountersTool(new FakeShoreWatch());

        var all = Value(tool.Invoke(includeQuiet: true, mineOnly: null));
        var mine = Value(tool.Invoke(includeQuiet: true, mineOnly: true));

        Assert.Equal(["none", "service_craft"], all.Encounters.Select(e => e.Quiet));
        Assert.False(all.Encounters[1].Mine);
        Assert.Null(all.Encounters[1].Vessels[1].Name);
        Assert.Equal(["none"], mine.Encounters.Select(e => e.Quiet));
    }

    [Theory]
    [InlineData(null, new[] { "report-1", "report-2" })]
    [InlineData("open", new[] { "report-1", "report-2" })]
    [InlineData("overdue", new[] { "report-2" })]
    [InlineData("answered", new string[0])]
    public void List_reports_filters_by_state(string? state, string[] expected)
    {
        var result = Value(new ListReportsTool(new FakeShoreWatch()).Invoke(state, mineOnly: null));

        Assert.Equal(expected, result.Reports.Select(r => r.Id));
        Assert.Equal(1, result.OverdueInMySectors);
    }

    [Fact]
    public void List_reports_returns_the_item_with_its_place_and_vessel_name()
    {
        var report = Value(new ListReportsTool(new FakeShoreWatch()).Invoke(null, null)).Reports[1];

        Assert.Equal(("overdue", true, true), (report.State, report.Open, report.Mine));
        Assert.Equal("BRAVO", report.Vessel.Name);
        Assert.Equal(("line-1", "North"), (report.LineId, report.Place));
        Assert.Equal(FakeShoreWatch.Now.AddMinutes(-4), report.DueBy);
        Assert.Equal("right", report.From);
    }

    [Fact]
    public void List_reports_refuses_an_unknown_state()
    {
        Assert.Equal("state", Assert.IsType<InvalidArgument>(Error(new ListReportsTool(new FakeShoreWatch()).Invoke("late", null))).Parameter);
    }

    [Fact]
    public async Task Answer_report_records_the_answer()
    {
        var watch = new FakeShoreWatch();
        var tool = new AnswerReportTool(watch);

        var result = Value(await tool.InvokeAsync("report-2", "not_required", TestContext.Current.CancellationToken));

        Assert.Equal(("not_required", false), (result.Report.State, result.Report.Open));
        Assert.Equal(FakeShoreWatch.Now, result.Report.AnsweredAt);
        Assert.Equal(0, Value(new ListReportsTool(watch).Invoke(null, null)).OverdueInMySectors);
    }

    [Fact]
    public async Task Answer_report_fails_for_an_unknown_item_or_answer()
    {
        var tool = new AnswerReportTool(new FakeShoreWatch());

        Assert.Equal("report_not_found", Error(await tool.InvokeAsync("report-9", "reported", TestContext.Current.CancellationToken)).Code);
        Assert.Equal("answer", Assert.IsType<InvalidArgument>(Error(await tool.InvokeAsync("report-1", "maybe", TestContext.Current.CancellationToken))).Parameter);
    }

    [Fact]
    public void List_anchored_returns_the_swing_circle_and_dragging()
    {
        var result = Value(new ListAnchoredTool(new FakeShoreWatch()).Invoke(mineOnly: null));

        Assert.Equal(1, result.AlertingInMySectors);
        var vessel = Assert.Single(result.Vessels);
        Assert.Equal("BRAVO", vessel.Vessel.Name);
        Assert.True(vessel.Mine);
        Assert.Equal(80, vessel.SwingRadiusMetres);
        Assert.Equal(31, vessel.OutsideByMetres!.Value, 6);
        Assert.True(vessel.Dragging);
        Assert.False(vessel.InAnchorage);
    }

    [Fact]
    public async Task Tag_vessel_resolves_ids_and_names_and_makes_new_tags()
    {
        var tagging = new FakeVesselTagging();
        var tool = new TagVesselTool(tagging);

        var result = Value(await tool.InvokeAsync(235000001, ["dg", "pilot required", "Suspicious"], " Called in late ", "never", null, TestContext.Current.CancellationToken));

        Assert.Equal(["dg", "pilot", "custom:3"], result.Tags.Select(t => t.Id));
        Assert.Equal("Called in late", result.Note);
        Assert.Equal("never", result.Expiry);
        Assert.Equal("Suspicious", Assert.Single(result.Created).Name);
        Assert.Equal(4, result.Available.Count);
    }

    [Fact]
    public async Task Tag_vessel_keeps_what_is_omitted_and_clear_forgets()
    {
        var tool = new TagVesselTool(new FakeVesselTagging());
        var ct = TestContext.Current.CancellationToken;
        await tool.InvokeAsync(235000001, ["watch"], "note", "twelve_hours", null, ct);

        var kept = Value(await tool.InvokeAsync(235000001, null, null, null, null, ct));
        var cleared = Value(await tool.InvokeAsync(235000001, null, null, null, true, ct));

        Assert.Equal(["watch"], kept.Tags.Select(t => t.Id));
        Assert.Equal(("note", "twelve_hours"), (kept.Note, kept.Expiry));
        Assert.Empty(cleared.Tags);
        Assert.Null(cleared.Note);
        Assert.Null(cleared.Expiry);
    }

    [Theory]
    [InlineData(0L, null, "mmsi")]
    [InlineData(1_000_000_000L, null, "mmsi")]
    [InlineData(235000001L, "forever", "expiry")]
    public async Task Tag_vessel_refuses_bad_arguments(long mmsi, string? expiry, string parameter)
    {
        var error = Assert.IsType<InvalidArgument>(Error(await new TagVesselTool(new FakeVesselTagging())
            .InvokeAsync(mmsi, ["dg"], null, expiry, null, TestContext.Current.CancellationToken)));

        Assert.Equal(parameter, error.Parameter);
    }

    private static T Value<T>(ToolResult<T> result)
    {
        Assert.True(result.TryGetValue(out var value), result.TryGetError(out var error) ? error.Message : "no value");
        return value;
    }

    private static ToolError Error<T>(ToolResult<T> result)
    {
        Assert.True(result.TryGetError(out var error));
        return error;
    }
}
