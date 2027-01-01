using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Timing;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.McpTools;

// Viewer-only tools that let an agent read and drive the Timeline, a loaded
// dataset's display state, the notifications and (with --mcp-test-hooks) the
// clock, through the same view models the UI uses (#715 slice 1).

// ---------------------------------------------------------------------------
// Wire types
// ---------------------------------------------------------------------------

/// <summary>A window of the Timeline in which some layer draws.</summary>
[Description("A window of the Timeline in which at least one layer draws.")]
internal sealed record TimeWindowDto(
    [property: Description("Start of the window, UTC ISO-8601.")] DateTime Start,
    [property: Description("End of the window, UTC ISO-8601.")] DateTime End);

/// <summary>A gap collapsed on the Timeline's axis.</summary>
[Description("A stretch with no data, collapsed on the Timeline's axis.")]
internal sealed record TimelineGapDto(
    [property: Description("Start of the gap, UTC ISO-8601.")] DateTime From,
    [property: Description("End of the gap, UTC ISO-8601.")] DateTime To,
    [property: Description("Its length as the axis labels it, e.g. '6 wk'.")] string Length);

/// <summary>What one time-aware layer draws at the view time.</summary>
[Description("What one time-aware layer draws at the view time.")]
internal sealed record TimelineLayerDto(
    [property: Description("Dataset id, as list_datasets reports it.")] string Id,
    [property: Description("Product specification, e.g. 'S-111'.")] string Spec,
    [property: Description("True when the user has the layer switched on (set_dataset_state changes it).")] bool Visible,
    [property: Description("The sample the layer draws, UTC ISO-8601; null when the layer has no data within its tolerance of the view time and hides.")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTime? DrawnTime,
    [property: Description("The latest sample at or before the view time, UTC ISO-8601, or null.")] DateTime? PreviousSample,
    [property: Description("The earliest sample after the view time, UTC ISO-8601, or null.")] DateTime? NextSample,
    [property: Description("Number of samples in the layer.")] int SampleCount,
    [property: Description("The layer time as its row in the Datasets list shows it: '08:00Z · T+20 h', '20:06Z (−24 min)', 'no data · last 18:00Z, 6 h earlier', 'drawing…'; null for none.")] string? Time,
    [property: Description("True when the layer has no data within its tolerance of the view time and hides (its row's Hidden tag).")] bool Hidden,
    [property: Description("True while the layer is drawing the view time.")] bool Drawing,
    [property: Description("For a layer drawing stale data at the view time (its row's Stale tag), such as a surface analysis over 6 hours old, the data's age to the nearest hour; null otherwise.")] int? StaleHours = null,
    [property: Description("The row's warning tag: 'Hidden' for a hidden layer, or 'Beyond forecast' or 'Before track' for a tropical cyclone outside its track and forecast (its cone still draws, so it isn't hidden); null otherwise.")] string? Tag = null);

/// <summary>The Timeline as the user sees it.</summary>
[Description("The viewer's Timeline: mode, now, view time, loaded range and what each time-aware layer draws.")]
internal sealed record TimelineStateDto(
    [property: Description("True when at least one time-aware dataset is loaded.")] bool Active,
    [property: Description("'live' while the view time follows now; 'pinned' when the user (or an agent) chose a time.")] string Mode,
    [property: Description("The viewer's current time, UTC ISO-8601 (moved by set_test_clock when test hooks are on).")] DateTime Now,
    [property: Description("The time the map shows, UTC ISO-8601, or null when inactive.")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTime? ViewTime,
    [property: Description("Earliest loaded sample, UTC ISO-8601, or null.")] DateTime? Minimum,
    [property: Description("Latest loaded sample, UTC ISO-8601, or null.")] DateTime? Maximum,
    [property: Description("Number of distinct loaded samples across all layers.")] int SampleCount,
    [property: Description("Merged windows in which some layer draws; the spaces between them are gaps.")] IReadOnlyList<TimeWindowDto> Coverage,
    [property: Description("Forecast runs loaded, e.g. 'cbofs 12:00Z': always UTC, whatever the user's Local/UTC display setting (the summary shows them as the user reads them).")] IReadOnlyList<string> Runs,
    [property: Description("True when now lies inside a loaded window (some layer has data now).")] bool NowInCoverage,
    [property: Description("True when every loaded forecast has ended.")] bool ForecastEnded,
    [property: Description("The Timeline's time readout as displayed (user's Local/UTC setting).")] string Readout,
    [property: Description("The Timeline's range summary as displayed.")] string Summary,
    [property: Description("The view time's offset from now as displayed: 'now', 'in 11 h 30', '5 h ago'.")] string Offset,
    [property: Description("The status line's message, e.g. 'Every forecast ended 10 h ago' or 'No data at this time for 1 of 2 layers'; null when all is well.")] string? Message,
    [property: Description("The message's action as displayed: 'Check for new runs', 'Next data ›' or '‹ Previous data'; null for none.")] string? MessageAction,
    [property: Description("The window the axis shows (set_timeline_view changes it).")] TimeWindowDto? Window,
    [property: Description("The window's preset as displayed: 'All loaded', 'Now ± 6 h', 'Today', 'Next 48 h', 'This run' or 'Custom'.")] string Preset,
    [property: Description("What the Timeline's ‹ › step by: 'ten_minutes', 'hour', 'six_hours', 'day', 'sample', 'boundary' or 'data'.")] string Step,
    [property: Description("The layer whose samples 'sample' steps follow and whose ticks show, or null.")] string? StepDriver,
    [property: Description("The gaps collapsed on the axis, with their length as labelled ('6 wk').")] IReadOnlyList<TimelineGapDto> Gaps,
    [property: Description("The time-aware layers in Datasets-list order. Layer times settle after the map's time refresh; call await_render_idle after set_view_time before reading them.")] IReadOnlyList<TimelineLayerDto> Layers,
    [property: Description("True while the In map view filter is on: only the layers in the map view are listed and set the axis (set_timeline_view inMapView changes it).")] bool InMapView,
    [property: Description("'lanes' (one lane per layer) or 'strip' (the single strip); set_timeline_view layout changes it.")] string Layout,
    [property: Description("The Timeline's lanes: the listed ones by product group, then any folded outside the map view (listed=false).")] IReadOnlyList<TimelineLaneDto> Lanes,
    [property: Description("True while the lanes also show what the Library knows but has not loaded: online (dashed) and on disk (outlined); set_timeline_view showOnline changes it.")] bool ShowOnline,
    [property: Description("The passage and departure-window lanes, shown above the product groups while Check route is on and the passage has ETAs; null otherwise.")] TimelinePassageDto? Passage,
    [property: Description("True while Follow passage pins the view time to the ETA at the Clearance cursor (set_follow_passage changes it).")] bool FollowPassage,
    [property: Description("The Tide predictions lane: the station nearest the map centre and its highs and lows on the axis; null when the lane doesn't show (predictions off, or no station near).")] TimelineTidePredictionsDto? TidePredictions,
    [property: Description("Whether the maps' times are linked (set_time_link): moving one map's time moves the others by the same amount, keeping each one's offset.")] bool TimeLinked,
    [property: Description("Each map's time, in reading order (one entry with one map). The rest of the state is the active map's.")] IReadOnlyList<MapTimeDto> Maps);

/// <summary>One map's time (split map step 3 §2.10).</summary>
[Description("One map's time.")]
internal sealed record MapTimeDto(
    [property: Description("The map's id, as list_maps reports it.")] string Map,
    [property: Description("Whether it's the active map.")] bool Active,
    [property: Description("The time it draws at, UTC ISO-8601, or null without a view time.")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTime? Time,
    [property: Description("Whether it follows now (Live).")] bool Live,
    [property: Description("While Live, how far from now it is, as an ISO 8601 duration ('PT6H12M', '-PT45M'; 'PT0S' in real time); null while pinned.")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? LiveOffset,
    [property: Description("Its offset from the active map, as an ISO 8601 duration ('PT0S' for the active map); the link keeps it while the times are linked.")] string Offset);

/// <summary>The Timeline's Tide predictions lane (#1453).</summary>
[Description("The Timeline's Tide predictions lane.")]
internal sealed record TimelineTidePredictionsDto(
    [property: Description("The station the lane follows: the one nearest the map centre.")] string StationId,
    [property: Description("The lane's station text as displayed, e.g. 'Seattle 9447130 · 4.2 km from centre'.")] string Station,
    [property: Description("The highs and lows on the lane, in time order.")] IReadOnlyList<TimelineTideExtremeDto> Extremes);

/// <summary>A high or low on the Tide predictions lane.</summary>
[Description("A high or low on the Tide predictions lane.")]
internal sealed record TimelineTideExtremeDto(
    [property: Description("'high' or 'low'.")] string Kind,
    [property: Description("When, UTC.")] DateTime Time,
    [property: Description("The height above the station's datum (MLLW where NOAA has it), metres.")] double HeightMeters,
    [property: Description("The label as displayed, e.g. 'H 3.4'.")] string Label,
    [property: Description("Where on the axis, 0 (left) to 1 (right).")] double Position);

/// <summary>The Timeline's passage lanes (#904).</summary>
[Description("The Timeline's passage lane (departure to arrival, with a tick at the minimum UKC) and departure-window lane.")]
internal sealed record TimelinePassageDto(
    [property: Description("The checked departure, UTC.")] DateTimeOffset Departure,
    [property: Description("The arrival, UTC.")] DateTimeOffset Arrival,
    [property: Description("The ETA of the minimum UKC (the tick in the verdict colour), UTC; null when none was computed.")] DateTimeOffset? MinUkcTime,
    [property: Description("Verdict code, as check_route's clearance: water_level_ends_before_arrival, below_setting, incomplete_data, meets_settings_tight or meets_settings.")] string Verdict,
    [property: Description("True while the check is recomputing (the lanes are dimmed).")] bool Stale,
    [property: Description("The departure's position on the axis, 0 (left) to 1 (right), clamped.")] double Start,
    [property: Description("The arrival's position on the axis, 0–1, clamped.")] double End,
    [property: Description("The min-UKC tick's position on the axis, 0–1; null without one.")] double? MinUkcPosition,
    [property: Description("True when Follow passage can be turned on.")] bool CanFollow,
    [property: Description("The window lane's departure tick on the axis, 0–1; null without a window.")] double? DeparturePosition,
    [property: Description("The window lane's label: the runs that meet your settings, e.g. '06:00–06:40, 08:25–10:20'; null without a window.")] string? Windows,
    [property: Description("The window lane's runs of departures, positioned on the axis; empty without a window (no S-104 covers the route, or not swept yet).")] IReadOnlyList<DepartureBandSegmentDto> WindowSegments);

/// <summary>A window of data the Library knows for a Timeline lane.</summary>
[Description("A window of data the Library knows for a Timeline lane.")]
internal sealed record TimelineLibraryWindowDto(
    [property: Description("Library item id, for library_action / describe_library_item.")] string ItemId,
    [property: Description("'online', 'on_disk' or 'loaded'.")] string State,
    [property: Description("Start, UTC ISO-8601.")] DateTime Start,
    [property: Description("End, UTC ISO-8601.")] DateTime End,
    [property: Description("The forecast run, UTC ISO-8601, or null.")] DateTime? Run,
    [property: Description("True for a newer run online than the copy on disk ('New run').")] bool NewRun,
    [property: Description("True when the copy on disk has ended ('Expired').")] bool Expired);

/// <summary>One lane of the Timeline.</summary>
[Description("One lane of the Timeline: a time-aware layer on the shared axis.")]
internal sealed record TimelineLaneDto(
    [property: Description("Dataset id, as list_datasets reports it.")] string Id,
    [property: Description("The lane's code, e.g. 'cbofs'.")] string Label,
    [property: Description("The product group, e.g. 'S-111 Surface currents'.")] string Group,
    [property: Description("True when listed; false when folded into 'N more outside the map view'.")] bool Listed,
    [property: Description("Whether the layer's footprint intersects the map view; null when not known yet.")] bool? InMapView,
    [property: Description("True for a forecast that has ended (grey, Expired tag).")] bool Expired,
    [property: Description("The layer time as the lane shows it (a Library lane: its run).")] string Time,
    [property: Description("True for a lane of Library data that is not loaded (its id is 'library:<spec>/<model>').")] bool Library,
    [property: Description("True when a newer run is online ('New run' tag).")] bool NewRun,
    [property: Description("The Library's windows for the lane: the loaded copy, a newer run online, data on disk.")] IReadOnlyList<TimelineLibraryWindowDto> Windows,
    [property: Description("The lane's sub line under its label, e.g. 'adv 20 · 6 h' for a tropical cyclone or 'analysis · 3 h'.")] string Sub = "",
    [property: Description("UTC time of the lane's solid diamond, when the dataset was issued (a cyclone advisory); null when not marked.")] DateTime? Issued = null,
    [property: Description("UTC time of the lane's hollow diamond, when the next is expected (NHC's next advisory); null when not marked.")] DateTime? NextIssue = null,
    [property: Description("How many step ticks the lane draws, one per forecast point of a tropical cyclone; 0 for none.")] int StepTicks = 0,
    [property: Description("While the map is split, the ids of the maps that draw the lane, in reading order (its number chips); null while it isn't.")] IReadOnlyList<string>? ShownIn = null,
    [property: Description("True when the active map doesn't draw the lane, so it's dimmed in place.")] bool Dimmed = false);

/// <summary>A loaded dataset's display state before and after set_dataset_state.</summary>
[Description("A loaded dataset's display state before and after a change.")]
internal sealed record DatasetStateDto(
    [property: Description("Dataset id, as list_datasets reports it.")] string Id,
    [property: Description("Product specification, e.g. 'S-104'.")] string Spec,
    [property: Description("Whether the dataset is visible after the call: in the map named by 'map', else in any map.")] bool Visible,
    [property: Description("Dataset opacity in 0..1, after the call.")] double Opacity,
    [property: Description("Whether the dataset was visible before the call, as 'visible' asks.")] bool PreviousVisible,
    [property: Description("Dataset opacity in 0..1, before the call.")] double PreviousOpacity,
    [property: Description("True when the call changed anything.")] bool Changed,
    [property: Description("Row in the draw order after the call; 0 paints on top.")] int Position,
    [property: Description("Row in the draw order before the call.")] int PreviousPosition,
    [property: Description("The dataset's own viewing-group filter on top of the display settings, or null for none. Check route sets it on a received S-421 route's dataset to keep only its action points.")] DatasetViewingGroupsDto? ViewingGroups,
    [property: Description("The ids of the maps the dataset is visible in after the call, in reading order (list_maps), as its number chips show. Empty when it's hidden in every map.")] IReadOnlyList<string> ShownIn);

/// <summary>A dataset's own viewing-group filter (see <see cref="ViewingGroupFilter"/>).</summary>
[Description("A dataset's own viewing-group filter, applied on top of the map-wide display settings.")]
internal sealed record DatasetViewingGroupsDto(
    [property: Description("The only viewing groups the dataset draws, or null when not restricted to a set.")] IReadOnlyList<int>? ShownOnly,
    [property: Description("Viewing groups the dataset doesn't draw.")] IReadOnlyList<int> Hidden)
{
    /// <summary>The DTO for <paramref name="filter"/>, or <c>null</c>.</summary>
    public static DatasetViewingGroupsDto? From(ViewingGroupFilter? filter)
        => filter is null ? null : new(filter.ShownOnly?.Order().ToArray(), [.. filter.Hidden.Order()]);
}

/// <summary>A dataset's validation findings, as the inspector's Validation line counts them.</summary>
[Description("A dataset's validation findings, as the inspector's Validation line counts them. get_validation_groups lists them grouped; on screen they're in the bottom dock's Validation tab (set_panel 'Validation').")]
internal sealed record ValidationSummaryDto(
    [property: Description("'ready' (the rule pack ran; the counts are its findings), 'no_rule_pack' (the spec has no rules yet), 'not_loaded' (the dataset is still loading, deferred until it is in view, or failed to load), 'checking' (it loaded and its check is still running) or 'failed' (the check itself failed; see the logs). Counts are 0 unless 'ready'.")] string State,
    [property: Description("Total findings, expected ones included.")] int Total,
    [property: Description("Critical findings (S-58 / S-158 Critical Error), not counting expected ones.")] int Criticals,
    [property: Description("Error findings, not counting expected ones.")] int Errors,
    [property: Description("Warning findings, not counting expected ones.")] int Warnings,
    [property: Description("Info findings, not counting expected ones.")] int Infos,
    [property: Description("Findings of any severity that a standard says to expect (for example S-58 Check 2000 errors that S-65 Annex C says to ignore in a converted cell); they don't count as failures.")] int Expected,
    [property: Description("Findings with a location: the markers the map's validation overlay draws for the selected dataset.")] int Located,
    [property: Description("The inspector's Validation line as displayed: the counts in words ('101 critical, 3 warnings') or the check's state ('No findings. 24 rules checked.', 'SoundCharts has no validation rules for S-401.'); null when not loaded.")] string? Message);

/// <summary>Result of select_dataset.</summary>
[Description("The dataset selected in the Datasets panel and its validation summary.")]
internal sealed record DatasetSelectionDto(
    [property: Description("Dataset id, as list_datasets reports it.")] string Id,
    [property: Description("Product specification, e.g. 'S-57'.")] string Spec,
    [property: Description("The dataset the inspector showed before the call, or null.")] string? PreviousId,
    [property: Description("The inspector tab shown: 'dataset' or 'layers'.")] string Tab,
    [property: Description("True for an exchange-set cell that loads only once it is in view at a relevant scale (zoom to it, await_render_idle, then select it again for its findings).")] bool Deferred,
    [property: Description("The dataset's validation findings.")] ValidationSummaryDto Validation,
    [property: Description("The portrayal workarounds that concern the catalogue drawing the dataset: named adaptations of known defects in the upstream catalogue, each applied while its defect is present. Empty when none concern it or before it loads.")] IReadOnlyList<PortrayalWorkaroundDto> Workarounds);

/// <summary>A portrayal workaround and whether it applied (encoding-independent portrayal design note §6).</summary>
[Description("A portrayal workaround matched for the catalogue that draws a dataset.")]
internal sealed record PortrayalWorkaroundDto(
    [property: Description("Stable id, e.g. 's128.outline-only'.")] string Id,
    [property: Description("'applied', 'defect_absent' (the catalogue no longer has the defect) or 'check_failed' (see Detail).")] string Status,
    [property: Description("The hook it acts through: 'input_form', 'catalogue_overlay', 'engine_prelude', 'data_view_decorator', 'context_parameter_override' or 'instruction_transform'.")] string Hook,
    [property: Description("The defect it adapts, in one line.")] string Reason,
    [property: Description("The upstream issue or commit that records the defect, or null.")] string? UpstreamIssue,
    [property: Description("Why the check failed, or null.")] string? Detail)
{
    /// <summary>The DTO for <paramref name="outcome"/>.</summary>
    public static PortrayalWorkaroundDto From(EncDotNet.S100.Portrayals.PortrayalWorkaroundOutcome outcome) => new(
        outcome.Workaround.Id,
        outcome.Status switch
        {
            EncDotNet.S100.Portrayals.PortrayalWorkaroundStatus.Applied => "applied",
            EncDotNet.S100.Portrayals.PortrayalWorkaroundStatus.DefectAbsent => "defect_absent",
            EncDotNet.S100.Portrayals.PortrayalWorkaroundStatus.CheckFailed => "check_failed",
            _ => "out_of_scope",
        },
        outcome.Workaround.Hook.Kind switch
        {
            EncDotNet.S100.Portrayals.PortrayalHookKind.InputForm => "input_form",
            EncDotNet.S100.Portrayals.PortrayalHookKind.CatalogueOverlay => "catalogue_overlay",
            EncDotNet.S100.Portrayals.PortrayalHookKind.EnginePrelude => "engine_prelude",
            EncDotNet.S100.Portrayals.PortrayalHookKind.DataViewDecorator => "data_view_decorator",
            EncDotNet.S100.Portrayals.PortrayalHookKind.ContextParameterOverride => "context_parameter_override",
            _ => "instruction_transform",
        },
        outcome.Workaround.Reason,
        outcome.Workaround.UpstreamIssue?.ToString(),
        outcome.Detail);
}

/// <summary>A notification as the user sees it.</summary>
[Description("A notification shown in the viewer.")]
internal sealed record NotificationDto(
    [property: Description("Notification id; pass it to dismiss_notification.")] Guid Id,
    [property: Description("'info', 'success', 'warning' or 'error'.")] string Severity,
    [property: Description("Title text.")] string Title,
    [property: Description("Body text, or null.")] string? Message,
    [property: Description("When it was raised, UTC ISO-8601.")] DateTimeOffset CreatedUtc,
    [property: Description("True when it stays until dismissed.")] bool Persistent,
    [property: Description("Labels of its action buttons.")] IReadOnlyList<string> Actions,
    [property: Description("The code of the error it's about, such as 'SND2102', or null.")] string? ErrorCode);

/// <summary>The notifications on screen.</summary>
[Description("The notifications on screen, oldest first.")]
internal sealed record NotificationListDto(
    [property: Description("The active notifications, oldest first.")] IReadOnlyList<NotificationDto> Notifications);

/// <summary>Result of dismiss_notification.</summary>
[Description("The notifications dismissed.")]
internal sealed record DismissNotificationsDto(
    [property: Description("Ids of the notifications dismissed.")] IReadOnlyList<Guid> Dismissed);

/// <summary>Result of set_test_clock.</summary>
[Description("The viewer's test clock after the call.")]
internal sealed record TestClockDto(
    [property: Description("The viewer's now, UTC ISO-8601.")] DateTimeOffset Now,
    [property: Description("True when the clock is frozen.")] bool Frozen,
    [property: Description("How far now is ahead of the real time, in seconds; negative when behind.")] double OffsetSeconds,
    [property: Description("How fast the clock runs when it isn't frozen; 1 is real pace.")] double Rate);

/// <summary>set_view_time could not apply the requested time.</summary>
[Description("Raised when set_view_time cannot apply the requested time, e.g. no time-aware dataset is loaded.")]
internal sealed record ViewTimeNotApplied(
    [property: Description("Why the time was not applied.")] string Reason)
    : ToolError("view_time_not_applied", $"The view time was not changed: {Reason}.");

/// <summary>No notification has the given id.</summary>
[Description("Raised when no notification on screen has the requested id (call list_notifications).")]
internal sealed record NotificationNotFound(
    [property: Description("The notification id that could not be resolved.")] Guid Id)
    : ToolError("notification_not_found", $"No notification with id '{Id}' is on screen.");

// ---------------------------------------------------------------------------
// get_timeline_state / set_view_time
// ---------------------------------------------------------------------------

/// <summary>Reads the Timeline (MCP <c>get_timeline_state</c>).</summary>
internal sealed class GetTimelineStateTool(IViewerTimelineController timeline)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "get_timeline_state";

    private readonly IViewerTimelineController _timeline = timeline ?? throw new ArgumentNullException(nameof(timeline));

    /// <summary>Snapshots the Timeline.</summary>
    public async Task<ToolResult<TimelineStateDto>> InvokeAsync(CancellationToken ct = default) =>
        ToolResult<TimelineStateDto>.Ok(ToDto(await _timeline.GetStateAsync(ct).ConfigureAwait(false)));

    /// <summary>The wire name of a step kind: "hour", "ten_minutes", "sample", ….</summary>
    internal static string StepName(TimelineStepKind kind) => kind switch
    {
        TimelineStepKind.TenMinutes => "ten_minutes",
        TimelineStepKind.SixHours => "six_hours",
        _ => kind.ToString().ToLowerInvariant(),
    };

    internal static TimelineStateDto ToDto(ViewerTimelineState state) =>
        Strings.InEnglish(() => Read(state));

    private static TimelineStateDto Read(ViewerTimelineState state) => new(
        state.Active,
        state.FollowingNow ? "live" : "pinned",
        state.Now,
        state.ViewTime,
        state.Minimum,
        state.Maximum,
        state.SampleCount,
        [.. state.Coverage.Select(segment => new TimeWindowDto(segment.Start, segment.End))],
        state.Runs,
        state.NowInCoverage,
        state.ForecastEnded,
        state.Readout,
        state.Summary,
        state.Offset,
        state.Message,
        state.MessageAction,
        state.WindowStart is { } ws && state.WindowEnd is { } we ? new TimeWindowDto(ws, we) : null,
        state.Preset,
        StepName(state.Step),
        state.StepDriver,
        [.. state.Gaps.Select(g => new TimelineGapDto(g.From, g.To, TimelineAxisLabels.GapLength(g.Length, CultureInfo.InvariantCulture)))],
        [.. state.Layers.Select(layer => new TimelineLayerDto(
            layer.Id, layer.Spec, layer.Visible, layer.DrawnTime, layer.PreviousSample, layer.NextSample, layer.SampleCount, layer.Time, layer.Hidden, layer.Drawing, layer.StaleHours, layer.Tag))],
        state.InMapView,
        state.CollapsedToStrip ? "strip" : "lanes",
        [.. state.Lanes.Select(lane => new TimelineLaneDto(
            lane.Id, lane.Label, lane.Group, lane.Listed, lane.InMapView, lane.Expired, lane.Time, lane.Library, lane.NewRun,
            [.. lane.Windows.Select(w => new TimelineLibraryWindowDto(w.ItemId, WindowState(w.State), w.Start, w.End, w.Run, w.NewRun, w.Expired))],
            lane.Sub, lane.Issued, lane.NextIssue, lane.StepTicks, lane.ShownIn, lane.Dimmed))],
        state.ShowOnline,
        state.Passage is { } passage
            ? new TimelinePassageDto(
                passage.Departure,
                passage.Arrival,
                passage.MinimumTime,
                PassageCheckToolBase.Verdict(passage.Verdict),
                passage.Stale,
                Math.Round(passage.PassageStart, 4),
                Math.Round(passage.PassageEnd, 4),
                passage.MinimumPosition is { } m ? Math.Round(m, 4) : null,
                passage.CanFollow,
                passage.DeparturePosition is { } d ? Math.Round(d, 4) : null,
                passage.Windows,
                [.. passage.Segments.Select(ClearanceTools.Segment)])
            : null,
        state.FollowPassage,
        state.TidePredictions is { } tides
            ? new TimelineTidePredictionsDto(
                tides.StationId,
                tides.Station,
                [.. tides.Extremes.Select(e => new TimelineTideExtremeDto(
                    e.IsHigh ? "high" : "low", e.Time, Math.Round(e.HeightMeters, 3), e.Label, Math.Round(e.Position, 4)))])
            : null,
        state.TimeLinked,
        [.. state.Maps.Select(m => new MapTimeDto(
            m.Map, m.Active, m.Time, m.Live, m.Live ? Duration(m.LiveOffset) : null, Duration(m.Offset)))]);

    /// <summary>An ISO 8601 duration, whole seconds: "PT6H12M", "-PT45M", "PT0S".</summary>
    internal static string Duration(TimeSpan span) =>
        System.Xml.XmlConvert.ToString(TimeSpan.FromSeconds(Math.Round(span.TotalSeconds)));

    /// <summary>Parses an ISO 8601 duration such as "PT6H12M" or "-P1DT2H".</summary>
    internal static bool TryParseDuration(string? text, out TimeSpan span)
    {
        span = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        try
        {
            span = System.Xml.XmlConvert.ToTimeSpan(text.Trim());
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static string WindowState(LibraryTimedState state) => state switch
    {
        LibraryTimedState.Online => "online",
        LibraryTimedState.OnDisk => "on_disk",
        _ => "loaded",
    };
}

/// <summary>Request for <see cref="SetViewTimeTool"/>.</summary>
/// <param name="Time">'now', an ISO-8601 time, or an offset such as '+6h'; null with <paramref name="Live"/> or <paramref name="Tide"/>.</param>
/// <param name="Snap">'exact' (default) or 'nearest'.</param>
/// <param name="Map">A map id from list_maps, or null for the active map (Q6).</param>
/// <param name="Live">True goes Live, as 'now' does.</param>
/// <param name="Tide">'next_low_water' or 'next_high_water': the map's time chip jumps (split map step 3 D25).</param>
internal sealed record SetViewTimeRequest(string? Time, string? Snap, string? Map = null, bool? Live = null, string? Tide = null);

/// <summary>
/// Moves a map's view time (MCP <c>set_view_time</c>): to now (as the Now
/// button does, which then follows now), to an absolute time, by an offset
/// from that map's time, or to the next low or high water at the tide
/// station in its view. Without a map it moves the active map; while the
/// times are linked the others move with it (split map step 3 §2.10, Q6).
/// </summary>
internal sealed partial class SetViewTimeTool(IViewerTimelineController timeline)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "set_view_time";

    private readonly IViewerTimelineController _timeline = timeline ?? throw new ArgumentNullException(nameof(timeline));

    /// <summary>Applies the request.</summary>
    public async Task<ToolResult<TimelineStateDto>> InvokeAsync(SetViewTimeRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var nearest = request.Snap?.Trim().ToLowerInvariant() switch
        {
            null or "" or "exact" => false,
            "nearest" => true,
            _ => (bool?)null,
        };
        if (nearest is null)
            return ToolResult<TimelineStateDto>.Err(new InvalidArgument("snap", "expected 'exact' or 'nearest'"));

        var text = request.Time?.Trim() ?? string.Empty;
        var live = request.Live == true;
        var tide = request.Tide?.Trim().ToLowerInvariant();
        var given = (text.Length > 0 ? 1 : 0) + (live ? 1 : 0) + (string.IsNullOrEmpty(tide) ? 0 : 1);
        if (given != 1)
            return ToolResult<TimelineStateDto>.Err(new InvalidArgument("time", "give exactly one of time, live: true or tide"));
        var map = string.IsNullOrWhiteSpace(request.Map) ? null : request.Map.Trim();

        if (!string.IsNullOrEmpty(tide))
        {
            EncDotNet.S100.Tides.TideExtremeKind? kind = tide switch
            {
                "next_low_water" => EncDotNet.S100.Tides.TideExtremeKind.Low,
                "next_high_water" => EncDotNet.S100.Tides.TideExtremeKind.High,
                _ => null,
            };
            if (kind is null)
                return ToolResult<TimelineStateDto>.Err(new InvalidArgument("tide", "expected 'next_low_water' or 'next_high_water'"));
            return Result(await _timeline.JumpToTideAsync(map, kind.Value, ct).ConfigureAwait(false));
        }

        DateTime? target;
        if (live || string.Equals(text, "now", StringComparison.OrdinalIgnoreCase))
        {
            target = null;
        }
        else if (TryParseOffset(text, out var offset))
        {
            var current = await _timeline.GetStateAsync(ct).ConfigureAwait(false);
            DateTime? viewTime = map is null
                ? current.ViewTime
                : current.Maps.FirstOrDefault(m => m.Map == map) is { } named
                    ? named.Time
                    : null;
            if (map is not null && current.Maps.All(m => m.Map != map))
                return ToolResult<TimelineStateDto>.Err(new MapNotFound(map, [.. current.Maps.Select(m => m.Map)]));
            if (viewTime is not { } from)
                return ToolResult<TimelineStateDto>.Err(new ViewTimeNotApplied("no time-aware dataset is loaded"));
            target = from + offset;
        }
        else if (DateTime.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var absolute))
        {
            target = absolute;
        }
        else
        {
            return ToolResult<TimelineStateDto>.Err(new InvalidArgument(
                "time", "expected 'now', an ISO-8601 time, or an offset such as '+6h', '-30m' or '+1d'"));
        }

        return Result(await _timeline.SetViewTimeAsync(map, target, nearest.Value, ct).ConfigureAwait(false));
    }

    /// <summary>The tool result of a Timeline change.</summary>
    internal static ToolResult<TimelineStateDto> Result(ViewTimeOutcome outcome) =>
        outcome.Error is { } error
            ? ToolResult<TimelineStateDto>.Err(error)
            : outcome.Applied
                ? ToolResult<TimelineStateDto>.Ok(GetTimelineStateTool.ToDto(outcome.State))
                : ToolResult<TimelineStateDto>.Err(new ViewTimeNotApplied(outcome.Reason ?? "unknown"));

    /// <summary>Parses '+6h', '-30m', '+1d', '+90s', '+1.5h'.</summary>
    internal static bool TryParseOffset(string text, out TimeSpan offset)
    {
        offset = TimeSpan.Zero;
        var match = OffsetPattern().Match(text);
        if (!match.Success)
            return false;
        var amount = double.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture);
        if (match.Groups["sign"].Value == "-")
            amount = -amount;
        offset = match.Groups["unit"].Value switch
        {
            "s" => TimeSpan.FromSeconds(amount),
            "m" => TimeSpan.FromMinutes(amount),
            "h" => TimeSpan.FromHours(amount),
            _ => TimeSpan.FromDays(amount),
        };
        return true;
    }

    [GeneratedRegex(@"^(?<sign>[+-])(?<n>\d+(\.\d+)?)(?<unit>[smhd])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OffsetPattern();
}

// ---------------------------------------------------------------------------
// set_dataset_state
// ---------------------------------------------------------------------------

/// <summary>Request for <see cref="SetDatasetStateTool"/>.</summary>
internal sealed record SetDatasetStateRequest(string DatasetId, bool? Visible, double? Opacity, string? Order = null, string? Map = null);

/// <summary>
/// Shows or hides a loaded dataset and sets its opacity (MCP
/// <c>set_dataset_state</c>), as the Datasets list's eye icon does. With
/// neither value supplied it only reports the current state. With a map it
/// shows or hides the dataset in that map only, as a row's number chip does
/// (split map step 2 §2.7); opacity and order are global, so they can't be
/// paired with a map.
/// </summary>
internal sealed class SetDatasetStateTool(IViewerDatasetStateController datasets)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "set_dataset_state";

    private readonly IViewerDatasetStateController _datasets = datasets ?? throw new ArgumentNullException(nameof(datasets));

    /// <summary>Applies the request.</summary>
    public async Task<ToolResult<DatasetStateDto>> InvokeAsync(SetDatasetStateRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.DatasetId))
            return ToolResult<DatasetStateDto>.Err(new InvalidArgument("datasetId", "value is required; call list_datasets for the ids"));
        if (request.Opacity is { } opacity && (double.IsNaN(opacity) || opacity < 0 || opacity > 1))
            return ToolResult<DatasetStateDto>.Err(new InvalidArgument("opacity", "must be between 0 and 1"));
        var map = string.IsNullOrWhiteSpace(request.Map) ? null : request.Map.Trim();
        if (map is not null && request.Opacity is not null)
            return ToolResult<DatasetStateDto>.Err(new InvalidArgument("opacity", "is the same in every map, so it can't be set with map; call again without map"));
        if (map is not null && !string.IsNullOrWhiteSpace(request.Order))
            return ToolResult<DatasetStateDto>.Err(new InvalidArgument("order", "is the same in every map, so it can't be set with map; call again without map"));

        DatasetOrderMove? order = null;
        if (!string.IsNullOrWhiteSpace(request.Order))
        {
            var name = request.Order.Trim();
            if (!char.IsLetter(name[0]) || name.Contains(',') || !Enum.TryParse<DatasetOrderMove>(name, ignoreCase: true, out var move))
                return ToolResult<DatasetStateDto>.Err(new InvalidArgument("order", "must be 'up', 'down', 'front' or 'back'"));
            order = move;
        }

        var id = request.DatasetId.Trim();
        var result = await _datasets.SetStateAsync(id, map, request.Visible, request.Opacity, order, ct).ConfigureAwait(false);
        if (result.TryGetError(out var error))
            return ToolResult<DatasetStateDto>.Err(error);
        if (!result.TryGetValue(out var outcome))
            throw new InvalidOperationException("A tool result holds neither a value nor an error.");

        return ToolResult<DatasetStateDto>.Ok(new DatasetStateDto(
            outcome.Id,
            outcome.Spec,
            outcome.Visible,
            outcome.Opacity,
            outcome.PreviousVisible,
            outcome.PreviousOpacity,
            outcome.Visible != outcome.PreviousVisible || outcome.Opacity != outcome.PreviousOpacity
                || outcome.Position != outcome.PreviousPosition,
            outcome.Position,
            outcome.PreviousPosition,
            DatasetViewingGroupsDto.From(outcome.ViewingGroups),
            outcome.ShownIn));
    }
}

// ---------------------------------------------------------------------------
// select_dataset
// ---------------------------------------------------------------------------

/// <summary>Request for <see cref="SelectDatasetTool"/>.</summary>
internal sealed record SelectDatasetRequest(string DatasetId, string? Tab, int? TimeoutMs);

/// <summary>
/// Selects a loaded dataset in the Datasets panel and chooses the inspector
/// tab (MCP <c>select_dataset</c>), as the user does by clicking its row and a
/// tab. The selection drives the inspector and the map's validation overlay.
/// </summary>
internal sealed class SelectDatasetTool(IViewerDatasetStateController datasets)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "select_dataset";

    /// <summary>Default wait for a loading dataset's validation, in milliseconds.</summary>
    internal const int DefaultTimeoutMs = 10_000;

    /// <summary>Longest accepted wait, in milliseconds.</summary>
    internal const int MaxTimeoutMs = 120_000;

    private readonly IViewerDatasetStateController _datasets = datasets ?? throw new ArgumentNullException(nameof(datasets));

    /// <summary>Applies the request.</summary>
    public async Task<ToolResult<DatasetSelectionDto>> InvokeAsync(SelectDatasetRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.DatasetId))
            return ToolResult<DatasetSelectionDto>.Err(new InvalidArgument("datasetId", "value is required; call list_datasets for the ids"));

        DatasetInspectorTab? tab = null;
        if (!string.IsNullOrWhiteSpace(request.Tab))
        {
            tab = ParseTab(request.Tab);
            if (tab is null)
                return ToolResult<DatasetSelectionDto>.Err(new InvalidArgument("tab", "expected 'dataset' or 'layers'; findings are in the bottom dock's Validation tab (set_panel 'Validation')"));
        }

        var timeout = TimeSpan.FromMilliseconds(Math.Clamp(request.TimeoutMs ?? DefaultTimeoutMs, 0, MaxTimeoutMs));
        var id = request.DatasetId.Trim();
        var outcome = await _datasets.SelectAsync(id, tab, timeout, ct).ConfigureAwait(false);
        if (outcome is null)
            return ToolResult<DatasetSelectionDto>.Err(new DatasetNotFound(new DatasetId(id)));
        return ToolResult<DatasetSelectionDto>.Ok(ToDto(outcome));
    }

    /// <summary>Parses a tab name ('dataset', 'layers'; any casing), or null.</summary>
    internal static DatasetInspectorTab? ParseTab(string text) => text.Trim().ToLowerInvariant() switch
    {
        "dataset" => DatasetInspectorTab.Dataset,
        "layers" => DatasetInspectorTab.Layers,
        _ => null,
    };

    /// <summary>The MCP name of a validation state.</summary>
    internal static string StateName(DatasetValidationState state) => state switch
    {
        DatasetValidationState.Ready => "ready",
        DatasetValidationState.NoRulePack => "no_rule_pack",
        DatasetValidationState.Checking => "checking",
        DatasetValidationState.Failed => "failed",
        _ => "not_loaded",
    };

    internal static DatasetSelectionDto ToDto(DatasetSelectionOutcome outcome) => new(
        outcome.Id,
        outcome.Spec,
        outcome.PreviousId,
        outcome.Tab.ToString().ToLowerInvariant(),
        outcome.Deferred,
        new ValidationSummaryDto(
            StateName(outcome.ValidationState),
            outcome.Criticals + outcome.Errors + outcome.Warnings + outcome.Infos + outcome.Expected,
            outcome.Criticals,
            outcome.Errors,
            outcome.Warnings,
            outcome.Infos,
            outcome.Expected,
            outcome.Located,
            outcome.Message),
        [.. outcome.Workarounds.Select(PortrayalWorkaroundDto.From)]);
}

// ---------------------------------------------------------------------------
// list_notifications / dismiss_notification
// ---------------------------------------------------------------------------

/// <summary>Lists the notifications on screen (MCP <c>list_notifications</c>).</summary>
internal sealed class ListNotificationsTool(IViewerNotificationController notifications)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "list_notifications";

    private readonly IViewerNotificationController _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));

    /// <summary>Lists them.</summary>
    public async Task<ToolResult<NotificationListDto>> InvokeAsync(CancellationToken ct = default)
    {
        var list = await _notifications.ListAsync(ct).ConfigureAwait(false);
        return ToolResult<NotificationListDto>.Ok(new NotificationListDto(
            [.. list.Select(n => new NotificationDto(n.Id, n.Severity, n.Title, n.Message, n.CreatedUtc, n.Persistent, n.Actions, n.ErrorCode))]));
    }
}

/// <summary>Request for <see cref="DismissNotificationTool"/>.</summary>
internal sealed record DismissNotificationRequest(string? Id);

/// <summary>
/// Dismisses one notification, or all of them (MCP
/// <c>dismiss_notification</c>), as the user's × does.
/// </summary>
internal sealed class DismissNotificationTool(IViewerNotificationController notifications)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "dismiss_notification";

    private readonly IViewerNotificationController _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));

    /// <summary>Applies the request.</summary>
    public async Task<ToolResult<DismissNotificationsDto>> InvokeAsync(DismissNotificationRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Guid? id = null;
        if (!string.IsNullOrWhiteSpace(request.Id) && !string.Equals(request.Id.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            if (!Guid.TryParse(request.Id.Trim(), out var parsed))
                return ToolResult<DismissNotificationsDto>.Err(new InvalidArgument("id", "expected a notification id from list_notifications, or 'all'"));
            id = parsed;
        }

        var dismissed = await _notifications.DismissAsync(id, ct).ConfigureAwait(false);
        if (id is { } wanted && dismissed.Count == 0)
            return ToolResult<DismissNotificationsDto>.Err(new NotificationNotFound(wanted));
        return ToolResult<DismissNotificationsDto>.Ok(new DismissNotificationsDto(dismissed));
    }
}

// ---------------------------------------------------------------------------
// set_test_clock (only with --mcp-test-hooks)
// ---------------------------------------------------------------------------

/// <summary>Request for <see cref="SetTestClockTool"/>.</summary>
internal sealed record SetTestClockRequest(string? Now, string? Advance, bool? Freeze, bool? Reset, double? Rate);

/// <summary>
/// Moves, freezes, speeds up or resets operational time (MCP
/// <c>set_test_clock</c>). Registered only with <c>--mcp-test-hooks</c>.
/// </summary>
internal sealed class SetTestClockTool(AdjustableTimeProvider clock)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "set_test_clock";

    private readonly AdjustableTimeProvider _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    /// <summary>Applies the request.</summary>
    public ToolResult<TestClockDto> Invoke(SetTestClockRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var hasNow = !string.IsNullOrWhiteSpace(request.Now);
        var hasAdvance = !string.IsNullOrWhiteSpace(request.Advance);
        var reset = request.Reset == true;
        if ((hasNow ? 1 : 0) + (hasAdvance ? 1 : 0) + (reset ? 1 : 0) > 1)
            return ToolResult<TestClockDto>.Err(new InvalidArgument("now", "supply at most one of 'now', 'advance' and 'reset'"));

        if (request.Rate is { } rate && (!double.IsFinite(rate) || rate <= 0))
            return ToolResult<TestClockDto>.Err(new InvalidArgument("rate", "expected a number greater than 0"));
        if (reset && (request.Rate is not null || request.Freeze is not null))
            return ToolResult<TestClockDto>.Err(new InvalidArgument("reset", "can't be combined with 'rate' or 'freeze'"));

        DateTimeOffset? now = null;
        if (hasNow)
        {
            if (!DateTimeOffset.TryParse(request.Now, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
                return ToolResult<TestClockDto>.Err(new InvalidArgument("now", "expected an ISO-8601 time"));
            now = parsed.ToUniversalTime();
        }

        TimeSpan? advance = null;
        if (hasAdvance)
        {
            if (!SetViewTimeTool.TryParseOffset(request.Advance!.Trim(), out var delta))
                return ToolResult<TestClockDto>.Err(new InvalidArgument("advance", "expected an offset such as '+1h', '-30m' or '+2d'"));
            advance = delta;
        }

        if (reset)
            _clock.Reset();
        if (request.Rate is { } pace)
            _clock.SetRate(pace);

        // A time given without 'freeze' runs on from there.
        if (request.Freeze == true)
            _clock.Pause();
        else if (request.Freeze == false || now is not null)
            _clock.Resume();

        if (now is { } to)
            _clock.SetNow(to);
        else if (advance is { } forward && forward >= TimeSpan.Zero)
            _clock.Advance(forward);
        else if (advance is { } back)
            _clock.SetNow(_clock.GetUtcNow() + back);

        return ToolResult<TestClockDto>.Ok(new TestClockDto(
            _clock.GetUtcNow(), _clock.IsPaused, _clock.Offset.TotalSeconds, _clock.Rate));
    }
}

// ---------------------------------------------------------------------------
// step_time / set_timeline_view (#708, #715)
// ---------------------------------------------------------------------------

/// <summary>Request for <see cref="StepTimeTool"/>.</summary>
internal sealed record StepTimeRequest(string Direction, string? Unit, int? Count, string? Map = null);

/// <summary>Steps the Timeline as ‹ › and the arrow keys do (MCP <c>step_time</c>).</summary>
internal sealed class StepTimeTool(IViewerTimelineController timeline)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "step_time";

    private readonly IViewerTimelineController _timeline = timeline ?? throw new ArgumentNullException(nameof(timeline));

    /// <summary>Applies the request.</summary>
    public async Task<ToolResult<TimelineStateDto>> InvokeAsync(StepTimeRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var direction = request.Direction?.Trim().ToLowerInvariant() switch
        {
            "next" or "forward" or "+1" => +1,
            "previous" or "prev" or "back" or "-1" => -1,
            _ => 0,
        };
        if (direction == 0)
            return ToolResult<TimelineStateDto>.Err(new InvalidArgument("direction", "expected 'next' or 'previous'"));

        TimelineStepKind? kind = request.Unit?.Trim().ToLowerInvariant() switch
        {
            null or "" or "current" => null,
            "10min" or "ten_minutes" => TimelineStepKind.TenMinutes,
            "1h" or "hour" => TimelineStepKind.Hour,
            "6h" or "six_hours" => TimelineStepKind.SixHours,
            "1d" or "day" => TimelineStepKind.Day,
            "sample" => TimelineStepKind.Sample,
            "boundary" => TimelineStepKind.Boundary,
            "data" => TimelineStepKind.Data,
            _ => (TimelineStepKind)(-1),
        };
        if (kind is (TimelineStepKind)(-1))
            return ToolResult<TimelineStateDto>.Err(new InvalidArgument("unit", "expected 10min, 1h, 6h, 1d, sample, boundary, data or current"));

        var count = request.Count ?? 1;
        if (count is < 1 or > 1000)
            return ToolResult<TimelineStateDto>.Err(new InvalidArgument("count", "must be between 1 and 1000"));

        var map = string.IsNullOrWhiteSpace(request.Map) ? null : request.Map.Trim();
        return SetViewTimeTool.Result(await _timeline.StepAsync(map, kind, direction, count, ct).ConfigureAwait(false));
    }
}

/// <summary>Request for <see cref="SetTimeLinkTool"/>.</summary>
/// <param name="Linked">True links the maps' times.</param>
/// <param name="Offsets">Offsets from the active map by map id, as ISO 8601 durations ("PT6H12M"), or null.</param>
internal sealed record SetTimeLinkRequest(bool Linked, IReadOnlyDictionary<string, string>? Offsets);

/// <summary>
/// Links or unlinks the maps' times, as the Timeline's Link times does, and
/// sets offsets from the active map (MCP <c>set_time_link</c>, split map step 3 §2.10).
/// </summary>
internal sealed class SetTimeLinkTool(IViewerTimelineController timeline)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "set_time_link";

    private readonly IViewerTimelineController _timeline = timeline ?? throw new ArgumentNullException(nameof(timeline));

    /// <summary>Applies the request.</summary>
    public async Task<ToolResult<TimelineStateDto>> InvokeAsync(SetTimeLinkRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Dictionary<string, TimeSpan>? offsets = null;
        if (request.Offsets is { } given)
        {
            offsets = new Dictionary<string, TimeSpan>(StringComparer.Ordinal);
            foreach (var (map, text) in given)
            {
                if (!GetTimelineStateTool.TryParseDuration(text, out var offset))
                    return ToolResult<TimelineStateDto>.Err(new InvalidArgument("offsets", $"'{text}' for '{map}' isn't an ISO 8601 duration such as 'PT6H12M' or '-PT45M'"));
                offsets[map] = offset;
            }
        }

        return SetViewTimeTool.Result(await _timeline.SetTimeLinkAsync(request.Linked, offsets, ct).ConfigureAwait(false));
    }
}

/// <summary>Request for <see cref="SetTimelineViewTool"/>.</summary>
internal sealed record SetTimelineViewRequest(string? Preset, string? Zoom, string? Start, string? End, bool? InMapView = null, string? Layout = null, bool? ShowOnline = null);

/// <summary>Changes the window the Timeline's axis shows (MCP <c>set_timeline_view</c>).</summary>
internal sealed class SetTimelineViewTool(IViewerTimelineController timeline)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "set_timeline_view";

    private readonly IViewerTimelineController _timeline = timeline ?? throw new ArgumentNullException(nameof(timeline));

    /// <summary>Applies the request.</summary>
    public async Task<ToolResult<TimelineStateDto>> InvokeAsync(SetTimelineViewRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var hasWindow = !string.IsNullOrWhiteSpace(request.Start) || !string.IsNullOrWhiteSpace(request.End);
        var given = (string.IsNullOrWhiteSpace(request.Preset) ? 0 : 1) + (string.IsNullOrWhiteSpace(request.Zoom) ? 0 : 1) + (hasWindow ? 1 : 0);
        if (given > 1 || (given == 0 && request.InMapView is null && request.ShowOnline is null && string.IsNullOrWhiteSpace(request.Layout)))
            return ToolResult<TimelineStateDto>.Err(new InvalidArgument("preset", "supply at most one of preset, zoom, or start and end, and/or inMapView, showOnline or layout"));

        bool? strip = request.Layout?.Trim().ToLowerInvariant() switch
        {
            null or "" => null,
            "lanes" => false,
            "strip" => true,
            _ => (bool?)null,
        };
        if (strip is null && !string.IsNullOrWhiteSpace(request.Layout))
            return ToolResult<TimelineStateDto>.Err(new InvalidArgument("layout", "expected 'lanes' or 'strip'"));

        TimelineViewChange change;
        if (given == 0)
        {
            change = new TimelineViewChange(null, null, null);
        }
        else if (!string.IsNullOrWhiteSpace(request.Preset))
        {
            EncDotNet.S100.Viewer.ViewModels.TimelinePreset? preset = request.Preset.Trim().ToLowerInvariant() switch
            {
                "now_6h" or "now" => EncDotNet.S100.Viewer.ViewModels.TimelinePreset.NowSixHours,
                "today" => EncDotNet.S100.Viewer.ViewModels.TimelinePreset.Today,
                "next_48h" => EncDotNet.S100.Viewer.ViewModels.TimelinePreset.Next48Hours,
                "this_run" => EncDotNet.S100.Viewer.ViewModels.TimelinePreset.ThisRun,
                "in_view" => EncDotNet.S100.Viewer.ViewModels.TimelinePreset.InView,
                "all_loaded" or "all" => EncDotNet.S100.Viewer.ViewModels.TimelinePreset.AllLoaded,
                _ => null,
            };
            if (preset is null)
                return ToolResult<TimelineStateDto>.Err(new InvalidArgument("preset", "expected now_6h, today, next_48h, this_run, in_view or all_loaded"));
            change = new TimelineViewChange(preset, null, null);
        }
        else if (!string.IsNullOrWhiteSpace(request.Zoom))
        {
            var zoom = request.Zoom.Trim().ToLowerInvariant() switch { "in" => +1, "out" => -1, _ => 0 };
            if (zoom == 0)
                return ToolResult<TimelineStateDto>.Err(new InvalidArgument("zoom", "expected 'in' or 'out'"));
            change = new TimelineViewChange(null, zoom, null);
        }
        else
        {
            if (!TryParseUtc(request.Start, out var start) || !TryParseUtc(request.End, out var end) || end <= start)
                return ToolResult<TimelineStateDto>.Err(new InvalidArgument("start", "supply ISO-8601 start and end, end after start"));
            change = new TimelineViewChange(null, null, (start, end));
        }

        change = change with { InMapView = request.InMapView, CollapsedToStrip = strip, ShowOnline = request.ShowOnline };
        var outcome = await _timeline.SetViewAsync(change, ct).ConfigureAwait(false);
        return outcome.Applied
            ? ToolResult<TimelineStateDto>.Ok(GetTimelineStateTool.ToDto(outcome.State))
            : ToolResult<TimelineStateDto>.Err(new ViewTimeNotApplied(outcome.Reason ?? "unknown"));
    }

    private static bool TryParseUtc(string? text, out DateTime value) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out value);
}
