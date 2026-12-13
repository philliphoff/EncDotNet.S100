namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// Which way a source's z values point. ESRI ASCII grids and XYZ files
/// don't say, so the caller has to.
/// </summary>
/// <remarks>
/// S-102 depths are positive down (S-102 Ed 3.0.0 Table 10-2,
/// <c>verticalCS</c> 6498), so an elevation is negated and a depth is kept.
/// </remarks>
public enum ZPositive
{
    /// <summary>z is an elevation or height, positive up: depth is <c>-z</c>.</summary>
    Up,

    /// <summary>z is a depth or sounding, positive down: depth is <c>z</c>.</summary>
    Down,
}
