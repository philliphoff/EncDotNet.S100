using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Tides;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Tides;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>What a pane's time chip menu item does (split map step 3 D25).</summary>
internal enum MapTimeMenuAction
{
    /// <summary>Go live.</summary>
    GoLive,

    /// <summary>Same time as another pane.</summary>
    SameTimeAs,

    /// <summary>The next low water at the pane's station.</summary>
    NextLowWater,

    /// <summary>The next high water at the pane's station.</summary>
    NextHighWater,

    /// <summary>Pick a time on the Timeline.</summary>
    PickTime,
}

/// <summary>
/// One item of a pane's time chip menu (split map step 3 §2.6, D25).
/// </summary>
/// <param name="Action">What the item does.</param>
/// <param name="Header">The item's text, e.g. "Next low water · Seattle 9447130".</param>
/// <param name="Detail">The time and height of a tide item ("08:06 · 0.4 m"), or null.</param>
/// <param name="IsEnabled">Whether the item can be chosen.</param>
/// <param name="ToolTip">Why a disabled item is disabled, or null.</param>
/// <param name="Command">Runs the item.</param>
/// <param name="AutomationSuffix">
/// The item's automation id after the chip's: <c>GoLive</c>, <c>SameTime.map-1</c>,
/// <c>NextLowWater</c>, <c>NextHighWater</c>, <c>PickTime</c>.
/// </param>
internal sealed record MapTimeMenuItem(
    MapTimeMenuAction Action,
    string Header,
    string? Detail,
    bool IsEnabled,
    string? ToolTip,
    IRelayCommand Command,
    string AutomationSuffix);

/// <summary>
/// A map pane's time (split map step 3 §2.3, §2.6; D22, D24, D25): the
/// header's time chip ("08:06", "Live", "Live +6 h") with its <b>LW</b>/<b>HW</b>
/// tag, the chip's menu, and the pane's <i>Display Not Real Time</i> stamp.
/// </summary>
/// <remarks>
/// <para>
/// Reads and writes <see cref="MapTimes"/> for the pane's map only. Every
/// menu item makes the pane active and then sets that pane alone: the tide
/// and "same time" jumps through <see cref="MapTimes.SetTimeAlone"/>, which
/// re-captures the pane's offset while the times are linked (Q3).
/// </para>
/// <para>
/// The tide station is the one water level adjustment uses in the pane's view
/// (<see cref="ITidePredictionsInView.StationFor"/>), looked up again as the
/// pane's view moves.
/// </para>
/// </remarks>
internal sealed class MapTimeViewModel : ViewModelBase, IDisposable
{
    /// <summary>How close to a low or high water the chip shows its LW or HW tag (§2.6).</summary>
    public static readonly TimeSpan TideTagWindow = TimeSpan.FromMinutes(10);

    /// <summary>How far ahead the menu looks for the next low and high water.</summary>
    public static readonly TimeSpan TideSearchSpan = TimeSpan.FromDays(2);

    private readonly MapPaneViewModel _pane;
    private readonly MapSplitViewModel _split;
    private readonly MapTimes _times;
    private readonly ITidePredictionsInView _tides;
    private readonly ITimeFormatProvider _format;
    private readonly TimeProvider _clock;
    private readonly Action _pickTime;
    private readonly Action<Action> _dispatch;
    private ViewTideStation? _station;
    private bool _stationKnown;
    private bool _hasDateDependentData;
    private bool _isMapStampMode;
    private string? _drawingStampText;
    private bool _disposed;

    /// <summary>Creates the pane's time.</summary>
    /// <param name="pane">The pane.</param>
    /// <param name="split">The split, to make the pane active and to name the other panes.</param>
    /// <param name="times">Each map's time.</param>
    /// <param name="tides">The tide station in a view.</param>
    /// <param name="format">The Local/UTC setting.</param>
    /// <param name="pickTime">Opens the Timeline tab with the active pane's cursor focused (Pick a time…).</param>
    /// <param name="dispatch">Runs an action on the UI thread.</param>
    public MapTimeViewModel(
        MapPaneViewModel pane,
        MapSplitViewModel split,
        MapTimes times,
        ITidePredictionsInView tides,
        ITimeFormatProvider format,
        Action pickTime,
        Action<Action> dispatch)
    {
        ArgumentNullException.ThrowIfNull(pane);
        ArgumentNullException.ThrowIfNull(split);
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(tides);
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(pickTime);
        ArgumentNullException.ThrowIfNull(dispatch);
        _pane = pane;
        _split = split;
        _times = times;
        _tides = tides;
        _format = format;
        _clock = times.Range.Clock;
        _pickTime = pickTime;
        _dispatch = dispatch;

        _times.TimeChanged += OnTimeChanged;
        _times.ModeChanged += OnTimeChanged;
        _times.LinkChanged += OnLinkChanged;
        _times.Range.RangeChanged += OnRangeChanged;
        _tides.Changed += OnStationInputChanged;
        _format.TimeFormatChanged += OnFormatChanged;
        _pane.View.Viewport.ViewportChanged += OnViewportChanged;
        _pane.PropertyChanged += OnPanePropertyChanged;
    }

    /// <summary>The pane's map.</summary>
    public MapViewId Map => _pane.Id;

    /// <summary>The pane's time, or null without a view time (no timed data).</summary>
    public DateTime? Time => _times.TimeOf(_pane.Id);

    /// <summary>Whether the pane has a time to show: the chip shows only then.</summary>
    public bool HasTime => Time is not null;

    /// <summary>Whether the pane is Live.</summary>
    public bool IsLive => _times.ModeOf(_pane.Id) == TimeMode.Live;

    /// <summary>The pane's offset from now while Live ("Live +6 h"; D24).</summary>
    public TimeSpan LiveOffset => _times.LiveOffsetOf(_pane.Id);

    /// <summary>
    /// Whether the pane is in real time: Live with a zero offset (§2.3). A
    /// pane at "Live +6 h" isn't.
    /// </summary>
    public bool IsRealTime => IsLive && IsZero(LiveOffset);

    /// <summary>
    /// Whether date-dependent data is loaded (navigational warnings, dated
    /// chart features), so a pane that isn't in real time says so (S-98
    /// §12.8.2). Set by the window from the Timeline.
    /// </summary>
    public bool HasDateDependentData
    {
        get => _hasDateDependentData;
        set
        {
            if (SetProperty(ref _hasDateDependentData, value))
                RaiseStamp();
        }
    }

    /// <summary>
    /// Whether the pane shows <i>Display Not Real Time</i> (S-98 §12.8.2;
    /// D24): it has a time, isn't in real time, and date-dependent data is loaded.
    /// </summary>
    public bool IsNotRealTime => HasTime && !IsRealTime && _hasDateDependentData;

    /// <summary>
    /// Whether the map stamps show in every pane: while the dock shows the
    /// Timeline tab and the Time HUD is hidden (design note time-overlays D1).
    /// Set by the window.
    /// </summary>
    public bool IsMapStampMode
    {
        get => _isMapStampMode;
        set
        {
            if (SetProperty(ref _isMapStampMode, value))
                RaiseStamp();
        }
    }

    /// <summary>
    /// The stamp while the map is drawing a new time ("drawing 08:00 → 09:00"),
    /// or null. Set by the window for the active pane only, whose drawing the
    /// Timeline follows.
    /// </summary>
    public string? DrawingStampText
    {
        get => _drawingStampText;
        set
        {
            if (SetProperty(ref _drawingStampText, value))
                RaiseStamp();
        }
    }

    /// <summary>Whether the stamp's grey drawing dot shows.</summary>
    public bool IsDrawing => _drawingStampText is not null;

    /// <summary>
    /// Whether the pane's stamp shows (D24): in every pane while the Timeline
    /// tab is shown; otherwise, while split, in a pane that doesn't hold the
    /// Time HUD (the HUD is in the active pane) when it isn't in real time.
    /// </summary>
    public bool IsStampShown => HasTime
        && (_isMapStampMode || (_pane.IsSplit && !_pane.IsActive && IsNotRealTime));

    /// <summary>Whether the map is split, so the stamp sits below the scale bar and the window's view pill.</summary>
    public bool IsSplit => _pane.IsSplit;

    /// <summary>
    /// The pane's stamp: "28.11.2026 08:06 · in 6 h", starting
    /// "Display Not Real Time · " while <see cref="IsNotRealTime"/>. A pane
    /// that shows it only because it isn't in real time (the Time HUD is in
    /// another pane) shows just "Display Not Real Time": its header chip has the time.
    /// </summary>
    public string StampText
    {
        get
        {
            if (_drawingStampText is { } drawing)
                return drawing;
            if (Time is not { } t)
                return string.Empty;
            if (!_isMapStampMode && IsNotRealTime)
                return Strings.TimelinePanel_DisplayNotRealTime;
            var reading = $"{TimeFormatting.Format(t, _format.Current)} · {TimelineViewModel.Offset(t - Now)}";
            return IsNotRealTime ? $"{Strings.TimelinePanel_DisplayNotRealTime} · {reading}" : reading;
        }
    }

    /// <summary>The chip's text: "Live", "Live +6 h 12 m", or the pane's time of day ("08:06").</summary>
    public string ChipText => Time is not { } t
        ? string.Empty
        : IsLive
            ? IsZero(LiveOffset)
                ? Strings.TimeHud_Live
                : string.Format(CultureInfo.CurrentCulture, Strings.SplitMap_TimeChipLiveOffsetFormat, FormatOffset(LiveOffset))
            : TimeFormatting.FormatClock(t, _format.Current);

    /// <summary>
    /// "LW" or "HW" while the pane's time is within <see cref="TideTagWindow"/>
    /// of a low or high water at its station, else null (§2.6). Worked out
    /// from the time, so it stays true after stepping (O4).
    /// </summary>
    public string? TideTag
    {
        get
        {
            if (Time is not { } t || Station is not { } station)
                return null;
            var near = station.Predictor.FindExtremes(t - TideTagWindow, t + TideTagWindow);
            if (near.Count == 0)
                return null;
            var nearest = near.MinBy(e => (e.Time - t).Duration());
            return nearest.Kind == TideExtremeKind.Low ? Strings.SplitMap_TideTagLow : Strings.SplitMap_TideTagHigh;
        }
    }

    /// <summary>Whether the chip shows its LW or HW tag.</summary>
    public bool HasTideTag => TideTag is not null;

    /// <summary>The chip's accessible name: "Map 2 time".</summary>
    public string ChipName => string.Format(CultureInfo.CurrentCulture, Strings.SplitMap_TimeChipNameFormat, _pane.Label);

    /// <summary>The chip's tooltip and help text: the pane's full time, and what the chip does.</summary>
    public string ChipToolTip => Time is not { } t
        ? ChipName
        : string.Format(
            CultureInfo.CurrentCulture,
            Strings.SplitMap_TimeChipToolTipFormat,
            _pane.Label,
            TimeFormatting.Format(t, _format.Current),
            IsLive ? ChipText : TimelineViewModel.Offset(t - Now));

    /// <summary>
    /// The tide station in the pane's view, or null with none in reach. Looked
    /// up when first needed and again when the view moves or the station list changes.
    /// </summary>
    public ViewTideStation? Station
    {
        get
        {
            if (!_stationKnown)
            {
                _station = _tides.StationFor(TimelineMapScope.ViewOf(_pane.View.Viewport.Current));
                _stationKnown = true;
            }

            return _station;
        }
    }

    /// <summary>
    /// The chip's menu (D25): Go live, Same time as each other pane, the next
    /// low and high water at the pane's station with time and height, and
    /// Pick a time…. Built when the menu opens, from the pane's time then.
    /// </summary>
    /// <returns>The items, in menu order.</returns>
    public IReadOnlyList<MapTimeMenuItem> BuildMenu()
    {
        var items = new List<MapTimeMenuItem>
        {
            new(MapTimeMenuAction.GoLive, Strings.TimelinePanel_GoLive, null, HasTime, null, new RelayCommand(GoLive), "GoLive"),
        };

        foreach (var other in _split.Panes.Where(p => !ReferenceEquals(p, _pane)))
        {
            var id = other.Id;
            items.Add(new(
                MapTimeMenuAction.SameTimeAs,
                string.Format(CultureInfo.CurrentCulture, Strings.SplitMap_TimeMenuSameTimeAsFormat, other.Title),
                _times.TimeOf(id) is { } at ? TimeFormatting.FormatClock(at, _format.Current) : null,
                HasTime,
                null,
                new RelayCommand(() => SameTimeAs(id)),
                $"SameTime.{id.Value}"));
        }

        items.Add(TideItem(TideExtremeKind.Low));
        items.Add(TideItem(TideExtremeKind.High));
        items.Add(new(MapTimeMenuAction.PickTime, Strings.SplitMap_TimeMenuPickTime, null, true, null, new RelayCommand(PickTime), "PickTime"));
        return items;
    }

    /// <summary>Makes the pane active and Live (linked: every pane, each at its offset; D24).</summary>
    public void GoLive()
    {
        if (!Activate())
            return;
        _times.GoLive(_pane.Id);
    }

    /// <summary>
    /// Makes the pane active and sets it alone to another pane's time,
    /// re-capturing its offset while linked (Q3).
    /// </summary>
    /// <param name="other">The other pane's map.</param>
    public void SameTimeAs(MapViewId other)
    {
        if (!Activate() || _times.TimeOf(other) is not { } t)
            return;
        _times.SetTimeAlone(_pane.Id, t);
    }

    /// <summary>
    /// Makes the pane active and sets it alone to the first low or high water
    /// after its time at its station (<see cref="ITidePredictor.FindExtremes"/>),
    /// re-capturing its offset while linked (Q3, O4).
    /// </summary>
    /// <param name="kind">Low or high water.</param>
    /// <returns>True when the pane moved.</returns>
    public bool JumpToNextTide(TideExtremeKind kind)
    {
        if (NextExtreme(kind) is not { } extreme || !Activate())
            return false;
        _times.SetTimeAlone(_pane.Id, extreme.Time);
        return true;
    }

    /// <summary>Makes the pane active and opens the Timeline with its cursor focused.</summary>
    public void PickTime()
    {
        _split.Activate(_pane.Id);
        _pickTime();
    }

    /// <summary>
    /// The first low or high water strictly after the pane's time at its
    /// station, within <see cref="TideSearchSpan"/>; null without a time or a station.
    /// </summary>
    /// <param name="kind">Low or high water.</param>
    /// <returns>The extreme, or null.</returns>
    public TideExtreme? NextExtreme(TideExtremeKind kind)
    {
        if (Time is not { } t || Station is not { } station)
            return null;
        foreach (var extreme in station.Predictor.FindExtremes(t, t + TideSearchSpan))
        {
            if (extreme.Kind == kind && extreme.Time > t)
                return extreme;
        }

        return null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _times.TimeChanged -= OnTimeChanged;
        _times.ModeChanged -= OnTimeChanged;
        _times.LinkChanged -= OnLinkChanged;
        _times.Range.RangeChanged -= OnRangeChanged;
        _tides.Changed -= OnStationInputChanged;
        _format.TimeFormatChanged -= OnFormatChanged;
        _pane.View.Viewport.ViewportChanged -= OnViewportChanged;
        _pane.PropertyChanged -= OnPanePropertyChanged;
    }

    /// <summary>
    /// "+6 h 12 m", "−45 min", "+2 d 3 h": a pane's offset (D23, D24).
    /// </summary>
    /// <param name="offset">The offset.</param>
    /// <returns>The text.</returns>
    internal static string FormatOffset(TimeSpan offset)
    {
        var c = CultureInfo.CurrentCulture;
        var sign = offset < TimeSpan.Zero ? "−" : "+";
        var span = offset.Duration();
        // Whole minutes, as the stamp's "in 7 h 41" counts them.
        var minutes = (long)span.TotalMinutes;
        var (days, hours, mins) = (minutes / 1440, minutes / 60 % 24, minutes % 60);
        return minutes < 60
            ? string.Format(c, Strings.SplitMap_OffsetMinutesFormat, sign, minutes)
            : minutes < 48 * 60
                ? mins == 0
                    ? string.Format(c, Strings.SplitMap_OffsetHoursFormat, sign, minutes / 60)
                    : string.Format(c, Strings.SplitMap_OffsetHoursMinutesFormat, sign, minutes / 60, mins)
                : string.Format(c, Strings.SplitMap_OffsetDaysHoursFormat, sign, days, hours);
    }

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    private static bool IsZero(TimeSpan offset) => offset.Duration() < TimeSpan.FromMinutes(1);

    private MapTimeMenuItem TideItem(TideExtremeKind kind)
    {
        var low = kind == TideExtremeKind.Low;
        var (action, suffix) = low
            ? (MapTimeMenuAction.NextLowWater, "NextLowWater")
            : (MapTimeMenuAction.NextHighWater, "NextHighWater");
        var command = new RelayCommand(() => JumpToNextTide(kind));
        if (Station is not { } station)
        {
            return new(
                action,
                low ? Strings.SplitMap_TimeMenuNextLowWater : Strings.SplitMap_TimeMenuNextHighWater,
                null,
                false,
                Strings.SplitMap_TimeMenuNoStation,
                command,
                suffix);
        }

        var header = string.Format(
            CultureInfo.CurrentCulture,
            low ? Strings.SplitMap_TimeMenuNextLowWaterFormat : Strings.SplitMap_TimeMenuNextHighWaterFormat,
            station.Label);
        if (NextExtreme(kind) is not { } extreme)
            return new(action, header, null, false, HasTime ? Strings.SplitMap_TimeMenuNoTide : null, command, suffix);
        var detail = string.Format(
            CultureInfo.CurrentCulture,
            Strings.SplitMap_TimeMenuTideDetailFormat,
            TimeFormatting.FormatClock(extreme.Time, _format.Current),
            extreme.HeightMeters);
        return new(action, header, detail, true, null, command, suffix);
    }

    private bool Activate()
    {
        if (!_split.Panes.Contains(_pane))
            return false;
        _split.Activate(_pane.Id);
        return true;
    }

    private void OnTimeChanged(object? sender, MapViewId? map)
    {
        // A move while linked touches every map; a map's own move raises for it.
        if (map is null || map == _pane.Id || _times.IsSameMap(map, _pane.Id))
            Raise();
    }

    private void OnLinkChanged(object? sender, EventArgs e) => Raise();

    private void OnRangeChanged() => _dispatch(Raise);

    private void OnFormatChanged(TimeFormat format) => _dispatch(Raise);

    private void OnStationInputChanged(object? sender, EventArgs e) => _dispatch(() =>
    {
        _stationKnown = false;
        RaiseTide();
    });

    private void OnViewportChanged(object? sender, Services.MapViewportSnapshot e) => _dispatch(() =>
    {
        var before = _station;
        _stationKnown = false;
        if (!ReferenceEquals(before, Station))
            RaiseTide();
    });

    private void OnPanePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MapPaneViewModel.IsActive):
            case nameof(MapPaneViewModel.IsSplit):
                OnPropertyChanged(nameof(IsSplit));
                OnPropertyChanged(nameof(IsStampShown));
                break;
            case nameof(MapPaneViewModel.Number):
                OnPropertyChanged(nameof(ChipName));
                OnPropertyChanged(nameof(ChipToolTip));
                break;
        }
    }

    private void Raise()
    {
        if (_disposed)
            return;
        OnPropertyChanged(nameof(Time));
        OnPropertyChanged(nameof(HasTime));
        OnPropertyChanged(nameof(IsLive));
        OnPropertyChanged(nameof(LiveOffset));
        OnPropertyChanged(nameof(IsRealTime));
        OnPropertyChanged(nameof(ChipText));
        OnPropertyChanged(nameof(ChipToolTip));
        RaiseTide();
        RaiseStamp();
    }

    private void RaiseTide()
    {
        OnPropertyChanged(nameof(Station));
        OnPropertyChanged(nameof(TideTag));
        OnPropertyChanged(nameof(HasTideTag));
    }

    private void RaiseStamp()
    {
        OnPropertyChanged(nameof(IsNotRealTime));
        OnPropertyChanged(nameof(IsStampShown));
        OnPropertyChanged(nameof(IsDrawing));
        OnPropertyChanged(nameof(StampText));
    }
}
