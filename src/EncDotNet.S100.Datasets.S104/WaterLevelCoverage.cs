using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.S104;

/// <summary>
/// Represents a single water level coverage grid at a specific time within an S-104 dataset.
/// </summary>
public sealed class WaterLevelCoverage
{
    /// <summary>Latitude of the grid origin in decimal degrees.</summary>
    public required double OriginLatitude { get; init; }

    /// <summary>Longitude of the grid origin in decimal degrees.</summary>
    public required double OriginLongitude { get; init; }

    /// <summary>Grid spacing in the latitudinal direction in decimal degrees.</summary>
    public required double SpacingLatitudinal { get; init; }

    /// <summary>Grid spacing in the longitudinal direction in decimal degrees.</summary>
    public required double SpacingLongitudinal { get; init; }

    /// <summary>Number of grid points in the latitudinal direction (rows).</summary>
    public required int NumPointsLatitudinal { get; init; }

    /// <summary>Number of grid points in the longitudinal direction (columns).</summary>
    public required int NumPointsLongitudinal { get; init; }

    /// <summary>
    /// <c>true</c> when the instance declares <c>dataOffsetCode</c> 5 and
    /// stores its values at the cell centres in the reduced form, one row and
    /// one column smaller than its <c>numPointsLatitudinal</c> by
    /// <c>numPointsLongitudinal</c> grid (S-104 Ed 2.0.0 §10.2.2.7, Note).
    /// </summary>
    /// <remarks>
    /// <see cref="S104DatasetReader"/> then reads the cell centres as the grid
    /// points: <see cref="OriginLatitude"/> and <see cref="OriginLongitude"/>
    /// are the declared origin plus half a spacing, and
    /// <see cref="NumPointsLatitudinal"/> and <see cref="NumPointsLongitudinal"/>
    /// the declared counts minus one, so each point stands for its cell like
    /// any other grid point. <c>false</c> for values at the grid points,
    /// including a file that declares 5 with a full-size <c>values</c> array.
    /// </remarks>
    public bool PointsAtCellCentres { get; init; }

    /// <summary>Start sequence describing the origin corner of the grid (e.g. "0,0").</summary>
    public string? StartSequence { get; init; }

    /// <summary>
    /// The HDF5 instance-group path this coverage was read from, e.g.
    /// <c>"/WaterLevel/WaterLevel.01"</c>. Populated by
    /// <see cref="S104DatasetReader"/>; nullable so synthetic test
    /// fixtures may omit it. Validation rules surface this on
    /// per-coverage findings via <c>RelatedFeatureId</c>, and append
    /// <c>#timePoint</c> on per-time-step findings (per
    /// <c>docs/design/enc-validation-checks.md</c>). Multiple
    /// time-step coverages share an instance path; the
    /// <see cref="TimePoint"/> disambiguates them in finding messages.
    /// </summary>
    public string? GroupPath { get; init; }

    /// <summary>
    /// The instance's own <c>verticalDatum</c> code, which overrides the
    /// dataset's when the file has more than one vertical datum (S-104 Ed 2.0.0 §7.8), or
    /// <c>null</c> when the instance uses the dataset's.
    /// <see cref="S104Dataset.GetVerticalDatum"/> gives the datum that applies.
    /// </summary>
    public int? VerticalDatum { get; init; }

    /// <summary>
    /// The area the instance's data are valid in
    /// (<c>domainExtent.polygon</c>, S-104 Ed 2.0.0 §7.8), or <c>null</c> when the
    /// instance covers the whole grid.
    /// </summary>
    public CoverageDomainExtent? DomainExtent { get; init; }

    /// <summary>
    /// The instance's <c>dataDynamicity</c> (S-104 Ed 2.0.0 Table 12-3), or
    /// <c>null</c> when absent. See <see cref="S104Dataset.DataDynamicity"/>
    /// for the codes.
    /// </summary>
    public int? DataDynamicity { get; init; }

    /// <summary>
    /// The time point for this coverage, parsed from the HDF5 group's <c>timePoint</c> attribute.
    /// </summary>
    public required DateTime TimePoint { get; init; }

    /// <summary>
    /// Flat array of water level values, ordered row-major.
    /// Index a cell at (row, col) as <c>Values[row * NumPointsLongitudinal + col]</c>.
    /// </summary>
    public required WaterLevelValue[] Values { get; init; }

    /// <summary>
    /// The uncertainty of each value's height in metres (a ± value), row-major
    /// like <see cref="Values"/>, or <c>null</c> when the dataset carries none.
    /// A node's value is the <c>uncertainty</c> member of its values record
    /// when that isn't the fill value, otherwise the instance's
    /// <c>uncertainty</c> dataset (S-104 Ed 2.0.0 §10.2.2.4, §10.2.2.5 and
    /// Table 10-3). <see cref="UncertaintyFillValue"/> marks a node with neither.
    /// </summary>
    public float[]? Uncertainties { get; init; }

    /// <summary>The S-104 uncertainty fill value, −1.0 (S-104 Ed 2.0.0 Table 10-3).</summary>
    public const float UncertaintyFillValue = -1f;

    /// <summary>The uncertainty at a node in metres, or <c>null</c> when none is given.</summary>
    /// <param name="index">The row-major node index.</param>
    /// <returns>The uncertainty, or <c>null</c>.</returns>
    public double? UncertaintyAt(int index) => Uncertainty(Uncertainties, index);

    internal static double? Uncertainty(float[]? values, int index) =>
        values is not null && (uint)index < (uint)values.Length && IsUncertainty(values[index]) ? values[index] : null;

    internal static bool IsUncertainty(float value) => float.IsFinite(value) && value >= 0;
}
