using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The Timeline's lanes and its In map view filter (#710, handoff Part E):
/// one lane per loaded time-aware layer, grouped by product, on the shared
/// axis; with the filter on only the layers in the map view are listed and
/// set the axis, the rest fold into one row.
/// </summary>
internal sealed partial class TimelineViewModel
{
    /// <summary>Above this many lanes the In map view filter starts on (handoff E4).</summary>
    internal const int InMapViewDefaultThreshold = 6;

    private static readonly Color OtherProductColor = Color.Parse("#52525B");

    // Titles are looked up when shown: the MCP tools read them in English.
    private static readonly Dictionary<string, (Func<string> Title, Color Color, int Order)> Products = new(StringComparer.OrdinalIgnoreCase)
    {
        ["S-111"] = (static () => Strings.TimelinePanel_ProductS111, Color.Parse("#2563EB"), 0),
        ["S-104"] = (static () => Strings.TimelinePanel_ProductS104, Color.Parse("#0E7490"), 1),
        ["S-411"] = (static () => Strings.TimelinePanel_ProductS411, Color.Parse("#7C3AED"), 2),
        ["S-412"] = (static () => Strings.TimelinePanel_ProductS412, Color.Parse("#C2410C"), 3),
        ["S-413"] = (static () => Strings.TimelinePanel_ProductS413, Color.Parse("#4D7C0F"), 4),

        // Vector weather (vector-weather.md §6.5): the "other" lane colour, as
        // weather lanes have, under a group named for the product rather than
        // the spec (GroupTitles). Tropical cyclones (#1297) go beside it.
        [LayerTimes.TropicalCycloneSpec] = (static () => string.Empty, OtherProductColor, 19),
        [LayerTimes.SurfaceAnalysisSpec] = (static () => string.Empty, OtherProductColor, 20),
    };

    /// <summary>Groups titled in full, not "spec title": the vector weather products.</summary>
    private static readonly Dictionary<string, Func<string>> GroupTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        [LayerTimes.TropicalCycloneSpec] = static () => Strings.TimelinePanel_GroupTropicalCyclones,
        [LayerTimes.SurfaceAnalysisSpec] = static () => Strings.TimelinePanel_GroupSurfaceAnalysis,
    };


    private ITimelineMapScope? _scope;
    private ITimelinePanes? _panes;
    private bool? _inMapViewChoice;
    private bool _collapsedToStrip;
    private bool _outsideExpanded;
    private string _laneStructure = string.Empty;
    private string _inViewKey = string.Empty;
    private readonly Dictionary<string, TimelineLaneViewModel> _lanes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _collapsedGroups = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<TimelineLaneViewModel> _outsideLanes = [];
    private IReadOnlyList<NormalizedCoverageBand> _outsideBands = [];
    private TimelineLaneViewModel? _hoveredLane;

    private void InitializeLanes(ITimelineMapScope? scope, ILibraryTimeSource? library)
    {
        _scope = scope;
        InitializeLibrary(library);
        ToggleInMapViewCommand = new RelayCommand(() => IsInMapView = !IsInMapView, () => IsInMapViewAvailable);
        ToggleStripCommand = new RelayCommand(() => IsCollapsedToStrip = !IsCollapsedToStrip);
        ToggleOutsideCommand = new RelayCommand(() => IsOutsideExpanded = !IsOutsideExpanded);
        if (_scope is not null)
            _scope.Changed += OnMapScopeChanged;
    }

    /// <summary>
    /// Follows the map panes (split map step 2 §2.6, D20): each lane gets the
    /// number chips of the panes that draw it, and is dimmed when the active
    /// pane doesn't. The lane order doesn't depend on the panes, so switching
    /// the active pane never reflows the dock.
    /// </summary>
    /// <param name="panes">The panes and which of them draw each dataset.</param>
    internal void AttachPanes(ITimelinePanes panes)
    {
        ArgumentNullException.ThrowIfNull(panes);
        if (_panes is not null)
        {
            _panes.Changed -= UpdateLanePanes;
            _panes.Changed -= UpdateCursors;
        }
        _panes = panes;
        _panes.Changed += UpdateLanePanes;
        _panes.Changed += UpdateCursors;
        UpdateLanePanes();
        UpdateCursors();
    }

    /// <summary>
    /// The panes' maps in reading order, or <see langword="null"/> before the
    /// window attaches its panes (<see cref="AttachPanes"/>).
    /// </summary>
    internal IReadOnlyList<MapViewId>? PaneMaps => _panes is { } panes ? [.. panes.Panes.Select(p => p.Map)] : null;

    /// <summary>Refreshes every lane's pane chips and dimming.</summary>
    private void UpdateLanePanes()
    {
        foreach (var lane in _lanes.Values)
            UpdateLanePanes(lane);
    }

    private void UpdateLanePanes(TimelineLaneViewModel lane)
    {
        if (_panes is null || lane.DatasetId is not { } id)
        {
            lane.Chips = [];
            lane.IsDimmed = false;
            return;
        }

        var panes = _panes.Panes;
        var active = _panes.Active;
        lane.IsDimmed = active is { } map && !_panes.Draws(id, map);
        lane.Chips = panes.Count < 2
            ? []
            : [.. panes
                .Where(p => _panes.Draws(id, p.Map))
                .Select(p => new TimelineLaneChip(
                    p.Map,
                    p.Number,
                    p.Map == active,
                    string.Format(CultureInfo.CurrentCulture, Strings.SplitMap_PaneLabelFormat, p.Number),
                    string.Format(CultureInfo.CurrentCulture, Strings.Timeline_LaneDrawnInFormat, p.Title)))];
    }

    /// <summary>The lanes in scope, by product.</summary>
    public ObservableCollection<TimelineLaneGroupViewModel> LaneGroups { get; } = [];

    /// <summary>The lanes outside the map view, folded into one row while the filter is on.</summary>
    public IReadOnlyList<TimelineLaneViewModel> OutsideLanes => _outsideLanes;

    /// <summary>True when some lanes lie outside the map view and are folded.</summary>
    public bool HasOutsideLanes => IsFiltering && _outsideLanes.Count > 0;

    /// <summary>"12 more outside the map view".</summary>
    public string OutsideLabel => Strings.TimelinePanel_OutsideMapView.Format(_outsideLanes.Count);

    /// <summary>The folded lanes' data, as one grey band.</summary>
    public IReadOnlyList<NormalizedCoverageBand> OutsideBands => _outsideBands;

    /// <summary>True when the folded lanes are listed under their row.</summary>
    public bool IsOutsideExpanded
    {
        get => _outsideExpanded;
        set => SetProperty(ref _outsideExpanded, value);
    }

    /// <summary>Lists or folds the lanes outside the map view.</summary>
    public ICommand ToggleOutsideCommand { get; private set; } = null!;

    /// <summary>True when the dock shows the strip only (handoff E6; remembered).</summary>
    public bool IsCollapsedToStrip
    {
        get => _collapsedToStrip;
        set
        {
            if (!SetProperty(ref _collapsedToStrip, value))
                return;
            OnPropertyChanged(nameof(ShowLanes));
            OnPropertyChanged(nameof(StripToggleLabel));
        }
    }

    /// <summary>True when the lanes are shown under the summary row.</summary>
    public bool ShowLanes => IsActive && !IsCollapsedToStrip;

    /// <summary>The dock header's toggle: "Collapse to strip" or "Show lanes".</summary>
    public string StripToggleLabel => IsCollapsedToStrip ? Strings.TimelinePanel_ShowLanes : Strings.TimelinePanel_CollapseToStrip;

    /// <summary>Switches between lanes and the strip.</summary>
    public ICommand ToggleStripCommand { get; private set; } = null!;

    /// <summary>True when the map can say which layers are in view.</summary>
    public bool IsInMapViewAvailable => _scope is not null;

    /// <summary>
    /// The In map view filter: the user's choice, else on when there are more
    /// than <see cref="InMapViewDefaultThreshold"/> lanes (handoff E4).
    /// </summary>
    public bool IsInMapView
    {
        get => IsInMapViewAvailable && (_inMapViewChoice ?? LaneCount > InMapViewDefaultThreshold);
        set
        {
            if (!IsInMapViewAvailable || IsInMapView == value && _inMapViewChoice is not null)
                return;
            _inMapViewChoice = value;
            OnPropertyChanged();
            RebuildAxis();
            RaiseSteps();
            RaiseNow();
        }
    }

    /// <summary>Turns the In map view filter on or off.</summary>
    public ICommand ToggleInMapViewCommand { get; private set; } = null!;

    /// <summary>True when the filter is on and the map view is known.</summary>
    private bool IsFiltering => IsInMapView;

    /// <summary>The summary row's label: "In map view" or "All loaded".</summary>
    public string SummaryLabel => IsFiltering ? Strings.TimelinePanel_InMapView : Strings.TimelinePanel_PresetAllLoaded;

    /// <summary>"2 of 14 layers in map view", or null while the filter is off.</summary>
    private string? InMapViewCount =>
        IsFiltering
            ? Strings.TimelinePanel_InMapViewCount.Format(_service.TimedDatasets.Count, ScopedDatasets.Count)
            : null;

    /// <summary>The lane key of a dataset: its session id, else its name.</summary>
    private static string LaneKey(MapsuiMapTimedDataset dataset) => dataset.DatasetId ?? dataset.Name;

    /// <summary>True unless the map says the dataset lies outside the view.</summary>
    private bool IsInView(MapsuiMapTimedDataset dataset) =>
        _scope is null || dataset.DatasetId is not { } id || _scope.IsInMapView(id) != false;

    /// <summary>The layers the filter keeps: those in the map view, or every layer while it is off.</summary>
    internal IReadOnlyList<MapsuiMapTimedDataset> ScopedDatasets =>
        IsFiltering ? [.. _service.TimedDatasets.Where(IsInView)] : _service.TimedDatasets;

    /// <summary>
    /// The layers that set the axis: those the filter keeps, or every layer
    /// when none is in the map view (an empty axis helps nobody).
    /// </summary>
    private IReadOnlyList<MapsuiMapTimedDataset> AxisDatasets
    {
        get
        {
            var scoped = ScopedDatasets;
            return scoped.Count > 0 ? scoped : _service.TimedDatasets;
        }
    }

    /// <summary>True when the axis follows a subset of the layers.</summary>
    private bool IsAxisScoped => IsFiltering && AxisDatasets.Count < _service.TimedDatasets.Count;

    /// <summary>
    /// The range of the layers that set the axis, widened by the Library data
    /// shown with them (#711).
    /// </summary>
    private (DateTime Min, DateTime Max)? AxisRange
    {
        get
        {
            (DateTime Min, DateTime Max)? range;
            if (!IsAxisScoped)
            {
                range = _service.MinTime is { } min && _service.MaxTime is { } max ? (min, max) : null;
            }
            else
            {
                var datasets = AxisDatasets;
                range = (datasets.Min(d => d.First), datasets.Max(d => d.Last));
            }
            if (range is not { } loaded)
                return null;
            foreach (var window in KnownWindows())
                loaded = (window.Start < loaded.Min ? window.Start : loaded.Min, window.End > loaded.Max ? window.End : loaded.Max);
            return loaded;
        }
    }

    /// <summary>The coverage that lays out the axis: the layers in scope and the Library data shown, merged.</summary>
    private IReadOnlyList<CoverageSegment> AxisCoverage
    {
        get
        {
            var loaded = IsAxisScoped ? Merge(AxisDatasets.SelectMany(Segments)) : _service.CoverageSegments;
            var known = KnownWindows().ToArray();
            return known.Length == 0 ? loaded : Merge(loaded.Concat(known));
        }
    }

    /// <summary>The windows in which a dataset draws.</summary>
    private static IEnumerable<CoverageSegment> Segments(MapsuiMapTimedDataset dataset) =>
        dataset.Coverage.Count > 0
            ? dataset.Coverage.Select(c => new CoverageSegment(c.Start, c.End))
            : [new CoverageSegment(dataset.First, dataset.Last)];

    /// <summary>Sorts and merges overlapping segments.</summary>
    private static CoverageSegment[] Merge(IEnumerable<CoverageSegment> segments)
    {
        var merged = new List<CoverageSegment>();
        foreach (var segment in segments.OrderBy(s => s.Start))
        {
            if (merged.Count > 0 && segment.Start <= merged[^1].End)
            {
                if (segment.End > merged[^1].End)
                    merged[^1] = merged[^1] with { End = segment.End };
            }
            else
            {
                merged.Add(segment);
            }
        }
        return [.. merged];
    }

    /// <summary>
    /// The map view moved (or a footprint became known): re-filter, without
    /// moving the view time (scenario 5), when the set of layers in view changed.
    /// </summary>
    private void OnMapScopeChanged()
    {
        var key = string.Join('|', _service.TimedDatasets.Where(IsInView).Select(LaneKey))
            + "#" + (ShowOnline ? string.Join('|', LibraryEntries.Where(IsInView).Select(e => e.ItemId)) : string.Empty);
        if (key == _inViewKey)
            return;
        _inViewKey = key;
        if (IsFiltering)
        {
            RebuildAxis();
            RaiseSteps();
            RaiseNow();
        }
        else
        {
            RebuildLanes();
        }
    }

    /// <summary>Highlights the hovered lane's footprint on the map (handoff E4); null clears it.</summary>
    internal void HoverLane(TimelineLaneViewModel? lane)
    {
        if (ReferenceEquals(lane, _hoveredLane))
            return;
        _hoveredLane = lane;
        HighlightLane(lane);
    }

    /// <summary>
    /// Rebuilds the lanes from the loaded layers and the axis: their groups
    /// when the set of lanes changed, and every lane's bands.
    /// </summary>
    private void RebuildLanes()
    {
        var datasets = _service.TimedDatasets;
        var axis = _axis;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var lanes = new List<(TimelineLaneViewModel Lane, bool InScope)>();
        var filtering = IsFiltering;
        foreach (var dataset in datasets
            .OrderBy(d => Product(d.ProductSpec).Order)
            .ThenBy(d => d.ProductSpec, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
        {
            var key = LaneKey(dataset);
            if (!seen.Add(key))
                continue;
            if (!_lanes.TryGetValue(key, out var lane))
            {
                lane = new TimelineLaneViewModel(key, dataset, dataset.ProductSpec ?? string.Empty, Product(dataset.ProductSpec).Color, _view.SetTime, _library);
                _lanes[key] = lane;
            }
            lane.Dataset = dataset;
            lane.IsInMapView = _scope is not null && dataset.DatasetId is { } id ? _scope.IsInMapView(id) : null;
            var (bands, pastBands) = LaneBands(axis, dataset);
            lane.Bands = bands;
            lane.PastBands = pastBands;
            lane.Marks = axis is null ? [] : LaneMarks(axis, dataset);
            lane.Gaps = _gaps;
            UpdateLanePanes(lane);
            lanes.Add((lane, !filtering || IsInView(dataset)));
        }

        // Library data: linked to the loaded lanes, or lanes of their own (#711).
        LinkLibrary([.. lanes.Select(l => l.Lane)], lanes, seen);
        var ordered = lanes
            .OrderBy(l => Product(l.Lane.Spec).Order)
            .ThenBy(l => l.Lane.Spec, StringComparer.OrdinalIgnoreCase)
            .ThenBy(l => l.Lane.IsKnown)
            .ToArray();
        var inScope = ordered.Where(l => l.InScope).Select(l => l.Lane).ToList();
        var outside = ordered.Where(l => !l.InScope).Select(l => l.Lane).ToList();
        foreach (var stale in _lanes.Keys.Where(k => !seen.Contains(k)).ToArray())
            _lanes.Remove(stale);

        var structure = string.Join('|', inScope.Select(l => l.Key)) + "#" + string.Join('|', outside.Select(l => l.Key));
        if (structure != _laneStructure)
        {
            _laneStructure = structure;
            LaneGroups.Clear();
            foreach (var group in inScope.GroupBy(l => l.Spec, StringComparer.OrdinalIgnoreCase))
            {
                LaneGroups.Add(new TimelineLaneGroupViewModel(
                    group.Key,
                    GroupTitle(group.Key),
                    [.. group],
                    !_collapsedGroups.Contains(group.Key),
                    (key, expanded) =>
                    {
                        if (expanded)
                            _collapsedGroups.Remove(key);
                        else
                            _collapsedGroups.Add(key);
                    }));
            }
            _outsideLanes = outside;
        }
        _outsideBands = axis is null || outside.Count == 0
            ? []
            : axis.BandsFor(Merge(outside.SelectMany(LaneSegments)));

        UpdateLaneTimes();
        UpdateLaneProgress();
        OnPropertyChanged(nameof(OutsideLanes));
        OnPropertyChanged(nameof(HasOutsideLanes));
        OnPropertyChanged(nameof(OutsideLabel));
        OnPropertyChanged(nameof(OutsideBands));
        OnPropertyChanged(nameof(IsInMapView));
        OnPropertyChanged(nameof(SummaryLabel));
        OnPropertyChanged(nameof(ShowLanes));
    }

    /// <summary>Refreshes every lane's label, layer time and Expired tag.</summary>
    private void UpdateLaneTimes()
    {
        if (_lanes.Count == 0)
            return;
        var format = ActiveFormat;
        var now = Now;
        foreach (var lane in _lanes.Values)
        {
            if (lane.Dataset is not { } dataset)
            {
                UpdateKnownLane(lane, format);
                UpdateLaneActions(lane, format);
                continue;
            }
            UpdateLaneActions(lane, format);
            var run = ForecastRunNames.RunOf(dataset, LibraryEntries);
            lane.Code = DriverLabel(dataset);
            lane.Sub = LaneSub(dataset, run);
            lane.IsExpired = (IsForecastDataset(dataset) || LayerTimes.IsTropicalCyclone(dataset)) && now > dataset.Last;

            var time = LaneTime(dataset, run);
            lane.LayerTime = time?.Text ?? string.Empty;
            lane.IsHidden = time?.IsWarning == true;
            lane.Nearest = time?.IsWarning == true ? time.Nearest : null;
            lane.Tooltip = string.Format(
                CultureInfo.CurrentCulture,
                Strings.TimelinePanel_LaneTooltipFormat,
                dataset.Name,
                dataset.ProductSpec ?? string.Empty,
                TimeFormatting.Format(dataset.First, format),
                TimeFormatting.Format(dataset.Last, format))
                + (lane.LayerTime.Length > 0 ? "\n" + lane.LayerTime : string.Empty);
            if (LayerTimes.IsTropicalCyclone(dataset) && dataset.Samples.Count > 0)
            {
                lane.Tooltip = Strings.TimelinePanel_LaneCycloneTooltip.Format(dataset.Samples.Count, lane.Code, TimeFormatting.Format(dataset.Samples[0], format), TimeFormatting.Format(dataset.Samples[^1], format), dataset.IssueTime is { } issued ? TimeFormatting.Format(issued, format) : string.Empty, dataset.NextIssueTime is { } next ? TimeFormatting.Format(next, format) : string.Empty)
                    + (lane.LayerTime.Length > 0 ? "\n" + lane.LayerTime : string.Empty);
            }
        }
    }

    /// <summary>A lane's sub-label: "analysis · A1 · 12:00Z run · 1 h".</summary>
    private string LaneSub(MapsuiMapTimedDataset dataset, ForecastRun? run)
    {
        var tiled = ForecastRunNames.ModelAndTile(dataset.Name);
        var parts = new List<string>(3);
        if (dataset.TimelineDetail is { Length: > 0 } detail)
            parts.Add(detail);
        if (LayerTimes.IsSurfaceAnalysis(dataset))
            parts.Add(dataset.StepKind == TimeStepKind.Forecast ? Strings.TimelinePanel_LaneForecast : Strings.TimelinePanel_LaneAnalysis);
        if (tiled is { } tile)
            parts.Add(tile.Tile);
        if (run is { FromIssueTime: false } known)
            parts.Add(string.Format(CultureInfo.CurrentCulture, Strings.TimelinePanel_LaneRunFormat, ForecastRunNames.FormatRun(known.Time, ActiveFormat, Zone, Now)));
        if (LayerTimes.IsTropicalCyclone(dataset))
            parts.Add(Duration(TropicalCycloneDatasetProcessor.AdvisoryInterval));
        else if (TimelineStepper.Cadence(dataset.Samples) is { } cadence && cadence > TimeSpan.Zero)
            parts.Add(Duration(cadence));
        else if (LayerTimes.IsSurfaceAnalysis(dataset) && dataset.StepKind != TimeStepKind.Forecast)
            parts.Add(Duration(SurfaceAnalysisDatasetProcessor.AnalysisInterval));
        return string.Join(" · ", parts);
    }

    /// <summary>What a lane's layer draws at the view time, or null without one.</summary>
    private LayerTime? LaneTime(MapsuiMapTimedDataset dataset, ForecastRun? run) =>
        _view.Time is { } at
            ? LayerTimes.Describe(dataset, at, dataset.DatasetId is { } id && _progress?.IsDatasetDrawing(id) == true, ActiveFormat, Zone, run, _service.TimedDatasets, Now)
            : null;

    /// <summary>A lane's sub-label and layer time, looked up again, for the MCP tools inside <see cref="Strings.InEnglish"/>.</summary>
    internal (string Sub, string LayerTime) ReadLaneTexts(TimelineLaneViewModel lane)
    {
        ArgumentNullException.ThrowIfNull(lane);
        if (lane.Dataset is not { } dataset)
            return KnownLaneTexts(lane.Entries, ActiveFormat);
        var run = ForecastRunNames.RunOf(dataset, LibraryEntries);
        return (LaneSub(dataset, run), LaneTime(dataset, run)?.Text ?? string.Empty);
    }

    /// <summary>
    /// A lane's bands: its data, and for a dataset drawn before its first step
    /// (a storm's past track, V14) that part apart, to draw faded.
    /// </summary>
    private static (IReadOnlyList<NormalizedCoverageBand> Bands, IReadOnlyList<NormalizedCoverageBand> Past) LaneBands(TimelineAxisMap? axis, MapsuiMapTimedDataset dataset)
    {
        if (axis is null)
            return ([], []);
        if (dataset.Selection != MapsuiTimeSelectionKind.Continuous || dataset.Samples.Count == 0 || dataset.First >= dataset.Samples[0])
            return (axis.BandsFor(Segments(dataset)), []);
        var first = dataset.Samples[0];
        return (
            axis.BandsFor([new CoverageSegment(first, dataset.Last)]),
            axis.BandsFor([new CoverageSegment(dataset.First, first)]));
    }

    /// <summary>
    /// A lane's marks (V14): for a dataset drawn between its steps, a tick at
    /// each step (a storm's forecast points); and, when the producer says
    /// when the next is due, a solid diamond at the issue time and a hollow
    /// one at the next.
    /// </summary>
    internal static IReadOnlyList<TimelineLaneMark> LaneMarks(TimelineAxisMap axis, MapsuiMapTimedDataset dataset)
    {
        var marks = new List<TimelineLaneMark>();
        void Add(DateTime time, TimelineLaneMarkKind kind)
        {
            if (!axis.IsDegenerate && time >= axis.Start && time <= axis.End)
                marks.Add(new TimelineLaneMark(axis.ToPosition(time), kind));
        }

        if (dataset.Selection == MapsuiTimeSelectionKind.Continuous)
        {
            foreach (var step in dataset.Samples)
                Add(step, TimelineLaneMarkKind.Step);
        }

        if (dataset.NextIssueTime is { } next)
        {
            if (dataset.IssueTime is { } issued)
                Add(issued, TimelineLaneMarkKind.Issued);
            Add(next, TimelineLaneMarkKind.NextIssue);
        }

        return marks;
    }

    private static (Func<string> Title, Color Color, int Order) Product(string? spec) =>
        spec is not null && Products.TryGetValue(spec, out var product)
            ? product
            : (static () => string.Empty, OtherProductColor, int.MaxValue);

    /// <summary>"S-111 Surface currents", or the specification alone.</summary>
    internal static string GroupTitle(string spec) =>
        GroupTitles.TryGetValue(spec, out var full) ? full()
        : Product(spec).Title() is { Length: > 0 } title ? $"{spec} {title}" : spec;

    /// <summary>The window spanned by the layers in the map view, for the In view preset.</summary>
    private (DateTime, DateTime)? InViewWindow()
    {
        if (_scope is null)
            return null;
        var inView = _service.TimedDatasets.Where(d => d.DatasetId is { } id && _scope.IsInMapView(id) == true).ToArray();
        if (inView.Length == 0)
            return null;
        var first = inView.Min(d => d.First);
        var last = inView.Max(d => d.Last);
        return last > first ? (first, last) : (first.AddHours(-1), last.AddHours(1));
    }
}
