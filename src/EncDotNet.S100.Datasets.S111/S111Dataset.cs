namespace EncDotNet.S100.Datasets.S111;

/// <summary>
/// Root data model for an S-111 Surface Currents dataset.
/// </summary>
public sealed class S111Dataset
{
    /// <summary>EPSG code of the horizontal coordinate reference system.</summary>
    public int? HorizontalCRS { get; init; }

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
    /// root (e.g. <c>"INT.IHO.S-111.2.0.0"</c>), or <c>null</c> when the
    /// attribute is absent. S-100 Part 10c §10.2.1. Carried on the dataset
    /// itself so consumers holding only the dataset (coverage sources, catalog
    /// payloads) can report its declared edition.
    /// </summary>
    public string? DeclaredProductSpecification { get; init; }

    /// <summary>
    /// The <c>surfaceCurrentDepth</c> root attribute, in metres, interpreted per
    /// <c>depthTypeIndex</c>: a height on an upward axis relative to the reference
    /// level (so a level below the sea surface is negative, e.g. <c>-4.5</c>), or
    /// the positive thickness of a layer average.
    /// </summary>
    public float? SurfaceCurrentDepth { get; init; }

    /// <summary>
    /// The <c>depthTypeIndex</c> root attribute, or <c>null</c> when absent.
    /// In S-111 Edition 2.0.0 (Table 12-11) <c>1</c> is a height or depth
    /// relative to <see cref="VerticalDatum"/> and <c>2</c> a layer average;
    /// Edition 1.x files number these differently (NOAA's write <c>2</c> for
    /// a depth below the sea surface), so read it with the declared edition.
    /// </summary>
    public int? DepthTypeIndex { get; init; }

    /// <summary>
    /// The <c>verticalDatum</c> root attribute: the S-100 vertical datum code
    /// <see cref="SurfaceCurrentDepth"/> is measured from when
    /// <see cref="DepthTypeIndex"/> is 1 (S-111 Ed 2.0.0 Table 12-1 row 32;
    /// <c>48</c> is the sea surface), or <c>null</c> when absent.
    /// </summary>
    public int? VerticalDatum { get; init; }

    /// <summary>
    /// The data coding format used in this dataset: 2 (regular grid, the
    /// default) or 3 (ungeorectified grid with explicit positioning).
    /// </summary>
    public int DataCodingFormat { get; init; } = 2;

    /// <summary>
    /// The S-111 Edition 1.x <c>typeOfCurrentData</c> of the
    /// <c>/SurfaceCurrent</c> group (e.g. 6 = forecast model output), or
    /// <c>null</c> when absent. Edition 2.0.0 replaced it with
    /// <see cref="DataDynamicity"/>.
    /// </summary>
    public int? TypeOfCurrentData { get; init; }

    /// <summary>
    /// The <c>dataDynamicity</c> of the first <c>SurfaceCurrent.NN</c>
    /// instance (S-111 Ed 2.0.0 Table 12-3 row 10, Table 12-10): <c>1</c>
    /// observation, <c>2</c> astronomical prediction, <c>3</c> analysis or
    /// hybrid, <c>4</c> hindcast, <c>5</c> forecast, and <c>6</c> to
    /// <c>10</c> differences between those; <c>null</c> when absent.
    /// </summary>
    public int? DataDynamicity { get; init; }

    /// <summary>
    /// The <c>dataOffsetCode</c> the file declares (S-111 Ed 2.0.0 Table 12-2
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
    /// values, each point standing for the cell around it (§7.9), so the
    /// extent is <see cref="EncDotNet.S100.Pipelines.Coverage.GridMetadata.GetCellExtent"/>.
    /// </para>
    /// <para>
    /// Code <c>5</c> puts the values at the centres of the cells between the
    /// grid points, with a <c>values</c> array one row and one column smaller
    /// (§7.9; S-104 Ed 2.0.0 §10.2.2.7, Note). The reader reads that reduced
    /// form at the cell centres (see <see cref="SurfaceCurrentCoverage.PointsAtCellCentres"/>).
    /// A full-size array with code <c>5</c> is read at the grid points, as
    /// for code <c>1</c>: the S-164 S-104 and S-111 test datasets declare
    /// <c>5</c> on the feature container with a full <c>values</c> array, as
    /// S-102 Ed 3.0.0 does with the origin at the centre of the first cell
    /// (§4.4.1, Figure 4-5), and shifting such grids by half a cell would
    /// misplace them. Codes <c>2</c> to <c>4</c> aren't allowed in S-111
    /// (Table 12-2 row 14) and are read like <c>1</c>.
    /// </para>
    /// </remarks>
    public int? DataOffsetCode { get; init; }

    /// <summary>
    /// The <c>methodCurrentsProduct</c> attribute of the <c>/SurfaceCurrent</c>
    /// group: how the currents were produced, or <c>null</c> when absent.
    /// </summary>
    public string? MethodCurrentsProduct { get; init; }

    /// <summary>
    /// The outcome of the dataset-level axis-order check on the grid
    /// footprints (issue #650), or <c>null</c> when it was not run (no
    /// coverages, or a projected horizontal CRS). Grid georeferencing is
    /// reported, never rewritten.
    /// </summary>
    public EncDotNet.S100.DataModel.AxisOrderAssessment? AxisOrder { get; init; }

    /// <summary>The surface current coverages contained in the dataset, one per time step.</summary>
    public required IReadOnlyList<SurfaceCurrentCoverage> Coverages { get; init; }
}
