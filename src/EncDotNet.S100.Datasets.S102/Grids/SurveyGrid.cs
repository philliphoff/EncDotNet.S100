using EncDotNet.S100.Datasets.S102.Writing;

namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// A regular depth grid read from an ESRI ASCII grid, an XYZ file (gridded
/// or binned) or a GeoTIFF, laid out as S-102 lays out a coverage.
/// </summary>
/// <remarks>
/// <para>
/// Grid points are cell centres, row 0 is the southern row and column 0 the
/// western column, so the origin is the south-west cell centre
/// (S-102 Ed 3.0.0 §10.2, Table 10-6 <c>startSequence</c> <c>0,0</c>).
/// Depths are already positive down: the reader applied the
/// <see cref="ZPositive"/> the caller gave.
/// </para>
/// <para>
/// Make one with <see cref="EsriAsciiGridReader"/>, <see cref="XyzReader"/>,
/// <see cref="SoundingBinner"/> or <see cref="GeoTiffReader"/>, and turn it into S-102 with
/// <see cref="ToS102Dataset"/>.
/// </para>
/// </remarks>
public sealed class SurveyGrid
{
    /// <summary>
    /// The most cells a reader or <see cref="SoundingBinner"/> makes:
    /// 2^28 (268,435,456), about 2 GB of S-102 values. A larger grid is
    /// refused rather than exhausting memory.
    /// </summary>
    public const long MaxCells = 1L << 28;

    /// <summary>The number of rows, south to north.</summary>
    public required int Rows { get; init; }

    /// <summary>The number of columns, west to east.</summary>
    public required int Columns { get; init; }

    /// <summary>The x (easting or longitude) of the south-west cell centre, in the horizontal CRS's units.</summary>
    public required double OriginX { get; init; }

    /// <summary>The y (northing or latitude) of the south-west cell centre, in the horizontal CRS's units.</summary>
    public required double OriginY { get; init; }

    /// <summary>The distance between columns, in the horizontal CRS's units.</summary>
    public required double SpacingX { get; init; }

    /// <summary>The distance between rows, in the horizontal CRS's units.</summary>
    public required double SpacingY { get; init; }

    /// <summary>
    /// Depths in the source's units (normally metres), positive down,
    /// row-major from the southern row: <c>Depth[row * Columns + column]</c>.
    /// <see cref="float.NaN"/> marks a cell without data.
    /// </summary>
    public required float[] Depth { get; init; }

    /// <summary>
    /// Uncertainties laid out like <see cref="Depth"/>, with
    /// <see cref="float.NaN"/> for none, or <c>null</c> when the source
    /// has no uncertainty at all.
    /// </summary>
    public float[]? Uncertainty { get; init; }

    /// <summary>
    /// The EPSG code a sidecar <c>.prj</c> file or a GeoTIFF's GeoKeys
    /// identified, or <c>null</c> when there's none or it couldn't be identified.
    /// </summary>
    public int? HorizontalCrs { get; init; }

    /// <summary>
    /// What the source states about its CRS: the text of the sidecar
    /// <c>.prj</c> file, or a GeoTIFF's horizontal GeoKeys; <c>null</c> when
    /// there's none.
    /// </summary>
    public string? HorizontalReferenceSystem { get; init; }

    /// <summary>
    /// For an XYZ source, the number of points read (lines with a finite z);
    /// <c>null</c> for a gridded format.
    /// </summary>
    public long? PointCount { get; init; }

    /// <summary>
    /// The statistic the soundings were binned with, or <c>null</c> when the
    /// source was already a grid.
    /// </summary>
    public SoundingStatistic? Statistic { get; init; }

    /// <summary>The number of cells with a depth.</summary>
    public int CellsWithDepth => Depth.Count(d => !float.IsNaN(d));

    /// <summary>
    /// Maps the grid to an S-102 dataset with one coverage, ready for
    /// <see cref="S102DatasetWriter.Encode"/>.
    /// </summary>
    /// <remarks>
    /// A cell without a depth gets <see cref="S102DatasetWriter.FillValue"/>
    /// for both depth and uncertainty, and a cell without an uncertainty
    /// gets it for uncertainty (S-102 Ed 3.0.0 Table 10-3). Nothing is
    /// reprojected: the CRS labels the grid as it is.
    /// </remarks>
    /// <param name="options">The CRS, vertical datum and issue date.</param>
    /// <returns>The dataset.</returns>
    /// <exception cref="InvalidOperationException">
    /// The horizontal CRS is unknown and <paramref name="options"/> doesn't
    /// give it, or <paramref name="options"/> has no vertical datum or issue date.
    /// </exception>
    public S102Dataset ToS102Dataset(SurveyGridConversionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        int crs = options.HorizontalCrs ?? HorizontalCrs ?? throw new InvalidOperationException(
            HorizontalReferenceSystem is null
                ? $"The grid's horizontal CRS isn't stated; set {nameof(SurveyGridConversionOptions)}.{nameof(SurveyGridConversionOptions.HorizontalCrs)}."
                : $"The grid's stated CRS ({HorizontalReferenceSystem}) couldn't be identified as an EPSG code; set {nameof(SurveyGridConversionOptions)}.{nameof(SurveyGridConversionOptions.HorizontalCrs)}.");
        int datum = options.VerticalDatum ?? throw new InvalidOperationException(
            $"The grid's vertical datum isn't stated; set {nameof(SurveyGridConversionOptions)}.{nameof(SurveyGridConversionOptions.VerticalDatum)}.");
        string issueDate = options.IssueDate ?? throw new InvalidOperationException(
            $"The grid has no date; set {nameof(SurveyGridConversionOptions)}.{nameof(SurveyGridConversionOptions.IssueDate)}.");

        const float fill = S102DatasetWriter.FillValue;
        var values = new BathymetryValue[Depth.Length];
        for (int index = 0; index < values.Length; index++)
        {
            float depth = Depth[index];
            float uncertainty = Uncertainty is null ? float.NaN : Uncertainty[index];
            values[index] = float.IsNaN(depth)
                ? new BathymetryValue(fill, fill)
                : new BathymetryValue(depth, float.IsNaN(uncertainty) ? fill : uncertainty);
        }

        return new S102Dataset
        {
            HorizontalCRS = crs,
            VerticalDatum = datum,
            IssueDate = issueDate,
            IssueTime = options.IssueTime,
            Coverages =
            [
                new BathymetryCoverage
                {
                    OriginLatitude = OriginY,
                    OriginLongitude = OriginX,
                    SpacingLatitudinal = SpacingY,
                    SpacingLongitudinal = SpacingX,
                    NumPointsLatitudinal = Rows,
                    NumPointsLongitudinal = Columns,
                    StartSequence = "0,0",
                    Values = values,
                },
            ],
        };
    }

    /// <summary>Converts a source z value to a positive-down depth.</summary>
    internal static float ToDepth(double z, ZPositive positive) => (float)(positive == ZPositive.Up ? 0d - z : z);
}
