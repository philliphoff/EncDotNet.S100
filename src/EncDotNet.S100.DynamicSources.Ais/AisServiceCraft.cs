namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// The harbour service an AIS ship type code names, per ITU-R M.1371-5
/// Table 53: towing (31, 32), pilot vessel (50), tug (52) and port tender
/// (53). A VTS treats these as working craft that close on other vessels by
/// design.
/// </summary>
public enum AisServiceCraft
{
    /// <summary>Not a service craft.</summary>
    None = 0,

    /// <summary>Codes 31 and 32: towing, including towing over 200 m long or 25 m wide.</summary>
    Towing,

    /// <summary>Code 50: pilot vessel.</summary>
    Pilot,

    /// <summary>Code 52: tug.</summary>
    Tug,

    /// <summary>Code 53: port tender.</summary>
    PortTender,
}
