using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// A map pane's cursor on the Timeline (split map step 3 §2.6, D21): a flag
/// with the pane's number and time at <see cref="Position"/> along the axis
/// and, for a pane that isn't active, a dashed line down through the slider
/// and the band. It spans the whole axis, so a position is a fraction of its
/// width, but only the flag and the line take the pointer.
/// </summary>
/// <remarks>
/// <para>
/// Dragging a cursor raises <see cref="Moved"/> with the new position (and
/// whether Alt, Option on macOS, was held: move that pane alone, Q3), and
/// <see cref="Released"/> at the end, which makes the pane active. The active
/// pane's cursor is its slider's flag and takes no pointer input: the
/// slider does.
/// </para>
/// <para>
/// The keyboard and automation reach it too: it reads as a slider to screen
/// readers and the <c>ui_*</c> tools (the range value pattern, 0–1), so
/// <c>ui_set_value</c> moves the pane and makes it active. Focused, the arrow
/// keys move it by a hundredth of the axis, Page Up and Page Down by a
/// tenth, Home and End to the ends (Alt held: alone), and Enter or Space
/// makes its pane active.
/// </para>
/// </remarks>
internal sealed class TimelineCursor : Control, ICustomHitTest
{
    /// <summary>Defines the <see cref="Position"/> property.</summary>
    public static readonly StyledProperty<double> PositionProperty =
        AvaloniaProperty.Register<TimelineCursor, double>(nameof(Position), double.NaN);

    /// <summary>Defines the <see cref="Flag"/> property.</summary>
    public static readonly StyledProperty<string?> FlagProperty =
        AvaloniaProperty.Register<TimelineCursor, string?>(nameof(Flag));

    /// <summary>Defines the <see cref="IsActiveCursor"/> property.</summary>
    public static readonly StyledProperty<bool> IsActiveCursorProperty =
        AvaloniaProperty.Register<TimelineCursor, bool>(nameof(IsActiveCursor));

    /// <summary>Defines the <see cref="Stroke"/> property.</summary>
    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<TimelineCursor, IBrush?>(nameof(Stroke));

    /// <summary>Defines the <see cref="Fill"/> property.</summary>
    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<TimelineCursor, IBrush?>(nameof(Fill));

    /// <summary>The height of the flag at the top.</summary>
    public const double FlagHeight = 14;

    private const double FlagPadding = 4;
    private const double LineGrip = 4;
    private const double SmallChange = 0.01;
    private const double LargeChange = 0.1;

    private double? _dragFrom;
    private double _dragStart;
    private bool _alone;

    static TimelineCursor()
    {
        AffectsRender<TimelineCursor>(PositionProperty, FlagProperty, IsActiveCursorProperty, StrokeProperty, FillProperty);
        FocusableProperty.OverrideDefaultValue<TimelineCursor>(true);
        CursorProperty.OverrideDefaultValue<TimelineCursor>(new Cursor(StandardCursorType.SizeWestEast));
    }

    /// <summary>Where the pane's time lies on the axis, 0–1; NaN draws nothing.</summary>
    public double Position
    {
        get => GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    /// <summary>The flag's text: "2 14:18".</summary>
    public string? Flag
    {
        get => GetValue(FlagProperty);
        set => SetValue(FlagProperty, value);
    }

    /// <summary>True for the active pane's cursor: a solid flag over the slider, no line, no pointer input.</summary>
    public bool IsActiveCursor
    {
        get => GetValue(IsActiveCursorProperty);
        set => SetValue(IsActiveCursorProperty, value);
    }

    /// <summary>The accent: the line, an outlined flag's edge and text, an active flag's fill.</summary>
    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    /// <summary>An outlined flag's background (the panel's).</summary>
    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>Raised with the new position while the cursor is dragged or stepped.</summary>
    public event EventHandler<TimelineCursorMovedEventArgs>? Moved;

    /// <summary>Raised at the end of a drag, on Enter or Space, and after an automation client sets the value.</summary>
    public event EventHandler? Released;

    /// <inheritdoc />
    public bool HitTest(Point point)
    {
        if (IsActiveCursor || !IsEffectivelyVisible || FlagRect() is not { } flag)
            return false;
        var x = LineX();
        return flag.Inflate(2).Contains(point)
            || (Math.Abs(point.X - x) <= LineGrip && point.Y >= 0 && point.Y <= Bounds.Height);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Stroke is not { } stroke || FlagRect() is not { } flag || FlagText(IsActiveCursor ? Brushes.White : stroke) is not { } text)
            return;

        var x = LineX();
        if (!IsActiveCursor)
        {
            var pen = new Pen(stroke, 1.5, new DashStyle([3, 2], 0));
            context.DrawLine(pen, new Point(x, flag.Bottom), new Point(x, Bounds.Height));
            context.DrawRectangle(Fill, new Pen(stroke, IsFocused ? 2 : 1), flag, 3, 3);
        }
        else
        {
            context.DrawRectangle(stroke, null, flag, 3, 3);
        }
        context.DrawText(text, new Point(flag.X + FlagPadding, flag.Y + (flag.Height - text.Height) / 2));
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new TimelineCursorAutomationPeer(this);

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (IsActiveCursor || double.IsNaN(Position) || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        _dragFrom = e.GetPosition(this).X;
        _dragStart = Position;
        _alone = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        e.Pointer.Capture(this);
        Focus(NavigationMethod.Pointer);
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragFrom is not { } from || Bounds.Width <= 0)
            return;
        _alone |= e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        Move(_dragStart + (e.GetPosition(this).X - from) / Bounds.Width, _alone);
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragFrom is null)
            return;
        e.Pointer.Capture(null);
        EndDrag();
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndDrag();
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (double.IsNaN(Position))
            return;
        var alone = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        double? to = e.Key switch
        {
            Key.Left or Key.Down => Position - SmallChange,
            Key.Right or Key.Up => Position + SmallChange,
            Key.PageDown => Position - LargeChange,
            Key.PageUp => Position + LargeChange,
            Key.Home => 0,
            Key.End => 1,
            _ => null,
        };
        if (to is { } position)
        {
            Move(position, alone);
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Space)
        {
            Released?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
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

    private void Move(double position, bool alone) =>
        Moved?.Invoke(this, new TimelineCursorMovedEventArgs(Math.Clamp(position, 0, 1), alone));

    private void EndDrag()
    {
        if (_dragFrom is null)
            return;
        _dragFrom = null;
        _alone = false;
        Released?.Invoke(this, EventArgs.Empty);
    }

    private void SetFromAutomation(double value)
    {
        Move(value, alone: false);
        Released?.Invoke(this, EventArgs.Empty);
    }

    private double LineX() => Math.Round(Math.Clamp(Position, 0, 1) * Bounds.Width) + 0.5;

    private FormattedText? FlagText(IBrush brush) =>
        string.IsNullOrEmpty(Flag)
            ? null
            : new FormattedText(Flag, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), 9.5, brush);

    /// <summary>The flag's box, centred on the line and kept inside the axis; null when nothing is drawn.</summary>
    private Rect? FlagRect()
    {
        if (double.IsNaN(Position) || Bounds.Width <= 0 || FlagText(Brushes.Black) is not { } text)
            return null;
        var width = text.Width + 2 * FlagPadding;
        var left = Math.Clamp(LineX() - width / 2, 0, Math.Max(0, Bounds.Width - width));
        return new Rect(left, 0, width, Math.Min(FlagHeight, Bounds.Height));
    }

    /// <summary>Reads as a slider (0–1) whose value moves the pane.</summary>
    private sealed class TimelineCursorAutomationPeer(TimelineCursor owner) : ControlAutomationPeer(owner), IRangeValueProvider
    {
        public bool IsReadOnly => double.IsNaN(owner.Position);

        public double Minimum => 0;

        public double Maximum => 1;

        public double Value => double.IsNaN(owner.Position) ? 0 : owner.Position;

        double IRangeValueProvider.SmallChange => SmallChange;

        double IRangeValueProvider.LargeChange => LargeChange;

        public void SetValue(double value)
        {
            if (!IsReadOnly)
                owner.SetFromAutomation(value);
        }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

        protected override bool IsContentElementCore() => true;

        protected override bool IsControlElementCore() => true;
    }
}

/// <summary>A cursor's new position, and whether to move its pane alone (an Alt-drag, Q3).</summary>
/// <param name="Position">Where on the axis, 0–1.</param>
/// <param name="Alone">Move only that pane.</param>
internal sealed record TimelineCursorMovedEventArgs(double Position, bool Alone);

/// <summary>
/// The linked offset between two panes' cursors ("+6 h 12 m", D23): a chip
/// halfway between <see cref="From"/> and <see cref="To"/> on the flags' row,
/// drawn only where it fits between the two flags. Not hit-testable; the
/// Link times toggle and the Time HUD say the same.
/// </summary>
internal sealed class TimelineLinkChip : Control
{
    /// <summary>Defines the <see cref="From"/> property.</summary>
    public static readonly StyledProperty<double> FromProperty =
        AvaloniaProperty.Register<TimelineLinkChip, double>(nameof(From), double.NaN);

    /// <summary>Defines the <see cref="To"/> property.</summary>
    public static readonly StyledProperty<double> ToProperty =
        AvaloniaProperty.Register<TimelineLinkChip, double>(nameof(To), double.NaN);

    /// <summary>Defines the <see cref="Text"/> property.</summary>
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<TimelineLinkChip, string?>(nameof(Text));

    /// <summary>Defines the <see cref="Stroke"/> property.</summary>
    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<TimelineLinkChip, IBrush?>(nameof(Stroke));

    /// <summary>Defines the <see cref="Fill"/> property.</summary>
    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<TimelineLinkChip, IBrush?>(nameof(Fill));

    /// <summary>Room kept for each cursor's flag either side of the chip.</summary>
    private const double FlagRoom = 44;

    static TimelineLinkChip()
    {
        AffectsRender<TimelineLinkChip>(FromProperty, ToProperty, TextProperty, StrokeProperty, FillProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<TimelineLinkChip>(false);
    }

    /// <summary>One cursor's position, 0–1.</summary>
    public double From
    {
        get => GetValue(FromProperty);
        set => SetValue(FromProperty, value);
    }

    /// <summary>The other cursor's position, 0–1.</summary>
    public double To
    {
        get => GetValue(ToProperty);
        set => SetValue(ToProperty, value);
    }

    /// <summary>The offset: "+6 h 12 m".</summary>
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>The chip's edge and text.</summary>
    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    /// <summary>The chip's background.</summary>
    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>True when the chip fits between the cursors at <paramref name="width"/> px.</summary>
    internal bool Fits(double width, double textWidth) =>
        !double.IsNaN(From) && !double.IsNaN(To) && Math.Abs(To - From) * width >= textWidth + 8 + 2 * FlagRoom;

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (string.IsNullOrEmpty(Text) || Stroke is not { } stroke || Bounds.Width <= 0)
            return;
        var text = new FormattedText(Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), 9.5, stroke);
        if (!Fits(Bounds.Width, text.Width))
            return;
        var width = text.Width + 8;
        var centre = (From + To) / 2 * Bounds.Width;
        var box = new Rect(centre - width / 2, 0, width, Math.Min(TimelineCursor.FlagHeight, Bounds.Height));
        context.DrawRectangle(Fill, new Pen(stroke, 1), box, 7, 7);
        context.DrawText(text, new Point(box.X + 4, box.Y + (box.Height - text.Height) / 2));
    }
}
