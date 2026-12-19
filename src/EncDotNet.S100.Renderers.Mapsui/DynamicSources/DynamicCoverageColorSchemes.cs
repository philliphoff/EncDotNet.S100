using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Renderers.Mapsui.DynamicSources;

/// <summary>
/// Builds S-102-consistent depth-band <see cref="CoverageColorScheme"/>
/// instances from <see cref="MarinerSettings"/> and <see cref="PaletteType"/>
/// when a caller does not pass a scheme directly from
/// <c>S102PortrayalCatalogue.ResolveColorScheme</c>.
/// </summary>
public static class DynamicCoverageColorSchemes
{
    /// <summary>
    /// Creates an S-52 / S-102-consistent four-band depth colour scheme
    /// (drying/very shallow, shallow, medium, deep) aligned with
    /// <paramref name="mariner"/> and <paramref name="palette"/>.
    /// </summary>
    /// <param name="mariner">Mariner depth thresholds (shallow, safety, and deep contours).</param>
    /// <param name="palette">Active ECDIS colour palette (Day, Dusk, or Night).</param>
    /// <returns>A depth <see cref="CoverageColorScheme"/> for the <c>"depth"</c> field.</returns>
    public static CoverageColorScheme CreateBathymetryScheme(
        MarinerSettings? mariner = null,
        PaletteType palette = PaletteType.Day)
    {
        var settings = mariner ?? MarinerSettings.Default;
        var shallow = (float)Math.Max(0.0, settings.ShallowContour.TotalMetres);
        var safety = (float)Math.Max(shallow, settings.SafetyContour.TotalMetres);
        var deep = (float)Math.Max(safety, settings.DeepContour.TotalMetres);

        // S-52 / S-102 standard colour tokens: DEPIT, DEPVS, DEPMS, DEPMD, DEPDW.
        var (drying, veryShallow, mediumShallow, mediumDeep, deepWater) = palette switch
        {
            PaletteType.Dusk => ("#33482E", "#1A3D5C", "#245478", "#2B6A8C", "#13293D"),
            PaletteType.Night => ("#1A2618", "#0C2136", "#12324A", "#164159", "#081421"),
            _ => ("#83B577", "#73B6EF", "#93CAFA", "#BCE0FD", "#E6F4FF"),
        };

        var bands = new List<ColorBand>
        {
            new() { MinValue = float.NegativeInfinity, MaxValue = 0f, Color = drying, Label = "Drying" },
        };

        if (shallow > 0f)
        {
            bands.Add(new ColorBand { MinValue = 0f, MaxValue = shallow, Color = veryShallow, Label = $"0–{shallow:0.#} m" });
        }

        if (safety > shallow)
        {
            bands.Add(new ColorBand { MinValue = shallow, MaxValue = safety, Color = mediumShallow, Label = $"{shallow:0.#}–{safety:0.#} m" });
        }

        if (deep > safety)
        {
            bands.Add(new ColorBand { MinValue = safety, MaxValue = deep, Color = mediumDeep, Label = $"{safety:0.#}–{deep:0.#} m" });
        }

        bands.Add(new ColorBand { MinValue = deep, MaxValue = float.PositiveInfinity, Color = deepWater, Label = $">{deep:0.#} m" });

        return new CoverageColorScheme
        {
            FieldName = "depth",
            Bands = bands,
        };
    }
}
