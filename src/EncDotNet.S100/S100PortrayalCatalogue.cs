using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Portrayals.Themes;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100;

/// <summary>
/// A portrayal catalogue (S-100 Part 9) — the symbology rules used to render an
/// <see cref="S100Dataset"/>. Use <see cref="Bundled(string)"/> for the official
/// catalogue shipped in <c>EncDotNet.S100.Specifications</c>,
/// <see cref="PaperChart(string)"/> for the IHO S-4 / INT 1 paper-chart overlay
/// over the bundled catalogue, or <see cref="FromAssetSource(IAssetSource)"/> to
/// supply your own.
/// </summary>
public sealed class S100PortrayalCatalogue
{
    private S100PortrayalCatalogue(IAssetSource? customSource) => CustomSource = customSource;

    /// <summary>
    /// The caller-supplied portrayal-catalogue asset source, or <c>null</c> when this
    /// is the bundled catalogue (resolved from the specifications package).
    /// </summary>
    internal IAssetSource? CustomSource { get; }

    /// <summary>
    /// The official portrayal catalogue bundled in
    /// <c>EncDotNet.S100.Specifications</c> for the given product specification.
    /// </summary>
    /// <param name="productSpec">Product specification name (e.g. <c>"S-101"</c>).</param>
    public static S100PortrayalCatalogue Bundled(string productSpec)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);
        return new S100PortrayalCatalogue(customSource: null);
    }

    /// <summary>
    /// The bundled portrayal catalogue for <paramref name="productSpec"/> wrapped
    /// with the non-invasive IHO S-4 / INT 1 paper-chart overlay
    /// (<see cref="PaperChartPortrayalOverlay"/>).
    /// </summary>
    /// <param name="productSpec">Product specification name (default <c>"S-101"</c>).</param>
    /// <exception cref="NotSupportedException">
    /// Thrown when <paramref name="productSpec"/> does not support the paper-chart overlay.
    /// </exception>
    public static S100PortrayalCatalogue PaperChart(string productSpec = "S-101")
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);
        if (!ChartThemeOverlay.SupportsTheme(productSpec))
            throw new NotSupportedException($"Chart theme '{ChartTheme.PaperChart}' is not supported for product specification '{productSpec}'.");
        return new S100PortrayalCatalogue(
            PaperChartPortrayalOverlay.Create(Specification.CreatePortrayalCatalogueSource(productSpec)));
    }

    /// <summary>
    /// A caller-supplied portrayal catalogue backed by <paramref name="source"/>
    /// (a folder or ZIP asset source containing the catalogue XML and its
    /// referenced rule, symbol, and palette assets).
    /// </summary>
    public static S100PortrayalCatalogue FromAssetSource(IAssetSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new S100PortrayalCatalogue(source);
    }

    /// <summary>
    /// A caller-supplied portrayal catalogue backed by <paramref name="source"/>
    /// with <paramref name="theme"/> applied as a non-invasive overlay.
    /// </summary>
    /// <param name="source">The upstream portrayal-catalogue asset source.</param>
    /// <param name="theme">The chart theme to apply.</param>
    public static S100PortrayalCatalogue FromAssetSource(IAssetSource source, ChartTheme theme)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new S100PortrayalCatalogue(ChartThemeOverlay.Apply(source, theme, ownsUpstream: false));
    }
}
