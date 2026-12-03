namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// What a GeoTIFF's raster coordinates refer to: its
/// <c>GTRasterTypeGeoKey</c> (OGC GeoTIFF 1.1 §7.4.1, key 1025).
/// </summary>
/// <remarks>
/// It decides where a pixel's value lies. <see cref="GeoTiffReader"/> uses it
/// to put the S-102 origin on the south-west pixel's centre, which S-102 needs
/// (S-102 Ed 3.0.0 §4.4.1: grid points are cell centres).
/// </remarks>
public enum GeoTiffRasterType
{
    /// <summary>
    /// <c>RasterPixelIsArea</c> (1, the default): a pixel covers the area from
    /// raster coordinate (i, j) to (i + 1, j + 1), so the tie point is a
    /// pixel's outer corner and its centre is half a pixel in.
    /// </summary>
    PixelIsArea = 1,

    /// <summary>
    /// <c>RasterPixelIsPoint</c> (2): a pixel is the point at raster
    /// coordinate (i, j), so the tie point is the pixel's centre.
    /// </summary>
    PixelIsPoint = 2,
}
