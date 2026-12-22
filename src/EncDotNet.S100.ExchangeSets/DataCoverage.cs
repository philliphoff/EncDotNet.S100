namespace EncDotNet.S100.ExchangeSets;

/// <summary>
/// One <c>dataCoverage</c> entry of a <see cref="DatasetDiscoveryMetadata"/>
/// record: a coverage polygon plus the display-scale band in which the
/// dataset is intended to be shown there.
/// </summary>
/// <remarks>
/// S-100 Part 17. See <see cref="DatasetDiscoveryMetadata.ResolveMinimumDisplayScale"/>
/// and <see cref="DatasetDiscoveryMetadata.ResolveMaximumDisplayScale"/> for how the
/// scale bands of multiple coverages are combined.
/// </remarks>
public sealed class DataCoverage
{
    /// <summary>
    /// The raw XML of the <c>boundingPolygon</c> element, serialized as a
    /// string (the geometry is not parsed), or <see langword="null"/> when absent.
    /// </summary>
    public string? BoundingPolygon { get; init; }

    /// <summary>
    /// The coverage's own <c>boundingBox</c>, which some catalogues give here
    /// rather than on the dataset; <see langword="null"/> when absent or
    /// incomplete. See <see cref="DatasetDiscoveryMetadata.ResolveBoundingBox"/>.
    /// </summary>
    public BoundingBox? BoundingBox { get; init; }

    /// <summary>
    /// The period the coverage's data are for (<c>temporalExtent</c>, S-100
    /// Part 17), or <see langword="null"/> when absent.
    /// </summary>
    public TemporalExtent? TemporalExtent { get; init; }

    /// <summary>
    /// The <c>optimumDisplayScale</c> denominator (e.g. <c>25000</c> for
    /// 1:25 000): the scale at which the coverage is best displayed (S-100 Part 17).
    /// <see langword="null"/> when absent or not an integer.
    /// </summary>
    public int? OptimumDisplayScale { get; init; }

    /// <summary>
    /// The <c>maximumDisplayScale</c> denominator (e.g. <c>22000</c> for 1:22 000):
    /// the most zoomed-in scale at which the coverage is intended to be displayed.
    /// <see langword="null"/> when absent or not an integer.
    /// </summary>
    public int? MaximumDisplayScale { get; init; }

    /// <summary>
    /// The <c>minimumDisplayScale</c> denominator: the most zoomed-out scale at
    /// which the coverage is intended to be displayed.
    /// <see langword="null"/> when absent or not an integer.
    /// </summary>
    public int? MinimumDisplayScale { get; init; }

    /// <summary>
    /// The <c>approximateGridResolution</c> of a gridded (coverage) dataset,
    /// in metres (e.g. <c>4.0</c> for an S-102 port tile); <see langword="null"/>
    /// when absent or not a number.
    /// </summary>
    public double? ApproximateGridResolution { get; init; }
}
