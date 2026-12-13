using Avalonia;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>
/// One map's pointer gestures on own ship (own-ship UX design P3, Q4): a
/// click on own ship selects it; once selected, dragging the hull moves it
/// and dragging the vector handle sets course and speed (Shift snaps); a
/// click elsewhere on the map deselects it. Everything else is left to the
/// map, so a press beside own ship still pans.
/// </summary>
/// <remarks>
/// The map's <c>MapInteractionController</c> offers its pointer events here
/// after the active map tool (Measure and the rest keep theirs). The same
/// steering is reachable without a pointer: the keys while selected, the
/// map's context menu (Shift+F10) and the own-ship popover.
/// </remarks>
internal sealed class OwnShipMapGestures
{
    private readonly OwnShipMapEditor _editor;
    private readonly Func<Point, GeoPosition?> _toGeo;
    private readonly Func<GeoPosition, Point?> _toScreen;
    private readonly Func<double> _mercatorResolution;

    private Point? _press;
    private OwnShipHandle _pressed;
    private bool _pressedEmpty;
    private bool _moved;

    /// <summary>Creates the gestures for one map.</summary>
    /// <param name="editor">The shared own-ship editor.</param>
    /// <param name="toGeo">Projects a point on this map to a position.</param>
    /// <param name="toScreen">Projects a position to a point on this map.</param>
    /// <param name="mercatorResolution">This map's resolution in Web Mercator metres per pixel.</param>
    public OwnShipMapGestures(
        OwnShipMapEditor editor,
        Func<Point, GeoPosition?> toGeo,
        Func<GeoPosition, Point?> toScreen,
        Func<double> mercatorResolution)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(toGeo);
        ArgumentNullException.ThrowIfNull(toScreen);
        ArgumentNullException.ThrowIfNull(mercatorResolution);
        _editor = editor;
        _toGeo = toGeo;
        _toScreen = toScreen;
        _mercatorResolution = mercatorResolution;
    }

    /// <summary>The shared own-ship editor these gestures act through.</summary>
    public OwnShipMapEditor Editor => _editor;

    /// <summary>The position at a point on this map, or <see langword="null"/> off the projection.</summary>
    public GeoPosition? ToGeo(Point screen) => _toGeo(screen);

    /// <summary>Movement, in pixels, before a press on the hull becomes a drag.</summary>
    internal const double DragThresholdPx = 3.0;

    /// <summary>Ground metres per pixel at own ship on this map.</summary>
    public double MetresPerPixel =>
        _mercatorResolution() * Math.Cos((_editor.Position?.Latitude ?? 0.0) * Math.PI / 180.0);

    /// <summary>Which handle <paramref name="screen"/> is over.</summary>
    public OwnShipHandle HitTest(Point screen) => _editor.HitTest(screen, _toScreen, MetresPerPixel);

    /// <summary>A left-button press. Returns whether the map should not see it (no pan).</summary>
    /// <param name="screen">Where it landed.</param>
    public bool Pressed(Point screen)
    {
        _press = screen;
        _moved = false;
        _pressed = HitTest(screen);
        _pressedEmpty = _pressed == OwnShipHandle.None;
        if (_pressedEmpty)
            return false;

        if (!_editor.IsSelected)
        {
            // Select first (Q4): a click selects, it never moves.
            _editor.Select();
            _pressed = OwnShipHandle.None;
            return true;
        }

        if (_pressed == OwnShipHandle.VectorTip && _toGeo(screen) is { } at)
            _editor.BeginDrag(OwnShipHandle.VectorTip, at);
        return true;
    }

    /// <summary>The pointer moved. Returns whether a drag took it.</summary>
    /// <param name="screen">Where it is.</param>
    /// <param name="snap">Shift is held.</param>
    public bool Moved(Point screen, bool snap)
    {
        if (_press is not { } origin)
            return false;
        if (!_moved && (Math.Abs(screen.X - origin.X) > DragThresholdPx || Math.Abs(screen.Y - origin.Y) > DragThresholdPx))
        {
            _moved = true;
            if (_pressed == OwnShipHandle.Hull && _toGeo(origin) is { } start)
                _editor.BeginDrag(OwnShipHandle.Hull, start);
            else if (_pressedEmpty)
                _editor.NotifyUserPanned(); // the map is being panned: Follow stops
        }

        if (_editor.Dragging == OwnShipHandle.None)
            return _pressed != OwnShipHandle.None;
        if (_toGeo(screen) is { } at)
            _editor.DragTo(at, snap);
        return true;
    }

    /// <summary>The button was released. Returns whether the map should not see it.</summary>
    /// <param name="screen">Where it was released.</param>
    /// <param name="snap">Shift is held.</param>
    public bool Released(Point screen, bool snap)
    {
        if (_press is null)
            return false;
        var handled = Moved(screen, snap);
        var wasDragging = _editor.Dragging != OwnShipHandle.None;
        _editor.EndDrag();
        // A click on the empty map deselects; a pan doesn't.
        if (_pressedEmpty && !_moved && _editor.IsSelected)
            _editor.Deselect();
        Reset();
        return handled || wasDragging;
    }

    /// <summary>The press was lost (capture lost, pointer cancelled): ends any drag where it is.</summary>
    public void Cancel()
    {
        _editor.EndDrag();
        Reset();
    }

    /// <summary>Whether the press in progress has panned the map: it started off own ship and moved.</summary>
    public bool IsPanning => _press is not null && _pressedEmpty && _moved;

    private void Reset()
    {
        _press = null;
        _pressed = OwnShipHandle.None;
        _pressedEmpty = false;
        _moved = false;
    }
}
