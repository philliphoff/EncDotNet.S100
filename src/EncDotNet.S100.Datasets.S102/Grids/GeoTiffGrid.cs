namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// A single-band GeoTIFF read by <see cref="GeoTiffReader"/>: the depth grid
/// and what the file states about it.
/// </summary>
public sealed class GeoTiffGrid
{
    /// <summary>
    /// The grid, laid out as S-102 lays out a coverage: the origin is the
    /// south-west pixel's centre and row 0 the southern row. Its
    /// <see cref="SurveyGrid.HorizontalCrs"/> is the EPSG code the GeoKeys
    /// give, and <see cref="SurveyGrid.HorizontalReferenceSystem"/> the keys
    /// themselves.
    /// </summary>
    public required SurveyGrid Grid { get; init; }

    /// <summary>The file's raster type, which placed the origin.</summary>
    public required GeoTiffRasterType RasterType { get; init; }

    /// <summary>The sample type, such as <c>float32</c> or <c>int16</c>.</summary>
    public required string SampleType { get; init; }

    /// <summary>The compression, such as <c>none</c>, <c>LZW</c> or <c>Deflate</c>.</summary>
    public required string Compression { get; init; }

    /// <summary>Whether the pixels are stored in tiles rather than strips.</summary>
    public bool IsTiled { get; init; }

    /// <summary>Whether the file is a BigTIFF.</summary>
    public bool IsBigTiff { get; init; }

    /// <summary>The <c>GDAL_NODATA</c> value (tag 42113), or <c>null</c> when the file has none.</summary>
    public double? NoDataValue { get; init; }

    /// <summary>
    /// The factor that turned the file's z units into metres: 1, or the
    /// foot or US survey foot from <c>VerticalUnitsGeoKey</c> or GDAL's
    /// unit type.
    /// </summary>
    public double MetresPerUnit { get; init; } = 1;

    /// <summary>
    /// The EPSG vertical CRS in <c>VerticalCSTypeGeoKey</c>, or <c>null</c>
    /// when the file has none or a user-defined one.
    /// </summary>
    public int? VerticalCrs { get; init; }

    /// <summary>
    /// The S-100 vertical datum code <see cref="VerticalCrs"/> names, or
    /// <c>null</c> when it names none S-102 allows, or not unambiguously.
    /// </summary>
    public int? VerticalDatum { get; init; }

    /// <summary>
    /// The direction of <see cref="VerticalCrs"/>'s axis (EPSG "depth" CRSs
    /// point down, "height" CRSs up), or <c>null</c> when it's not known.
    /// <see cref="GeoTiffReader"/> doesn't take the sign from it; a caller can
    /// check that the sign it gave agrees.
    /// </summary>
    public ZPositive? VerticalAxis { get; init; }

    /// <summary>The vertical GeoKeys as text, or <c>null</c> when the file has none.</summary>
    public string? VerticalReferenceSystem { get; init; }

    /// <summary>
    /// Maps the grid to an S-102 dataset, as <see cref="SurveyGrid.ToS102Dataset"/>
    /// does, with <see cref="VerticalDatum"/> when the options don't give one.
    /// </summary>
    /// <param name="options">The CRS, vertical datum and issue date.</param>
    /// <returns>The dataset.</returns>
    /// <exception cref="InvalidOperationException">
    /// The CRS or vertical datum is unknown and <paramref name="options"/>
    /// doesn't give it, or there's no issue date.
    /// </exception>
    public S102Dataset ToS102Dataset(SurveyGridConversionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return Grid.ToS102Dataset(new SurveyGridConversionOptions
        {
            HorizontalCrs = options.HorizontalCrs,
            VerticalDatum = options.VerticalDatum ?? VerticalDatum,
            IssueDate = options.IssueDate,
        });
    }
}
