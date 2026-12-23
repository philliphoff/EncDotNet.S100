namespace EncDotNet.S100.Datasets.S102;

/// <summary>
/// The horizontal CRSs S-102 Edition 3.0.0 allows (S-102 Ed 3.0.0 §5.2,
/// Table 5-1): WGS 84 (EPSG:4326), the WGS 84 UTM zones (EPSG:32601 to
/// 32660 north, 32701 to 32760 south) and WGS 84 UPS North and South
/// (EPSG:5041, 5042).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Writing.S102DatasetWriter"/> writes only these CRSs, and the
/// validation check <c>S158-100-100_0199</c> reports any other. The reader still
/// reads a file on another CRS.
/// </para>
/// <para>
/// Survey data often comes on a regional datum, such as NAD83 or ETRS89,
/// whose UTM zones Table 5-1 doesn't list. <see cref="Wgs84Equivalent"/>
/// names the Table 5-1 CRS with the same zone. The datums differ from
/// WGS 84 by about a metre, so labelling such a grid with the WGS 84 code,
/// without a datum shift, is a decision for the data's producer.
/// </para>
/// </remarks>
public static class S102HorizontalCrs
{
    /// <summary>WGS 84 geographic, EPSG:4326 (S-102 Ed 3.0.0 Table 5-1).</summary>
    public const int Wgs84 = 4326;

    /// <summary>WGS 84 / UPS North (E,N), EPSG:5041 (S-102 Ed 3.0.0 Table 5-1).</summary>
    public const int UpsNorth = 5041;

    /// <summary>WGS 84 / UPS South (E,N), EPSG:5042 (S-102 Ed 3.0.0 Table 5-1).</summary>
    public const int UpsSouth = 5042;

    /// <summary>The CRSs Table 5-1 lists, as text for messages.</summary>
    public const string AllowedDescription =
        "EPSG:4326 (WGS 84), EPSG:32601 to 32660 and 32701 to 32760 (WGS 84 UTM zones 1N to 60N and 1S to 60S), " +
        "and EPSG:5041 and 5042 (WGS 84 UPS North and South)";

    private const int EpsgNad83 = 4269;
    private const int EpsgEtrs89 = 4258;

    /// <summary>
    /// Whether S-102 Edition 3.0.0 allows a horizontal CRS
    /// (S-102 Ed 3.0.0 Table 5-1).
    /// </summary>
    /// <param name="epsg">The EPSG code.</param>
    /// <returns><c>true</c> for a CRS Table 5-1 lists.</returns>
    public static bool IsAllowed(int epsg) =>
        epsg is Wgs84 or UpsNorth or UpsSouth or (>= 32601 and <= 32660) or (>= 32701 and <= 32760);

    /// <summary>
    /// The CRS in S-102 Ed 3.0.0 Table 5-1 that matches a NAD83 or ETRS89
    /// CRS: EPSG:4326 for NAD83 (EPSG:4269) or ETRS89 (EPSG:4258)
    /// geographic, and the WGS 84 UTM zone with the same number for a
    /// NAD83 (EPSG:26901 to 26923) or ETRS89 (EPSG:25828 to 25838) UTM zone.
    /// </summary>
    /// <remarks>
    /// Only the label changes: a grid relabelled this way isn't shifted
    /// from its datum to WGS 84, so its positions can be off by about a
    /// metre.
    /// </remarks>
    /// <param name="epsg">The EPSG code.</param>
    /// <returns>
    /// The WGS 84 EPSG code, or <c>null</c> when the CRS isn't one of these
    /// (including a CRS Table 5-1 already lists).
    /// </returns>
    public static int? Wgs84Equivalent(int epsg) => epsg switch
    {
        EpsgNad83 or EpsgEtrs89 => Wgs84,
        >= 26901 and <= 26923 => 32600 + (epsg - 26900),
        >= 25828 and <= 25838 => 32600 + (epsg - 25800),
        _ => null,
    };

    /// <summary>
    /// The EPSG name of a CRS in Table 5-1 or one that
    /// <see cref="Wgs84Equivalent"/> maps, such as <c>NAD83 / UTM zone 18N</c>.
    /// </summary>
    /// <param name="epsg">The EPSG code.</param>
    /// <returns>The name, or <c>null</c> for another CRS.</returns>
    public static string? Name(int epsg) => epsg switch
    {
        Wgs84 => "WGS 84",
        UpsNorth => "WGS 84 / UPS North (E,N)",
        UpsSouth => "WGS 84 / UPS South (E,N)",
        EpsgNad83 => "NAD83",
        EpsgEtrs89 => "ETRS89",
        >= 32601 and <= 32660 => $"WGS 84 / UTM zone {epsg - 32600}N",
        >= 32701 and <= 32760 => $"WGS 84 / UTM zone {epsg - 32700}S",
        >= 26901 and <= 26923 => $"NAD83 / UTM zone {epsg - 26900}N",
        >= 25828 and <= 25838 => $"ETRS89 / UTM zone {epsg - 25800}N",
        _ => null,
    };
}
