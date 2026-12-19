namespace EncDotNet.S100.DynamicSources;

/// <summary>
/// A single cell reading sampled from an <see cref="IDynamicCoverageSource"/>.
/// </summary>
/// <param name="Depth">
/// Observed depth in metres (positive down; negative for drying heights).
/// </param>
/// <param name="Uncertainty">
/// Estimated vertical uncertainty in metres, or <see cref="float.NaN"/> when
/// unavailable.
/// </param>
/// <param name="Confidence">
/// Normalized observation confidence in <c>[0, 1]</c>, where <c>1</c> is
/// highest confidence.
/// </param>
/// <param name="LastObservedUtc">
/// UTC timestamp of the most recent observation contributing to this cell.
/// </param>
/// <param name="HitCount">
/// Number of observations that have contributed to this cell.
/// </param>
/// <param name="VerticalReference">
/// Vertical reference surface of <paramref name="Depth"/>.
/// </param>
/// <param name="VerticalDatumCode">
/// S-100 vertical datum code when <paramref name="VerticalReference"/> is
/// <see cref="DynamicCoverageVerticalReferenceKind.VerticalDatum"/>;
/// otherwise <see langword="null"/>.
/// </param>
/// <param name="ConfirmedDepth">
/// Depth in metres that at least
/// <see cref="DynamicCoverageMetadata.ConfirmationPings"/> separate pings
/// measured at or above, on the same basis as <paramref name="Depth"/>; or
/// <see langword="null"/> when too few pings have reached the cell, or the
/// source doesn't track confirmation. A single false echo (fish, wake,
/// aeration) changes <paramref name="Depth"/> but not this value, so alerts
/// read this one.
/// </param>
public readonly record struct DynamicCoverageCellSample(
    float Depth,
    float Uncertainty,
    float Confidence,
    DateTimeOffset LastObservedUtc,
    int HitCount,
    DynamicCoverageVerticalReferenceKind VerticalReference,
    int? VerticalDatumCode = null,
    float? ConfirmedDepth = null);
