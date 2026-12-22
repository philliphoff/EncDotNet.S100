using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.CrossSections;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// The tide curve beside the section, on the section's height scale, with
/// the navigable width over the day below it (cross-section design note D11,
/// D13, D20). It sits in the same row as <see cref="CrossSectionPlotControl"/>,
/// so the same height is at the same place in both.
/// </summary>
/// <remarks>
/// <para>
/// Dragging or clicking asks for a time (<see cref="TimeRequested"/>), to five
/// minutes, or exactly at a high or low water near the pointer. With focus,
/// the arrow keys move one step, Page Up and Page Down an hour, Home and End
/// to the day's ends, and N asks to go Live.
/// </para>
/// <para>
/// To assistive technology and the <c>ui_*</c> tools it's a slider whose value
/// is the time and water level as text. It has only the value pattern: with
/// the range value pattern as well, macOS reads the number instead of the text.
/// </para>
/// </remarks>
internal sealed class CrossSectionTideControl : Control
{
    public static readonly StyledProperty<CrossSectionTideCurve?> CurveProperty =
        AvaloniaProperty.Register<CrossSectionTideControl, CrossSectionTideCurve?>(nameof(Curve));

    public static readonly StyledProperty<CrossSectionPlot?> SectionProperty =
        AvaloniaProperty.Register<CrossSectionTideControl, CrossSectionPlot?>(nameof(Section));

    public static readonly StyledProperty<DateTimeOffset> TimeProperty =
        AvaloniaProperty.Register<CrossSectionTideControl, DateTimeOffset>(nameof(Time));

    public static readonly StyledProperty<double?> LevelProperty =
        AvaloniaProperty.Register<CrossSectionTideControl, double?>(nameof(Level));

    public static readonly StyledProperty<string?> ClockTextProperty =
        AvaloniaProperty.Register<CrossSectionTideControl, string?>(nameof(ClockText));

    public static readonly StyledProperty<string?> ValueTextProperty =
        AvaloniaProperty.Register<CrossSectionTideControl, string?>(nameof(ValueText));

    public static readonly StyledProperty<IBrush?> AccentBrushProperty =
        AvaloniaProperty.Register<CrossSectionTideControl, IBrush?>(nameof(AccentBrush));

    public static readonly StyledProperty<Color> SuccessColorProperty =
        AvaloniaProperty.Register<CrossSectionTideControl, Color>(nameof(SuccessColor), Color.FromRgb(0x13, 0x89, 0x5B));

    public static readonly StyledProperty<Color> MutedColorProperty =
        AvaloniaProperty.Register<CrossSectionTideControl, Color>(nameof(MutedColor), Color.FromRgb(0x5E, 0x6B, 0x7E));

    public static readonly StyledProperty<Color> InkColorProperty =
        AvaloniaProperty.Register<CrossSectionTideControl, Color>(nameof(InkColor), Colors.Black);

    public static readonly StyledProperty<Color> SurfaceColorProperty =
        AvaloniaProperty.Register<CrossSectionTideControl, Color>(nameof(SurfaceColor), Colors.White);

    private const double LeftMargin = 18;
    private const double RightMargin = 52;

    /// <summary>The room the width's caption takes under the curve.</summary>
    private const double CaptionHeight = 18;

    /// <summary>The least height worth drawing the width in.</summary>
    private const double LeastWidthHeight = 14;

    /// <summary>How near a high or low water a click goes to it, in pixels.</summary>
    private const double TurnReach = 6;

    private static readonly TimeSpan DragStep = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PageStep = TimeSpan.FromHours(1);

    private static readonly ImmutableDashStyle Dashes = new([4, 3], 0);
    private static readonly ImmutableDashStyle Dots = new([1, 3], 0);

    private bool _dragging;

    static CrossSectionTideControl()
    {
        AffectsRender<CrossSectionTideControl>(
            CurveProperty, SectionProperty, TimeProperty, LevelProperty, ClockTextProperty, AccentBrushProperty,
            SuccessColorProperty, MutedColorProperty, InkColorProperty, SurfaceColorProperty, IsFocusedProperty);
        FocusableProperty.OverrideDefaultValue<CrossSectionTideControl>(true);
        ClipToBoundsProperty.OverrideDefaultValue<CrossSectionTideControl>(true);
    }

    /// <summary>The day to draw.</summary>
    public CrossSectionTideCurve? Curve { get => GetValue(CurveProperty); set => SetValue(CurveProperty, value); }

    /// <summary>The section beside it, whose height scale this shares.</summary>
    public CrossSectionPlot? Section { get => GetValue(SectionProperty); set => SetValue(SectionProperty, value); }

    /// <summary>The app's view time.</summary>
    public DateTimeOffset Time { get => GetValue(TimeProperty); set => SetValue(TimeProperty, value); }

    /// <summary>The level at <see cref="Time"/> in metres, or <c>null</c> outside the data.</summary>
    public double? Level { get => GetValue(LevelProperty); set => SetValue(LevelProperty, value); }

    /// <summary>The marker's time of day.</summary>
    public string? ClockText { get => GetValue(ClockTextProperty); set => SetValue(ClockTextProperty, value); }

    /// <summary>The time and water level, for assistive technology.</summary>
    public string? ValueText { get => GetValue(ValueTextProperty); set => SetValue(ValueTextProperty, value); }

    public IBrush? AccentBrush { get => GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }

    public Color SuccessColor { get => GetValue(SuccessColorProperty); set => SetValue(SuccessColorProperty, value); }

    public Color MutedColor { get => GetValue(MutedColorProperty); set => SetValue(MutedColorProperty, value); }

    public Color InkColor { get => GetValue(InkColorProperty); set => SetValue(InkColorProperty, value); }

    public Color SurfaceColor { get => GetValue(SurfaceColorProperty); set => SetValue(SurfaceColorProperty, value); }

    /// <summary>The user asked for a time.</summary>
    public event EventHandler<DateTimeOffset>? TimeRequested;

    /// <summary>The user asked to return to Live (N).</summary>
    public event EventHandler? LiveRequested;

    /// <summary>Takes a time typed by an automation client; <c>false</c> refuses it.</summary>
    internal Func<string?, bool>? SetText { get; set; }

    private Color AccentColor => (AccentBrush as ISolidColorBrush)?.Color ?? Color.FromRgb(0x25, 0x63, 0xEB);

    /// <summary>Where a time is across the control, for tests and the marks.</summary>
    internal double? XOf(DateTimeOffset time) => Frame.Of(this) is { } frame ? frame.X(time) : null;

    /// <summary>Where a height is down the control: the same place as in the section.</summary>
    internal double? YOf(double height) => Frame.Of(this) is { } frame ? frame.Y(height) : null;

    protected override AutomationPeer OnCreateAutomationPeer() => new TidePeer(this);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueTextProperty)
        {
            ControlAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(
                ValuePatternIdentifiers.ValueProperty, change.OldValue, change.NewValue);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Frame.Of(this) is null)
            return;
        Focus(NavigationMethod.Pointer);
        _dragging = true;
        e.Pointer.Capture(this);
        Ask(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging)
            return;
        Ask(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging)
            return;
        _dragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = false;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // With a modifier it's someone else's: Ctrl+arrow, ⌘N.
        if (e.Handled || e.KeyModifiers != KeyModifiers.None)
            return;
        if (e.Key == Key.N)
        {
            LiveRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        if (Curve?.Period is not { } period)
            return;
        DateTimeOffset? to = e.Key switch
        {
            Key.Left or Key.Down => Time - CrossSectionDayService.Step,
            Key.Right or Key.Up => Time + CrossSectionDayService.Step,
            Key.PageDown => Time - PageStep,
            Key.PageUp => Time + PageStep,
            Key.Home => period.Start,
            Key.End => period.End,
            _ => null,
        };
        if (to is not { } time)
            return;
        TimeRequested?.Invoke(this, CrossSectionTideViewModel.Clamp(time, period));
        e.Handled = true;
    }

    private void Ask(double x)
    {
        if (Frame.Of(this) is not { } frame || Curve?.Period is not { } period)
            return;
        var turn = period.Tides.MinBy(t => Math.Abs(frame.X(t.Time) - x));
        var time = turn is not null && Math.Abs(frame.X(turn.Time) - x) <= TurnReach
            ? turn.Time
            : period.Start + (Math.Round((frame.TimeAt(x) - period.Start) / DragStep) * DragStep);
        time = CrossSectionTideViewModel.Clamp(time, period);
        if (time != Time || !_dragging)
            TimeRequested?.Invoke(this, time);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        // Hit-testable everywhere.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Frame.Of(this) is not { } frame || Curve is not { } curve)
            return;

        DrawAxis(context, curve, frame);
        DrawLevels(context, curve.Period, frame);
        DrawWidths(context, curve, frame);
        DrawTime(context, curve.Period, frame);
        if (IsFocused)
            context.DrawRectangle(null, new Pen(Brush(AccentColor), 1) { DashStyle = Dashes }, new Rect(Bounds.Size).Deflate(0.5));
    }

    private void DrawAxis(DrawingContext context, CrossSectionTideCurve curve, Frame frame)
    {
        var rule = new Pen(Brush(MutedColor, 0.5), 1);
        var grid = new Pen(Brush(MutedColor, 0.15), 1);
        context.DrawLine(rule, new Point(frame.Area.Left, frame.Y(0)), new Point(frame.Area.Right, frame.Y(0)));
        context.DrawLine(rule, frame.Area.BottomLeft, frame.Area.BottomRight);
        var free = double.NegativeInfinity;
        foreach (var (time, label) in curve.Ticks)
        {
            var x = frame.X(time);
            context.DrawLine(grid, new Point(x, frame.Area.Top), new Point(x, frame.Area.Bottom));
            var text = Text(label, MutedColor);
            var left = Math.Clamp(x - (text.Width / 2), 0, Math.Max(0, Bounds.Width - text.Width));
            if (left < free)
                continue;
            context.DrawText(text, new Point(left, frame.Area.Bottom + 3));
            free = left + text.Width + 6;
        }
    }

    // Broken where there's no level: never held or joined across a gap.
    private void DrawLevels(DrawingContext context, CrossSectionPeriod period, Frame frame)
    {
        var dark = SurfaceColor.R + SurfaceColor.G + SurfaceColor.B < 3 * 128;
        var water = Brush(dark ? Color.FromRgb(0x17, 0x2F, 0x52) : Color.FromRgb(0xCF, 0xE3, 0xF8));
        var datum = frame.Y(0);
        foreach (var part in Parts(period.Steps, s => s.WaterLevel?.TotalMetres))
        {
            var points = part.Select(p => new Point(frame.X(p.Step.Time), frame.Y(p.Value))).ToList();
            context.DrawGeometry(water, null, Band(points, datum));
            var pen = new Pen(Brush(AccentColor), 2) { DashStyle = part.Any(p => p.Step.IsPredicted) ? Dashes : null };
            context.DrawGeometry(null, pen, Line(points));
        }

        foreach (var tide in period.Tides)
            context.DrawEllipse(Brush(AccentColor), null, new Point(frame.X(tide.Time), frame.Y(tide.WaterLevel.TotalMetres)), 3, 3);
    }

    private void DrawWidths(DrawingContext context, CrossSectionTideCurve curve, Frame frame)
    {
        if (frame.Widths is not { } area)
            return;
        context.DrawText(Text(Strings.CrossSection_NavigableWidth, MutedColor), new Point(frame.Area.Left, area.Top - CaptionHeight + 3));
        var pen = new Pen(Brush(SuccessColor), 1.5);
        foreach (var part in Parts(curve.Period.Steps, s => s.NavigableWidth?.TotalMetres))
        {
            var points = part.Select(p => new Point(frame.X(p.Step.Time), Y(p.Value))).ToList();
            context.DrawGeometry(Brush(SuccessColor, 0.2), null, Band(points, area.Bottom));
            context.DrawGeometry(null, pen, Line(points));
        }

        double? taken = null;
        if (curve.NeededWidth is { } needed)
        {
            var y = Y(needed);
            context.DrawLine(new Pen(Brush(InkColor), 1) { DashStyle = Dashes }, new Point(area.Left, y), new Point(area.Right, y));
            var text = Text(curve.NeededLabel ?? string.Empty, InkColor);
            context.DrawText(text, new Point(area.Right + 4, y - (text.Height / 2)));
            taken = y;
            // Bars as well as the line, so the times don't rest on reading a crossing.
            foreach (var span in curve.Spans)
            {
                var (left, right) = (frame.X(span.Start), frame.X(span.End));
                context.FillRectangle(Brush(SuccessColor), new Rect(left, area.Bottom - 4, Math.Max(2, right - left), 4));
            }
        }

        var widest = curve.Period.Steps.Max(s => s.NavigableWidth?.TotalMetres);
        if (curve.WidestLabel is { } label && widest is { } most && !(taken is { } at && Math.Abs(at - Y(most)) < 12))
        {
            var text = Text(label, SuccessColor);
            context.DrawText(text, new Point(area.Right + 4, Y(most) - (text.Height / 2)));
        }

        double Y(double width) => area.Bottom - (width / curve.WidestMetres * area.Height);
    }

    // The surface runs straight across from the section to its point here (D13).
    private void DrawTime(DrawingContext context, CrossSectionPeriod period, Frame frame)
    {
        if (Time < period.Start || Time > period.End)
            return;
        var x = frame.X(Time);
        context.DrawLine(new Pen(Brush(AccentColor), 1.5), new Point(x, frame.Area.Top - 4), new Point(x, frame.Area.Bottom));
        if (Level is { } level)
        {
            var point = new Point(x, frame.Y(level));
            context.DrawLine(new Pen(Brush(AccentColor), 1) { DashStyle = Dots }, new Point(0, point.Y), point);
            context.DrawEllipse(Brush(SurfaceColor), new Pen(Brush(AccentColor), 2), point, 5, 5);
        }

        var text = Text(ClockText ?? string.Empty, AccentColor, bold: true);
        context.DrawText(text, new Point(
            Math.Clamp(x - (text.Width / 2), 0, Math.Max(0, Bounds.Width - text.Width)),
            frame.Area.Top - 6 - text.Height));
    }

    private static List<List<(CrossSectionPeriodStep Step, double Value)>> Parts(IReadOnlyList<CrossSectionPeriodStep> steps, Func<CrossSectionPeriodStep, double?> value)
    {
        var parts = new List<List<(CrossSectionPeriodStep, double)>>();
        List<(CrossSectionPeriodStep, double)>? part = null;
        foreach (var step in steps)
        {
            if (value(step) is not { } v)
            {
                part = null;
                continue;
            }

            if (part is null)
                parts.Add(part = []);
            part.Add((step, v));
        }

        return parts;
    }

    private static StreamGeometry Line(List<Point> points)
    {
        var geometry = new StreamGeometry();
        using var sink = geometry.Open();
        sink.BeginFigure(points[0], isFilled: false);
        foreach (var point in points.Skip(1))
            sink.LineTo(point);
        sink.EndFigure(isClosed: false);
        return geometry;
    }

    private static StreamGeometry Band(List<Point> points, double bottom)
    {
        var geometry = new StreamGeometry();
        using var sink = geometry.Open();
        sink.BeginFigure(new Point(points[0].X, bottom), isFilled: true);
        foreach (var point in points)
            sink.LineTo(point);
        sink.LineTo(new Point(points[^1].X, bottom));
        sink.EndFigure(isClosed: true);
        return geometry;
    }

    private FormattedText Text(string text, Color color, bool bold = false) => new(
        text,
        CultureInfo.CurrentCulture,
        FlowDirection.LeftToRight,
        new Typeface(TextElement.GetFontFamily(this), FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal),
        CrossSectionPlotControl.FontSizePx,
        Brush(color));

    private static ImmutableSolidColorBrush Brush(Color color, double opacity = 1) => new(color, opacity);

    /// <summary>The curve's area and scales, with the width's area under it.</summary>
    private readonly record struct Frame(Rect Area, Rect? Widths, double Lowest, double Highest, DateTimeOffset Start, DateTimeOffset End)
    {
        public double X(DateTimeOffset time) => Area.Left + ((time - Start) / (End - Start) * Area.Width);

        public double Y(double height) => Area.Top + ((Highest - height) / (Highest - Lowest) * Area.Height);

        public DateTimeOffset TimeAt(double x) => Start + (Math.Clamp((x - Area.Left) / Area.Width, 0, 1) * (End - Start));

        public static Frame? Of(CrossSectionTideControl control)
        {
            if (control is not { Curve.Period: { } period, Section: { } section } || period.End <= period.Start)
                return null;
            var area = new Rect(
                LeftMargin,
                CrossSectionPlotControl.TopMargin,
                Math.Max(0, control.Bounds.Width - LeftMargin - RightMargin),
                Math.Max(0, control.Bounds.Height - CrossSectionPlotControl.TopMargin - CrossSectionPlotControl.BottomMargin));
            if (area.Width < 20 || area.Height < 20)
                return null;
            var (lowest, highest) = CrossSectionPlotControl.HeightRange(section);
            var frame = new Frame(area, null, lowest, highest, period.Start, period.End);
            var floor = Math.Min(0, period.Steps.Min(s => s.WaterLevel?.TotalMetres) ?? 0);
            var top = frame.Y(floor) + CaptionHeight;
            return area.Bottom - top >= LeastWidthHeight
                ? frame with { Widths = new Rect(new Point(area.Left, top), area.BottomRight) }
                : frame;
        }
    }

    private sealed class TidePeer(CrossSectionTideControl owner) : ControlAutomationPeer(owner), IValueProvider
    {
        public bool IsReadOnly => owner.Curve is null;

        public string? Value => owner.ValueText;

        public void SetValue(string? value)
        {
            if (owner.SetText?.Invoke(value) != true)
                throw new ArgumentException(Strings.CrossSection_InvalidTideTime);
        }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

        protected override bool IsContentElementCore() => true;

        protected override bool IsControlElementCore() => true;
    }
}
