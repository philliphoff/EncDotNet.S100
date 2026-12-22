using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels;
using Mapsui;
using Mapsui.Projections;

namespace EncDotNet.S100.Viewer.Services.CrossSections;

/// <summary>
/// Shows the Cross section tab when B is placed, and moves the map when the
/// dock would hide the line (cross-section design note D4).
/// </summary>
internal sealed class CrossSectionPresenter : IDisposable
{
    /// <summary>How much of the map to leave round a line that's brought into view, as a part of its size.</summary>
    private const double Margin = 0.15;

    /// <summary>The bottom of the map the Time HUD can cover, as a part of its height: a line there isn't in view.</summary>
    private const double HudShare = 0.15;

    private readonly CrossSectionState _state;
    private readonly ShellLayoutViewModel _layout;
    private readonly MapViews _views;
    private readonly ICapabilityAccessor<IMapViewportController> _viewport;
    private readonly Action<Action> _afterLayout;

    /// <param name="state">The line.</param>
    /// <param name="layout">The docks.</param>
    /// <param name="views">The open maps, for what the active one shows.</param>
    /// <param name="viewport">Moves the active map.</param>
    /// <param name="afterLayout">Runs work once the opened dock has taken its space from the map.</param>
    public CrossSectionPresenter(
        CrossSectionState state,
        ShellLayoutViewModel layout,
        MapViews views,
        ICapabilityAccessor<IMapViewportController> viewport,
        Action<Action> afterLayout)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(viewport);
        ArgumentNullException.ThrowIfNull(afterLayout);
        _state = state;
        _layout = layout;
        _views = views;
        _viewport = viewport;
        _afterLayout = afterLayout;
        _state.Placed += OnPlaced;
    }

    public void Dispose() => _state.Placed -= OnPlaced;

    private void OnPlaced(object? sender, EventArgs e)
    {
        _layout.ShowCrossSection();
        _afterLayout(KeepInView);
    }

    private void KeepInView()
    {
        if (_state.Line is not { } line
            || _views.Active?.Viewport.Current is not { } shown
            || _viewport.Current is not { } controller)
            return;

        var (minX, minY) = SphericalMercator.FromLonLat(shown.MinLongitude, shown.MinLatitude);
        var (maxX, maxY) = SphericalMercator.FromLonLat(shown.MaxLongitude, shown.MaxLatitude);
        switch (Reframe(new MRect(minX, minY, maxX, maxY), Project(line.A), Project(line.B)))
        {
            case { Extent: { } extent }:
                controller.ZoomToExtent(extent);
                break;
            case { Centre: { } centre }:
                var (longitude, latitude) = SphericalMercator.ToLonLat(centre.X, centre.Y);
                controller.CenterOn(latitude, longitude);
                break;
        }

        static MPoint Project(GeoPosition p)
        {
            var (x, y) = SphericalMercator.FromLonLat(p.Longitude, p.Latitude);
            return new MPoint(x, y);
        }
    }

    /// <summary>
    /// What brings a line into view: nothing when it already is, the nearest
    /// centre that does when it fits, and an extent to zoom out to otherwise.
    /// </summary>
    internal static (MPoint? Centre, MRect? Extent) Reframe(MRect shown, MPoint a, MPoint b)
    {
        // A map drawn across the antimeridian reports one side of it; leave it alone.
        if (!(shown.Width > 0) || !(shown.Height > 0))
            return default;
        var inner = new MRect(
            shown.MinX + (shown.Width * Margin),
            shown.MinY + (shown.Height * Margin),
            shown.MaxX - (shown.Width * Margin),
            shown.MaxY - (shown.Height * Margin));
        var (west, east) = (Math.Min(a.X, b.X), Math.Max(a.X, b.X));
        var (south, north) = (Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y));
        if (west >= shown.MinX && east <= shown.MaxX && south >= shown.MinY + (shown.Height * HudShare) && north <= shown.MaxY)
            return default;
        if (east - west > inner.Width || north - south > inner.Height)
        {
            var pad = Math.Max(east - west, north - south) * Margin * 2;
            return (null, new MRect(west - pad, south - pad, east + pad, north + pad));
        }

        return (new MPoint(
            shown.Centroid.X + Shift(west, east, inner.MinX, inner.MaxX),
            shown.Centroid.Y + Shift(south, north, inner.MinY, inner.MaxY)), null);

        static double Shift(double low, double high, double min, double max) =>
            low < min ? low - min : high > max ? high - max : 0;
    }
}
