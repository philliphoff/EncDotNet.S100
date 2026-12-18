using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.CrossSections;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>What the tide curve draws; the view time is apart, since it moves on its own.</summary>
/// <param name="Period">The day's levels, widths and turns.</param>
/// <param name="NeededWidth">The width asked for in metres, or <c>null</c>.</param>
/// <param name="NeededLabel">Its label.</param>
/// <param name="Spans">When the line is that wide.</param>
/// <param name="WidestMetres">The top of the width scale.</param>
/// <param name="WidestLabel">The day's greatest width, or <c>null</c> when none is known.</param>
/// <param name="Ticks">The times along the axis.</param>
internal sealed record CrossSectionTideCurve(
    CrossSectionPeriod Period,
    double? NeededWidth,
    string? NeededLabel,
    IReadOnlyList<CrossSectionWidthSpan> Spans,
    double WidestMetres,
    string? WidestLabel,
    IReadOnlyList<(DateTimeOffset Time, string Label)> Ticks);

/// <summary>A button to a high or low water.</summary>
/// <param name="Text">"HW 12:40".</param>
/// <param name="Name">"High water 12:40, +4.9 m", for assistive technology.</param>
/// <param name="Command">Goes there.</param>
internal sealed record CrossSectionTideMark(string Text, string Name, ICommand Command);

/// <summary>
/// The tide curve beside the section, the width over the day and the needed
/// width's times (cross-section design note D11–D13, D20). The values come
/// from <see cref="CrossSectionDayService"/>.
/// </summary>
internal sealed class CrossSectionTideViewModel : ViewModelBase
{
    /// <summary>How near a turn the time reads as high or low water.</summary>
    private static readonly TimeSpan AtTurn = TimeSpan.FromMinutes(1);

    private readonly CrossSectionService _service;
    private readonly CrossSectionDayService _day;
    private readonly IMarinerSettingsProvider? _mariner;
    private readonly ITimeFormatProvider? _timeFormat;
    private object? _curveKey;
    private CrossSection? _levelsOf;

    public CrossSectionTideViewModel(CrossSectionService service, IMarinerSettingsProvider? mariner, ITimeFormatProvider? timeFormat)
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = service;
        _day = service.OverDay;
        _mariner = mariner;
        _timeFormat = timeFormat;
        GoToNextCommand = new RelayCommand(() =>
        {
            if (Next is { } next)
                _day.SetTime(next);
        });
        _service.Changed += (_, _) => Refresh();
        _day.Changed += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>Whether there's a curve to show: the line has a water level that day (D18).</summary>
    public bool HasCurve { get; private set; }

    /// <summary>What to draw, or <c>null</c> without a curve or while it's worked out.</summary>
    public CrossSectionTideCurve? Curve { get; private set; }

    /// <summary>The app's view time.</summary>
    public DateTimeOffset Time { get; private set; }

    /// <summary>The level then at the line's deepest charted point, in metres; <c>null</c> outside the data.</summary>
    public double? Level { get; private set; }

    /// <summary>The time and water level: the slider's value.</summary>
    public string ValueText { get; private set; } = string.Empty;

    /// <summary>The time alone, for the curve's marker.</summary>
    public string ClockText { get; private set; } = string.Empty;

    /// <summary>The day's high and low waters.</summary>
    public IReadOnlyList<CrossSectionTideMark> Marks { get; private set; } = [];

    /// <summary>When the line is at least as wide as needed that day, or <c>null</c> without a needed width (D11).</summary>
    public string? TimesText { get; private set; }

    /// <summary>That there's no next such time, or that it's being looked for; <c>null</c> otherwise.</summary>
    public string? NextNote { get; private set; }

    /// <summary>The button to the next such time, when the line isn't wide enough now; <c>null</c> otherwise.</summary>
    public string? NextText { get; private set; }

    /// <summary>Goes to the next such time.</summary>
    public ICommand GoToNextCommand { get; }

    /// <summary>The day's lowest and highest level, kept for the section while another day is worked out.</summary>
    public (double Lowest, double Highest)? Levels { get; private set; }

    private DateTimeOffset? Next { get; set; }

    private DepthUnit DepthUnit => (_mariner?.Current ?? new MarinerSettings()).DepthUnit;

    private TimeFormat TimeFormat => _timeFormat?.Current ?? TimeFormat.Local;

    /// <summary>A needed width as it's shown: "100 m".</summary>
    public static string WidthText(Length width) => string.Format(
        CultureInfo.CurrentCulture,
        Strings.CrossSection_WidthFormat,
        width.TotalMetres.ToString("#,0.##", CultureInfo.CurrentCulture));

    /// <summary>Moves the view time, from the curve: never out of the day shown.</summary>
    public void SetTime(DateTimeOffset time)
    {
        if (Curve is not { Period: { } period })
            return;
        _day.SetTime(Clamp(time, period));
    }

    /// <summary>Returns to Live.</summary>
    public void GoLive() => _day.GoLive();

    /// <summary>
    /// Moves to a time given as text: a clock time on the day shown, or a
    /// date and time. Text without an offset is in the Local or UTC setting.
    /// </summary>
    /// <returns><c>false</c> when it can't be read or isn't on the day shown.</returns>
    public bool TrySetTime(string? text)
    {
        if (Curve is not { Period: { } period } || string.IsNullOrWhiteSpace(text))
            return false;
        DateTimeOffset time;
        if (TimeOnly.TryParse(text, CultureInfo.CurrentCulture, out var clock))
        {
            time = OnDay(period, clock.ToTimeSpan());
        }
        else if (!DateTimeOffset.TryParse(
            text,
            CultureInfo.CurrentCulture,
            TimeFormat == TimeFormat.Utc ? DateTimeStyles.AssumeUniversal : DateTimeStyles.AssumeLocal,
            out time))
        {
            return false;
        }

        if (time < period.Start || time >= period.End)
            return false;
        _day.SetTime(time);
        return true;
    }

    /// <summary>The last time of the day that's still that day: its end is the next day's start.</summary>
    internal static DateTimeOffset Clamp(DateTimeOffset time, CrossSectionPeriod period)
    {
        var last = period.End - TimeSpan.FromMinutes(1);
        return time < period.Start ? period.Start : time > last ? last : time;
    }

    private void Refresh()
    {
        var section = _service.IsStale ? null : _service.Current?.Section;
        var day = _day.Current;
        Time = _day.Time;
        if (section is null)
        {
            // Of an earlier line: it stays, dimmed with the rest, until there's a new one.
            if (_service.Current is null)
                (HasCurve, Curve, Marks, Levels, _curveKey, _levelsOf) = (false, null, [], null, null, null);
        }
        else if (day is not null)
        {
            ShowDay(day.Period);
            _levelsOf = section;
        }
        else
        {
            // Being worked out, so the widths aren't known. The place it's drawn
            // and the scale stay, so nothing jumps when it's back.
            (Curve, Marks, _curveKey) = (null, [], null);
            if (!ReferenceEquals(section, _levelsOf) && !_day.IsBuilding)
                (HasCurve, Levels) = (false, null);
        }

        Level = section?.DeepestSample is { } deepest ? LevelAt(deepest, Time) : null;
        ClockText = Clock(Time);
        ValueText = Value();
        ShowNeededWidth(day?.Period);
        OnPropertyChanged(string.Empty); // all of it: they change together
    }

    private void ShowDay(CrossSectionPeriod period)
    {
        var key = (period, DepthUnit, TimeFormat, _day.NeededWidth, CultureInfo.CurrentCulture);
        if (key.Equals(_curveKey))
            return; // the marks keep their buttons, and their focus
        _curveKey = key;
        var levels = period.Steps.Where(s => s.WaterLevel is not null).Select(s => s.WaterLevel!.Value.TotalMetres).ToList();
        HasCurve = levels.Count > 0;
        Levels = HasCurve ? (levels.Min(), levels.Max()) : null;
        if (!HasCurve)
        {
            (Curve, Marks) = (null, []);
            return;
        }

        var needed = _day.NeededWidth;
        var widest = period.Steps.Where(s => s.NavigableWidth is not null).MaxBy(s => (s.NavigableWidth!.Value.TotalMetres, s.IsAtLeast));
        Curve = new CrossSectionTideCurve(
            period,
            needed?.TotalMetres,
            needed is { } n ? WidthText(n) : null,
            needed is { } w ? period.TimesAtLeast(w) : [],
            Math.Max(1, Math.Max(widest?.NavigableWidth?.TotalMetres ?? 0, needed?.TotalMetres ?? 0)),
            widest?.NavigableWidth is { } most
                ? string.Format(
                    CultureInfo.CurrentCulture,
                    widest.IsAtLeast ? Strings.CrossSection_WidthAtLeastFormat : Strings.CrossSection_WidthFormat,
                    CrossSectionText.Metres(most.TotalMetres))
                : null,
            [.. new[] { 0, 6, 12, 18, 24 }.Select(h => OnDay(period, TimeSpan.FromHours(h))).Select(t => (t, Clock(t)))]);
        Marks = [.. period.Tides.Select(t => new CrossSectionTideMark(
            string.Format(
                CultureInfo.CurrentCulture,
                t.Kind == CrossSectionTideKind.High ? Strings.CrossSection_HighWaterFormat : Strings.CrossSection_LowWaterFormat,
                Clock(t.Time)),
            string.Format(
                CultureInfo.CurrentCulture,
                t.Kind == CrossSectionTideKind.High ? Strings.Label_CrossSectionHighWaterFormat : Strings.Label_CrossSectionLowWaterFormat,
                Clock(t.Time),
                CrossSectionText.Height(t.WaterLevel.TotalMetres, DepthUnit)),
            new RelayCommand(() => _day.SetTime(t.Time))))];
    }

    private void ShowNeededWidth(CrossSectionPeriod? period)
    {
        (TimesText, NextNote, NextText, Next) = (null, null, null, null);
        if (_day.NeededWidth is not { } width || _service.IsStale || _service.Current is not { } current)
            return;
        var label = WidthText(width);
        if (period is null)
        {
            TimesText = _day.IsBuilding ? Strings.CrossSection_WidthTimesBuilding : null;
            return;
        }

        var spans = period.TimesAtLeast(width);
        TimesText = spans.Count > 0
            ? string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_WidthTimesFormat, label, string.Join(", ", spans.Select(Span)))
            : period.Steps.All(s => s.NavigableWidth is null)
                ? Strings.CrossSection_WidthTimesNoLevel
                : string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_WidthTimesNoneFormat, label);

        if (current.Active is { HasSurface: true, NavigableWidth: { } now } && now >= width)
            return;
        Next = period.NextAtLeast(current.Active.Time, width) ?? _day.Later?.Time;
        if (Next is { } next)
        {
            NextText = string.Format(
                CultureInfo.CurrentCulture,
                Strings.CrossSection_WidthNextFormat,
                next < period.End ? Clock(next) : TimeFormatting.Format(next, TimeFormat));
        }
        else if (_day.Later is { } later)
        {
            NextNote = later.Until > period.End
                ? string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_WidthNextNoneFormat, TimeFormatting.Format(later.Until, TimeFormat))
                : Strings.CrossSection_WidthNextNoLevel;
        }
        else if (_day.IsBuilding)
        {
            NextNote = Strings.CrossSection_WidthNextBuilding;
        }

        // To whole minutes inside the span, so it's never said to be wide when it isn't.
        string Span(CrossSectionWidthSpan span)
        {
            var minute = TimeSpan.TicksPerMinute;
            var start = new DateTimeOffset((span.Start.Ticks + minute - 1) / minute * minute, span.Start.Offset);
            var end = new DateTimeOffset(span.End.Ticks / minute * minute, span.End.Offset);
            return start < end
                ? string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_WidthSpanFormat, Clock(start), Clock(end))
                : Clock(end);
        }
    }

    private string Value()
    {
        var time = TimeFormatting.Format(Time, TimeFormat);
        if (Level is not { } level)
            return string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_NoLevelAtFormat, time);
        var text = string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_LevelAtFormat, time, CrossSectionText.Height(level, DepthUnit));
        return Curve?.Period.Tides.FirstOrDefault(t => (t.Time - Time).Duration() < AtTurn) is { } turn
            ? string.Format(
                CultureInfo.CurrentCulture,
                turn.Kind == CrossSectionTideKind.High ? Strings.CrossSection_AtHighWaterFormat : Strings.CrossSection_AtLowWaterFormat,
                text)
            : text;
    }

    private static double? LevelAt(CrossSectionSample sample, DateTimeOffset time) =>
        WaterLevelSnapshot.Resolve(sample.Series, time.UtcDateTime, sample.Depth?.VerticalDatum) is { Status: WaterLevelStatus.Applied, Sample: { } level }
            ? level.HeightMeters
            : null;

    // A time of day on the day shown; a day the clocks change on isn't 24 hours long.
    private DateTimeOffset OnDay(CrossSectionPeriod period, TimeSpan clock)
    {
        if (TimeFormat == TimeFormat.Utc)
            return period.Start + clock;
        var local = DateTime.SpecifyKind(period.Start.LocalDateTime + clock, DateTimeKind.Local);
        return new DateTimeOffset(local.ToUniversalTime());
    }

    private string Clock(DateTimeOffset time) => TimeFormat == TimeFormat.Utc
        ? time.UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture)
        : time.LocalDateTime.ToString("t", CultureInfo.CurrentCulture);
}
