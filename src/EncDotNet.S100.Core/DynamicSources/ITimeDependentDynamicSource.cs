namespace EncDotNet.S100.DynamicSources;

/// <summary>
/// Optional capability of an <see cref="IDynamicFeatureSource"/> whose
/// features depend on the time a map shows, and on what it shows, such as
/// predicted tide or current stations: it can give its features at any time
/// for any map, so each map draws them at its own time (S-98 §12.8.1
/// portrayal time) in its own view.
/// </summary>
/// <remarks>
/// <see cref="IDynamicFeatureSource.CurrentFeatures"/> stays the features at
/// the source's own time and in its own view, which hit tests and queries
/// read. A processor that renders with a
/// <see cref="EncDotNet.S100.Datasets.Pipelines.RenderContext.PortrayalTime"/>
/// asks <see cref="FeaturesAt"/> instead, with the render's
/// <see cref="EncDotNet.S100.Datasets.Pipelines.RenderContext.MapId"/>, so a
/// map at another time or showing another area draws its own.
/// </remarks>
public interface ITimeDependentDynamicSource : IDynamicFeatureSource
{
    /// <summary>
    /// The features as drawn at <paramref name="time"/> in map
    /// <paramref name="mapId"/>: the features in that map's view, with their
    /// values at that time.
    /// </summary>
    /// <param name="time">The time the map shows.</param>
    /// <param name="mapId">
    /// The host's id of the map, or <see langword="null"/> for the source's
    /// own view. A source that doesn't know the map uses its own view.
    /// </param>
    /// <returns>The features; empty while the source draws nothing.</returns>
    IReadOnlyList<DynamicFeature> FeaturesAt(DateTimeOffset time, string? mapId);
}
