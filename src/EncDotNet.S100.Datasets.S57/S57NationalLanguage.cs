using System.Collections.Frozen;

namespace EncDotNet.S100.Datasets.S57;

/// <summary>
/// The language of a cell's national text (<c>NOBJNM</c>, <c>NINFOM</c>,
/// <c>NTXTDS</c>), inferred from its producing agency.
/// </summary>
/// <remarks>
/// S-57 has no field for it: the NATF lexical level (<c>NALL</c>, Part 3 §2.4)
/// only names a character set. S-65 Annex B Ed 2.1.0 §2.3 and §14 let a
/// converter fill in the S-101 <c>language</c> itself. An agency is listed only
/// when its national text can be expected to be in one language. The rest stay
/// <see cref="Undetermined"/>, among them:
/// <list type="bullet">
/// <item>countries that chart in several languages (Belgium, Canada, Finland,
/// India, Cyprus, Algeria, Morocco, Tunisia, Lebanon);</item>
/// <item>the United States, whose national names are Hawaiian;</item>
/// <item>Norway, whose text may be labelled <c>nor</c>, <c>nob</c> or
/// <c>nno</c>;</item>
/// <item>the United Kingdom, which also charts other countries' waters.</item>
/// </list>
/// </remarks>
public static class S57NationalLanguage
{
    /// <summary>ISO 639-2 <c>und</c>: the language isn't known.</summary>
    public const string Undetermined = "und";

    // DSID AGEN (S-57 Part 3 §7.3.1.1) → ISO 639-2/T. The numbers are the IHO
    // S-62 producer codes, whose register is under maintenance; they were
    // taken from the list GDAL (MIT) keeps and checked against real cells.
    private static readonly FrozenDictionary<int, string> ByAgency = new Dictionary<int, string>
    {
        [1] = "spa",    // Argentina
        [20] = "ara",   // Bahrain
        [40] = "por",   // Brazil
        [60] = "spa",   // Chile
        [70] = "zho",   // China, Maritime Safety Administration
        [71] = "zho",   // China, Navigation Guarantee Department
        [72] = "zho",   // Hong Kong
        [80] = "hrv",   // Croatia
        [90] = "spa",   // Cuba
        [110] = "dan",  // Denmark
        [111] = "dan",  // Denmark
        [120] = "spa",  // Dominican Republic
        [130] = "spa",  // Ecuador
        [140] = "ara",  // Egypt
        [170] = "fra",  // France
        [180] = "deu",  // Germany
        [190] = "ell",  // Greece
        [210] = "isl",  // Iceland
        [230] = "ind",  // Indonesia
        [240] = "fas",  // Iran
        [250] = "ita",  // Italy
        [260] = "jpn",  // Japan
        [270] = "kor",  // Korea; 270 and 280 are the two Koreas
        [280] = "kor",  // Korea
        [290] = "msa",  // Malaysia
        [310] = "nld",  // Netherlands
        [350] = "ara",  // Oman
        [380] = "spa",  // Peru
        [400] = "pol",  // Poland
        [410] = "por",  // Portugal
        [420] = "rus",  // Russian Federation
        [450] = "spa",  // Spain
        [480] = "swe",  // Sweden
        [490] = "ara",  // Syria
        [500] = "tha",  // Thailand
        [520] = "tur",  // Türkiye
        [530] = "ara",  // United Arab Emirates
        [560] = "spa",  // Uruguay
        [570] = "spa",  // Venezuela
        [720] = "bul",  // Bulgaria
        [760] = "spa",  // Colombia
        [870] = "est",  // Estonia
        [1050] = "ara", // Kuwait
        [1060] = "lav", // Latvia
        [1100] = "lit", // Lithuania
        [1180] = "spa", // Mexico
        [1290] = "ara", // Qatar
        [1300] = "ron", // Romania
        [1360] = "ara", // Saudi Arabia
        [1400] = "slv", // Slovenia
        [1490] = "ukr", // Ukraine
        [1510] = "vie", // Vietnam
        [7982] = "zho", // National Taiwan Ocean University, ENC Center
    }.ToFrozenDictionary();

    /// <summary>The national language of an agency's cells.</summary>
    /// <param name="agencyCode">The producing agency (DSID <c>AGEN</c>); null when the cell has none.</param>
    /// <returns>An ISO 639-2/T code, or <see cref="Undetermined"/> when the agency doesn't settle it.</returns>
    public static string ForAgency(int? agencyCode) =>
        agencyCode is { } code ? ByAgency.GetValueOrDefault(code, Undetermined) : Undetermined;

    /// <summary>The national language of a cell, from its DSID <c>AGEN</c>.</summary>
    /// <param name="document">The cell.</param>
    /// <returns>An ISO 639-2/T code, or <see cref="Undetermined"/>.</returns>
    public static string For(EncDotNet.S57.S57Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return ForAgency(document.DataSetIdentification?.ProducingAgency);
    }
}
