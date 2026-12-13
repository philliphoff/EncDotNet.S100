using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// The Own ship panel's rate-of-turn bar (own-ship UX design P5a), as on a
/// ROT indicator: a bar from the centre, red to port and green to starboard,
/// as long as <see cref="Value"/> is of <see cref="Maximum"/>. Display only;
/// the panel says the rate in words beside it.
/// </summary>
internal sealed class RateOfTurnBar : Control
{
    /// <summary>The rate of turn, degrees per minute: positive to starboard.</summary>
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<RateOfTurnBar, double>(nameof(Value));

    /// <summary>The rate at either end of the bar, degrees per minute.</summary>
    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<RateOfTurnBar, double>(nameof(Maximum), 600.0);

    static RateOfTurnBar()
    {
        AffectsRender<RateOfTurnBar>(ValueProperty, MaximumProperty);
    }

    /// <summary>Creates the bar.</summary>
    public RateOfTurnBar()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    /// <inheritdoc cref="ValueProperty" />
    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <inheritdoc cref="MaximumProperty" />
    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    /// <summary>The share of half the bar <see cref="Value"/> fills, in [-1, 1].</summary>
    public double Fraction => Maximum > 0.0 && double.IsFinite(Value) ? Math.Clamp(Value / Maximum, -1.0, 1.0) : 0.0;

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 4.0 || height <= 2.0)
            return;
        var track = Brush("MutedBackgroundColor", Brushes.LightGray);
        var tick = Brush("BorderColor", Brushes.Gray);
        context.DrawRectangle(track, null, new Rect(0, 0, width, height), height / 2.0, height / 2.0);

        var centre = width / 2.0;
        var fraction = Fraction;
        if (fraction != 0.0)
        {
            var length = Math.Abs(fraction) * centre;
            var rect = fraction > 0.0
                ? new Rect(centre, 0, length, height)
                : new Rect(centre - length, 0, length, height);
            var fill = fraction > 0.0
                ? Brush("OwnShipStarboardBrush", Brushes.Green)
                : Brush("OwnShipPortBrush", Brushes.Red);
            context.DrawRectangle(fill, null, rect, height / 2.0, height / 2.0);
        }
        context.DrawLine(new Pen(tick, 1.0), new Point(centre, -1.0), new Point(centre, height + 1.0));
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
