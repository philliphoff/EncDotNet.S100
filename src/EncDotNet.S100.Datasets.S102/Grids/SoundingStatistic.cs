namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// How <see cref="SoundingBinner"/> turns the soundings that fall in one
/// grid cell into the cell's depth. Depths are positive down, so a drying
/// height is a negative depth.
/// </summary>
public enum SoundingStatistic
{
    /// <summary>
    /// The least depth (the minimum depth, so the highest point). The safe
    /// choice for a navigation product: a shoal is never hidden by deeper
    /// soundings around it.
    /// </summary>
    Shoalest,

    /// <summary>The arithmetic mean of the depths.</summary>
    Mean,

    /// <summary>The greatest depth (the maximum depth, so the lowest point).</summary>
    Deepest,
}
