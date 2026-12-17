using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>
/// Draws and reshapes a watch area, sector or reporting line on the map
/// (shore watch design note P1 and P4, mocks A4 and A5), for <see cref="WatchAreaEditor"/>. Drawing a new
/// outline, a click adds a corner; a double-click or Enter finishes, Backspace
/// removes the last corner. Corners are square handles that drag; the round
/// handle at each side's midpoint adds a corner there. Delete removes the
/// selected corner. Leaving the tool any other way (Esc, another tool)
/// cancels the drawing.
/// </summary>
/// <remarks>
/// The outline and its handles are drawn by the watch overlay (<see cref="WatchAreaOverlayLayer"/>),
/// which lays them out as <see cref="WatchAreaHandles"/> does here, so what's
/// drawn is what's hit.
/// </remarks>
internal sealed class WatchAreaDrawTool : IMapTool
{
    /// <summary>The tool's id.</summary>
    public const string ToolId = "watch-area-draw";

    private const double DragThresholdPx = 3.0;

    private readonly WatchAreaEditor _editor;
    private MapToolContext? _context;
    private Point? _press;
    private int? _dragVertex;
    private int? _pressMidpoint;
    private bool _dragging;
    private Cursor? _cursor;

    /// <summary>Creates the tool.</summary>
    /// <param name="editor">The drawing it changes.</param>
    public WatchAreaDrawTool(WatchAreaEditor editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        _editor = editor;
    }

    /// <inheritdoc />
    public string Id => ToolId;

    /// <inheritdoc />
    public Cursor? Cursor => _cursor ??= new Cursor(StandardCursorType.Cross);

    /// <inheritdoc />
    public void OnActivated(MapToolContext context) => _context = context;

    /// <inheritdoc />
    public void OnDeactivated()
    {
        _context = null;
        ResetPress();
        // Leaving the tool without Done (Esc, another tool) cancels.
        _editor.Cancel();
    }

    /// <inheritdoc />
    public void OnContextChanged(MapToolContext context)
    {
        _context = context;
        ResetPress();
    }

    /// <inheritdoc />
    public bool OnPointerPressed(PointerPressedEventArgs e)
    {
        if (_context is null)
            return false;
        var properties = e.GetCurrentPoint(_context.MapControl).Properties;
        if (properties.IsRightButtonPressed)
            return true; // no context menu while drawing
        if (!properties.IsLeftButtonPressed)
            return false;

        if (!_context.MapControl.Focus())
            TopLevel.GetTopLevel(_context.MapControl)?.Focus();
        var at = e.GetPosition(_context.MapControl);
        _press = at;
        _dragging = false;
        _dragVertex = WatchAreaHandles.HitVertex(_editor.Vertices, _context.LatLonToScreen, at);
        _pressMidpoint = _dragVertex is null && _editor.HasMidpoints
            ? WatchAreaHandles.HitMidpoint(_editor.Vertices, _context.LatLonToScreen, at)
            : null;
        return _dragVertex is not null || _pressMidpoint is not null;
    }

    /// <inheritdoc />
    public bool OnPointerMoved(PointerEventArgs e)
    {
        if (_context is null || _press is not { } press || (_dragVertex is null && _pressMidpoint is null))
            return false;

        var at = e.GetPosition(_context.MapControl);
        if (!_dragging)
        {
            var dx = at.X - press.X;
            var dy = at.Y - press.Y;
            if ((dx * dx) + (dy * dy) <= DragThresholdPx * DragThresholdPx)
                return true;
            _dragging = true;
        }

        if (_context.ScreenToLatLon(at) is not { } world)
            return true;
        if (_pressMidpoint is { } side)
        {
            // Dragging a midpoint adds a corner there and drags it.
            _pressMidpoint = null;
            _editor.InsertVertex(side + 1, world);
            _dragVertex = side + 1;
        }
        else if (_dragVertex is { } index)
        {
            _editor.MoveVertex(index, world);
            _editor.Select(index);
        }

        return true;
    }

    /// <inheritdoc />
    public bool OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_context is null || _press is not { } press)
            return false;
        var at = e.GetPosition(_context.MapControl);
        var vertex = _dragVertex;
        var midpoint = _pressMidpoint;
        var dragged = _dragging;
        ResetPress();

        if (midpoint is { } side)
        {
            // A click on a midpoint adds a corner there.
            if (_context.LatLonToScreen(_editor.Vertices[side]) is { } a
                && _context.LatLonToScreen(_editor.Vertices[(side + 1) % _editor.Vertices.Count]) is { } b
                && _context.ScreenToLatLon(new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2)) is { } middle)
            {
                _editor.InsertVertex(side + 1, middle);
            }

            return true;
        }

        if (vertex is { } index)
        {
            if (!dragged)
                _editor.Select(index);
            return true;
        }

        var dx = at.X - press.X;
        var dy = at.Y - press.Y;
        if ((dx * dx) + (dy * dy) > DragThresholdPx * DragThresholdPx)
            return false; // a pan
        if (!_editor.AddsCorners)
        {
            _editor.Select(null);
            return true;
        }

        if (_context.ScreenToLatLon(at) is not { } world)
            return false;
        _editor.AddVertex(world);
        return true;
    }

    /// <inheritdoc />
    public bool OnDoubleTapped(TappedEventArgs e)
    {
        // Each click of the double-click may have added a corner at the same place: keep one.
        var corners = _editor.Vertices;
        if (_editor.AddsCorners && corners.Count > _editor.MinimumVertices && _context is { } context
            && context.LatLonToScreen(corners[^1]) is { } last
            && context.LatLonToScreen(corners[^2]) is { } before
            && Math.Abs(last.X - before.X) <= WatchAreaHandles.HitRadius
            && Math.Abs(last.Y - before.Y) <= WatchAreaHandles.HitRadius)
        {
            _editor.RemoveVertex(corners.Count - 1);
        }

        _editor.Finish();
        return true;
    }

    /// <inheritdoc />
    public bool OnAction(MapToolAction action)
    {
        if (!_editor.IsActive)
            return false;
        switch (action)
        {
            case MapToolAction.Commit:
                return _editor.Finish();
            case MapToolAction.Backstep when _editor.AddsCorners && _editor.Vertices.Count > 0:
                return _editor.RemoveVertex(_editor.Vertices.Count - 1);
            case MapToolAction.Discard when _editor.SelectedVertex is { } selected:
                return _editor.RemoveVertex(selected);
            default:
                return false;
        }
    }

    private void ResetPress()
    {
        _press = null;
        _dragVertex = null;
        _pressMidpoint = null;
        _dragging = false;
    }
}

/// <summary>Where a drawing's handles are on screen: square corners and round midpoints.</summary>
internal static class WatchAreaHandles
{
    /// <summary>How near the pointer must be to a handle, in pixels.</summary>
    public const double HitRadius = 9.0;

    /// <summary>A side shorter than this on screen shows no midpoint handle.</summary>
    public const double MinSideForMidpoint = 28.0;

    /// <summary>The corner under <paramref name="pointer"/>, the nearest if several.</summary>
    /// <param name="vertices">The corners.</param>
    /// <param name="toScreen">Projects a position onto the map.</param>
    /// <param name="pointer">The pointer.</param>
    public static int? HitVertex(IReadOnlyList<GeoPosition> vertices, Func<GeoPosition, Point?> toScreen, Point pointer)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(toScreen);
        return Nearest(vertices.Select(toScreen).ToList(), pointer);
    }

    /// <summary>The side whose midpoint handle is under <paramref name="pointer"/>: side <c>i</c> runs from corner <c>i</c> to the next.</summary>
    /// <param name="vertices">The corners.</param>
    /// <param name="toScreen">Projects a position onto the map.</param>
    /// <param name="pointer">The pointer.</param>
    public static int? HitMidpoint(IReadOnlyList<GeoPosition> vertices, Func<GeoPosition, Point?> toScreen, Point pointer)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(toScreen);
        return Nearest(Midpoints(vertices.Select(toScreen).ToList()), pointer);
    }

    /// <summary>The midpoint handles of a closed outline on screen; <see langword="null"/> where a side is too short or off screen.</summary>
    /// <param name="corners">The corners on screen.</param>
    public static IReadOnlyList<Point?> Midpoints(IReadOnlyList<Point?> corners)
    {
        ArgumentNullException.ThrowIfNull(corners);
        if (corners.Count < 3)
            return [];
        var result = new Point?[corners.Count];
        for (var i = 0; i < corners.Count; i++)
        {
            if (corners[i] is not { } a || corners[(i + 1) % corners.Count] is not { } b)
                continue;
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            if ((dx * dx) + (dy * dy) >= MinSideForMidpoint * MinSideForMidpoint)
                result[i] = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        }

        return result;
    }

    private static int? Nearest(IReadOnlyList<Point?> points, Point pointer)
    {
        int? best = null;
        var bestSq = HitRadius * HitRadius;
        for (var i = 0; i < points.Count; i++)
        {
            if (points[i] is not { } p)
                continue;
            var dx = p.X - pointer.X;
            var dy = p.Y - pointer.Y;
            var sq = (dx * dx) + (dy * dy);
            if (sq <= bestSq)
            {
                bestSq = sq;
                best = i;
            }
        }

        return best;
    }
}
