namespace EncDotNet.S100.Datasets.Pipelines.Portrayal;

/// <summary>
/// Picks a dataset's features as one render drew them: which features are
/// there to hit, where they are, and their pick report, with each feature's
/// drawing priority in that render's display list (S-98 15.1) and anything
/// that render changed about it, such as the water level adjustment it applied
/// (S-98 Appendix D-3) or the time it drew a storm at.
/// </summary>
/// <remarks>
/// A processor that renders one dataset for several maps at once (a split
/// map with panes at different times) returns one with each
/// <see cref="VectorPortrayalResult"/>, so a pick in a pane reports what that
/// pane drew, not what the processor rendered last. The source never changes
/// after the render, and is safe to read while the processor renders again.
/// A hit's <see cref="FeatureGeometryHit.Ordinal"/> belongs to the source that
/// returned it: resolve it with the same source's
/// <see cref="GetFeatureInfoAt"/> and <see cref="GetFeatureGeometryAt"/>.
/// </remarks>
public interface IDrawnFeatureInfoSource
{
    /// <summary>
    /// Hit-tests the features this render drew (and those the product picks
    /// without drawing), as <see cref="IDatasetProcessor.HitTestFeatures"/>
    /// does.
    /// </summary>
    /// <param name="latitude">Pick latitude in WGS-84 degrees.</param>
    /// <param name="longitude">Pick longitude in WGS-84 degrees.</param>
    /// <param name="radiusMeters">Search tolerance for point and curve features in metres.</param>
    /// <returns>The features hit, or an empty list.</returns>
    IReadOnlyList<FeatureGeometryHit> HitTestFeatures(double latitude, double longitude, double radiusMeters);

    /// <summary>
    /// Hit-tests the features as <see cref="HitTestFeatures(double, double, double)"/>
    /// does, and also hits a feature whose symbol covers the pick on screen,
    /// where the render knows the symbols' extents. By default it doesn't, and
    /// only the features' geometry is hit.
    /// </summary>
    /// <param name="latitude">Pick latitude in WGS-84 degrees.</param>
    /// <param name="longitude">Pick longitude in WGS-84 degrees.</param>
    /// <param name="radiusMeters">Search tolerance for point and curve features in metres.</param>
    /// <param name="metersPerPixel">
    /// Ground metres per device-independent pixel at the pick, or
    /// <see langword="null"/> when the zoom isn't known.
    /// </param>
    /// <returns>The features hit, or an empty list.</returns>
    IReadOnlyList<FeatureGeometryHit> HitTestFeatures(double latitude, double longitude, double radiusMeters, double? metersPerPixel) =>
        HitTestFeatures(latitude, longitude, radiusMeters);

    /// <summary>
    /// The feature with the given reference as this render drew it, or
    /// <see langword="null"/> when the dataset has no such feature.
    /// </summary>
    /// <param name="featureRef">The feature reference, as for <see cref="IDatasetProcessor.GetFeatureInfo(string)"/>.</param>
    /// <returns>The feature information, or <see langword="null"/>.</returns>
    FeatureInfo? GetFeatureInfo(string featureRef);

    /// <summary>
    /// The feature at the given ordinal as this render drew it, or
    /// <see langword="null"/> when the ordinal is out of range.
    /// </summary>
    /// <param name="ordinal">The ordinal of a hit from <see cref="HitTestFeatures(double, double, double)"/>.</param>
    /// <returns>The feature information, or <see langword="null"/>.</returns>
    FeatureInfo? GetFeatureInfoAt(int ordinal);

    /// <summary>
    /// The geometry of the feature at the given ordinal as this render drew
    /// it, or <see langword="null"/> when the ordinal is out of range or the
    /// product gives no pick geometry.
    /// </summary>
    /// <param name="ordinal">The ordinal of a hit from <see cref="HitTestFeatures(double, double, double)"/>.</param>
    /// <returns>The geometry, or <see langword="null"/>.</returns>
    S100FeatureGeometry? GetFeatureGeometryAt(int ordinal);
}
