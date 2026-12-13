using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// The Own ship panel's heading dial (own-ship UX design P5a): a head-up
/// gyro-repeater card that turns under a fixed lubber line to
/// <see cref="Heading"/>, with an orange set-heading bug on the rim at
/// <see cref="RangeBase.Value"/>. Dragging the bug, or pressing ←/→
/// (Shift for 10°) while the dial has focus, sets the heading.
/// </summary>
/// <remarks>
/// A <see cref="RangeBase"/>, so screen readers and the <c>ui_*</c> tools
/// read and set the set heading through its range-value automation peer as
/// well as through the pointer. The centre is left clear for the typed entry
/// the panel lays over it.
/// </remarks>
internal sealed class HeadingDial : RangeBase
{
    /// <summary>The ship's heading now, degrees true: the card turns so it is under the lubber line.</summary>
    public static readonly StyledProperty<double> HeadingProperty =
        AvaloniaProperty.Register<HeadingDial, double>(nameof(Heading));

    /// <summary>The share of the radius inside which a press doesn't grab the bug (the centre entry).</summary>
    private const double InnerGrabFraction = 0.5;

    private bool _dragging;

    static HeadingDial()
    {
        AffectsRender<HeadingDial>(HeadingProperty, ValueProperty);
        FocusableProperty.OverrideDefaultValue<HeadingDial>(true);
        MinimumProperty.OverrideDefaultValue<HeadingDial>(0.0);
        MaximumProperty.OverrideDefaultValue<HeadingDial>(360.0);
        SmallChangeProperty.OverrideDefaultValue<HeadingDial>(1.0);
        LargeChangeProperty.OverrideDefaultValue<HeadingDial>(10.0);
    }

    /// <summary>Creates the dial.</summary>
    public HeadingDial()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    /// <inheritdoc cref="HeadingProperty" />
    public double Heading
    {
        get => GetValue(HeadingProperty);
        set => SetValue(HeadingProperty, value);
    }

    /// <summary>
    /// The set heading a point on the dial gives: its direction from the
    /// centre, head-up, added to <see cref="Heading"/>.
    /// </summary>
    /// <param name="point">A point in the dial's coordinates.</param>
    public double HeadingAt(Point point)
    {
        var centre = new Point(Bounds.Width / 2.0, Bounds.Height / 2.0);
        var dx = point.X - centre.X;
        var dy = point.Y - centre.Y;
        var screen = Math.Atan2(dx, -dy) * 180.0 / Math.PI;
        return Normalize(Heading + screen);
    }

    /// <summary>Where the bug is drawn, in the dial's coordinates.</summary>
    public Point BugPoint()
    {
        var (centre, radius) = Geometry();
        return Polar(centre, radius - 6.0, Value - Heading);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var (centre, radius) = Geometry();
        if (radius <= 8.0)
            return;

        var foreground = Brush("ForegroundColor", Brushes.Black);
        var muted = Brush("BorderColor", Brushes.Gray);
        var accent = Brush("OwnShipAccentBrush", Brushes.OrangeRed);
        var face = Brush("MutedBackgroundColor", Brushes.Transparent);

        context.DrawEllipse(face, new Pen(muted, 1.0), centre, radius, radius);

        // The card: a tick every 5°, longer every 10°, figures every 30°.
        var tickPen = new Pen(muted, 1.0) { LineCap = PenLineCap.Round };
        var majorPen = new Pen(foreground, 1.4) { LineCap = PenLineCap.Round };
        var typeface = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var figureSize = Math.Max(8.0, radius * 0.12);
        for (var bearing = 0; bearing < 360; bearing += 5)
        {
            var screen = bearing - Heading;
            var major = bearing % 10 == 0;
            var length = bearing % 30 == 0 ? radius * 0.14 : major ? radius * 0.09 : radius * 0.05;
            context.DrawLine(major ? majorPen : tickPen, Polar(centre, radius - 2.0, screen), Polar(centre, radius - 2.0 - length, screen));
            if (bearing % 30 != 0)
                continue;
            var label = bearing switch
            {
                0 => "N",
                90 => "E",
                180 => "S",
                270 => "W",
                _ => (bearing / 10).ToString(CultureInfo.InvariantCulture),
            };
            var text = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, figureSize, foreground);
            var at = Polar(centre, radius - 2.0 - radius * 0.14 - figureSize * 0.8, screen);
            context.DrawText(text, new Point(at.X - text.Width / 2.0, at.Y - text.Height / 2.0));
        }

        // The lubber line, fixed at the top: the ship's head.
        var lubber = new Pen(accent, 2.5) { LineCap = PenLineCap.Round };
        context.DrawLine(lubber, new Point(centre.X, centre.Y - radius - 3.0), new Point(centre.X, centre.Y - radius * 0.72));

        // The set-heading bug on the rim.
        var bugAngle = Value - Heading;
        var tip = Polar(centre, radius - 10.0, bugAngle);
        var left = Polar(centre, radius + 1.0, bugAngle - 6.0);
        var right = Polar(centre, radius + 1.0, bugAngle + 6.0);
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(tip, isFilled: true);
            g.LineTo(right);
            g.LineTo(left);
            g.EndFigure(isClosed: true);
        }
        context.DrawGeometry(accent, new Pen(Brushes.White, 1.0), geometry);

        if (IsFocused)
            context.DrawEllipse(null, new Pen(accent, 1.0), centre, radius + 2.0, radius + 2.0);
    }

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var (centre, radius) = Geometry();
        var point = e.GetPosition(this);
        var distance = Math.Sqrt(Math.Pow(point.X - centre.X, 2) + Math.Pow(point.Y - centre.Y, 2));
        if (distance < radius * InnerGrabFraction || distance > radius + 8.0)
            return;
        _dragging = true;
        Focus();
        e.Pointer.Capture(this);
        Value = HeadingAt(point);
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging)
            return;
        Value = HeadingAt(e.GetPosition(this));
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging)
            return;
        _dragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = false;
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
            return;
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? LargeChange : SmallChange;
        switch (e.Key)
        {
            case Key.Left:
                Value = Normalize(Value - step);
                e.Handled = true;
                break;
            case Key.Right:
                Value = Normalize(Value + step);
                e.Handled = true;
                break;
        }
    }

    /// <inheritdoc />
    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        InvalidateVisual();
    }

    private (Point Centre, double Radius) Geometry()
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        return (new Point(Bounds.Width / 2.0, Bounds.Height / 2.0), size / 2.0 - 6.0);
    }

    // Screen angle 0 is up, clockwise positive.
    private static Point Polar(Point centre, double radius, double degrees)
    {
        var radians = degrees * Math.PI / 180.0;
        return new Point(centre.X + radius * Math.Sin(radians), centre.Y - radius * Math.Cos(radians));
    }

    private static double Normalize(double degrees)
    {
        var r = degrees % 360.0;
        return r < 0.0 ? r + 360.0 : r;
    }

    private IBrush Brush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var resource)
            ? resource switch
            {
                IBrush brush => brush,
                Color color => new SolidColorBrush(color),
                _ => fallback,
            }
            : fallback;
}
