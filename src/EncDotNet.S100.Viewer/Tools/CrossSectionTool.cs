using System.Globalization;
using Avalonia;
using Avalonia.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Viewer.Geodesy;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>
/// The Cross section map tool (cross-section design note D1, D2): the first
/// click places A, B follows the pointer, and the second click places it. With
/// a line placed, dragging A or B moves that end and dragging the middle moves
/// the line; a click elsewhere starts a new one. Backspace removes the last
/// point, and Esc (handled by the window) leaves the tool but not the section.
/// </summary>
/// <remarks>
/// The ends only drag while the tool is on, so panning the map can't move a
/// line that was left on it.
/// </remarks>
internal sealed class CrossSectionTool : IMapTool
{
    public const string ToolId = "crossSection";

    /// <summary>Click vs. drag threshold (DIPs), as for the measure tool.</summary>
    private const double DragThresholdPx = 3.0;

    /// <summary>How close a press must be to an end to take hold of it (DIPs).</summary>
    internal const double EndGripPx = 12.0;

    /// <summary>How close a press must be to the line to take hold of it (DIPs).</summary>
    internal const double LineGripPx = 8.0;

    private readonly CrossSectionState _state;
    private MapToolContext? _context;
    private Point? _press;
    private Grip _grip;
    private bool _dragging;
    private GeoPosition _gripWorld;
    private (GeoPosition A, GeoPosition B) _gripLine;
    private Cursor? _cross;
    private Cursor? _move;

    public CrossSectionTool(CrossSectionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
    }

    private enum Grip
    {
        None,
        A,
        B,
        Line,
    }

    public string Id => ToolId;

    /// <inheritdoc />
    public Cursor? Cursor => _cross ??= new Cursor(StandardCursorType.Cross);

    private Cursor MoveCursor => _move ??= new Cursor(StandardCursorType.SizeAll);

    public void OnActivated(MapToolContext context)
    {
        _context = context;
        _state.Changed += OnChanged;
        Refresh();
    }

    public void OnDeactivated()
    {
        _state.Changed -= OnChanged;
        _context?.SetStatusSummary(null);
        Release();
        _context = null;
    }

    /// <summary>The input moved to another map: the line stays, a drag ends.</summary>
    public void OnContextChanged(MapToolContext context)
    {
        Release();
        _context = context;
    }

    public bool OnPointerPressed(PointerPressedEventArgs e)
    {
        if (_context is null)
            return false;
        var props = e.GetCurrentPoint(_context.MapControl).Properties;
        if (props.IsRightButtonPressed)
        {
            _state.Commit();
            return true; // no context menu
        }

        if (!props.IsLeftButtonPressed)
            return false;
        var position = e.GetPosition(_context.MapControl);
        _press = position;
        _dragging = false;
        _grip = HitTest(position);
        if (_grip == Grip.None || _state.Line is not { } line || _context.ScreenToLatLon(position) is not { } world)
        {
            _grip = Grip.None;
            return false; // a drag still pans
        }

        _gripWorld = world;
        _gripLine = line;
        e.Pointer.Capture(_context.MapControl);
        return true;
    }

    public bool OnPointerMoved(PointerEventArgs e)
    {
        if (_context is null)
            return false;
        var position = e.GetPosition(_context.MapControl);
        if (_grip != Grip.None && _press is { } press)
        {
            _dragging |= IsDrag(press, position);
            if (_dragging && _context.ScreenToLatLon(position) is { } to)
                Drag(to);
            return true;
        }

        var bounds = _context.MapControl.Bounds;
        var inside = position.X >= 0 && position.Y >= 0 && position.X <= bounds.Width && position.Y <= bounds.Height;
        if (!inside)
            return false;
        _state.Hover(_context.ScreenToLatLon(position));
        _context.MapControl.Cursor = HitTest(position) == Grip.None ? Cursor : MoveCursor;
        return false; // keep the lat/long readout updating
    }

    public bool OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_context is null || _press is not { } press)
            return false;
        var position = e.GetPosition(_context.MapControl);
        if (_grip != Grip.None)
        {
            e.Pointer.Capture(null);
            Release();
            return true; // a click on the line isn't a new A
        }

        _press = null;
        if (IsDrag(press, position) || _context.ScreenToLatLon(position) is not { } world)
            return false;
        _state.Click(world);
        return true;
    }

    // A double click is two clicks; the second can't place B on A. Don't zoom.
    public bool OnDoubleTapped(TappedEventArgs e) => true;

    public bool OnAction(MapToolAction action) => action switch
    {
        MapToolAction.Commit => _state.Commit(),
        MapToolAction.Backstep => _state.Backstep(),
        _ => false,
    };

    private void Drag(GeoPosition to)
    {
        switch (_grip)
        {
            case Grip.A:
                _state.SetEnd(first: true, to);
                break;
            case Grip.B:
                _state.SetEnd(first: false, to);
                break;
            case Grip.Line:
                _state.MoveLine(_gripLine, _gripWorld, to);
                break;
        }
    }

    private Grip HitTest(Point at)
    {
        if (_context is null
            || _state.Phase != CrossSectionState.CrossSectionPhase.Placed
            || _state.Line is not { } line
            || _context.LatLonToScreen(line.A) is not { } a
            || _context.LatLonToScreen(line.B) is not { } b)
            return Grip.None;

        var toA = Distance(at, a);
        var toB = Distance(at, b);
        if (Math.Min(toA, toB) <= EndGripPx)
            return toA <= toB ? Grip.A : Grip.B;

        var along = b - a;
        var squared = (along.X * along.X) + (along.Y * along.Y);
        if (squared <= 0)
            return Grip.None;
        var fraction = Math.Clamp((((at.X - a.X) * along.X) + ((at.Y - a.Y) * along.Y)) / squared, 0, 1);
        return Distance(at, a + (along * fraction)) <= LineGripPx ? Grip.Line : Grip.None;
    }

    private void Release()
    {
        _press = null;
        _grip = Grip.None;
        _dragging = false;
    }

    private void OnChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh() => _context?.SetStatusSummary(Summary(_state));

    /// <summary>The status bar's line for the tool: what to click next, or the line's length and bearing.</summary>
    internal static string Summary(CrossSectionState state) => state.Line is { } line
        ? LineText(line.A, line.B)
        : state.Phase == CrossSectionState.CrossSectionPhase.PlacingB
            ? Strings.CrossSection_PlaceB
            : Strings.CrossSection_PlaceA;

    /// <summary>The line's length and true bearing, such as <c>A–B 560 m · 110.0°</c>.</summary>
    internal static string LineText(GeoPosition a, GeoPosition b) => string.Format(
        CultureInfo.CurrentCulture,
        Strings.CrossSection_LineFormat,
        MeasureFormat.Distance(Wgs84Geodesy.GeodesicDistanceMetres(a, b), DistanceUnit.Metric),
        MeasureFormat.Bearing(Wgs84Geodesy.GeodesicInitialBearingDegrees(a, b)));

    private static bool IsDrag(Point from, Point to) => Distance(from, to) > DragThresholdPx;

    private static double Distance(Point a, Point b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
}
