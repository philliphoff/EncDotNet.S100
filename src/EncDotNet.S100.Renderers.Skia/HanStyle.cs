namespace EncDotNet.S100.Renderers.Skia;

/// <summary>
/// The regional forms of Han characters. Unicode gives a character one code
/// point, but fonts draw some of them differently for each region.
/// </summary>
public enum HanStyle
{
    /// <summary>Simplified Chinese forms.</summary>
    SimplifiedChinese,

    /// <summary>Traditional Chinese forms.</summary>
    TraditionalChinese,

    /// <summary>Japanese forms.</summary>
    Japanese,

    /// <summary>Korean forms.</summary>
    Korean,
}
