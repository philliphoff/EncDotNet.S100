using EncDotNet.S100.Datasets.S102.Writing;

namespace EncDotNet.S100.Datasets.S102.Bag;

/// <summary>
/// A single-resolution BAG (Bathymetric Attributed Grid) surface:
/// elevation and uncertainty on a regular grid, with the georeferencing,
/// reference systems and date its XML metadata gives.
/// </summary>
/// <remarks>
/// <para>
/// Grid points are cell centres (the metadata's <c>pointInPixel</c> is
/// <c>center</c>), row 0 is the southern row and column 0 the western
/// column, as in S-102 (S-102 Ed 3.0.0 §4.2.1.1.6, Table 10-6
/// <c>startSequence</c> <c>0,0</c>), so the grid maps to S-102 without a
/// flip or a half-cell shift.
/// </para>
/// <para>
/// Read one with <see cref="BagReader.Read"/>, and turn it into S-102 with
/// <see cref="ToS102Dataset"/>.
/// </para>
/// </remarks>
public sealed class BagSurface
{
    /// <summary>The <c>Bag Version</c> attribute of <c>/BAG_root</c>, such as <c>1.6.2</c>, or <c>null</c> when absent.</summary>
    public string? Version { get; init; }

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
    /// Elevations in metres, positive up, row-major from the southern row:
    /// <c>Elevation[row * Columns + column]</c>. <see cref="BagReader.NullValue"/>
    /// marks a cell without data.
    /// </summary>
    public required float[] Elevation { get; init; }

    /// <summary>
    /// Uncertainties in metres, laid out like <see cref="Elevation"/>.
    /// <see cref="BagReader.NullValue"/> marks a cell without data.
    /// </summary>
    public required float[] Uncertainty { get; init; }

    /// <summary>The horizontal reference system as the metadata states it, or <c>null</c> when there's none.</summary>
    public BagReferenceSystem? HorizontalReferenceSystem { get; init; }

    /// <summary>The vertical reference system as the metadata states it, or <c>null</c> when there's none.</summary>
    public BagReferenceSystem? VerticalReferenceSystem { get; init; }

    /// <summary>
    /// The EPSG code identified from <see cref="HorizontalReferenceSystem"/>:
    /// a stated EPSG code or authority, or a geographic CRS or UTM zone on
    /// WGS 84, NAD83 or ETRS89 recognised from WKT or a PROJ string.
    /// <c>null</c> when it can't be identified.
    /// </summary>
    public int? HorizontalCrs { get; init; }

    /// <summary>
    /// The S-100 vertical datum code identified from
    /// <see cref="VerticalReferenceSystem"/> by
    /// <see cref="S102VerticalDatumNames"/>, or <c>null</c> when its names
    /// don't identify one datum S-102 allows.
    /// </summary>
    public int? VerticalDatum { get; init; }

    /// <summary>
    /// The date (<c>yyyyMMdd</c>) of the metadata's data identification
    /// citation, else its <c>dateStamp</c>, or <c>null</c> when it has neither.
    /// </summary>
    public string? Date { get; init; }

    /// <summary>The ISO 19115/19139 XML metadata, as stored in <c>/BAG_root/metadata</c>.</summary>
    public required string MetadataXml { get; init; }

    /// <summary>
    /// Maps the surface to an S-102 dataset with one coverage, ready for
    /// <see cref="S102DatasetWriter.Encode"/>.
    /// </summary>
    /// <remarks>
    /// Depth is the negated elevation (S-102 depths are positive down,
    /// S-102 Ed 3.0.0 Table 10-2 <c>verticalCS</c> 6498); uncertainty is
    /// kept. A null or <c>NaN</c> elevation becomes
    /// <see cref="S102DatasetWriter.FillValue"/> for both depth and
    /// uncertainty, and a null uncertainty becomes the fill value
    /// (S-102 Ed 3.0.0 Table 10-3). The grid origin is the south-west cell
    /// centre, with the BAG's spacing.
    /// </remarks>
    /// <param name="options">Values that override or complete the metadata, or <c>null</c>.</param>
    /// <returns>The dataset.</returns>
    /// <exception cref="InvalidOperationException">
    /// The horizontal CRS, vertical datum or issue date is unknown and
    /// <paramref name="options"/> doesn't give it.
    /// </exception>
    public S102Dataset ToS102Dataset(BagConversionOptions? options = null)
    {
        int crs = options?.HorizontalCrs ?? HorizontalCrs ?? throw new InvalidOperationException(
            $"The BAG's horizontal reference system ({Describe(HorizontalReferenceSystem)}) isn't an EPSG code that could be identified; " +
            $"set {nameof(BagConversionOptions)}.{nameof(BagConversionOptions.HorizontalCrs)}.");
        int datum = options?.VerticalDatum ?? VerticalDatum ?? throw new InvalidOperationException(
            $"The BAG's vertical reference system ({Describe(VerticalReferenceSystem)}) doesn't name one S-102 vertical datum; " +
            $"set {nameof(BagConversionOptions)}.{nameof(BagConversionOptions.VerticalDatum)}.");
        string issueDate = options?.IssueDate ?? Date ?? throw new InvalidOperationException(
            $"The BAG's metadata has no date; set {nameof(BagConversionOptions)}.{nameof(BagConversionOptions.IssueDate)}.");

        var values = new BathymetryValue[Elevation.Length];
        for (int index = 0; index < values.Length; index++)
        {
            float elevation = Elevation[index];
            float uncertainty = Uncertainty[index];
            values[index] = IsNull(elevation)
                ? new BathymetryValue(S102DatasetWriter.FillValue, S102DatasetWriter.FillValue)
                : new BathymetryValue(0f - elevation, IsNull(uncertainty) ? S102DatasetWriter.FillValue : uncertainty);
        }

        return new S102Dataset
        {
            HorizontalCRS = crs,
            VerticalDatum = datum,
            IssueDate = issueDate,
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

    private static bool IsNull(float value) => float.IsNaN(value) || value == BagReader.NullValue;

    private static string Describe(BagReferenceSystem? system) => system is null
        ? "none"
        : system.Type is null ? system.Definition : $"{system.Type}: {system.Definition}";
}
