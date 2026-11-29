namespace EncDotNet.S100.Datasets.Pipelines.Portrayal;

/// <summary>
/// The pick report of a dataset's features as one render drew them: each
/// feature's drawing priority in that render's display list (S-98 15.1) and
/// anything that render changed about it, such as the water level adjustment
/// it applied (S-98 Appendix D-3).
/// </summary>
/// <remarks>
/// A processor that renders one dataset for several maps at once (a split
/// map with panes at different times) returns one with each
/// <see cref="VectorPortrayalResult"/>, so a pick in a pane reports what that
/// pane drew, not what the processor rendered last. The lookups match
/// <see cref="IDatasetProcessor.GetFeatureInfo(string)"/> and
/// <see cref="IDatasetProcessor.GetFeatureInfoAt"/>.
/// </remarks>
public interface IDrawnFeatureInfoSource
{
    /// <summary>
    /// The feature with the given reference as this render drew it, or
    /// <see langword="null"/> when the dataset has no such feature.
    /// </summary>
    /// <param name="featureRef">The feature reference, as for <see cref="IDatasetProcessor.GetFeatureInfo(string)"/>.</param>
    /// <returns>The feature information, or <see langword="null"/>.</returns>
    FeatureInfo? GetFeatureInfo(string featureRef);

    /// <summary>
    /// The feature at the given enumeration ordinal as this render drew it, or
    /// <see langword="null"/> when the ordinal is out of range.
    /// </summary>
    /// <param name="ordinal">The ordinal, as for <see cref="IDatasetProcessor.GetFeatureInfoAt"/>.</param>
    /// <returns>The feature information, or <see langword="null"/>.</returns>
    FeatureInfo? GetFeatureInfoAt(int ordinal);
}
