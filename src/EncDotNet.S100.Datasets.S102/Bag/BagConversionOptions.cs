namespace EncDotNet.S100.Datasets.S102.Bag;

/// <summary>
/// What <see cref="BagSurface.ToS102Dataset"/> uses in place of, or in
/// addition to, what the BAG's metadata states.
/// </summary>
public sealed class BagConversionOptions
{
    /// <summary>
    /// The EPSG code of the grid's horizontal CRS, overriding
    /// <see cref="BagSurface.HorizontalCrs"/>. Needed when the metadata's
    /// reference system can't be identified as an EPSG code.
    /// </summary>
    public int? HorizontalCrs { get; init; }

    /// <summary>
    /// The S-100 vertical datum code, overriding
    /// <see cref="BagSurface.VerticalDatum"/>. Needed when the metadata's
    /// vertical datum doesn't name one S-102 datum.
    /// </summary>
    public int? VerticalDatum { get; init; }

    /// <summary>
    /// The issue date (<c>yyyyMMdd</c>), overriding
    /// <see cref="BagSurface.Date"/>. Needed when the metadata has no date.
    /// </summary>
    public string? IssueDate { get; init; }
}
