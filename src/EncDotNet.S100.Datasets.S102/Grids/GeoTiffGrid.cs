namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// One band of a GeoTIFF read by <see cref="GeoTiffReader"/>, and optionally
/// a band of uncertainties: the depth grid and what the file states about it.
/// </summary>
public sealed class GeoTiffGrid
{
    /// <summary>
    /// The grid, laid out as S-102 lays out a coverage: the origin is the
    /// south-west pixel's centre and row 0 the southern row. Its
    /// <see cref="SurveyGrid.HorizontalCrs"/> is the EPSG code the GeoKeys
    /// give, and <see cref="SurveyGrid.HorizontalReferenceSystem"/> the keys
    /// themselves. Its <see cref="SurveyGrid.Uncertainty"/> holds
    /// <see cref="UncertaintyBand"/>'s values in metres, as read (negative
    /// values included), with <see cref="float.NaN"/> for none; it is
    /// <c>null</c> when no uncertainty band was read.
    /// </summary>
    public required SurveyGrid Grid { get; init; }

    /// <summary>The file's raster type, which placed the origin.</summary>
    public required GeoTiffRasterType RasterType { get; init; }

    /// <summary>The band read, numbered from 1 as GDAL numbers them.</summary>
    public int Band { get; init; } = 1;

    /// <summary>The file's bands (samples per pixel).</summary>
    public int BandCount { get; init; } = 1;

    /// <summary>
    /// The band's description in <c>GDAL_METADATA</c> (an item with the role
    /// <c>description</c>), such as <c>elevation</c>, or <c>null</c> when the
    /// file has none.
    /// </summary>
    public string? BandDescription { get; init; }

    /// <summary>
    /// The band of uncertainties read, numbered from 1, or <c>null</c> when
    /// none was. Its values fill S-102's <c>uncertainty</c> (S-102 Ed 3.0.0
    /// §4.4.2.1, Table 10-3).
    /// </summary>
    public int? UncertaintyBand { get; init; }

    /// <summary>
    /// <see cref="UncertaintyBand"/>'s description in <c>GDAL_METADATA</c>, or
    /// <c>null</c> when the file has none or no uncertainty band was read.
    /// </summary>
    public string? UncertaintyBandDescription { get; init; }

    /// <summary>
    /// <see cref="UncertaintyBand"/>'s sample type, such as <c>float32</c>, or
    /// <c>null</c> when no uncertainty band was read.
    /// </summary>
    public string? UncertaintySampleType { get; init; }

    /// <summary>
    /// The factor that turned <see cref="UncertaintyBand"/>'s units into
    /// metres, as <see cref="MetresPerUnit"/> does for depths; 1 when no
    /// uncertainty band was read.
    /// </summary>
    public double UncertaintyMetresPerUnit { get; init; } = 1;

    /// <summary>The band's sample type, such as <c>float32</c> or <c>int16</c>.</summary>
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
    /// Uncertainties from <see cref="UncertaintyBand"/> are carried over; a
    /// cell without one gets the fill value.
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
