namespace EncDotNet.S100.Viewer.Services.Depth;

/// <summary>
/// The base (static, tide-independent) depth chosen for a picked location,
/// together with the source it came from and any source-specific detail.
/// Produced by <see cref="BaseDepthResolver"/> and consumed by the depth
/// assimilation service to compute tide-adjusted depth over time.
/// </summary>
/// <param name="DepthMeters">
/// The chosen base depth in metres (positive down), relative to the source's
/// own vertical datum.
/// </param>
/// <param name="Source">Which S-100 source supplied the value.</param>
/// <param name="UncertaintyMeters">
/// Vertical uncertainty in metres — populated only when
/// <see cref="Source"/> is <see cref="BaseDepthSource.Bathymetry"/>;
/// <c>null</c> otherwise.
/// </param>
/// <param name="VerticalDatumCode">
/// The source vertical datum as an S-100 register code, when known: the
/// S-102 root <c>verticalDatum</c>, or for an S-101 (or S-57) source the
/// <c>SoundingDatum</c> area containing the pick. <c>null</c> when the source
/// doesn't declare one.
/// </param>
/// <param name="SoundingDistanceMeters">
/// Planar distance in metres from the pick to the chosen sounding —
/// populated only when <see cref="Source"/> is
/// <see cref="BaseDepthSource.Sounding"/>; <c>null</c> otherwise.
/// </param>
/// <param name="SourceDatasetId">
/// Display name (no path) of the dataset the base depth was read from — the
/// S-102 surface, or the S-101 cell carrying the area / sounding. Surfaced on
/// hover in the depth card so the mariner can see the exact source file;
/// <c>null</c> when the source is unknown (e.g. unit-test fixtures).
/// </param>
internal sealed record BaseDepthResult(
    double DepthMeters,
    BaseDepthSource Source,
    double? UncertaintyMeters,
    int? VerticalDatumCode,
    double? SoundingDistanceMeters,
    string? SourceDatasetId = null)
{
    /// <summary>
    /// The product the depth is from, such as <c>S-102</c>, <c>S-101</c> or
    /// <c>S-57</c>; when the source doesn't say, <c>S-102</c> for
    /// <see cref="BaseDepthSource.Bathymetry"/> and <c>S-101</c> otherwise.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public string Product
    {
        get => field ?? (Source == BaseDepthSource.Bathymetry ? "S-102" : "S-101");
        init;
    }
}
