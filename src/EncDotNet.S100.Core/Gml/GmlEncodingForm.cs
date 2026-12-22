namespace EncDotNet.S100.Features;

/// <summary>
/// Which GML encoding rules a dataset was written to, so that validation
/// doesn't hold older or non-IHO data to rules it was never meant to follow.
/// </summary>
public enum GmlEncodingForm
{
    /// <summary>
    /// The current S-100 GML profile (<c>http://www.iho.int/s100gml/5.0</c>,
    /// S-100 Edition 5.0.0 and later, Part 10b). A dataset that uses no S-100
    /// GML namespace at all is held to this form too.
    /// </summary>
    S100,

    /// <summary>
    /// The first S-100 GML profile (<c>http://www.iho.int/s100gml/1.0</c> or
    /// <c>http://www.iho.int/S100/profile/s100gml/1.0</c>, S-100 Editions
    /// 2.0.0 to 4.0.0, Part 10b), used by S-124 Edition 1.0.0, S-421 Edition
    /// 1.0.0 and other data of that age.
    /// </summary>
    S100Edition4,

    /// <summary>
    /// A GML application schema that isn't built on the S-100 GML profile,
    /// such as the JCOMM <c>ice:IceDataSet</c> form of S-411.
    /// </summary>
    NonS100,
}
