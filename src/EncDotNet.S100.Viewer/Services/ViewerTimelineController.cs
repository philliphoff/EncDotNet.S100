using EncDotNet.S100.Tides;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Tides;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Default <see cref="IViewerTimelineController"/> over the viewer's
/// active map's time (<see cref="ActiveViewTime"/>), <see cref="TimelineViewModel"/> and
/// <see cref="DatasetsViewModel"/>.
/// </summary>
internal sealed class ViewerTimelineController : IViewerTimelineController
{
    private readonly ActiveViewTime _time;
    private readonly MapTimes _times;
    private readonly TimelineViewModel _timeline;
    private readonly DatasetsViewModel _datasets;
    private readonly ITidePredictionsInView _tides;
    private readonly TimeProvider _clock;
    private readonly Func<Action, Task> _dispatch;

    /// <summary>Creates the controller.</summary>
    /// <param name="time">The active map's time; its <see cref="FollowedViewTime.Times"/> are every map's.</param>
    /// <param name="timeline">The Timeline.</param>
    /// <param name="datasets">The Datasets list.</param>
    /// <param name="tides">The tide station in a map's view, for the low and high water jumps.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="dispatch">Runs an action on the UI thread.</param>
    public ViewerTimelineController(
        ActiveViewTime time,
        TimelineViewModel timeline,
        DatasetsViewModel datasets,
        ITidePredictionsInView tides,
        TimeProvider clock,
        Func<Action, Task> dispatch)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(datasets);
        ArgumentNullException.ThrowIfNull(tides);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(dispatch);
        _time = time;
        _times = time.Times;
        _timeline = timeline;
        _datasets = datasets;
        _tides = tides;
        _clock = clock;
        _dispatch = dispatch;
    }

    /// <inheritdoc />
    public async Task<ViewerTimelineState> GetStateAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ViewerTimelineState? state = null;
        await _dispatch(() => state = Snapshot()).ConfigureAwait(false);
        return state!;
    }

    /// <inheritdoc />
    public Task<ViewTimeOutcome> SetViewTimeAsync(string? map, DateTime? time, bool snapToNearestSample, CancellationToken ct = default) =>
        RunAsync(map, ct, target => Apply(target, time, snapToNearestSample));

    /// <inheritdoc />
    public Task<ViewTimeOutcome> JumpToTideAsync(string? map, TideExtremeKind kind, CancellationToken ct = default) =>
        RunAsync(map, ct, target =>
        {
            if (!_times.Range.HasViewTime || _times.TimeOf(target) is not { } at)
                return "no time-aware dataset is loaded";
            var view = target is { } id ? _times.Views.Find(id.Value) : _times.Views.Active;
            if (_tides.StationFor(TimelineMapScope.ViewOf(view?.Viewport.Current)) is not { } station)
                return "no tide station is in reach of the map's view (or tide predictions are off)";
            var next = station.Predictor.FindExtremes(at, at + MapTimeViewModel.TideSearchSpan)
                .Where(e => e.Kind == kind && e.Time > at)
                .Select(e => (TideExtreme?)e)
                .FirstOrDefault();
            if (next is null)
                return kind == TideExtremeKind.Low ? "the station predicts no low water in the next two days" : "the station predicts no high water in the next two days";
            _times.SetTimeAlone(target, next.Value.Time);
            return null;
        });

    /// <inheritdoc />
    public Task<ViewTimeOutcome> StepAsync(string? map, TimelineStepKind? kind, int direction, int count, CancellationToken ct = default) =>
        RunAsync(map, ct, target =>
        {
            if (!_time.Range.IsActive)
                return "no time-aware dataset is loaded";
            var step = kind ?? _timeline.StepKind;
            var moved = 0;
            for (; moved < count; moved++)
            {
                // A step of the active map goes through the Timeline, as ‹ › do.
                if (target is null || target == _times.ActiveMap)
                {
                    if (_timeline.StepTarget(step, direction) is null)
                        break;
                    _timeline.StepBy(direction, kind);
                }
                else if (_times.TimeOf(target) is { } from && _timeline.StepTarget(step, direction, from) is { } to)
                {
                    _times.SetTime(target, to);
                }
                else
                {
                    break;
                }
            }
            return moved == 0
                ? direction > 0 ? "there is nothing later to step to" : "there is nothing earlier to step to"
                : null;
        });

    /// <inheritdoc />
    public async Task<ViewTimeOutcome> SetTimeLinkAsync(bool linked, IReadOnlyDictionary<string, TimeSpan>? offsets, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        string? reason = null;
        EncDotNet.S100.Datasets.Pipelines.Query.ToolError? error = null;
        ViewerTimelineState? state = null;
        await _dispatch(() =>
        {
            var resolved = new Dictionary<MapViewId, TimeSpan>();
            foreach (var (map, offset) in offsets ?? new Dictionary<string, TimeSpan>())
            {
                if (_times.Views.Find(map) is not { } view)
                {
                    error = NotFound(map);
                    break;
                }
                if (view.Id == _times.ActiveMap && offset != TimeSpan.Zero)
                {
                    error = new EncDotNet.S100.Datasets.Pipelines.Query.InvalidArgument(
                        "offsets", $"'{map}' is the active map, which the offsets are from; give it no offset or zero");
                    break;
                }
                resolved[view.Id] = offset;
            }

            if (error is null)
            {
                if (resolved.Count > 0 && !_times.Range.HasViewTime)
                {
                    reason = "no time-aware dataset is loaded";
                }
                else
                {
                    _times.SetLinked(linked);
                    if (resolved.Count > 0)
                        _times.SetOffsets(resolved);
                }
            }
            state = Snapshot();
        }).ConfigureAwait(false);
        return new ViewTimeOutcome(reason is null && error is null, reason, state!) { Error = error };
    }

    /// <inheritdoc />
    public async Task<ViewTimeOutcome> SetViewAsync(TimelineViewChange change, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        ct.ThrowIfCancellationRequested();
        string? reason = null;
        ViewerTimelineState? state = null;
        await _dispatch(() =>
        {
            var windowed = change.Preset is not null || change.Zoom is not null || change.Window is not null;
            if (change.InMapView is not null && !_timeline.IsInMapViewAvailable)
                reason = "the map view is not available";
            else if (change.ShowOnline is not null && !_timeline.IsShowOnlineAvailable)
                reason = "the Library is not available";
            else if (windowed && !_time.Range.IsActive)
                reason = "no time-aware dataset is loaded";
            else
            {
                // Lanes and the filter first: the filter decides what a preset spans.
                if (change.CollapsedToStrip is { } strip)
                    _timeline.IsCollapsedToStrip = strip;
                if (change.InMapView is { } inMapView)
                    _timeline.IsInMapView = inMapView;
                if (change.ShowOnline is { } showOnline)
                    _timeline.ShowOnline = showOnline;
                if (change.Preset is { } preset && !_timeline.ApplyPreset(preset))
                    reason = preset == TimelinePreset.InView ? "no layer is in the map view" : "there is no run to show";
                else if (change.Zoom is { } zoom)
                    _timeline.ZoomBy(zoom > 0 ? 0.5 : 2);
                else if (change.Window is { } window)
                    _timeline.SetWindow(window.Start, window.End);
            }
            state = Snapshot();
        }).ConfigureAwait(false);
        return new ViewTimeOutcome(reason is null, reason, state!);
    }

    /// <summary>Resolves the map on the UI thread, applies <paramref name="work"/> there and snapshots the result.</summary>
    private async Task<ViewTimeOutcome> RunAsync(string? map, CancellationToken ct, Func<MapViewId?, string?> work)
    {
        ct.ThrowIfCancellationRequested();
        string? reason = null;
        EncDotNet.S100.Datasets.Pipelines.Query.ToolError? error = null;
        ViewerTimelineState? state = null;
        await _dispatch(() =>
        {
            if (string.IsNullOrWhiteSpace(map))
                reason = work(null);
            else if (_times.Views.Find(map) is { } view)
                reason = work(view.Id);
            else
                error = NotFound(map);
            state = Snapshot();
        }).ConfigureAwait(false);
        return new ViewTimeOutcome(reason is null && error is null, reason, state!) { Error = error };
    }

    private EncDotNet.S100.Datasets.Pipelines.Query.MapNotFound NotFound(string map) => new(map, _times.Views.MapIds());

    private string? Apply(MapViewId? map, DateTime? time, bool snapToNearestSample)
    {
        if (!_time.Range.IsActive)
            return "no time-aware dataset is loaded";

        if (time is null)
        {
            // Go live through the Timeline's own command, as the user does;
            // already live is already there. Another map goes live itself.
            if (map is null || map == _times.ActiveMap)
            {
                if (_timeline.NowCommand.CanExecute(null))
                    _timeline.NowCommand.Execute(null);
            }
            else
            {
                _times.GoLive(map);
            }
            return null;
        }

        var target = time.Value;
        var samples = _time.Range.AllSamples;
        if (snapToNearestSample && samples.Count > 0)
            target = samples.MinBy(sample => (sample - target).Duration());
        _times.SetTime(map, target);
        return null;
    }

    private IReadOnlyList<MapTimeState> Maps()
    {
        var order = _timeline.PaneMaps is { Count: > 0 } panes
            ? panes
            : [.. _times.Views.All.Select(v => v.Id)];
        var active = _times.ActiveMap;
        return
        [
            .. order.Select(map => new MapTimeState(
                map.Value,
                map == active,
                _times.TimeOf(map),
                _times.ModeOf(map) == TimeMode.Live,
                _times.LiveOffsetOf(map),
                map == active || !_times.Range.HasViewTime ? TimeSpan.Zero : _times.OffsetOf(map))),
        ];
    }

    // For the MCP tools, so its texts are in English.
    private ViewerTimelineState Snapshot() => Strings.InEnglish(ReadSnapshot);

    private ViewerTimelineState ReadSnapshot()
    {
        var viewTime = _time.Time;
        var layers = _datasets.Entries
            .Where(entry => entry.HasTimeSteps)
            .Select(entry => Layer(entry, viewTime))
            .ToArray();
        return new ViewerTimelineState(
            Active: _time.Range.IsActive,
            Now: _clock.GetUtcNow().UtcDateTime,
            ViewTime: viewTime,
            FollowingNow: _time.Mode == TimeMode.Live,
            Minimum: _time.Range.MinTime,
            Maximum: _time.Range.MaxTime,
            SampleCount: _time.Range.AllSamples.Count,
            Coverage: _time.Range.CoverageSegments,
            Runs: _timeline.Runs,
            NowInCoverage: _timeline.IsNowInCoverage,
            ForecastEnded: _timeline.IsForecastEnded,
            Readout: _timeline.CurrentTimeLabel,
            Summary: _timeline.RangeLabel,
            Layers: layers)
        {
            WindowStart = _timeline.VisibleStart,
            WindowEnd = _timeline.VisibleEnd,
            Preset = _timeline.PresetLabel,
            Step = _timeline.StepKind,
            StepDriver = _timeline.Driver?.Name,
            Gaps = _timeline.AxisGaps,
            InMapView = _timeline.IsInMapView,
            ShowOnline = _timeline.ShowOnline,
            CollapsedToStrip = _timeline.IsCollapsedToStrip,
            Lanes = Lanes(),
            Passage = Passage(),
            FollowPassage = _timeline.Passage?.IsFollowing == true,
            TimeLinked = _times.IsLinked,
            Maps = Maps(),
            TidePredictions = _timeline.TidePredictions is { HasLane: true, StationId: { } stationId } tides
                ? new TimelineTidePredictionsState(stationId, tides.StationText, tides.Marks)
                : null,
            Offset = _timeline.OffsetText,
            Message = _timeline.HasStatusMessage ? _timeline.StatusMessage : null,
            MessageAction = _timeline.HasStatusAction ? _timeline.StatusActionText : null,
        };
    }

    private TimelinePassageState? Passage()
    {
        if (_timeline.Passage is not { HasLanes: true, Departure: { } departure, Arrival: { } arrival, Verdict: { } verdict } p)
            return null;
        return new TimelinePassageState(
            departure,
            arrival,
            p.MinimumTime,
            verdict,
            p.IsStale,
            p.PassageStart,
            p.PassageEnd,
            double.IsFinite(p.MinimumPosition) ? p.MinimumPosition : null,
            p.CanFollow)
        {
            DeparturePosition = p.HasWindow ? p.DeparturePosition : null,
            Windows = p.HasWindow ? p.ReadWindowSub() : null,
            Segments = p.HasWindow ? p.WindowSegments : [],
        };
    }

    private TimelineLaneState[] Lanes()
    {
        string Id(TimelineLaneViewModel lane) =>
            lane.Dataset is { } dataset
                ? _datasets.Entries.FirstOrDefault(e => e.Id.Value == lane.DatasetId)?.DisplayName ?? dataset.Name
                : lane.Key;
        TimelineLaneState State(TimelineLaneViewModel lane, string group, bool listed) =>
            new(Id(lane), lane.Code, group, listed, lane.IsInMapView, lane.IsExpired, _timeline.ReadLaneTexts(lane).LayerTime)
            {
                Library = lane.IsKnown,
                NewRun = lane.IsNewRun,
                Windows = [.. lane.Entries.Select(e => new TimelineLibraryWindow(e.ItemId, e.State, e.Start, e.End, e.Run, e.IsNewRun, e.IsExpired))],
                Sub = _timeline.ReadLaneTexts(lane).Sub,
                Issued = lane.Marks.Any(m => m.Kind == TimelineLaneMarkKind.Issued) ? lane.Dataset?.IssueTime : null,
                NextIssue = lane.Marks.Any(m => m.Kind == TimelineLaneMarkKind.NextIssue) ? lane.Dataset?.NextIssueTime : null,
                StepTicks = lane.Marks.Count(m => m.Kind == TimelineLaneMarkKind.Step),
                ShownIn = lane.HasChips ? [.. lane.Chips.Select(c => c.Map.Value)] : null,
                Dimmed = lane.IsDimmed,
            };
        var listed = _timeline.LaneGroups.SelectMany(g => g.Lanes.Select(lane => State(lane, TimelineViewModel.GroupTitle(g.Key), true)));
        var folded = _timeline.HasOutsideLanes
            ? _timeline.OutsideLanes.Select(lane => State(lane, TimelineViewModel.GroupTitle(lane.Spec), false))
            : [];
        return [.. listed, .. folded];
    }

    private static TimelineLayerState Layer(DatasetEntry entry, DateTime? viewTime)
    {
        var samples = entry.AvailableTimes ?? [];
        DateTime? previous = null;
        DateTime? next = null;
        if (viewTime is { } at)
        {
            foreach (var sample in samples)
            {
                if (sample <= at && (previous is null || sample > previous))
                    previous = sample;
                else if (sample > at && (next is null || sample < next))
                    next = sample;
            }
        }
        return new TimelineLayerState(
            Id: entry.DisplayName,
            Spec: entry.ProductSpec,
            // A lane shows while any pane draws the dataset (split map D20).
            Visible: entry.IsVisibleAnywhere,
            DrawnTime: entry.CurrentTime,
            PreviousSample: previous,
            NextSample: next,
            SampleCount: samples.Count)
        {
            Time = entry.LayerTime?.EnglishText ?? entry.LayerTime?.Text,
            Hidden = entry.IsLayerHidden,
            Drawing = entry.IsLayerDrawing,
            StaleHours = entry.LayerTime?.StaleAge is { } age ? (int)age.TotalHours : null,
            Tag = entry.IsLayerWarning ? entry.LayerTagText : null,
        };
    }
}
