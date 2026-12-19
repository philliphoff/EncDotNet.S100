using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.DynamicSources;

/// <summary>
/// Static and vertical-basis metadata describing an
/// <see cref="IDynamicCoverageSource"/>.
/// </summary>
public sealed class DynamicCoverageMetadata
{
    /// <summary>
    /// Human-readable label shown in layer stacks, legends, and diagnostics.
    /// </summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// Optional longer description shown in tooltips and settings panels.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// S-98 display plane this coverage belongs to. Defaults to
    /// <see cref="S98DisplayPlane.Bathymetry"/> so live bathymetry renders
    /// above base fills and below <see cref="S98DisplayPlane.BaseChartOver"/>.
    /// </summary>
    public S98DisplayPlane Plane { get; init; } = S98DisplayPlane.Bathymetry;

    /// <summary>
    /// Ordering hint within <see cref="Plane"/>, ascending: lower draws first.
    /// Defaults to <c>100</c> so live bathymetry draws above static S-102
    /// (<c>0</c>) while remaining strictly below
    /// <see cref="S98DisplayPlane.BaseChartOver"/>.
    /// </summary>
    public int WithinPlanePriority { get; init; } = 100;

    /// <summary>
    /// Native horizontal CRS identifier of the tiled grid (for example
    /// <c>"EPSG:3857"</c> or <c>"EPSG:32610"</c>).
    /// </summary>
    public string HorizontalCrs { get; init; } = "EPSG:3857";

    /// <summary>
    /// Width and height of one square grid cell in <see cref="HorizontalCrs"/>
    /// units.
    /// </summary>
    public required double CellSize { get; init; }

    /// <summary>
    /// Number of cells along each edge of a spatial tile (for example
    /// <c>128</c> for a 128×128 tile).
    /// </summary>
    public required int TileSize { get; init; }

    /// <summary>
    /// Vertical reference basis of the coverage's depth values.
    /// </summary>
    public DynamicCoverageVerticalReferenceKind VerticalReference { get; init; } =
        DynamicCoverageVerticalReferenceKind.InstantaneousWaterline;

    /// <summary>
    /// S-100 vertical datum register code (S-102 Ed 3.0.0 §10.2.1) when
    /// <see cref="VerticalReference"/> is
    /// <see cref="DynamicCoverageVerticalReferenceKind.VerticalDatum"/>;
    /// otherwise <see langword="null"/>.
    /// </summary>
    public int? VerticalDatumCode { get; init; }

    /// <summary>
    /// How many separate pings must agree before
    /// <see cref="DynamicCoverageCellSample.ConfirmedDepth"/> is set, or
    /// <see langword="null"/> when the source doesn't track confirmation.
    /// </summary>
    public int? ConfirmationPings { get; init; }

    /// <summary>
    /// Sentinel value marking unobserved cells. Defaults to
    /// <see cref="float.NaN"/>.
    /// </summary>
    public float NoDataValue { get; init; } = float.NaN;

    /// <summary>
    /// Value fields carried by each tile snapshot (typically <c>depth</c> and
    /// <c>uncertainty</c>).
    /// </summary>
    public IReadOnlyList<CoverageValueField> ValueFields { get; init; } = [];
}
