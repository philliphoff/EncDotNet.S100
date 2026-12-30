using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// The section (cross-section design note D5, D6, D10, D16–D20): heights
/// relative to chart datum, A on the left. The seabed stays where it is; the
/// water surface, the keel and the needed depth move with the water level.
/// Hovering it, or Left and Right while it has focus, marks a point on the
/// line. Its container gives the same facts as text.
/// </summary>
internal sealed class CrossSectionPlotControl : Control
{
    public static readonly StyledProperty<CrossSectionPlot?> PlotProperty =
        AvaloniaProperty.Register<CrossSectionPlotControl, CrossSectionPlot?>(nameof(Plot));

    public static readonly StyledProperty<double?> CursorDistanceProperty =
        AvaloniaProperty.Register<CrossSectionPlotControl, double?>(nameof(CursorDistance));

    public static readonly StyledProperty<IBrush?> AccentBrushProperty =
        AvaloniaProperty.Register<CrossSectionPlotControl, IBrush?>(nameof(AccentBrush));

    public static readonly StyledProperty<Color> SuccessColorProperty =
        AvaloniaProperty.Register<CrossSectionPlotControl, Color>(nameof(SuccessColor), Color.FromRgb(0x13, 0x89, 0x5B));

    public static readonly StyledProperty<Color> DestructiveColorProperty =
        AvaloniaProperty.Register<CrossSectionPlotControl, Color>(nameof(DestructiveColor), Color.FromRgb(0xD4, 0x2A, 0x3A));

    public static readonly StyledProperty<Color> WarningColorProperty =
        AvaloniaProperty.Register<CrossSectionPlotControl, Color>(nameof(WarningColor), Color.FromRgb(0xB0, 0x7D, 0x00));

    public static readonly StyledProperty<Color> MutedColorProperty =
        AvaloniaProperty.Register<CrossSectionPlotControl, Color>(nameof(MutedColor), Color.FromRgb(0x5E, 0x6B, 0x7E));

    public static readonly StyledProperty<Color> InkColorProperty =
        AvaloniaProperty.Register<CrossSectionPlotControl, Color>(nameof(InkColor), Colors.Black);

    public static readonly StyledProperty<Color> SurfaceColorProperty =
        AvaloniaProperty.Register<CrossSectionPlotControl, Color>(nameof(SurfaceColor), Colors.White);

    private const double LeftMargin = 40;
    private const double MinRightMargin = 104;
    private const double LevelLabelInset = 6;

    /// <summary>The most of the width the labels beside the plot take.</summary>
    private const double MostLabelShare = 0.4;

    // The tide curve beside it has the same ones, so the two share heights (D13).
    internal const double TopMargin = 36;
    internal const double BottomMargin = 18;
    internal const double FontSizePx = 10.5;
    private const double LabelGap = 13;

    /// <summary>The most of the height the day's levels take.</summary>
    private const double MostTideShare = 0.55;

    private const double EndRadius = 8;

    private static readonly ImmutableDashStyle Dashes = new([4, 3], 0);
    private static readonly ImmutableDashStyle Dots = new([1, 3], 0);

    static CrossSectionPlotControl()
    {
        AffectsRender<CrossSectionPlotControl>(
            PlotProperty, CursorDistanceProperty, AccentBrushProperty, SuccessColorProperty, DestructiveColorProperty,
            WarningColorProperty, MutedColorProperty, InkColorProperty, SurfaceColorProperty, IsFocusedProperty);
        FocusableProperty.OverrideDefaultValue<CrossSectionPlotControl>(true);
        ClipToBoundsProperty.OverrideDefaultValue<CrossSectionPlotControl>(true);
    }

    /// <summary>What to draw.</summary>
    public CrossSectionPlot? Plot
    {
        get => GetValue(PlotProperty);
        set => SetValue(PlotProperty, value);
    }

    /// <summary>The marked point's distance from A in metres, or <c>null</c>.</summary>
    public double? CursorDistance
    {
        get => GetValue(CursorDistanceProperty);
        set => SetValue(CursorDistanceProperty, value);
    }

    public IBrush? AccentBrush { get => GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }

    public Color SuccessColor { get => GetValue(SuccessColorProperty); set => SetValue(SuccessColorProperty, value); }

    public Color DestructiveColor { get => GetValue(DestructiveColorProperty); set => SetValue(DestructiveColorProperty, value); }

    public Color WarningColor { get => GetValue(WarningColorProperty); set => SetValue(WarningColorProperty, value); }

    public Color MutedColor { get => GetValue(MutedColorProperty); set => SetValue(MutedColorProperty, value); }

    public Color InkColor { get => GetValue(InkColorProperty); set => SetValue(InkColorProperty, value); }

    public Color SurfaceColor { get => GetValue(SurfaceColorProperty); set => SetValue(SurfaceColorProperty, value); }

    private Color AccentColor => (AccentBrush as ISolidColorBrush)?.Color ?? Color.FromRgb(0x25, 0x63, 0xEB);

    /// <summary>The user marked a point on the line (metres from A), or none.</summary>
    public event EventHandler<double?>? CursorRequested;

    /// <summary>The width beside the plot area for the levels' labels.</summary>
    internal double? LabelRoom => Plot is { } plot && FrameOf(plot) is { } frame ? Bounds.Width - frame.Area.Right : null;

    /// <summary>How many times larger heights are drawn than distances (D6), or <c>null</c> with nothing drawn.</summary>
    internal double? VerticalStretch => Plot is { } plot && FrameOf(plot) is { } frame ? frame.Stretch : null;

    /// <summary>Where a height is down the control, for tests.</summary>
    internal double? YOf(double height) => Plot is { } plot && FrameOf(plot) is { } frame ? frame.Y(height) : null;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Plot is not { } plot || FrameOf(plot) is not { } frame)
            return;
        CursorRequested?.Invoke(this, frame.DistanceAt(e.GetPosition(this).X));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        // The keyboard's mark stays.
        if (!IsFocused)
            CursorRequested?.Invoke(this, null);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Plot is not { } plot)
            return;
        var step = plot.Length * (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0.1 : 0.01);
        var from = CursorDistance ?? plot.Length / 2;
        double? to = e.Key switch
        {
            Key.Left => from - step,
            Key.Right => from + step,
            Key.Home => 0,
            Key.End => plot.Length,
            _ => null,
        };
        if (to is not { } distance)
            return;
        CursorRequested?.Invoke(this, Math.Clamp(distance, 0, plot.Length));
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        // Hit-testable everywhere.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Plot is not { } plot || FrameOf(plot) is not { } frame)
            return;

        // The low-light chrome themes are dark too, so go by the surface.
        var dark = SurfaceColor.R + SurfaceColor.G + SurfaceColor.B < 3 * 128;
        var water = Brush(dark ? Color.FromRgb(0x17, 0x2F, 0x52) : Color.FromRgb(0xCF, 0xE3, 0xF8));
        var seabed = Brush(dark ? Color.FromRgb(0x4B, 0x41, 0x30) : Color.FromRgb(0xE6, 0xDB, 0xB9));
        var edge = Brush(dark ? Color.FromRgb(0xC4, 0xB1, 0x86) : Color.FromRgb(0x84, 0x72, 0x46));
        var runs = Runs(plot);

        using (context.PushClip(frame.Area))
        {
            DrawWater(context, plot, frame, runs, water);
            DrawGaps(context, plot, frame);
            foreach (var run in runs)
                context.DrawGeometry(seabed, null, Band(run, frame, v => v.Height, _ => frame.Lowest));
            DrawAreaRanges(context, plot, frame);
            DrawUncertainty(context, runs, frame, edge);
            foreach (var run in runs)
                context.DrawGeometry(null, new Pen(edge, 1.5), Line(run, frame, v => v.Height));
            DrawBelowSurface(context, plot, frame, runs, opacity: 0.35);
            DrawLevels(context, plot, frame);
            DrawSurface(context, plot, frame, runs);
        }

        DrawAxes(context, plot, frame);
        DrawDangers(context, plot, frame);
        DrawStretches(context, plot, frame);
        DrawEnds(context, frame);
        DrawLineLabels(context, plot, frame);
        DrawCursor(context, plot, frame);
        if (IsFocused)
            context.DrawRectangle(null, new Pen(Brush(AccentColor), 1) { DashStyle = DashStyle.Dash }, new Rect(Bounds.Size).Deflate(0.5));
    }

    // Water fills down to the bottom of the plot; the seabed drawn over it
    // leaves it only where there is some, so a bank above it reads as dry.
    private void DrawWater(DrawingContext context, CrossSectionPlot plot, Frame frame, List<List<Vertex>> runs, IBrush water)
    {
        var tint = Brush(SuccessColor, 0.28);
        var ukc = Brush(WarningColor, 0.4);
        foreach (var run in runs)
        {
            foreach (var wet in Wet(run))
            {
                context.DrawGeometry(water, null, Band(wet, frame, v => v.Level!.Value, _ => frame.Lowest));
            }

            foreach (var stretch in plot.Stretches)
            {
                var part = Cut(run, stretch.Start, stretch.End);
                if (part.Count > 1)
                    context.DrawGeometry(tint, null, Band(part, frame, v => v.Level ?? 0, _ => frame.Lowest));
            }

            if (plot is { Keel: { } keel, Needed: { } needed })
                context.DrawGeometry(ukc, null, Band(run, frame, v => (v.Level ?? 0) - keel.Height, v => (v.Level ?? 0) - needed.Height));
        }

        DrawBelowSurface(context, plot, frame, runs, opacity: 1);
    }

    // The keel line, solid, and the needed depth, dashed. Drawn under the
    // seabed, and again faintly over it so they can be followed into a bank.
    private void DrawBelowSurface(DrawingContext context, CrossSectionPlot plot, Frame frame, List<List<Vertex>> runs, double opacity)
    {
        foreach (var run in runs)
        {
            if (plot.Keel is { } keel)
                context.DrawGeometry(null, new Pen(Brush(InkColor, opacity), 1.5), Line(run, frame, v => (v.Level ?? 0) - keel.Height));
            if (plot.Needed is { } needed)
                context.DrawGeometry(null, new Pen(Brush(WarningColor, opacity), 1.5) { DashStyle = Dashes }, Line(run, frame, v => (v.Level ?? 0) - needed.Height));
        }
    }

    private void DrawSurface(DrawingContext context, CrossSectionPlot plot, Frame frame, List<List<Vertex>> runs)
    {
        var pen = new Pen(Brush(AccentColor), 2) { DashStyle = plot.IsPredicted ? Dashes : null };
        foreach (var run in runs)
        {
            foreach (var wet in Wet(run))
            {
                // Only over water: a bank above it has no surface.
                var covered = new List<Vertex>();
                foreach (var v in wet)
                {
                    if (v.Level > v.Height)
                    {
                        covered.Add(v);
                        continue;
                    }

                    Flush();
                }

                Flush();

                void Flush()
                {
                    if (covered.Count > 1)
                        context.DrawGeometry(null, pen, Line(covered, frame, v => v.Level!.Value));
                    covered = [];
                }
            }
        }
    }

    private void DrawLevels(DrawingContext context, CrossSectionPlot plot, Frame frame)
    {
        var pen = new Pen(Brush(AccentColor, 0.8), 1) { DashStyle = Dots };
        foreach (var level in new[] { plot.HighWater, plot.LowWater })
        {
            if (level is not null)
                context.DrawLine(pen, new Point(frame.Area.Left, frame.Y(level.Height)), new Point(frame.Area.Right, frame.Y(level.Height)));
        }
    }

    private void DrawGaps(DrawingContext context, CrossSectionPlot plot, Frame frame)
    {
        var fill = Brush(MutedColor, 0.12);
        var half = HalfStep(plot);
        foreach (var gap in plot.Gaps)
        {
            var rect = frame.Span(Math.Max(0, gap.Start - half), Math.Min(plot.Length, gap.End + half));
            context.FillRectangle(fill, rect);
            Hatch(context, rect, Brush(MutedColor, 0.6));
            var text = Text(gap.Label, InkColor);
            if (text.Width + 8 > rect.Width)
                continue;
            var box = new Rect(rect.Center.X - (text.Width / 2) - 4, rect.Center.Y - 9, text.Width + 8, 18);
            context.DrawRectangle(Brush(SurfaceColor, 0.9), null, box, 4, 4);
            context.DrawText(text, new Point(box.Left + 4, box.Center.Y - (text.Height / 2)));
        }
    }

    // D16: hatched from an area's minimum depth down to its maximum.
    private void DrawAreaRanges(DrawingContext context, CrossSectionPlot plot, Frame frame)
    {
        var half = HalfStep(plot);
        for (var i = 0; i < plot.Points.Count; i++)
        {
            var point = plot.Points[i];
            if (point.LowestHeight is not { } lowest)
                continue;
            var first = i;
            while (i + 1 < plot.Points.Count && plot.Points[i + 1].LowestHeight == lowest && plot.Points[i + 1].Height == point.Height)
                i++;
            var span = frame.Span(Math.Max(0, plot.Points[first].Distance - half), Math.Min(plot.Length, plot.Points[i].Distance + half));
            var rect = new Rect(new Point(span.Left, frame.Y(point.Height)), new Point(span.Right, Math.Min(frame.Area.Bottom, frame.Y(lowest))));
            context.FillRectangle(Brush(SurfaceColor, 0.45), rect);
            Hatch(context, rect, Brush(MutedColor, 0.8));
        }
    }

    private static void DrawUncertainty(DrawingContext context, List<List<Vertex>> runs, Frame frame, ISolidColorBrush edge)
    {
        var band = new ImmutableSolidColorBrush(edge.Color, 0.35);
        foreach (var run in runs)
        {
            if (run.Any(v => v.Uncertainty > 0))
                context.DrawGeometry(band, null, Band(run, frame, v => v.Height + v.Uncertainty, v => v.Height - v.Uncertainty));
        }
    }

    private void DrawAxes(DrawingContext context, CrossSectionPlot plot, Frame frame)
    {
        var rule = new Pen(Brush(MutedColor, 0.5), 1);
        context.DrawLine(rule, frame.Area.BottomLeft, frame.Area.BottomRight);

        // Heights, in the depth unit: chart datum is named.
        var step = NiceStep((frame.Highest - frame.Lowest) * plot.UnitsPerMetre, Math.Max(2, (int)(frame.Area.Height / 32)));
        for (var value = Math.Ceiling(frame.Lowest * plot.UnitsPerMetre / step) * step; value <= frame.Highest * plot.UnitsPerMetre; value += step)
        {
            var isDatum = Math.Abs(value) < step / 1000;
            var y = frame.Y(value / plot.UnitsPerMetre);
            var label = isDatum
                ? Strings.CrossSection_ChartDatumAxis
                : (value > 0 ? "+" : "−") + Math.Abs(value).ToString("0.##", CultureInfo.CurrentCulture);
            var text = Text(label, MutedColor);
            context.DrawText(text, new Point(frame.Area.Left - 6 - text.Width, y - (text.Height / 2)));
            context.DrawLine(isDatum ? rule : new Pen(Brush(MutedColor, 0.15), 1), new Point(frame.Area.Left, y), new Point(frame.Area.Right, y));
        }

        // Distances from A.
        var total = Text(string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_WidthFormat, Metres(plot.Length)), MutedColor);
        var top = frame.Area.Bottom + 3;
        context.DrawText(total, new Point(frame.Area.Right - (total.Width / 2), top));
        var along = NiceStep(plot.Length, Math.Max(2, (int)(frame.Area.Width / 90)));
        for (var distance = 0.0; distance < plot.Length; distance += along)
        {
            var text = Text(Metres(distance), MutedColor);
            var x = frame.X(distance) - (text.Width / 2);
            if (x + text.Width + 8 < frame.Area.Right - (total.Width / 2))
                context.DrawText(text, new Point(x, top));
        }

        // D6: the stretch is always stated.
        var stretch = Text(
            string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_VerticalFormat, frame.Stretch.ToString(frame.Stretch >= 9.95 ? "#,0" : "0.0", CultureInfo.CurrentCulture)),
            InkColor);
        var box = new Rect(frame.Area.Left + 4, frame.Area.Bottom - stretch.Height - 7, stretch.Width + 8, stretch.Height + 3);
        context.DrawRectangle(Brush(SurfaceColor, 0.8), null, box, 3, 3);
        context.DrawText(stretch, new Point(box.Left + 4, box.Top + 1.5));

        static string Metres(double value) => Math.Floor(value + 1e-6).ToString("#,0", CultureInfo.CurrentCulture);
    }

    // D7: a bracket with end ticks and the number, so it doesn't rest on the green.
    private void DrawStretches(DrawingContext context, CrossSectionPlot plot, Frame frame)
    {
        const double y = TopMargin - 8;
        var side = new Pen(Brush(SuccessColor, 0.8), 1) { DashStyle = Dots };
        foreach (var stretch in plot.Stretches)
        {
            var pen = new Pen(Brush(SuccessColor), stretch.IsWidest ? 2 : 1);
            var (left, right) = (frame.X(stretch.Start), frame.X(stretch.End));
            context.DrawLine(pen, new Point(left, y), new Point(right, y));
            context.DrawLine(pen, new Point(left, y - 4), new Point(left, y + 4));
            context.DrawLine(pen, new Point(right, y - 4), new Point(right, y + 4));
            context.DrawLine(side, new Point(left, y + 4), new Point(left, frame.Area.Bottom));
            context.DrawLine(side, new Point(right, y + 4), new Point(right, frame.Area.Bottom));
            var text = Text(stretch.Label, SuccessColor, stretch.IsWidest ? 12 : FontSizePx, stretch.IsWidest);
            if (stretch.IsWidest || text.Width < right - left)
            {
                var x = Math.Clamp(((left + right) / 2) - (text.Width / 2), frame.Area.Left + EndRadius + 4, frame.Area.Right - EndRadius - 4 - text.Width);
                context.DrawText(text, new Point(x, y - 5 - text.Height));
            }
        }
    }

    private void DrawEnds(DrawingContext context, Frame frame)
    {
        foreach (var (letter, x) in new[] { (Strings.CrossSection_EndA, frame.Area.Left), (Strings.CrossSection_EndB, frame.Area.Right) })
        {
            var centre = new Point(x, EndRadius + 2);
            context.DrawEllipse(Brush(SurfaceColor), new Pen(Brush(AccentColor), 1.5), centre, EndRadius, EndRadius);
            var text = Text(letter, InkColor, FontSizePx, bold: true);
            context.DrawText(text, new Point(centre.X - (text.Width / 2), centre.Y - (text.Height / 2)));
        }
    }

    // D10: at its distance from A, up to its depth, or the full height when that's unknown.
    private void DrawDangers(DrawingContext context, CrossSectionPlot plot, Frame frame)
    {
        var taken = new List<Rect>();
        foreach (var danger in plot.Dangers.OrderByDescending(d => d.Blocks))
        {
            var color = danger.Blocks ? DestructiveColor : MutedColor;
            var x = frame.X(danger.Distance);
            var top = danger.Height is { } height ? Math.Clamp(frame.Y(height), frame.Area.Top, frame.Area.Bottom) : frame.Area.Top;
            if (danger.Blocks)
            {
                var span = frame.Span(danger.Start, danger.End);
                context.FillRectangle(Brush(color, 0.12), new Rect(new Point(span.Left, top), new Point(Math.Max(span.Right, span.Left + 1), frame.Area.Bottom)));
            }

            context.DrawLine(new Pen(Brush(color), 2) { DashStyle = danger.Height is null ? Dashes : null }, new Point(x, top), new Point(x, frame.Area.Bottom));
            var pen = new Pen(Brush(color), 2);
            context.DrawLine(pen, new Point(x - 4, top - 4), new Point(x + 4, top + 4));
            context.DrawLine(pen, new Point(x - 4, top + 4), new Point(x + 4, top - 4));

            var text = Text(danger.Label, InkColor);
            var left = x + 8 + text.Width > frame.Area.Right ? x - 8 - text.Width : x + 8;
            var box = new Rect(left - 2, Math.Clamp(top - 6, frame.Area.Top, frame.Area.Bottom - 14), text.Width + 4, text.Height + 2);
            if (taken.Any(t => t.Intersects(box)))
                continue;
            taken.Add(box);
            context.DrawRectangle(Brush(SurfaceColor, 0.85), null, box, 3, 3);
            context.DrawText(text, new Point(box.Left + 2, box.Top + 1));
        }
    }

    // D5: a drawn line always has its value beside it, moved apart where they'd overlap.
    private void DrawLineLabels(DrawingContext context, CrossSectionPlot plot, Frame frame)
    {
        var level = plot.Points.Where(p => p.WaterLevel is not null).Select(p => p.WaterLevel!.Value).LastOrDefault();
        var labels = new List<(double Y, string Text, Color Color, bool Bold)>();
        if (plot.SurfaceLabel is { } surface)
            labels.Add((frame.Y(level), surface, AccentColor, true));
        if (plot.HighWater is { } high)
            labels.Add((frame.Y(high.Height), high.Label, AccentColor, false));
        if (plot.LowWater is { } low)
            labels.Add((frame.Y(low.Height), low.Label, AccentColor, false));
        if (plot.Keel is { } keel)
            labels.Add((frame.Y(level - keel.Height), keel.Label, InkColor, false));
        if (plot.Needed is { } needed)
            labels.Add((frame.Y(level - needed.Height), needed.Label, WarningColor, false));
        if (labels.Count == 0)
            return;

        labels.Sort((a, b) => a.Y.CompareTo(b.Y));
        var ys = labels.Select(l => l.Y).ToArray();
        for (var i = 1; i < ys.Length; i++)
            ys[i] = Math.Max(ys[i], ys[i - 1] + LabelGap);
        var limit = frame.Area.Bottom;
        for (var i = ys.Length - 1; i >= 0; i--)
        {
            ys[i] = Math.Min(ys[i], limit);
            limit = ys[i] - LabelGap;
        }

        var x = frame.Area.Right + LevelLabelInset;
        for (var i = 0; i < ys.Length; i++)
        {
            var text = Text(labels[i].Text, labels[i].Color, FontSizePx, labels[i].Bold);
            context.DrawText(text, new Point(x, ys[i] - (text.Height / 2)));
        }
    }

    private void DrawCursor(DrawingContext context, CrossSectionPlot plot, Frame frame)
    {
        if (CursorDistance is not { } distance || plot.Points.Count == 0)
            return;
        var point = plot.Points.MinBy(p => Math.Abs(p.Distance - distance));
        var x = frame.X(point.Distance);
        var pen = new Pen(Brush(InkColor), 1);
        context.DrawLine(pen, new Point(x, frame.Area.Top), new Point(x, frame.Area.Bottom));
        if (point.Seabed is CrossSectionSeabed.Surveyed or CrossSectionSeabed.Area)
            context.DrawEllipse(Brush(SurfaceColor), new Pen(Brush(InkColor), 2), new Point(x, frame.Y(point.Height)), 4, 4);
    }

    /// <summary>The plot area, narrowed when the labels beside it need more than the usual room.</summary>
    private Frame? FrameOf(CrossSectionPlot plot)
    {
        var size = Bounds.Size;
        string?[] labels = [plot.SurfaceLabel, plot.HighWater?.Label, plot.LowWater?.Label, plot.Keel?.Label, plot.Needed?.Label];
        var widest = labels.Max(l => l is null ? 0 : Text(l, InkColor, FontSizePx, bold: true).Width);
        var margin = Math.Max(MinRightMargin, Math.Min(LevelLabelInset + Math.Ceiling(widest) + 2, size.Width * MostLabelShare));
        return Frame.Of(plot, size, margin);
    }

    private static void Hatch(DrawingContext context, Rect rect, IBrush brush)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
            return;
        var pen = new Pen(brush, 1);
        using (context.PushClip(rect))
        {
            for (var x = rect.Left - rect.Height; x < rect.Right; x += 8)
                context.DrawLine(pen, new Point(x, rect.Bottom), new Point(x + rect.Height, rect.Top));
        }
    }

    private FormattedText Text(string text, Color color, double size = FontSizePx, bool bold = false) => new(
        text,
        CultureInfo.CurrentCulture,
        FlowDirection.LeftToRight,
        new Typeface(TextElement.GetFontFamily(this), FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal),
        size,
        Brush(color));

    private static ImmutableSolidColorBrush Brush(Color color, double opacity = 1) => new(color, opacity);

    /// <summary>A step of 1, 2 or 5 times a power of ten that gives about <paramref name="count"/> ticks.</summary>
    internal static double NiceStep(double span, int count)
    {
        if (!(span > 0) || !double.IsFinite(span))
            return 1;
        var raw = span / Math.Max(1, count);
        var power = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        return (raw / power) switch
        {
            <= 1 => power,
            <= 2 => 2 * power,
            <= 5 => 5 * power,
            _ => 10 * power,
        };
    }

    /// <summary>The heights the section shows, for the tide curve beside it (D13).</summary>
    internal static (double Lowest, double Highest) HeightRange(CrossSectionPlot plot) => Frame.HeightRange(plot);

    private static double HalfStep(CrossSectionPlot plot) =>
        plot.Points.Count > 1 ? (plot.Points[1].Distance - plot.Points[0].Distance) / 2 : 0;

    private readonly record struct Vertex(double Distance, double Height, double Uncertainty, double? Level);

    // The seabed as polylines, one per part with a depth. Surveyed samples are
    // joined; an area is a step as wide as its samples (D16), and a part ends
    // half a sample from a gap (D17).
    private static List<List<Vertex>> Runs(CrossSectionPlot plot)
    {
        var runs = new List<List<Vertex>>();
        var half = HalfStep(plot);
        List<Vertex>? run = null;
        for (var i = 0; i < plot.Points.Count; i++)
        {
            var p = plot.Points[i];
            if (p.Seabed is CrossSectionSeabed.None or CrossSectionSeabed.Land)
            {
                run = null;
                continue;
            }

            if (run is null)
                runs.Add(run = []);
            var surveyed = p.Seabed == CrossSectionSeabed.Surveyed;
            var at = new Vertex(p.Distance, p.Height, p.Uncertainty ?? 0, p.WaterLevel);
            if (i > 0 && !(surveyed && plot.Points[i - 1].Seabed == CrossSectionSeabed.Surveyed))
                run.Add(at with { Distance = p.Distance - half });
            run.Add(at);
            if (i < plot.Points.Count - 1 && !(surveyed && plot.Points[i + 1].Seabed == CrossSectionSeabed.Surveyed))
                run.Add(at with { Distance = p.Distance + half });
        }

        return runs;
    }

    private static IEnumerable<List<Vertex>> Wet(List<Vertex> run)
    {
        var part = new List<Vertex>();
        foreach (var v in run)
        {
            if (v.Level is not null)
            {
                part.Add(v);
                continue;
            }

            if (part.Count > 1)
                yield return part;
            part = [];
        }

        if (part.Count > 1)
            yield return part;
    }

    private static List<Vertex> Cut(List<Vertex> run, double start, double end) =>
        run.Where(v => v.Distance >= start - 1e-6 && v.Distance <= end + 1e-6).ToList();

    private static StreamGeometry Line(List<Vertex> run, Frame frame, Func<Vertex, double> height)
    {
        var geometry = new StreamGeometry();
        using var sink = geometry.Open();
        for (var i = 0; i < run.Count; i++)
        {
            var point = new Point(frame.X(run[i].Distance), frame.Y(height(run[i])));
            if (i == 0)
                sink.BeginFigure(point, isFilled: false);
            else
                sink.LineTo(point);
        }

        sink.EndFigure(isClosed: false);
        return geometry;
    }

    private static StreamGeometry Band(List<Vertex> run, Frame frame, Func<Vertex, double> top, Func<Vertex, double> bottom)
    {
        var geometry = new StreamGeometry();
        using var sink = geometry.Open();
        for (var i = 0; i < run.Count; i++)
        {
            var point = new Point(frame.X(run[i].Distance), frame.Y(top(run[i])));
            if (i == 0)
                sink.BeginFigure(point, isFilled: true);
            else
                sink.LineTo(point);
        }

        for (var i = run.Count - 1; i >= 0; i--)
            sink.LineTo(new Point(frame.X(run[i].Distance), frame.Y(bottom(run[i]))));
        sink.EndFigure(isClosed: true);
        return geometry;
    }

    /// <summary>The plot area and its scales.</summary>
    private readonly record struct Frame(Rect Area, double Length, double Lowest, double Highest)
    {
        public double Stretch => Area.Height / (Highest - Lowest) / (Area.Width / Length);

        public double X(double distance) => Area.Left + (distance / Length * Area.Width);

        public double Y(double height) => Area.Top + ((Highest - height) / (Highest - Lowest) * Area.Height);

        public double DistanceAt(double x) => Math.Clamp((x - Area.Left) / Area.Width, 0, 1) * Length;

        public Rect Span(double start, double end) => new(new Point(X(start), Area.Top), new Point(X(end), Area.Bottom));

        public static Frame? Of(CrossSectionPlot plot, Size size, double rightMargin)
        {
            var area = new Rect(
                LeftMargin,
                TopMargin,
                Math.Max(0, size.Width - LeftMargin - rightMargin),
                Math.Max(0, size.Height - TopMargin - BottomMargin));
            if (area.Width < 20 || area.Height < 20 || !(plot.Length > 0))
                return null;

            var (lowest, highest) = HeightRange(plot);
            return new Frame(area, plot.Length, lowest, highest);
        }

        /// <summary>The heights shown, from the bottom of the plot to its top.</summary>
        public static (double Lowest, double Highest) HeightRange(CrossSectionPlot plot)
        {
            // Chart datum is always in view, with every line that's drawn.
            double low = 0, high = 0, level = 0;
            void Include(double height)
            {
                low = Math.Min(low, height);
                high = Math.Max(high, height);
            }

            foreach (var p in plot.Points)
            {
                if (p.Seabed is CrossSectionSeabed.Surveyed or CrossSectionSeabed.Area)
                {
                    Include(p.Height + (p.Uncertainty ?? 0));
                    Include(p.LowestHeight ?? (p.Height - (p.Uncertainty ?? 0)));
                }

                if (p.WaterLevel is { } w)
                {
                    Include(w);
                    level = w;
                }
            }

            if (plot.HighWater is { } hw)
                Include(hw.Height);
            if (plot.LowWater is { } lw)
                Include(lw.Height);
            if (plot.Needed is { } needed)
                Include(level - needed.Height);
            if (plot.DayLevels is { } day)
            {
                // All of the day's, so the scale stays put while the time moves.
                Include(day.Lowest - (plot.Needed?.Height ?? 0));
                Include(day.Highest);

                // The curve beside it leaves at least this much below for the width over the day.
                low = Math.Min(low, high - ((high - Math.Min(0, day.Lowest)) / MostTideShare));
            }

            foreach (var danger in plot.Dangers)
            {
                if (danger.Height is { } top)
                    Include(top);
            }

            var pad = Math.Max((high - low) * 0.08, 0.5);
            return (low - pad, high + pad);
        }
    }
}
