using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// Under-keel clearance evaluation at a single point (either directly beneath
/// the vessel's hull or at a sample station along its look-ahead corridor).
/// </summary>
public sealed record LiveUkcSample
{
    /// <summary>WGS-84 position where the depth was sampled.</summary>
    public required GeoPosition Position { get; init; }

    /// <summary>Charted depth at <see cref="Position"/>, or <see langword="null"/> when no depth source covers it.</summary>
    public ChartedDepth? ChartedDepth { get; init; }

    /// <summary>Water-level resolution outcome at <see cref="Position"/>, or <see langword="null"/> when no water-level source is configured.</summary>
    public WaterLevelAtPoint? WaterLevel { get; init; }

    /// <summary>
    /// Effective water depth used for clearance calculation (charted depth plus
    /// water level when <see cref="Basis"/> is <see cref="LiveUkcBasis.Adjusted"/>,
    /// otherwise charted depth alone), or <see langword="null"/> when
    /// <see cref="Basis"/> is <see cref="LiveUkcBasis.NoChartData"/>.
    /// </summary>
    public Depth? WaterDepth { get; init; }

    /// <summary>Squat allowance subtracted when computing <see cref="Clearance"/>.</summary>
    public required AppliedSquat AppliedSquat { get; init; }

    /// <summary>
    /// Calculated under-keel clearance (<c>WaterDepth − draft − squat</c>), or
    /// <see langword="null"/> when no charted depth is available.
    /// </summary>
    public Length? Clearance { get; init; }

    /// <summary>Effective required under-keel clearance used to classify <see cref="Band"/>.</summary>
    public required Depth RequiredUkc { get; init; }

    /// <summary>Clearance band relative to <see cref="RequiredUkc"/>, or <see langword="null"/> when <see cref="Clearance"/> is unavailable.</summary>
    public ClearanceBand? Band { get; init; }

    /// <summary>Data basis used to derive <see cref="WaterDepth"/> and <see cref="Clearance"/>.</summary>
    public required LiveUkcBasis Basis { get; init; }

    /// <summary>Vertical datum agreement between charted depth and water level, when a water level was read.</summary>
    public DatumAgreement? DatumAgreement { get; init; }
}
