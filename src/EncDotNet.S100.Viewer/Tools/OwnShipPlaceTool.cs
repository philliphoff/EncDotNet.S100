using Avalonia.Input;
using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>
/// "Pick on map" for own ship (own-ship UX design P4): a crosshair cursor
/// until the user clicks the chart, which puts own ship there, keeping its
/// course and speed. A drag still pans. Esc cancels, as it ends any tool
/// (<see cref="ViewModels.MapToolsViewModel.ExitPickModeCommand"/>).
/// </summary>
internal sealed class OwnShipPlaceTool : IMapTool
{
    /// <summary>The tool's id.</summary>
    public const string ToolId = "own-ship-place";

    /// <summary>How far, in pixels, a press may move and still be a click.</summary>
    private const double DragThresholdPx = 5.0;

    private readonly Action<GeoPosition> _place;
    private MapToolContext? _context;
    private Avalonia.Point? _press;
    private Cursor? _cursor;

    /// <summary>Creates the tool.</summary>
    /// <param name="place">Puts own ship at the clicked position and ends the tool.</param>
    public OwnShipPlaceTool(Action<GeoPosition> place)
    {
        ArgumentNullException.ThrowIfNull(place);
        _place = place;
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
        _press = null;
    }

    /// <inheritdoc />
    public void OnContextChanged(MapToolContext context) => _context = context;

    /// <inheritdoc />
    public bool OnPointerPressed(PointerPressedEventArgs e)
    {
        if (_context is null)
            return false;
        _press = e.GetCurrentPoint(_context.MapControl).Properties.IsLeftButtonPressed
            ? e.GetPosition(_context.MapControl)
            : null;
        // Not consumed: a drag still pans.
        return false;
    }

    /// <inheritdoc />
    public bool OnPointerMoved(PointerEventArgs e) => false;

    /// <inheritdoc />
    public bool OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_context is null || _press is not { } press)
            return false;
        _press = null;
        return Click(press, e.GetPosition(_context.MapControl));
    }

    /// <summary>
    /// Puts own ship where a press at <paramref name="press"/> was released
    /// at <paramref name="release"/>, unless it moved far enough to be a drag.
    /// </summary>
    /// <returns>Whether own ship was placed.</returns>
    internal bool Click(Avalonia.Point press, Avalonia.Point release)
    {
        if (_context is null)
            return false;
        var dx = release.X - press.X;
        var dy = release.Y - press.Y;
        if (dx * dx + dy * dy > DragThresholdPx * DragThresholdPx)
            return false;
        if (_context.ScreenToLatLon(release) is not { } position)
            return false;
        _place(position);
        return true;
    }

    /// <inheritdoc />
    public bool OnDoubleTapped(TappedEventArgs e) => _context is not null;

    /// <inheritdoc />
    public bool OnAction(MapToolAction action) => false;
}
