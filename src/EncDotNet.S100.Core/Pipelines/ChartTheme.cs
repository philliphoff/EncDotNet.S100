namespace EncDotNet.S100.Pipelines;

/// <summary>
/// The visual portrayal theme applied to S-101 and S-57 nautical charts.
/// </summary>
/// <remarks>
/// Orthogonal to <see cref="PaletteType"/> (Day, Dusk, Night): each theme
/// provides Day, Dusk and Night palettes matched to ambient bridge lighting.
/// </remarks>
public enum ChartTheme
{
    /// <summary>
    /// Standard IHO S-101 / S-52 ECDIS electronic chart portrayal (default).
    /// </summary>
    Ecdis,

    /// <summary>
    /// Traditional IHO S-4 / INT 1 paper-chart portrayal applied as a
    /// non-invasive overlay over the active S-101 portrayal catalogue.
    /// </summary>
    PaperChart,
}
