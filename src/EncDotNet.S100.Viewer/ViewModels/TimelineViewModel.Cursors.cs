using System.Collections.ObjectModel;
using System.Globalization;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The Timeline's cursor per pane and the time link (split map step 3 §2.3
/// and §2.6, D21, D23, #1800). While the map is split every pane has a
/// cursor: the active pane's is the slider, with a solid flag; the others are
/// dashed and draggable. With one pane there are none and the Timeline is
/// unchanged.
/// </summary>
internal sealed partial class TimelineViewModel
{
    private MapTimes Times => _view.Times;

    /// <summary>One cursor per pane, in reading order, while the map is split; empty with one pane.</summary>
    public ObservableCollection<TimelineCursorViewModel> Cursors { get; } = [];

    /// <summary>True while the map is split, so each pane has a cursor and the link toggle shows.</summary>
    public bool IsSplit => Cursors.Count > 1;

    /// <summary>
    /// Whether the panes' times are linked (D23): moving any cursor moves
    /// them all and keeps their offsets. Setting it links or unlinks them.
    /// </summary>
    public bool IsTimeLinked
    {
        get => Times.IsLinked;
        set => Times.SetLinked(value);
    }

    /// <summary>"Map 2": the active pane, named beside the readout while split (§2.6).</summary>
    public string ActivePaneLabel =>
        Cursors.FirstOrDefault(c => c.IsActive) is { } active ? active.Label : string.Empty;

    /// <summary>
    /// The active pane's offset from the pane it's linked to (the first other
    /// pane in reading order), e.g. "+6 h 12 m"; empty unless split, linked
    /// and not zero. The Time HUD, the link chip and the toggle show it.
    /// </summary>
    public string LinkOffsetText => LinkOffset() is { } offset ? FormatLinkOffset(offset) : string.Empty;

    /// <summary>True when <see cref="LinkOffsetText"/> is shown.</summary>
    public bool HasLinkOffset => LinkOffsetText.Length > 0;

    /// <summary>The HUD offset's tooltip: "+6 h 12 m from Map 1, kept while times are linked"; empty with no offset.</summary>
    public string LinkOffsetTooltip =>
        HasLinkOffset && ReferenceCursor() is { } reference
            ? string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_TimelineLinkOffsetFormat, LinkOffsetText, reference.Label)
            : string.Empty;

    /// <summary>"Link times", or with two panes at an offset "Link times · +6 h 12 m" (§2.6).</summary>
    public string LinkTimesText =>
        HasLinkOffset && Cursors.Count == 2
            ? string.Format(CultureInfo.CurrentCulture, Strings.Timeline_LinkTimesOffsetFormat, Strings.Timeline_LinkTimes, LinkOffsetText)
            : Strings.Timeline_LinkTimes;

    /// <summary>True when the offset chip between the two cursors shows: two panes, linked, at an offset.</summary>
    public bool HasLinkChip => HasLinkOffset && Cursors.Count == 2;

    /// <summary>The first cursor's place on the axis (0–1), for the chip between the two; NaN unless there are two.</summary>
    public double LinkChipFrom => Cursors.Count == 2 ? Cursors[0].Position : double.NaN;

    /// <summary>The second cursor's place on the axis (0–1); NaN unless there are two.</summary>
    public double LinkChipTo => Cursors.Count == 2 ? Cursors[1].Position : double.NaN;

    /// <summary>
    /// Moves <paramref name="cursor"/>'s pane to the time at
    /// <paramref name="position"/> on the axis, snapped to a tick as the
    /// slider snaps. Linked, every pane moves by the same amount; with
    /// <paramref name="alone"/> (an Alt-drag) only that pane moves and its
    /// offset is re-captured (Q3).
    /// </summary>
    /// <param name="cursor">The pane's cursor.</param>
    /// <param name="position">Where on the axis (0–1).</param>
    /// <param name="alone">Move only that pane.</param>
    internal void MoveCursor(TimelineCursorViewModel cursor, double position, bool alone)
    {
        ArgumentNullException.ThrowIfNull(cursor);
        if (Axis is not { } axis || Times.TimeOf(cursor.Map) is not { } current)
            return;
        // To the minute: a drag between ticks shouldn't leave a pane at 02:59:37.
        var time = RoundToMinute(axis.ToTime(Snap(Math.Clamp(position, 0, 1), axis.ToPosition(current))));
        if (Times.TimeOf(cursor.Map) == time)
            return;
        _scrubbing = true;
        try
        {
            if (alone)
                Times.SetTimeAlone(cursor.Map, time);
            else
                Times.SetTime(cursor.Map, time);
        }
        finally
        {
            _scrubbing = false;
        }
    }

    /// <summary>Makes <paramref name="cursor"/>'s pane active: the end of a drag on its cursor (D21).</summary>
    /// <param name="cursor">The pane's cursor.</param>
    internal void ActivateCursor(TimelineCursorViewModel cursor)
    {
        ArgumentNullException.ThrowIfNull(cursor);
        if (!cursor.IsActive)
            _panes?.Activate(cursor.Map);
    }

    private static DateTime RoundToMinute(DateTime time) =>
        new(time.Ticks + TimeSpan.TicksPerMinute / 2 - (time.Ticks + TimeSpan.TicksPerMinute / 2) % TimeSpan.TicksPerMinute, time.Kind);

    /// <summary>
    /// The tick nearest <paramref name="position"/>; when that is where the
    /// cursor already is (a small keyboard step), the next tick that way.
    /// </summary>
    private double Snap(double position, double from)
    {
        if (!IsSnapToTickEnabled)
            return position;
        var nearest = position;
        var best = double.MaxValue;
        foreach (var tick in Ticks)
        {
            var distance = Math.Abs(tick - position);
            if (distance < best)
            {
                best = distance;
                nearest = tick;
            }
        }
        if (Math.Abs(nearest - from) > 1e-9 || Math.Abs(position - from) <= 1e-9)
            return nearest;
        var ahead = position > from
            ? Ticks.Where(t => t > from + 1e-9).DefaultIfEmpty(nearest).Min()
            : Ticks.Where(t => t < from - 1e-9).DefaultIfEmpty(nearest).Max();
        return ahead;
    }

    private void InitializeCursors()
    {
        Times.TimeChanged += (_, _) => OnPaneTimeMoved();
        Times.ModeChanged += (_, _) => UpdateCursors();
        Times.LinkChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsTimeLinked));
            UpdateCursors();
        };
        Times.ActiveMapChanged += (_, _) => UpdateCursors();
    }

    private void OnPaneTimeMoved()
    {
        // A pane's time off the window or in a collapsed gap rebuilds the axis
        // around it, as the active pane's does, but not under a drag.
        if (!_scrubbing && Cursors.Any(c => Times.TimeOf(c.Map) is { } t && NeedsAxisFor(t)))
        {
            foreach (var cursor in Cursors)
            {
                if (Times.TimeOf(cursor.Map) is { } t)
                    KeepInView(t);
            }
            RebuildAxis();
            return;
        }
        UpdateCursors();
    }

    /// <summary>The panes' times besides the active one's, kept on stretches drawn to scale.</summary>
    private IEnumerable<DateTime> OtherPaneTimes() =>
        Cursors.Where(c => !c.IsActive).Select(c => Times.TimeOf(c.Map)).OfType<DateTime>();

    /// <summary>Syncs the cursors with the panes, then each one's place, flag and offset.</summary>
    private void UpdateCursors()
    {
        var panes = _panes?.Panes ?? [];
        if (panes.Count < 2)
        {
            Cursors.Clear();
        }
        else
        {
            // Keep each pane's cursor (a drag holds it) and its reading order.
            for (var i = Cursors.Count - 1; i >= 0; i--)
            {
                if (!panes.Any(p => p.Map == Cursors[i].Map))
                    Cursors.RemoveAt(i);
            }
            for (var i = 0; i < panes.Count; i++)
            {
                var existing = Cursors.FirstOrDefault(c => c.Map == panes[i].Map);
                if (existing is null)
                {
                    Cursors.Insert(i, new TimelineCursorViewModel(this, panes[i].Map));
                }
                else if (Cursors.IndexOf(existing) != i)
                {
                    Cursors.Move(Cursors.IndexOf(existing), i);
                }
            }
        }

        var active = Times.ActiveMap;
        var showOffsets = Times.IsLinked && Cursors.Count > 2;
        foreach (var cursor in Cursors)
        {
            var pane = panes.First(p => p.Map == cursor.Map);
            var time = Times.TimeOf(cursor.Map);
            var isActive = cursor.Map == active;
            var offset = isActive || !showOffsets ? TimeSpan.Zero : Times.OffsetOf(cursor.Map);
            cursor.Update(
                pane.Number,
                isActive,
                time is { } t && Axis is { } axis ? axis.ToPosition(t) : double.NaN,
                time is { } at ? FlagTime(at) : string.Empty,
                offset == TimeSpan.Zero ? string.Empty : FormatLinkOffset(offset),
                time is { } full ? TimeFormatting.Format(full, ActiveFormat) : string.Empty);
        }

        OnPropertyChanged(nameof(IsSplit));
        OnPropertyChanged(nameof(ActivePaneLabel));
        OnPropertyChanged(nameof(LinkOffsetText));
        OnPropertyChanged(nameof(HasLinkOffset));
        OnPropertyChanged(nameof(LinkOffsetTooltip));
        OnPropertyChanged(nameof(LinkTimesText));
        OnPropertyChanged(nameof(HasLinkChip));
        OnPropertyChanged(nameof(LinkChipFrom));
        OnPropertyChanged(nameof(LinkChipTo));
        OnPropertyChanged(nameof(TimeReading));
    }

    /// <summary>The first other pane in reading order: the one the active pane's offset is read from.</summary>
    private TimelineCursorViewModel? ReferenceCursor() =>
        Cursors.Count > 1 ? Cursors.FirstOrDefault(c => !c.IsActive) : null;

    private TimeSpan? LinkOffset()
    {
        if (!Times.IsLinked || ReferenceCursor() is not { } reference || Times.TimeOf(null) is null)
            return null;
        var offset = -Times.OffsetOf(reference.Map);
        return offset == TimeSpan.Zero ? null : offset;
    }

    /// <summary>A cursor's flag time: "08:06" in the user's zone, "08:06Z" in UTC.</summary>
    private string FlagTime(DateTime time)
    {
        var utc = time.Kind switch
        {
            DateTimeKind.Utc => time,
            DateTimeKind.Local => time.ToUniversalTime(),
            _ => DateTime.SpecifyKind(time, DateTimeKind.Utc),
        };
        return ActiveFormat == TimeFormat.Utc
            ? utc.ToString("HH:mm'Z'", CultureInfo.InvariantCulture)
            : TimeZoneInfo.ConvertTimeFromUtc(utc, _time.LocalTimeZone).ToString("t", CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// A signed offset between two panes' times (D23): "+6 h 12 m", "−45 m",
    /// "+2 d 3 h", "+6 h".
    /// </summary>
    /// <param name="offset">The offset.</param>
    /// <returns>The text.</returns>
    internal static string FormatLinkOffset(TimeSpan offset)
    {
        var c = CultureInfo.CurrentCulture;
        var sign = offset < TimeSpan.Zero ? "−" : "+";
        var span = offset.Duration();
        var days = (int)span.TotalDays;
        return days > 0
            ? span.Hours == 0
                ? string.Format(c, Strings.Timeline_LinkOffsetDaysFormat, sign, days)
                : string.Format(c, Strings.Timeline_LinkOffsetDaysHoursFormat, sign, days, span.Hours)
            : span.Hours > 0
                ? span.Minutes == 0
                    ? string.Format(c, Strings.Timeline_LinkOffsetHoursFormat, sign, span.Hours)
                    : string.Format(c, Strings.Timeline_LinkOffsetHoursMinutesFormat, sign, span.Hours, span.Minutes)
                : string.Format(c, Strings.Timeline_LinkOffsetMinutesFormat, sign, Math.Max(1, span.Minutes));
    }
}

/// <summary>
/// One pane's cursor on the Timeline (split map step 3 §2.6, D21): where its
/// time is on the axis and the flag over it with the pane's number and time.
/// The active pane's is drawn solid over the slider; the others are dashed
/// and dragged on their own.
/// </summary>
internal sealed class TimelineCursorViewModel : ViewModelBase
{
    private readonly TimelineViewModel _timeline;

    /// <summary>Creates the cursor of <paramref name="map"/>'s pane.</summary>
    /// <param name="timeline">The Timeline it moves.</param>
    /// <param name="map">The pane's map.</param>
    internal TimelineCursorViewModel(TimelineViewModel timeline, MapViewId map)
    {
        _timeline = timeline;
        Map = map;
    }

    /// <summary>The pane's map.</summary>
    public MapViewId Map { get; }

    /// <summary>The pane's number in reading order, from 1 (D19).</summary>
    public int Number { get; private set; }

    /// <summary>True for the active pane's cursor: the slider's flag.</summary>
    public bool IsActive { get; private set; }

    /// <summary>Where the pane's time is on the axis (0–1); NaN without a view time.</summary>
    public double Position { get; private set; } = double.NaN;

    /// <summary>The flag's time: "08:06".</summary>
    public string Time { get; private set; } = string.Empty;

    /// <summary>With three or more linked panes, the pane's offset from the active one ("−6 h 12 m"); else empty.</summary>
    public string Offset { get; private set; } = string.Empty;

    /// <summary>The pane's full time, as the readout shows it.</summary>
    public string FullTime { get; private set; } = string.Empty;

    /// <summary>"Map 2".</summary>
    public string Label => string.Format(CultureInfo.CurrentCulture, Strings.SplitMap_PaneLabelFormat, Number);

    /// <summary>The cursor's accessible name: "Map 2 time".</summary>
    public string Name => string.Format(CultureInfo.CurrentCulture, Strings.Timeline_CursorNameFormat, Label);

    /// <summary>What the flag reads: "2 14:18", with an offset "1 08:06 · −6 h 12 m".</summary>
    public string Flag => Offset.Length > 0
        ? string.Format(CultureInfo.CurrentCulture, Strings.Timeline_CursorFlagOffsetFormat, Number, Time, Offset)
        : string.Format(CultureInfo.CurrentCulture, Strings.Timeline_CursorFlagFormat, Number, Time);

    /// <summary>The cursor's tooltip and help text: the pane, its full time, and how to drag it.</summary>
    public string Tooltip => string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_TimelineCursorFormat, Label, FullTime);

    /// <summary>Moves the pane (and, linked, the others) to <paramref name="position"/>; alone with <paramref name="alone"/> (Q3).</summary>
    /// <param name="position">Where on the axis (0–1).</param>
    /// <param name="alone">Move only this pane.</param>
    public void MoveTo(double position, bool alone) => _timeline.MoveCursor(this, position, alone);

    /// <summary>Makes the pane active.</summary>
    public void Activate() => _timeline.ActivateCursor(this);

    internal void Update(int number, bool isActive, double position, string time, string offset, string fullTime)
    {
        var text = Number != number || Time != time || Offset != offset || FullTime != fullTime;
        if (Number != number)
        {
            Number = number;
            OnPropertyChanged(nameof(Number));
        }
        if (IsActive != isActive)
        {
            IsActive = isActive;
            OnPropertyChanged(nameof(IsActive));
        }
        if (!Position.Equals(position))
        {
            Position = position;
            OnPropertyChanged(nameof(Position));
        }
        Time = time;
        Offset = offset;
        FullTime = fullTime;
        if (text)
        {
            OnPropertyChanged(nameof(Time));
            OnPropertyChanged(nameof(Offset));
            OnPropertyChanged(nameof(FullTime));
            OnPropertyChanged(nameof(Label));
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(Flag));
            OnPropertyChanged(nameof(Tooltip));
        }
    }
}
