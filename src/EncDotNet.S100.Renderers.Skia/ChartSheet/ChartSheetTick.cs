namespace EncDotNet.S100.Renderers.Skia.ChartSheet;

/// <summary>
/// A single latitude or longitude graduation tick along the inner neatline of a
/// <see cref="ChartSheetLayout"/>.
/// </summary>
/// <param name="ValueDegrees">Coordinate value in decimal degrees (WGS-84).</param>
/// <param name="PixelOffset">
/// Offset in pixels from the start of the inner map axis (from
/// <c>InnerMapRect.Left</c> for longitude; from <c>InnerMapRect.Top</c> for
/// latitude, computed in Spherical Web Mercator so ticks align with the
/// projected map pixels).
/// </param>
/// <param name="Label">Formatted degrees-minutes-seconds label (e.g. <c>47°36'N</c>).</param>
/// <param name="IsMajor">
/// <see langword="true"/> when this tick carries a full DMS margin label;
/// <see langword="false"/> for an unlabelled subdivision tick.
/// </param>
public readonly record struct ChartSheetTick(
    double ValueDegrees,
    float PixelOffset,
    string Label,
    bool IsMajor);
