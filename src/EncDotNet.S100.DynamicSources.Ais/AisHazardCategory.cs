namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// The hazard or pollutant category an AIS ship type code gives in its second
/// digit, per ITU-R M.1371-5 Table 53 (codes 21–24, 41–44, 61–64, 71–74,
/// 81–84 and 91–94): the vessel carries dangerous goods (DG), harmful
/// substances (HS) or marine pollutants (MP) of that IMO category.
/// </summary>
/// <remarks>
/// Older editions of ITU-R M.1371 name the categories A, B, C and D; they are
/// the same second digits 1 to 4.
/// </remarks>
public enum AisHazardCategory
{
    /// <summary>The code gives no hazard category: second digit 0 or 5–9, or a type whose second digit means something else (30–59).</summary>
    None = 0,

    /// <summary>Second digit 1: hazard or pollutant category X (formerly A).</summary>
    X = 1,

    /// <summary>Second digit 2: hazard or pollutant category Y (formerly B).</summary>
    Y = 2,

    /// <summary>Second digit 3: hazard or pollutant category Z (formerly C).</summary>
    Z = 3,

    /// <summary>Second digit 4: hazard or pollutant category OS (formerly D).</summary>
    OS = 4,
}
