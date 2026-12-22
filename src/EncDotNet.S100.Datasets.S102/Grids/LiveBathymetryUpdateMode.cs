namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// How a <see cref="LiveBathymetryGrid"/> combines multiple observations that
/// fall into the same cell.
/// </summary>
public enum LiveBathymetryUpdateMode
{
    /// <summary>
    /// Keeps the shoalest (least) depth in the cell (depths are positive down),
    /// matching <see cref="SoundingStatistic.Shoalest"/> for conservative
    /// navigational safety.
    /// </summary>
    Shoalest,

    /// <summary>
    /// Computes the running arithmetic mean of all observations in the cell
    /// and retains the largest uncertainty.
    /// </summary>
    Mean,

    /// <summary>
    /// Computes a confidence-weighted average across observations in the cell,
    /// favouring higher-confidence beams (e.g. near-range, steeper grazing
    /// angles) over noisier far-range returns.
    /// </summary>
    ConfidenceWeighted,
}
