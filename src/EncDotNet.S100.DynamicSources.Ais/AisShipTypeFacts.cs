using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// Facts an AIS ship type code, navigation status and draught give about a
/// vessel, per ITU-R M.1371-5 Table 53 (ship type) and Table 45 (navigation
/// status): its hazard category, whether it is a harbour service craft,
/// whether it tows, and whether it is deep-draught. Any host can use them to
/// tag, filter or quiet vessels.
/// </summary>
public static class AisShipTypeFacts
{
    /// <summary>
    /// The hazard or pollutant category of a ship type code: the second digit
    /// (1 to 4) of a code whose first digit is 2 (wing in ground), 4 (high
    /// speed craft), 6 (passenger), 7 (cargo), 8 (tanker) or 9 (other),
    /// per ITU-R M.1371-5 Table 53.
    /// </summary>
    /// <param name="code">The ship type code, 0–99.</param>
    /// <returns>The category, or <see cref="AisHazardCategory.None"/>.</returns>
    public static AisHazardCategory HazardCategory(int code)
    {
        if (code is < 20 or > 99)
            return AisHazardCategory.None;
        var first = code / 10;
        var second = code % 10;

        // For first digits 3 and 5 the second digit names the type itself.
        return first is 3 or 5 || second is < 1 or > 4
            ? AisHazardCategory.None
            : (AisHazardCategory)second;
    }

    /// <inheritdoc cref="HazardCategory(int)"/>
    /// <param name="type">The ship type.</param>
    public static AisHazardCategory HazardCategory(this AisShipType type) => HazardCategory((int)type);

    /// <summary>
    /// Whether a ship type code says the vessel carries dangerous goods,
    /// harmful substances or marine pollutants: any
    /// <see cref="HazardCategory(int)"/> but <see cref="AisHazardCategory.None"/>.
    /// </summary>
    /// <param name="code">The ship type code, 0–99.</param>
    public static bool IsHazardous(int code) => HazardCategory(code) != AisHazardCategory.None;

    /// <inheritdoc cref="IsHazardous(int)"/>
    /// <param name="type">The ship type.</param>
    public static bool IsHazardous(this AisShipType type) => IsHazardous((int)type);

    /// <summary>
    /// The harbour service a ship type code names, per ITU-R M.1371-5
    /// Table 53: 31 and 32 towing, 50 pilot vessel, 52 tug, 53 port tender.
    /// </summary>
    /// <param name="code">The ship type code, 0–99.</param>
    /// <returns>The service, or <see cref="AisServiceCraft.None"/>.</returns>
    public static AisServiceCraft ServiceCraft(int code) => code switch
    {
        31 or 32 => AisServiceCraft.Towing,
        50 => AisServiceCraft.Pilot,
        52 => AisServiceCraft.Tug,
        53 => AisServiceCraft.PortTender,
        _ => AisServiceCraft.None,
    };

    /// <inheritdoc cref="ServiceCraft(int)"/>
    /// <param name="type">The ship type.</param>
    public static AisServiceCraft ServiceCraft(this AisShipType type) => ServiceCraft((int)type);

    /// <summary>
    /// Whether a display class holds only harbour service craft:
    /// <see cref="AisShipTypeClass.Tug"/> (codes 31, 32, 52, 53) and
    /// <see cref="AisShipTypeClass.PilotVessel"/> (code 50).
    /// </summary>
    /// <param name="cls">The display class.</param>
    public static bool IsServiceCraft(this AisShipTypeClass cls) =>
        cls is AisShipTypeClass.Tug or AisShipTypeClass.PilotVessel;

    /// <summary>
    /// Whether a vessel is towing or pushing: its ship type is towing (31,
    /// 32, ITU-R M.1371-5 Table 53) or its navigation status is power-driven
    /// vessel towing astern (11) or pushing ahead or towing alongside (12,
    /// Table 45; both for regional use).
    /// </summary>
    /// <param name="code">The ship type code, or <see langword="null"/> when none was received.</param>
    /// <param name="status">The navigation status, or <see langword="null"/> when none was received.</param>
    public static bool IsTowing(int? code, AisNavigationStatus? status) =>
        (code is { } c && ServiceCraft(c) == AisServiceCraft.Towing)
        || status is AisNavigationStatus.PowerDrivenTowingAstern or AisNavigationStatus.PowerDrivenPushingAhead;

    /// <summary>
    /// Whether a vessel's reported draught is at least
    /// <paramref name="threshold"/>. AIS reports the maximum present static
    /// draught in a type 5 or type 24 message, in tenths of a metre (ITU-R
    /// M.1371-5 Table 48); 0 means not available.
    /// </summary>
    /// <param name="draught">The reported draught, or <see langword="null"/> when none was received.</param>
    /// <param name="threshold">The draught from which a vessel counts as deep.</param>
    /// <returns><see langword="false"/> when no draught was received or it is zero.</returns>
    public static bool IsDeepDraught(Length? draught, Length threshold) =>
        draught is { } d && d.TotalMetres > 0 && d >= threshold;
}
