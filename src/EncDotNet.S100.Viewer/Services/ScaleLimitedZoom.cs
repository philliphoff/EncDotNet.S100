using EncDotNet.S100.Viewer.Services.LazyLoading;
using Mapsui;
using Mapsui.Projections;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Zooms to an extent no closer than a compilation scale, so zooming to a
/// Validation finding doesn't overscale its cell (validation-findings-ux D21).
/// </summary>
internal static class ScaleLimitedZoom
{
    /// <summary>
    /// Zooms <paramref name="viewport"/> to <paramref name="extent"/>; when that
    /// shows the map at a larger scale than <paramref name="compilationScale"/>
    /// (1:N), backs out to the compilation scale around the extent's centre.
    /// </summary>
    /// <param name="viewport">The map to zoom.</param>
    /// <param name="extent">The EPSG:3857 extent to show.</param>
    /// <param name="compilationScale">The cell's compilation scale denominator; null or non-positive zooms to the extent alone.</param>
    public static void Zoom(IMapViewportController viewport, MRect extent, int? compilationScale)
    {
        ArgumentNullException.ThrowIfNull(viewport);
        ArgumentNullException.ThrowIfNull(extent);
        viewport.ZoomToExtent(extent);
        if (compilationScale is not int scale || scale <= 0 || viewport.TryGetViewportResolution() is not double resolution)
            return;

        var centre = extent.Centroid;
        var latitude = SphericalMercator.ToLonLat(centre.X, centre.Y).lat;
        if (LazyCellGate.ScaleDenominator(resolution, latitude) is var shown && !double.IsNaN(shown) && shown < scale)
            viewport.SetViewportToCenterAndResolution(centre, ResolutionFor(scale, latitude));
    }

    /// <summary>
    /// The EPSG:3857 resolution (metres per pixel) at which the map shows
    /// 1:<paramref name="scaleDenominator"/> at <paramref name="latitudeDegrees"/>;
    /// the inverse of <see cref="LazyCellGate.ScaleDenominator"/>.
    /// </summary>
    public static double ResolutionFor(double scaleDenominator, double latitudeDegrees) =>
        scaleDenominator * MapScaleFormatter.PixelSizeMeters / Math.Cos(latitudeDegrees * Math.PI / 180.0);
}
