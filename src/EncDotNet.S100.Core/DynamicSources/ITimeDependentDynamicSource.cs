namespace EncDotNet.S100.DynamicSources;

/// <summary>
/// Optional capability of an <see cref="IDynamicFeatureSource"/> whose
/// features depend on the time a map shows, such as predicted tide or current
/// stations: it can give its features at any time, so each map draws them at
/// its own time (S-98 §12.8.1 portrayal time).
/// </summary>
/// <remarks>
/// <see cref="IDynamicFeatureSource.CurrentFeatures"/> stays the features at
/// the source's own time, which hit tests and queries read. A processor that
/// renders with a <see cref="EncDotNet.S100.Datasets.Pipelines.RenderContext.PortrayalTime"/>
/// asks <see cref="FeaturesAt"/> instead, so a map at another time draws its
/// own values.
/// </remarks>
public interface ITimeDependentDynamicSource : IDynamicFeatureSource
{
    /// <summary>
    /// The features as drawn at <paramref name="time"/>: the same features as
    /// <see cref="IDynamicFeatureSource.CurrentFeatures"/>, with their values
    /// at that time.
    /// </summary>
    /// <param name="time">The time the map shows.</param>
    /// <returns>The features; empty while the source draws nothing.</returns>
    IReadOnlyList<DynamicFeature> FeaturesAt(DateTimeOffset time);
}
