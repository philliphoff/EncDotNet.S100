using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Datasets.Pipelines.Portrayal;

/// <summary>
/// Capability of a chart cell processor (S-57, S-101, S-401) that can report
/// the cell-wide values its <see cref="VectorPortrayalResult"/> carries without
/// running the portrayal rules, so a host can index many cells cheaply and
/// portray only those it draws (<c>s100 tiles serve</c>, issue #1933).
/// </summary>
/// <remarks>
/// The processor computes its portrayal result's
/// <see cref="VectorPortrayalResult.CellMinimumDisplayScale"/>,
/// <see cref="VectorPortrayalResult.CellMaximumDisplayScale"/>,
/// <see cref="VectorPortrayalResult.CellCompilationScale"/> and
/// <see cref="VectorPortrayalResult.CoverageAreas"/> from this summary, so the
/// two always agree. A cell's portrayal carries no legend rows.
/// </remarks>
public interface IVectorCellSummary
{
    /// <summary>The cell-wide values of the cell's portrayal, read from its features.</summary>
    VectorCellSummary CellSummary { get; }
}

/// <summary>
/// The cell-wide values of a chart cell's portrayal (<see cref="IVectorCellSummary"/>).
/// </summary>
/// <param name="MinimumDisplayScale">
/// The <see cref="VectorPortrayalResult.CellMinimumDisplayScale"/>: the
/// denominator past which the whole cell stops drawing (S-101 FC §3.1.1
/// <c>DataCoverage.minimumDisplayScale</c>; S-57 DSPM/M_CSCL window), or <see langword="null"/>.
/// </param>
/// <param name="MaximumDisplayScale">The <see cref="VectorPortrayalResult.CellMaximumDisplayScale"/>, or <see langword="null"/>.</param>
/// <param name="CompilationScale">The <see cref="VectorPortrayalResult.CellCompilationScale"/> (S-57 DSPM CSCL), or <see langword="null"/>.</param>
/// <param name="CoverageAreas">The <see cref="VectorPortrayalResult.CoverageAreas"/>: the cell's declared <c>DataCoverage</c> (S-57 <c>M_COVR</c>); empty when it declares none.</param>
public sealed record VectorCellSummary(
    int? MinimumDisplayScale,
    int? MaximumDisplayScale,
    int? CompilationScale,
    IReadOnlyList<CoverageArea> CoverageAreas);
