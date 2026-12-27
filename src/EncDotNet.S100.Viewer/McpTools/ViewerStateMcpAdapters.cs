using System.ComponentModel;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Viewer.McpTools;

/// <summary>
/// Wraps the viewer-state tools (<see cref="GetTimelineStateTool"/>,
/// <see cref="SetViewTimeTool"/>, <see cref="SetDatasetStateTool"/>,
/// <see cref="SelectDatasetTool"/>, <see cref="GetValidationGroupsTool"/>,
/// <see cref="ListNotificationsTool"/>, <see cref="DismissNotificationTool"/>,
/// <see cref="SetTestClockTool"/>) as MCP server tools (#715).
/// </summary>
internal static class ViewerStateMcpAdapters
{
    /// <summary>Creates <c>get_timeline_state</c>.</summary>
    public static McpServerTool Create(GetTimelineStateTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(ct));
        return Tool(del, GetTimelineStateTool.Name,
            "Reads the live viewer's Timeline as the user sees it: mode ('live' while the view time follows now, else "
            + "'pinned'), now, the view time, the loaded range and its coverage windows (gaps lie between them), the "
            + "forecast runs, the readout, offset ('in 11 h 30') and summary text, the status message and its action, and for each time-aware layer the sample it draws (null when "
            + "it has no data near the view time and hides) with its previous and next samples. Use it to explain why a "
            + "layer isn't drawn, or to check Timeline behaviour. Layer times settle after the map's time refresh: call "
            + "await_render_idle after set_view_time before reading them. With the map split each pane has its own "
            + "time: the state is the active map's, 'timeLinked' says whether the times are linked, and 'maps' lists "
            + "each map's time, live, liveOffset and offset from the active map (ISO 8601 durations). Read-only; "
            + "viewer-injected tool.");
    }

    /// <summary>Creates <c>set_view_time</c>.</summary>
    public static McpServerTool Create(SetViewTimeTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("'now' (as the Timeline's Now button: the view then follows now), an ISO-8601 time (UTC assumed when no offset is given), or an offset from the map's current time such as '+6h', '-30m', '+1d'. Omit with live or tide.")] string? time = null,
            [Description("'exact' (default) shows exactly that time, so each layer applies its own time limits; 'nearest' moves to the loaded sample nearest it.")] string? snap = null,
            [Description("The map to move: an id from list_maps. Omit for the active map. While the times are linked the other maps move with it either way.")] string? map = null,
            [Description("True goes Live, as 'now' does; linked maps go Live at their offsets.")] bool? live = null,
            [Description("'next_low_water' or 'next_high_water': moves the map alone to the next low or high water at the tide station in its view, as its time chip does, re-capturing its offset while linked. Needs tide predictions on and a station within 10 km of the map's centre.")] string? tide = null,
            CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(new SetViewTimeRequest(time, snap, map, live, tide), ct));
        return Tool(del, SetViewTimeTool.Name,
            "Moves the live viewer's view time, as the user does by scrubbing, pressing Now or using a pane's time "
            + "chip. Give exactly one of time, live: true or tide. Unlike set_time_step it can show an exact time "
            + "between samples. Choosing a time leaves Live mode; 'now' or live: true enters it. With the map split, "
            + "each pane has its own time: map names one, and without map the active map moves. While the times are "
            + "linked (set_time_link) the others move by the same amount, keeping their offsets; a tide jump moves "
            + "the map alone. Returns the Timeline state (see get_timeline_state); call await_render_idle before "
            + "relying on layer times. Fails with view_time_not_applied when no time-aware dataset is loaded or no "
            + "tide station is in reach, and map_not_found for an unknown map. 'now' works past every loaded window "
            + "too: Live follows the clock and layers without data hide (get_timeline_state's message says so). "
            + "Pane times aren't saved. Mutating; viewer-injected tool.");
    }

    /// <summary>Creates <c>step_time</c>.</summary>
    public static McpServerTool Create(StepTimeTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("'next' or 'previous'.")] string direction,
            [Description("What to step by: 10min, 1h, 6h, 1d, sample (of the step driver layer), boundary (dataset or run start/end), data (next cluster, skipping gaps), or current (the Timeline's chosen step, the default).")] string? unit = null,
            [Description("How many steps, 1–1000 (default 1); stops early at the end of the data.")] int? count = null,
            [Description("The map to step: an id from list_maps. Omit for the active map.")] string? map = null,
            CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(new StepTimeRequest(direction, unit, count, map), ct));
        return Tool(del, StepTimeTool.Name,
            "Steps the live viewer's Timeline as its ‹ › buttons and arrow keys do: by a fixed interval (landing on "
            + "whole units), by the samples of the step driver layer, by dataset/run boundaries, or to the next / "
            + "previous cluster of data skipping gaps. Stepping pins the time (leaves Live). With the map split, map "
            + "names the pane to step (default the active one); while the times are linked the others move by the "
            + "same amount, so the offsets stay fixed. Returns the Timeline state; view_time_not_applied when nothing "
            + "is loaded or there is nothing further in that direction, map_not_found for an unknown map. Mutating; "
            + "viewer-injected tool.");
    }

    /// <summary>Creates <c>set_time_link</c>.</summary>
    public static McpServerTool Create(SetTimeLinkTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("True links the maps' times; false unlinks them, leaving every map where it is.")] bool linked,
            [Description("Optional offsets from the active map by map id, as ISO 8601 durations, e.g. { \"map-2\": \"PT6H12M\" } or { \"map-1\": \"-PT45M\" }. Each named map moves to the active map's time plus its offset, in the active map's mode (Live at that offset from now, or pinned).")] Dictionary<string, string>? offsets = null,
            CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(new SetTimeLinkRequest(linked, offsets), ct));
        return Tool(del, SetTimeLinkTool.Name,
            "Links or unlinks the split map panes' times, as the Timeline's Link times button does. Linking keeps each "
            + "pane's offset from the active map from then on (moving one pane's time moves the others by the same "
            + "amount) and the panes take the active map's mode. offsets sets those offsets directly. The link starts "
            + "on, isn't saved, and a restored split starts linked at zero offsets. Returns the Timeline state with "
            + "'timeLinked' and 'maps'; invalid_argument for a malformed duration or a non-zero offset for the active "
            + "map, map_not_found for an unknown map. Mutating; viewer-injected tool.");
    }

    /// <summary>Creates <c>set_timeline_view</c>.</summary>
    public static McpServerTool Create(SetTimelineViewTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("A window preset: now_6h, today, next_48h, this_run (the run holding the view time), in_view (the data of the layers in the map view) or all_loaded.")] string? preset = null,
            [Description("'in' halves the window around the view time; 'out' doubles it, up to all loaded.")] string? zoom = null,
            [Description("Start of a custom window, ISO-8601 (with end).")] string? start = null,
            [Description("End of a custom window, ISO-8601 (with start).")] string? end = null,
            [Description("True lists only the layers whose footprint intersects the map view (they also set the axis; the rest fold into one row); false lists every layer. Omit to leave it.")] bool? inMapView = null,
            [Description("'lanes' (one lane per layer, grouped by product) or 'strip' (the single strip), as the dock header's Collapse to strip does. Omit to leave it.")] string? layout = null,
            [Description("True also shows what the Library knows but has not loaded (online dashed, on disk outlined) on the lanes; false shows loaded data only. Omit to leave it.")] bool? showOnline = null,
            CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(new SetTimelineViewRequest(preset, zoom, start, end, inMapView, layout, showOnline), ct));
        return Tool(del, SetTimelineViewTool.Name,
            "Changes what the live viewer's Timeline shows, as its preset menu, mouse wheel, drag, In map view checkbox "
            + "and Collapse to strip do: at most one of a preset, a zoom step or a custom start/end, and/or the In map "
            + "view filter, Show online and the lanes/strip layout (applied first, so a preset follows them). The view "
            + "time is not changed. Returns the Timeline state, whose 'window', 'preset', 'gaps', 'inMapView', "
            + "'showOnline', 'layout' and 'lanes' describe it. A lane's 'windows' carry Library item ids for "
            + "library_action (Get = download, Load = load) and describe_library_item. Mutating; viewer-injected tool.");
    }

    /// <summary>Creates <c>set_dataset_state</c>.</summary>
    public static McpServerTool Create(SetDatasetStateTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("Dataset id, as list_datasets reports it.")] string datasetId,
            [Description("True shows the dataset, false hides it: in the map named by 'map', else in every map; omit to leave it.")] bool? visible = null,
            [Description("Opacity in 0..1, the same in every map; omit to leave it. Can't be paired with map.")] double? opacity = null,
            [Description("Move in the draw order, the same in every map: 'up', 'down', 'front' or 'back'; omit to leave it. Can't be paired with map.")] string? order = null,
            [Description("The map to show or hide the dataset in, an id from list_maps such as 'map-2'; omit for every map.")] string? map = null,
            CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(new SetDatasetStateRequest(datasetId, visible, opacity, order, map), ct));
        return Tool(del, SetDatasetStateTool.Name,
            "Shows or hides a loaded dataset, sets its opacity and moves it in the draw order, as the eye icon, opacity "
            + "control and move buttons in the Datasets list do. Some datasets load hidden (e.g. gridded S-104 water-level surfaces, or duplicate variants in an "
            + "exchange set); use this to switch them on. With the map split, each map draws its own subset: 'map' shows "
            + "or hides the dataset in that map only, as a row's number chip does; without 'map', 'visible' applies to "
            + "every map, as the eye does with one map. Opacity and order are the same in every map, so pairing them "
            + "with 'map' fails with invalid_argument; an unknown map fails with map_not_found. With no change given it "
            + "only reports the current state. Returns the state before and after ('visible' is for the named map, else "
            + "any map) and 'shownIn', the ids of the maps it's visible in. Mutating; viewer-injected tool.");
    }

    /// <summary>Creates <c>select_dataset</c>.</summary>
    public static McpServerTool Create(SelectDatasetTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("Dataset id, as list_datasets / open_dataset report it.")] string datasetId,
            [Description("The inspector tab to show: 'dataset' or 'layers'; omit to leave it.")] string? tab = null,
            [Description("How long to wait for a dataset that is still loading to finish validation, in ms (default 10000, 0–120000).")] int? timeoutMs = null,
            CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(new SelectDatasetRequest(datasetId, tab, timeoutMs), ct));
        return Tool(del, SelectDatasetTool.Name,
            "Selects a loaded dataset in the Datasets panel, as the user does by clicking its row, and optionally "
            + "switches the inspector to its Dataset or Layers tab. The panel switches to its Datasets tab "
            + "when needed. The selection drives the inspector, the bottom dock's Validation tab and the map's "
            + "validation overlay, which draws the selected dataset's located findings (get_validation_groups lists them). It does not open the panel: call set_panel Datasets first to see "
            + "it. Returns the selection and a validation summary (finding counts by severity, or the empty-state "
            + "message). Validation runs when a dataset loads (open_dataset returns after it); for a dataset still "
            + "loading or being checked this waits up to timeoutMs, and an exchange-set cell deferred until it is in view reports "
            + "'not_loaded'. Call await_render_idle before capture_app_screenshot so the overlay has painted. "
            + "dataset_not_found for an unknown id. Mutating; viewer-injected tool.");
    }

    /// <summary>Creates <c>get_validation_groups</c>.</summary>
    public static McpServerTool Create(GetValidationGroupsTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("Dataset id, as list_datasets reports it; omit for the selected dataset.")] string? datasetId = null,
            [Description("A Validation tab search: words match the message, rule, class, attribute, feature id or title; 'rule:S58-507', 'class:LNDRGN' and 'attribute:CATLND' match exactly, and a leading '-' hides those findings. Quote values with spaces.")] string? search = null,
            [Description("Severities to include: any of 'critical', 'error', 'warning', 'info', 'expected'; omit for all.")] string[]? severities = null,
            [Description("List each group's findings (message, feature id, position). Default false: counts only.")] bool includeFindings = false,
            [Description("With includeFindings, the most findings to list per group (default 20, 1–500).")] int? maxFindingsPerGroup = null,
            CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(
                new GetValidationGroupsRequest(datasetId, search, severities, includeFindings, maxFindingsPerGroup), ct));
        return Tool(del, GetValidationGroupsTool.Name,
            "Lists a loaded dataset's validation findings grouped as the bottom dock's Validation tab groups them: one "
            + "group per rule, severity, expected-by clause, object class and attribute, in the tab's order (Critical, "
            + "Error, Warning, Info, then expected; larger groups first). Each group gives the rule id, severity, class, "
            + "attribute, the rule's description, the published check it implements and counts; includeFindings lists "
            + "the findings too. search and severities filter as the tab's search box and severity buttons do, but "
            + "independently: this doesn't change the tab, the selection or the map. Use it to summarise what's wrong "
            + "with a cell before opening the tab (set_panel 'Validation'). dataset_not_found for an unknown id; "
            + "invalid_argument when no dataset is selected and none is given. Read-only; viewer-injected tool.");
    }

    /// <summary>Creates <c>list_notifications</c>.</summary>
    public static McpServerTool Create(ListNotificationsTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(ct));
        return Tool(del, ListNotificationsTool.Name,
            "Lists the notifications on screen in the live viewer, oldest first: id, severity, title, message, when "
            + "raised, whether it stays until dismissed, and its action labels. Use it to tell the user about warnings "
            + "or to clear the screen before a screenshot (dismiss_notification). Read-only; viewer-injected tool.");
    }

    /// <summary>Creates <c>dismiss_notification</c>.</summary>
    public static McpServerTool Create(DismissNotificationTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("Notification id from list_notifications, or 'all' (the default) to dismiss every notification.")] string? id = null,
            CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => inner.InvokeAsync(new DismissNotificationRequest(id), ct));
        return Tool(del, DismissNotificationTool.Name,
            "Dismisses one notification, or all of them, as the user's close button does. Returns the ids dismissed. "
            + "Fails with notification_not_found for an id that is not on screen. Mutating; viewer-injected tool.");
    }

    /// <summary>Creates <c>set_test_clock</c>.</summary>
    public static McpServerTool Create(SetTestClockTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("Set now to this ISO-8601 time (UTC assumed when no offset is given).")] string? now = null,
            [Description("Let this much time pass at once, such as '+1h' or '+2d'; own ship and other moving things move. A negative offset such as '-30m' sets the clock back.")] string? advance = null,
            [Description("True stops the clock (at 'now' when given, else at the current now); false lets it run again.")] bool? freeze = null,
            [Description("True returns to the real clock, at real pace.")] bool? reset = null,
            [Description("How fast the clock runs: 1 is real pace, 4 four times as fast.")] double? rate = null,
            CancellationToken ct = default) =>
            McpAdapterShared.DispatchAsync(() => Task.FromResult(inner.Invoke(new SetTestClockRequest(now, advance, freeze, reset, rate))));
        return Tool(del, SetTestClockTool.Name,
            "TEST ONLY (registered with --mcp-test-hooks). Moves, freezes, speeds up or resets operational time: the "
            + "now that vessels, alerts, own ship, routes, forecasts and warnings follow. Certificates, downloads, logs "
            + "and notifications keep real time. Supply at most one of 'now', 'advance' and 'reset'. 'now' jumps, so no "
            + "time passes and own ship stays where it is; 'advance' lets time pass. 'freeze' and 'rate' can be given "
            + "alone or with either. Returns the resulting clock. "
            + "Mutating; viewer-injected tool.");
    }

    private static McpServerTool Tool(Delegate del, string name, string description) =>
        McpServerTool.Create(del, new McpServerToolCreateOptions
        {
            Name = name,
            Description = description,
            SerializerOptions = McpAdapterShared.Options,
        });
}
