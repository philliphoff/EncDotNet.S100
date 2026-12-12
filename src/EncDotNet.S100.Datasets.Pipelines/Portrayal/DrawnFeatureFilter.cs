using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Features;

namespace EncDotNet.S100.Datasets.Pipelines.Portrayal;

/// <summary>
/// The picks of a render that drew some of a dataset's features: the
/// processor's own answers, with hits only on the features drawn. For products
/// whose features are in force or not at a time, or hidden, but otherwise
/// don't change between renders.
/// </summary>
/// <typeparam name="TFeature">The dataset's feature type.</typeparam>
/// <param name="processor">The processor, whose answers don't depend on a render.</param>
/// <param name="features">The dataset's features, in the processor's ordinal order.</param>
/// <param name="isDrawn">Whether the render drew the feature with a reference.</param>
internal sealed class DrawnFeatureFilter<TFeature>(
    IDatasetProcessor processor,
    IReadOnlyList<TFeature> features,
    Func<string, bool> isDrawn) : IDrawnFeatureInfoSource
    where TFeature : IS100Feature
{
    /// <inheritdoc />
    public IReadOnlyList<FeatureGeometryHit> HitTestFeatures(double latitude, double longitude, double radiusMeters) =>
        [.. FeatureHitTester.HitTest(features, latitude, longitude, radiusMeters).Where(hit => isDrawn(hit.FeatureRef))];

    /// <inheritdoc />
    public FeatureInfo? GetFeatureInfo(string featureRef) => processor.GetFeatureInfo(featureRef);

    /// <inheritdoc />
    public FeatureInfo? GetFeatureInfoAt(int ordinal) => processor.GetFeatureInfoAt(ordinal);

    /// <inheritdoc />
    public S100FeatureGeometry? GetFeatureGeometryAt(int ordinal) => processor.GetFeatureGeometryAt(ordinal);
}
