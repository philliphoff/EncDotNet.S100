namespace EncDotNet.S100.Datasets.S104;

/// <summary>
/// Root data model for an S-104 Water Level Information for Surface Navigation dataset.
/// </summary>
public sealed class S104Dataset
{
    /// <summary>EPSG code of the horizontal coordinate reference system.</summary>
    public int? HorizontalCRS { get; init; }

    /// <summary>
    /// The S-100 <c>verticalDatum</c> code declared on the dataset root, or
    /// <c>null</c> when the attribute is absent. This is the reference level
    /// for the coverage's water-level heights (S-104 Ed 2.0.0 §10.2.4;
    /// S-100 register codelist, source identifier 996). Resolve to a label
    /// with <c>EncDotNet.S100.DataModel.VerticalDatums.GetLabel</c>.
    /// </summary>
    public int? VerticalDatum { get; init; }

    /// <summary>Epoch of the coordinate reference system (e.g. "G1762").</summary>
    public string? Epoch { get; init; }

    /// <summary>A geographic description of the dataset coverage area.</summary>
    public string? GeographicIdentifier { get; init; }

    /// <summary>Issue date of the dataset (ISO 8601).</summary>
    public string? IssueDate { get; init; }

    /// <summary>
    /// Issue time of the dataset as written (<c>issueTime</c>, e.g. <c>135227Z</c>
    /// or <c>13:45:43.63</c>); <see cref="Pipelines.S100IssueTime"/> combines it with <see cref="IssueDate"/>.
    /// </summary>
    public string? IssueTime { get; init; }

    /// <summary>Reference to an associated metadata file.</summary>
    public string? Metadata { get; init; }

    /// <summary>
    /// The raw <c>productSpecification</c> string declared on the dataset
    /// root (e.g. <c>"INT.IHO.S-104.2.0.0"</c>), or <c>null</c> when the
    /// attribute is absent. S-100 Part 10c §10.2.1. Carried on the dataset
    /// itself so consumers holding only the dataset (coverage sources, catalog
    /// payloads) can report its declared edition.
    /// </summary>
    public string? DeclaredProductSpecification { get; init; }

    /// <summary>
    /// The data coding format used in this dataset (S-100 Part 10c
    /// §10c-10.1): <c>2</c>, regular grid, the only one S-104 Edition 2.0.0
    /// allows for grids (Table 10-1) and the default.
    /// </summary>
    public int DataCodingFormat { get; init; } = 2;

    /// <summary>
    /// Method or source used to compute water level values (e.g. model name or description).
    /// </summary>
    public string? MethodWaterLevelProduct { get; init; }

    /// <summary>
    /// The rate of change, in metres per hour, below which a water level is
    /// steady: the root <c>waterLevelTrendThreshold</c> attribute (S-104
    /// Ed 2.0.0 Table 12-1), or <c>null</c> when absent.
    /// </summary>
    public double? WaterLevelTrendThreshold { get; init; }

    /// <summary>
    /// The interval, in minutes, over which the trend at a time is judged
    /// against <see cref="WaterLevelTrendThreshold"/>: the root
    /// <c>trendInterval</c> attribute (S-104 Ed 2.0.0 Table 12-1), or
    /// <c>null</c> when absent.
    /// </summary>
    public int? TrendInterval { get; init; }

    /// <summary>
    /// How the water levels were produced (the instance's
    /// <c>dataDynamicity</c>, S-104 Edition 2.0.0 Table 12-10): <c>1</c>
    /// observation, <c>2</c> astronomical prediction, <c>3</c> analysis or
    /// hybrid, <c>5</c> hydrodynamic forecast; or <c>null</c> when absent.
    /// Read from the first <c>WaterLevel.NN</c> instance that has it. The
    /// reader also accepts <c>4</c> (hydrodynamic hindcast) from earlier
    /// editions, which the writers refuse.
    /// </summary>
    public int? DataDynamicity { get; init; }

    /// <summary>
    /// The <c>dataOffsetCode</c> the file declares (S-104 Ed 2.0.0 Table 12-2
    /// row 14, S-100 Part 10c Table 10c-10, §10c-9.6.1): <c>1</c> data at
    /// the lower-left (XMin, YMin) corner of the cell, <c>2</c> to <c>4</c>
    /// the other corners, <c>5</c> the barycentre of the cell; or
    /// <c>null</c> when absent, as the writers leave it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Absent or <c>1</c> is the default convention: value
    /// <c>(row, column)</c> is at <c>gridOrigin + index × gridSpacing</c>,
    /// with <c>numPointsLatitudinal</c> by <c>numPointsLongitudinal</c>
    /// values, each point standing for the cell around it (§7.9.1), so the
    /// extent is <see cref="EncDotNet.S100.Pipelines.Coverage.GridMetadata.GetCellExtent"/>.
    /// </para>
    /// <para>
    /// Code <c>5</c> puts the values at the centres of the cells between the
    /// grid points, with a <c>values</c> array one row and one column smaller
    /// (§7.9.1, §10.2.2.7 Note). The reader reads that reduced
    /// form at the cell centres (see <see cref="WaterLevelCoverage.PointsAtCellCentres"/>).
    /// A full-size array with code <c>5</c> is read at the grid points, as
    /// for code <c>1</c>: the S-164 S-104 and S-111 test datasets declare
    /// <c>5</c> on the feature container with a full <c>values</c> array, as
    /// S-102 Ed 3.0.0 does with the origin at the centre of the first cell
    /// (§4.4.1, Figure 4-5), and shifting such grids by half a cell would
    /// misplace them. Codes <c>2</c> to <c>4</c> aren't allowed in S-104
    /// (Table 12-2 row 14) and are read like <c>1</c>.
    /// </para>
    /// </remarks>
    public int? DataOffsetCode { get; init; }

    /// <summary>
    /// The outcome of the dataset-level axis-order check on the grid
    /// footprints (issue #650), or <c>null</c> when it was not run (no
    /// coverages, or a projected horizontal CRS). Grid georeferencing is
    /// reported, never rewritten.
    /// </summary>
    public EncDotNet.S100.DataModel.AxisOrderAssessment? AxisOrder { get; init; }

    /// <summary>The water level coverages contained in the dataset, one per time step.</summary>
    public required IReadOnlyList<WaterLevelCoverage> Coverages { get; init; }

    /// <summary>
    /// The vertical datum that applies to a coverage: its own
    /// <see cref="WaterLevelCoverage.VerticalDatum"/> when it overrides the
    /// dataset's (S-104 Ed 2.0.0 §7.8), otherwise <see cref="VerticalDatum"/>.
    /// </summary>
    /// <param name="coverage">One of <see cref="Coverages"/>.</param>
    /// <returns>The S-100 vertical datum code, or <c>null</c> when neither declares one.</returns>
    public int? GetVerticalDatum(WaterLevelCoverage coverage)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        return coverage.VerticalDatum ?? VerticalDatum;
    }
}
