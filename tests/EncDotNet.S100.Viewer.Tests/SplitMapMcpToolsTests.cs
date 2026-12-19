using System.Text.Json.Nodes;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.S124;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Tides;
using static EncDotNet.S100.Viewer.Tests.SplitMapMcpTestKit;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The split-map MCP tools (#1735, dual-map design D28), called through a
/// running MCP server: the new tools (list_maps, set_split_map,
/// set_active_map, set_map_link, set_map_name), the map tools' map argument,
/// shownIn on picks, and per-map settle, idle and render stats.
/// </summary>
public sealed class SplitMapMcpToolsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<SplitMapMcpFixture> StartAsync(bool split = true, IDatasetCatalog? catalog = null, ViewTideStation? station = null)
    {
        var f = new SplitMapMcpFixture(catalog, station);
        if (split)
            f.Split.OpenSplit();
        await f.StartAsync(Ct);
        return f;
    }

    private static Dictionary<string, object?> Args(params (string Name, object? Value)[] args) =>
        args.ToDictionary(a => a.Name, a => a.Value);

    private static string[] Ids(JsonNode list) =>
        [.. list["maps"]!.AsArray().Select(m => m!["id"]!.GetValue<string>())];

    [Fact]
    public async Task List_maps_reports_each_map_with_its_label_active_and_viewport()
    {
        await using var f = await StartAsync();
        f.Map("map-1").Notifier.Publish(Viewport(47.6, -122.4));

        var list = Json(await f.CallAsync("list_maps", null, Ct));

        Assert.True(list["split"]!.GetValue<bool>());
        Assert.False(list["linked"]!.GetValue<bool>());
        Assert.Equal("map-2", list["active"]!.GetValue<string>());
        Assert.Equal(["map-1", "map-2"], Ids(list));
        var first = list["maps"]![0]!;
        Assert.Equal("Map 1", first["label"]!.GetValue<string>());
        Assert.False(first["active"]!.GetValue<bool>());
        Assert.False(first["folded"]!.GetValue<bool>());
        Assert.Equal(47.6, first["viewport"]!["centerLatitude"]!.GetValue<double>(), 6);
        Assert.Equal(-122.4, first["viewport"]!["centerLongitude"]!.GetValue<double>(), 6);
        Assert.Null(list["maps"]![1]!["viewport"]);
    }

    [Fact]
    public async Task Set_split_map_opens_a_second_active_map_and_closes_back_to_it()
    {
        await using var f = await StartAsync(split: false);

        var opened = Json(await f.CallAsync("set_split_map", Args(("open", true)), Ct));
        Assert.True(opened["split"]!.GetValue<bool>());
        Assert.Equal(["map-1", "map-2"], Ids(opened));
        Assert.Equal("map-2", opened["active"]!.GetValue<string>());

        // Opening a split map changes nothing.
        Assert.Equal(["map-1", "map-2"], Ids(Json(await f.CallAsync("set_split_map", Args(("open", true)), Ct))));

        var closed = Json(await f.CallAsync("set_split_map", Args(("open", false)), Ct));
        Assert.False(closed["split"]!.GetValue<bool>());
        Assert.Equal(["map-2"], Ids(closed));
        Assert.Equal("map-2", closed["active"]!.GetValue<string>());
    }

    [Fact]
    public async Task Set_active_map_activates_a_map_and_refuses_an_unknown_one()
    {
        await using var f = await StartAsync();

        var list = Json(await f.CallAsync("set_active_map", Args(("map", "map-1")), Ct));
        Assert.Equal("map-1", list["active"]!.GetValue<string>());
        Assert.Same(f.Map("map-1"), f.Views.Active);

        Assert.Equal("map_not_found", ErrorCode(await f.CallAsync("set_active_map", Args(("map", "map-9")), Ct)));
        Assert.Same(f.Map("map-1"), f.Views.Active);
    }

    [Fact]
    public async Task Set_map_link_links_a_split_and_refuses_one_map()
    {
        await using var f = await StartAsync(split: false);
        Assert.Equal("invalid_argument", ErrorCode(await f.CallAsync("set_map_link", Args(("linked", true)), Ct)));

        await f.CallAsync("set_split_map", Args(("open", true)), Ct);
        var linked = Json(await f.CallAsync("set_map_link", Args(("linked", true)), Ct));
        Assert.True(linked["linked"]!.GetValue<bool>());
        Assert.All(linked["maps"]!.AsArray(), m => Assert.True(m!["linked"]!.GetValue<bool>()));
        Assert.True(f.Split.IsLinked);

        var unlinked = Json(await f.CallAsync("set_map_link", Args(("linked", false)), Ct));
        Assert.False(unlinked["linked"]!.GetValue<bool>());
        Assert.False(f.Split.IsLinked);
    }

    [Fact]
    public async Task Set_map_name_names_a_pane_and_a_blank_name_clears_it()
    {
        await using var f = await StartAsync();

        var named = Json(await f.CallAsync("set_map_name", Args(("map", "map-1"), ("name", "  Low water ")), Ct));
        Assert.Equal("Low water", named["maps"]![0]!["name"]!.GetValue<string>());
        Assert.Equal("Map 1", named["maps"]![0]!["label"]!.GetValue<string>());
        var pane = f.Split.Panes.Single(p => p.Id.Value == "map-1");
        Assert.Equal("Low water", pane.Title);

        var cleared = Json(await f.CallAsync("set_map_name", Args(("map", "map-1"), ("name", "")), Ct));
        Assert.Null(cleared["maps"]![0]!["name"]);
        Assert.Equal("Map 1", pane.Title);

        Assert.Equal("map_not_found", ErrorCode(await f.CallAsync("set_map_name", Args(("map", "map-7"), ("name", "x")), Ct)));
        Assert.Equal("invalid_argument", ErrorCode(await f.CallAsync("set_map_name", Args(("map", "map-1"), ("name", new string('x', 41))), Ct)));
    }

    [Fact]
    public async Task Set_viewport_moves_the_named_map_without_changing_the_active_map()
    {
        await using var f = await StartAsync();

        Json(await f.CallAsync("set_viewport", Args(("centerLatitude", 47.6), ("centerLongitude", -122.4), ("zoom", 12.0), ("map", "map-1")), Ct));

        Assert.Contains("SetViewportToCenterAndResolution", f.Map("map-1").Host.Calls);
        Assert.Empty(f.Map("map-2").Host.Calls);
        Assert.Same(f.Map("map-2"), f.Views.Active);

        // No map: the active map.
        Json(await f.CallAsync("set_viewport", Args(("centerLatitude", 47.6), ("centerLongitude", -122.4), ("zoom", 12.0)), Ct));
        Assert.Contains("SetViewportToCenterAndResolution", f.Map("map-2").Host.Calls);

        Assert.Equal("map_not_found", ErrorCode(await f.CallAsync(
            "set_viewport", Args(("centerLatitude", 1.0), ("centerLongitude", 1.0), ("zoom", 3.0), ("map", "map-3")), Ct)));
    }

    [Fact]
    public async Task Fling_flings_the_named_map()
    {
        await using var f = await StartAsync();

        var fling = Json(await f.CallAsync("fling", Args(("velocityX", 1500.0), ("velocityY", 0.0), ("map", "map-1")), Ct));

        Assert.True(fling["started"]!.GetValue<bool>());
        Assert.Contains("Fling(1500,0)", f.Map("map-1").Host.Calls);
        Assert.Empty(f.Map("map-2").Host.Calls);
        Assert.Same(f.Map("map-2"), f.Views.Active);
    }

    [Fact]
    public async Task Set_viewport_reports_the_map_it_moved()
    {
        await using var f = await StartAsync();

        var named = Json(await f.CallAsync("set_viewport", Args(("centerLatitude", 47.6), ("centerLongitude", -122.4), ("zoom", 12.0), ("map", "map-1")), Ct));
        Assert.Equal("map-1", named["map"]!.GetValue<string>());
        Assert.Empty(named["linkedMaps"]!.AsArray());

        // No map: the active map.
        var active = Json(await f.CallAsync("set_viewport", Args(("centerLatitude", 47.6), ("centerLongitude", -122.4), ("zoom", 12.0)), Ct));
        Assert.Equal("map-2", active["map"]!.GetValue<string>());
        Assert.Empty(active["linkedMaps"]!.AsArray());
    }

    [Fact]
    public async Task Set_viewport_reports_the_maps_that_moved_with_it_through_the_link()
    {
        await using var f = await StartAsync();
        Json(await f.CallAsync("set_map_link", Args(("linked", true)), Ct));

        var named = Json(await f.CallAsync("set_viewport", Args(("south", 47.0), ("west", -123.0), ("north", 48.0), ("east", -122.0), ("map", "map-1")), Ct));
        Assert.Equal("map-1", named["map"]!.GetValue<string>());
        Assert.Equal(["map-2"], named["linkedMaps"]!.AsArray().Select(m => m!.GetValue<string>()));

        var active = Json(await f.CallAsync("set_viewport", Args(("centerLatitude", 47.6), ("centerLongitude", -122.4), ("zoom", 12.0)), Ct));
        Assert.Equal("map-2", active["map"]!.GetValue<string>());
        Assert.Equal(["map-1"], active["linkedMaps"]!.AsArray().Select(m => m!.GetValue<string>()));
    }

    [Fact]
    public async Task Fling_reports_the_map_it_flung_and_the_maps_linked_to_it()
    {
        await using var f = await StartAsync();

        var named = Json(await f.CallAsync("fling", Args(("velocityX", 1500.0), ("velocityY", 0.0), ("map", "map-1")), Ct));
        Assert.Equal("map-1", named["map"]!.GetValue<string>());
        Assert.Empty(named["linkedMaps"]!.AsArray());

        Json(await f.CallAsync("set_map_link", Args(("linked", true)), Ct));
        var active = Json(await f.CallAsync("fling", Args(("velocityX", 0.0), ("velocityY", 1500.0)), Ct));
        Assert.Equal("map-2", active["map"]!.GetValue<string>());
        Assert.Equal(["map-1"], active["linkedMaps"]!.AsArray().Select(m => m!.GetValue<string>()));
    }

    [Fact]
    public async Task Render_to_image_renders_the_named_map()
    {
        await using var f = await StartAsync();

        var result = await f.CallAsync("render_to_image", Args(("width", 200), ("height", 100), ("map", "map-1")), Ct);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(["Render(200x100)"], f.Map("map-1").Host.Calls);
        Assert.Empty(f.Map("map-2").Host.Calls);
        Assert.Equal("map_not_found", ErrorCode(await f.CallAsync("render_to_image", Args(("map", "map-5")), Ct)));
    }

    [Fact]
    public async Task Identify_features_takes_a_map_and_refuses_an_unknown_one()
    {
        await using var f = await StartAsync(catalog: WarningCatalog());

        var found = Json(await f.CallAsync("identify_features", Args(("latitude", 0.0), ("longitude", 0.0), ("map", "map-1")), Ct));
        Assert.Equal("W1", found["features"]![0]!["featureId"]!.GetValue<string>());

        Assert.Equal("map_not_found", ErrorCode(await f.CallAsync(
            "identify_features", Args(("latitude", 0.0), ("longitude", 0.0), ("map", "map-4")), Ct)));
    }

    [Fact]
    public async Task Pick_features_reports_shownIn_for_each_map()
    {
        await using var f = await StartAsync(catalog: WarningCatalog());
        // Map 1 draws the warning's dataset with the point in view; Map 2
        // draws it but looks elsewhere.
        DrawWarnings(f.Map("map-1"));
        DrawWarnings(f.Map("map-2"));
        f.Map("map-1").Notifier.Publish(Viewport(0, 0));
        f.Map("map-2").Notifier.Publish(Viewport(50, 10));

        var pick = Json(await f.CallAsync("pick_features", Args(("latitude", 0.0), ("longitude", 0.0)), Ct));

        Assert.Equal("W1", pick["features"]![0]!["featureId"]!.GetValue<string>());
        var shownIn = pick["shownIn"]!.AsArray();
        Assert.Equal(["map-1", "map-2"], shownIn.Select(s => s!["map"]!.GetValue<string>()));
        Assert.True(shownIn[0]!["shown"]!.GetValue<bool>());
        Assert.Null(shownIn[0]!["reason"]);
        Assert.False(shownIn[1]!["shown"]!.GetValue<bool>());
        Assert.Equal("out_of_view", shownIn[1]!["reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task Pick_features_in_a_named_map_uses_its_pixels_and_says_where_the_dataset_is_hidden()
    {
        await using var f = await StartAsync(catalog: WarningCatalog());
        DrawWarnings(f.Map("map-1"));
        f.Map("map-1").Notifier.Publish(Viewport(0, 0));
        f.Map("map-2").Notifier.Publish(Viewport(0, 0));
        f.Map("map-1").Host.ScreenPoint = new GeoPosition(0, 0);
        f.Map("map-2").Host.ScreenPoint = new GeoPosition(30, 30);

        var pick = Json(await f.CallAsync("pick_features", Args(("x", 400.0), ("y", 300.0), ("map", "map-1")), Ct));

        Assert.Equal(0.0, pick["latitude"]!.GetValue<double>());
        Assert.Equal("W1", pick["features"]![0]!["featureId"]!.GetValue<string>());
        var shownIn = pick["shownIn"]!.AsArray();
        Assert.True(shownIn[0]!["shown"]!.GetValue<bool>());
        Assert.Equal("dataset_hidden", shownIn[1]!["reason"]!.GetValue<string>());
        Assert.Same(f.Map("map-2"), f.Views.Active);
    }

    [Fact]
    public async Task Pick_features_with_select_in_a_map_that_isnt_active_shows_the_pick_at_that_map()
    {
        // #1763: Object Information reports at the map picked in, which the
        // call doesn't activate.
        await using var f = await StartAsync(catalog: WarningCatalog());
        DrawWarnings(f.Map("map-1"));
        f.Map("map-1").Notifier.Publish(Viewport(0, 0));
        f.Map("map-1").Host.ScreenPoint = new GeoPosition(0, 0);

        var pick = Json(await f.CallAsync("pick_features", Args(("x", 400.0), ("y", 300.0), ("map", "map-1"), ("select", true)), Ct));

        Assert.True(pick["selected"]!.GetValue<bool>());
        var presented = Assert.Single(f.Presenter.Presented);
        Assert.Equal(new MapViewId("map-1"), presented.Map);
        Assert.Equal("W1", presented.Features[0].FeatureRef);
        Assert.Same(f.Map("map-2"), f.Views.Active);
    }

    [Fact]
    public async Task Await_settled_waits_for_the_named_map_only()
    {
        await using var f = await StartAsync();
        f.Map("map-1").Settle = TestMap.SettledNow;

        var one = Json(await f.CallAsync("await_settled", Args(("map", "map-1"), ("confirmMs", 0), ("timeoutMs", 2000)), Ct));
        Assert.True(one["settled"]!.GetValue<bool>());
        Assert.Equal(1, f.Map("map-1").Redraws);

        // Map 2 (the active map) never paints, so it times out.
        var two = Json(await f.CallAsync("await_settled", Args(("map", "map-2"), ("confirmMs", 0), ("timeoutMs", 100)), Ct));
        Assert.False(two["settled"]!.GetValue<bool>());
        Assert.True(two["timedOut"]!.GetValue<bool>());

        Assert.Equal("map_not_found", ErrorCode(await f.CallAsync("await_settled", Args(("map", "map-8")), Ct)));
    }

    [Fact]
    public async Task Await_render_idle_waits_on_the_named_map_or_every_map()
    {
        await using var f = await StartAsync();

        var one = Json(await f.CallAsync("await_render_idle", Args(("map", "map-1"), ("quietPeriodMs", 0)), Ct));
        Assert.Equal("map-1", one["map"]!.GetValue<string>());
        Assert.Equal(1, f.Map("map-1").Activity.Waits);
        Assert.Equal(0, f.Map("map-2").Activity.Waits);
        Assert.Equal(0, f.WindowActivity.Waits);

        var all = Json(await f.CallAsync("await_render_idle", Args(("quietPeriodMs", 0)), Ct));
        Assert.Null(all["map"]);
        Assert.Equal(1, f.WindowActivity.Waits);
    }

    [Fact]
    public async Task Get_render_stats_reports_the_named_map()
    {
        await using var f = await StartAsync();
        f.Map("map-2").Activity.LatestStats = new RenderStatsSnapshot(12.5, null, 7, [], 3, DateTimeOffset.UnixEpoch);

        var two = Json(await f.CallAsync("get_render_stats", Args(("map", "map-2")), Ct));
        Assert.True(two["hasData"]!.GetValue<bool>());
        Assert.Equal("map-2", two["map"]!.GetValue<string>());
        Assert.Equal(12.5, two["frameDurationMs"]!.GetValue<double>());

        var all = Json(await f.CallAsync("get_render_stats", null, Ct));
        Assert.False(all["hasData"]!.GetValue<bool>());
        Assert.Null(all["map"]);
    }

    [Fact]
    public async Task Set_dataset_state_with_a_map_hides_the_dataset_in_that_map_only()
    {
        await using var f = await StartAsync();
        var entry = f.Datasets.Add("/tmp/warnings", "S-124");

        var state = Json(await f.CallAsync(
            "set_dataset_state", Args(("datasetId", entry.DisplayName), ("visible", false), ("map", "map-2")), Ct));

        Assert.False(entry.IsVisibleIn(new MapViewId("map-2")));
        Assert.True(entry.IsVisibleIn(new MapViewId("map-1")));
        Assert.False(state["visible"]!.GetValue<bool>());
        Assert.True(state["previousVisible"]!.GetValue<bool>());
        Assert.True(state["changed"]!.GetValue<bool>());
        Assert.Equal(["map-1"], state["shownIn"]!.AsArray().Select(m => m!.GetValue<string>()));
    }

    [Fact]
    public async Task Set_dataset_state_without_a_map_applies_to_every_map()
    {
        // Split map step 2, Q6.
        await using var f = await StartAsync();
        var entry = f.Datasets.Add("/tmp/warnings", "S-124");
        entry.SetVisibleIn(new MapViewId("map-2"), false);

        var shown = Json(await f.CallAsync(
            "set_dataset_state", Args(("datasetId", entry.DisplayName), ("visible", true)), Ct));
        Assert.Equal(["map-1", "map-2"], shown["shownIn"]!.AsArray().Select(m => m!.GetValue<string>()));

        var hidden = Json(await f.CallAsync(
            "set_dataset_state", Args(("datasetId", entry.DisplayName), ("visible", false)), Ct));
        Assert.False(hidden["visible"]!.GetValue<bool>());
        Assert.Empty(hidden["shownIn"]!.AsArray());
        Assert.False(entry.IsVisibleAnywhere);
    }

    [Theory]
    [InlineData("opacity", 0.5)]
    [InlineData("order", "up")]
    public async Task Set_dataset_state_refuses_a_global_property_with_a_map(string property, object value)
    {
        await using var f = await StartAsync();
        var entry = f.Datasets.Add("/tmp/warnings", "S-124");

        var result = await f.CallAsync(
            "set_dataset_state", Args(("datasetId", entry.DisplayName), (property, value), ("map", "map-2")), Ct);

        Assert.Equal("invalid_argument", ErrorCode(result));
        Assert.Equal(1.0, entry.Opacity);
        Assert.True(entry.IsVisibleIn(new MapViewId("map-2")));
    }

    [Fact]
    public async Task Set_dataset_state_refuses_an_unknown_map()
    {
        await using var f = await StartAsync();
        var entry = f.Datasets.Add("/tmp/warnings", "S-124");

        var result = await f.CallAsync(
            "set_dataset_state", Args(("datasetId", entry.DisplayName), ("visible", false), ("map", "map-9")), Ct);

        Assert.Equal("map_not_found", ErrorCode(result));
        Assert.True(entry.IsVisibleAnywhere);
    }

    [Fact]
    public async Task List_maps_reports_what_each_map_draws()
    {
        await using var f = await StartAsync();
        var a = f.Datasets.Add("/tmp/a.000", "S-57");
        var b = f.Datasets.Add("/tmp/b.000", "S-57");
        a.SetVisibleIn(new MapViewId("map-2"), false);

        var list = Json(await f.CallAsync("list_maps", null, Ct));

        var one = list["maps"]![0]!["datasets"]!;
        Assert.Equal(2, one["shown"]!.GetValue<int>());
        Assert.Equal(2, one["total"]!.GetValue<int>());
        Assert.Empty(one["hidden"]!.AsArray());
        var two = list["maps"]![1]!["datasets"]!;
        Assert.Equal(1, two["shown"]!.GetValue<int>());
        Assert.Equal(2, two["total"]!.GetValue<int>());
        Assert.Equal([a.DisplayName], two["hidden"]!.AsArray().Select(h => h!.GetValue<string>()));
        Assert.NotEqual(a.DisplayName, b.DisplayName);
    }

    [Fact]
    public async Task List_datasets_reports_the_maps_that_draw_each_dataset()
    {
        await using var f = await StartAsync(catalog: WarningCatalog());
        var entry = f.Datasets.Add("/tmp/warnings", "S-124");
        Assert.Equal("warnings", entry.DisplayName);
        entry.SetVisibleIn(new MapViewId("map-1"), false);

        var list = Json(await f.CallAsync("list_datasets", null, Ct));

        var dataset = Assert.Single(list["datasets"]!.AsArray())!;
        Assert.Equal(["map-2"], dataset["shownIn"]!.AsArray().Select(m => m!.GetValue<string>()));
    }

    [Fact]
    public async Task Pick_features_reports_dataset_hidden_for_a_map_that_hides_the_dataset()
    {
        await using var f = await StartAsync(catalog: WarningCatalog());
        // Both maps hold the dataset, but Map 2 holds it hidden (step 2 §2.2).
        DrawWarnings(f.Map("map-1"));
        DrawWarnings(f.Map("map-2"), visible: false);
        f.Map("map-1").Notifier.Publish(Viewport(0, 0));
        f.Map("map-2").Notifier.Publish(Viewport(0, 0));

        var pick = Json(await f.CallAsync("pick_features", Args(("latitude", 0.0), ("longitude", 0.0)), Ct));

        var shownIn = pick["shownIn"]!.AsArray();
        Assert.True(shownIn[0]!["shown"]!.GetValue<bool>());
        Assert.False(shownIn[1]!["shown"]!.GetValue<bool>());
        Assert.Equal("dataset_hidden", shownIn[1]!["reason"]!.GetValue<string>());
    }

    // ── per-pane time (split map step 3 §2.10, #1804) ─────────────────

    private static readonly DateTime Run = SplitMapMcpFixture.Run;

    /// <summary>A split (Map 2 active) with 48 hourly samples loaded and both maps pinned at <see cref="Run"/>, linked.</summary>
    private static async Task<SplitMapMcpFixture> TimedAsync(ViewTideStation? station = null)
    {
        var f = await StartAsync(station: station);
        f.LoadHourlySamples();
        // Now (05:00) is in the data, so the maps start Live: pin them at the first sample.
        f.Times.SetTime(null, Run);
        return f;
    }

    private static DateTime? TimeOf(JsonNode list, string map) =>
        list["maps"]!.AsArray().Single(m => (m!["id"] ?? m["map"])!.GetValue<string>() == map)!["time"]?.GetValue<DateTime>().ToUniversalTime();

    private static JsonNode MapOf(JsonNode list, string map) =>
        list["maps"]!.AsArray().Single(m => (m!["id"] ?? m["map"])!.GetValue<string>() == map)!;

    private async Task<JsonNode> ListMaps(SplitMapMcpFixture f) => Json(await f.CallAsync("list_maps", null, Ct));

    [Fact]
    public async Task Set_view_time_without_a_map_moves_the_active_map_and_the_link_moves_the_other()
    {
        await using var f = await TimedAsync();
        Json(await f.CallAsync("set_time_link", Args(("linked", true), ("offsets", new Dictionary<string, string> { ["map-1"] = "-PT2H" })), Ct));

        var state = Json(await f.CallAsync("set_view_time", Args(("time", "2026-11-28T06:00:00Z")), Ct));

        Assert.Equal(Run.AddHours(6), state["viewTime"]!.GetValue<DateTime>().ToUniversalTime());
        var maps = await ListMaps(f);
        Assert.Equal(Run.AddHours(6), TimeOf(maps, "map-2"));
        Assert.Equal(Run.AddHours(4), TimeOf(maps, "map-1"));
        Assert.Equal("map-2", maps["active"]!.GetValue<string>());
    }

    [Fact]
    public async Task Set_view_time_with_a_map_moves_that_map_alone_while_unlinked()
    {
        await using var f = await TimedAsync();
        Json(await f.CallAsync("set_time_link", Args(("linked", false)), Ct));

        var state = Json(await f.CallAsync("set_view_time", Args(("time", "2026-11-28T10:00:00Z"), ("map", "map-1")), Ct));

        // The rest of the state is still the active map's.
        Assert.Equal(Run, state["viewTime"]!.GetValue<DateTime>().ToUniversalTime());
        Assert.Equal(Run.AddHours(10), TimeOf(state, "map-1"));
        Assert.Equal("PT10H", MapOf(state, "map-1")["offset"]!.GetValue<string>());
        var maps = await ListMaps(f);
        Assert.Equal(Run.AddHours(10), TimeOf(maps, "map-1"));
        Assert.Equal(Run, TimeOf(maps, "map-2"));
        Assert.Equal("map-2", maps["active"]!.GetValue<string>());
        Assert.False(MapOf(maps, "map-1")["timeLinked"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Set_view_time_with_a_map_moves_the_others_while_linked_and_offsets_from_that_map()
    {
        await using var f = await TimedAsync();
        Json(await f.CallAsync("set_view_time", Args(("time", "2026-11-28T03:00:00Z"), ("map", "map-1")), Ct));

        // An offset is from the named map's own time.
        Json(await f.CallAsync("set_view_time", Args(("time", "+2h"), ("map", "map-1")), Ct));

        var maps = await ListMaps(f);
        Assert.Equal(Run.AddHours(5), TimeOf(maps, "map-1"));
        Assert.Equal(Run.AddHours(5), TimeOf(maps, "map-2"));
        Assert.True(MapOf(maps, "map-1")["timeLinked"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Set_view_time_live_takes_a_map_and_list_maps_reports_live_and_its_offset()
    {
        await using var f = await TimedAsync();
        Json(await f.CallAsync("set_time_link", Args(("linked", false)), Ct));

        Json(await f.CallAsync("set_view_time", Args(("live", true), ("map", "map-1")), Ct));

        var maps = await ListMaps(f);
        var one = MapOf(maps, "map-1");
        Assert.True(one["live"]!.GetValue<bool>());
        Assert.Equal("PT0S", one["liveOffset"]!.GetValue<string>());
        Assert.Equal(Run.AddHours(5), TimeOf(maps, "map-1"));
        var two = MapOf(maps, "map-2");
        Assert.False(two["live"]!.GetValue<bool>());
        Assert.Null(two["liveOffset"]);
        Assert.Equal(Run, TimeOf(maps, "map-2"));
    }

    [Fact]
    public async Task Set_view_time_live_while_linked_keeps_each_maps_offset_from_now()
    {
        await using var f = await TimedAsync();
        Json(await f.CallAsync("set_time_link", Args(("linked", true), ("offsets", new Dictionary<string, string> { ["map-1"] = "PT6H" })), Ct));

        var state = Json(await f.CallAsync("set_view_time", Args(("live", true)), Ct));

        Assert.Equal("live", state["mode"]!.GetValue<string>());
        Assert.True(state["timeLinked"]!.GetValue<bool>());
        var one = MapOf(state, "map-1");
        Assert.True(one["live"]!.GetValue<bool>());
        Assert.Equal("PT6H", one["liveOffset"]!.GetValue<string>());
        Assert.Equal(Run.AddHours(11), TimeOf(state, "map-1"));
    }

    [Theory]
    [InlineData("next_low_water", 12)]
    [InlineData("next_high_water", 6)]
    public async Task Set_view_time_tide_jumps_the_map_alone_and_recaptures_its_offset(string tide, int hours)
    {
        // Lows at 00:00 and 12:00, highs at 06:00 and 18:00.
        await using var f = await TimedAsync(new ViewTideStation("Seattle", "9447130", new SineTide()));

        var state = Json(await f.CallAsync("set_view_time", Args(("tide", tide), ("map", "map-1")), Ct));

        Assert.Equal(Run.AddHours(hours), TimeOf(state, "map-1"));
        Assert.Equal(Run, TimeOf(state, "map-2"));
        Assert.True(state["timeLinked"]!.GetValue<bool>());
        Assert.Equal($"PT{hours}H", MapOf(state, "map-1")["offset"]!.GetValue<string>());

        // The link keeps the new offset.
        Json(await f.CallAsync("step_time", Args(("direction", "next"), ("unit", "1h")), Ct));
        var maps = await ListMaps(f);
        Assert.Equal(Run.AddHours(hours + 1), TimeOf(maps, "map-1"));
        Assert.Equal(Run.AddHours(1), TimeOf(maps, "map-2"));
    }

    [Fact]
    public async Task Set_view_time_tide_without_a_station_is_not_applied_and_bad_arguments_are_refused()
    {
        await using var f = await TimedAsync();

        Assert.Equal("view_time_not_applied", ErrorCode(await f.CallAsync("set_view_time", Args(("tide", "next_low_water")), Ct)));
        Assert.Equal("invalid_argument", ErrorCode(await f.CallAsync("set_view_time", Args(("tide", "spring")), Ct)));
        Assert.Equal("invalid_argument", ErrorCode(await f.CallAsync("set_view_time", Args(("time", "+1h"), ("live", true)), Ct)));
        Assert.Equal("invalid_argument", ErrorCode(await f.CallAsync("set_view_time", Args(("map", "map-1")), Ct)));
        Assert.Equal("map_not_found", ErrorCode(await f.CallAsync("set_view_time", Args(("time", "+1h"), ("map", "map-9")), Ct)));
        Assert.Equal("map_not_found", ErrorCode(await f.CallAsync("set_view_time", Args(("time", "2026-11-28T01:00:00Z"), ("map", "map-9")), Ct)));
    }

    [Fact]
    public async Task Step_time_without_a_map_steps_the_active_map_and_the_link_moves_the_other()
    {
        await using var f = await TimedAsync();
        Json(await f.CallAsync("set_time_link", Args(("linked", true), ("offsets", new Dictionary<string, string> { ["map-1"] = "PT3H" })), Ct));

        Json(await f.CallAsync("step_time", Args(("direction", "next"), ("unit", "1h"), ("count", 2)), Ct));

        var maps = await ListMaps(f);
        Assert.Equal(Run.AddHours(2), TimeOf(maps, "map-2"));
        Assert.Equal(Run.AddHours(5), TimeOf(maps, "map-1"));
    }

    [Fact]
    public async Task Step_time_with_a_map_steps_that_map_alone_while_unlinked()
    {
        await using var f = await TimedAsync();
        Json(await f.CallAsync("set_time_link", Args(("linked", false)), Ct));

        Json(await f.CallAsync("step_time", Args(("direction", "next"), ("unit", "6h"), ("map", "map-1")), Ct));

        var maps = await ListMaps(f);
        Assert.Equal(Run.AddHours(6), TimeOf(maps, "map-1"));
        Assert.Equal(Run, TimeOf(maps, "map-2"));
        Assert.Equal("map-2", maps["active"]!.GetValue<string>());
    }

    [Fact]
    public async Task Step_time_with_a_map_moves_the_others_by_the_same_amount_while_linked()
    {
        await using var f = await TimedAsync();
        Json(await f.CallAsync("set_time_link", Args(("linked", true), ("offsets", new Dictionary<string, string> { ["map-1"] = "PT1H" })), Ct));

        Json(await f.CallAsync("step_time", Args(("direction", "next"), ("unit", "6h"), ("map", "map-1")), Ct));

        // Map 1 lands on a whole 6 h (06:00); Map 2 moves by the same 5 h.
        var maps = await ListMaps(f);
        Assert.Equal(Run.AddHours(6), TimeOf(maps, "map-1"));
        Assert.Equal(Run.AddHours(5), TimeOf(maps, "map-2"));
        Assert.Equal("map_not_found", ErrorCode(await f.CallAsync("step_time", Args(("direction", "next"), ("map", "map-7")), Ct)));
    }

    [Fact]
    public async Task Set_time_link_unlinks_sets_offsets_and_refuses_bad_ones()
    {
        await using var f = await TimedAsync();

        var unlinked = Json(await f.CallAsync("set_time_link", Args(("linked", false)), Ct));
        Assert.False(unlinked["timeLinked"]!.GetValue<bool>());
        Assert.False(MapOf(await ListMaps(f), "map-2")["timeLinked"]!.GetValue<bool>());

        var linked = Json(await f.CallAsync("set_time_link", Args(("linked", true), ("offsets", new Dictionary<string, string> { ["map-1"] = "PT6H12M" })), Ct));
        Assert.True(linked["timeLinked"]!.GetValue<bool>());
        Assert.Equal("PT6H12M", MapOf(linked, "map-1")["offset"]!.GetValue<string>());
        Assert.Equal("PT0S", MapOf(linked, "map-2")["offset"]!.GetValue<string>());
        Assert.True(MapOf(linked, "map-2")["active"]!.GetValue<bool>());
        Assert.Equal(Run.AddHours(6).AddMinutes(12), TimeOf(linked, "map-1"));

        Assert.Equal("invalid_argument", ErrorCode(await f.CallAsync(
            "set_time_link", Args(("linked", true), ("offsets", new Dictionary<string, string> { ["map-1"] = "6 hours" })), Ct)));
        Assert.Equal("invalid_argument", ErrorCode(await f.CallAsync(
            "set_time_link", Args(("linked", true), ("offsets", new Dictionary<string, string> { ["map-2"] = "PT1H" })), Ct)));
        Assert.Equal("map_not_found", ErrorCode(await f.CallAsync(
            "set_time_link", Args(("linked", true), ("offsets", new Dictionary<string, string> { ["map-5"] = "PT1H" })), Ct)));
        // A refused call changes nothing.
        Assert.Equal(Run.AddHours(6).AddMinutes(12), TimeOf(await ListMaps(f), "map-1"));
    }

    [Fact]
    public async Task List_maps_reports_no_time_before_time_aware_data_loads()
    {
        await using var f = await StartAsync();

        var maps = await ListMaps(f);

        Assert.Null(TimeOf(maps, "map-1"));
        Assert.False(MapOf(maps, "map-1")["live"]!.GetValue<bool>());
        Assert.True(MapOf(maps, "map-1")["timeLinked"]!.GetValue<bool>());
        Assert.Equal("view_time_not_applied", ErrorCode(await f.CallAsync("set_view_time", Args(("time", "now"), ("map", "map-1")), Ct)));
    }

    [Fact]
    public async Task Each_maps_draw_state_follows_its_own_time()
    {
        await using var f = await TimedAsync();
        f.Times.SetLinked(false);
        f.Times.SetTime(new MapViewId("map-1"), Run.AddHours(7));
        var drawStates = new ViewerMapDrawStates(f.Times, f.DrawCatalog);

        Assert.Equal(new DateTimeOffset(Run.AddHours(7)), drawStates.Get("map-1")!.Time);
        Assert.Equal(new DateTimeOffset(Run), drawStates.Get("map-2")!.Time);
        Assert.Equal(new DateTimeOffset(Run), drawStates.Current!.Time);
        Assert.Null(drawStates.Get("map-3"));
    }

    [Fact]
    public async Task Pick_features_reports_not_at_time_for_a_map_that_doesnt_draw_the_part_at_its_time()
    {
        await using var f = await StartAsync(catalog: WarningCatalog());
        // Map 2's time is outside the warning part's period, so its session hides W1.
        DrawWarnings(f.Map("map-1"));
        DrawWarnings(f.Map("map-2"), hidden: ["W1"]);
        f.Map("map-1").Notifier.Publish(Viewport(0, 0));
        f.Map("map-2").Notifier.Publish(Viewport(0, 0));

        var pick = Json(await f.CallAsync("pick_features", Args(("latitude", 0.0), ("longitude", 0.0), ("map", "map-1")), Ct));

        Assert.Equal("W1", pick["features"]![0]!["featureId"]!.GetValue<string>());
        var shownIn = pick["shownIn"]!.AsArray();
        Assert.True(shownIn[0]!["shown"]!.GetValue<bool>());
        Assert.False(shownIn[1]!["shown"]!.GetValue<bool>());
        Assert.Equal("not_at_time", shownIn[1]!["reason"]!.GetValue<string>());
    }

    private static void DrawWarnings(TestMap map, bool visible = true, string[]? hidden = null) =>
        map.Session.SetDataset(
            new MapDataset(
                new MapDatasetId("warnings"),
                "warnings",
                new DatasetMetadata { Spec = WarningSpec },
                isVisible: visible,
                hiddenFeatures: hidden is null ? null : new HashSet<string>(hidden, StringComparer.Ordinal)),
            minimumDisplayScale: null,
            maximumDisplayScale: null);

    private static readonly SpecRef WarningSpec = new("S-124", new SpecVersion(2, 0, 0));

    private static IDatasetCatalog WarningCatalog()
    {
        var dataset = new LoadedDataset(
            new DatasetId("warnings"),
            WarningSpec,
            new BoundingBox(-1, -1, 1, 1),
            TimeRange: null,
            new S124DatasetData(new S124Dataset
            {
                Features =
                [
                    new S124Feature
                    {
                        Id = "W1",
                        FeatureType = "NavwarnPart",
                        GeometryType = S100GeometryType.Point,
                        Points = [new GeoPosition(0.0, 0.0)],
                        Attributes = S100AttributeSet.Empty,
                    },
                ],
                InformationTypes = [],
            }));
        return new SingleDatasetCatalog(dataset);
    }

    private sealed class SingleDatasetCatalog(LoadedDataset dataset) : IDatasetCatalog
    {
        public IReadOnlyList<LoadedDataset> Datasets => [dataset];

        public event EventHandler<DatasetCatalogChangedEventArgs>? Changed { add { } remove { } }
    }
}
