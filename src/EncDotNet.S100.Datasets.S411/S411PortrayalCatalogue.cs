using System.Xml;
using System.Xml.Xsl;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Portrayals;

namespace EncDotNet.S100.Datasets.S411;

/// <summary>
/// S-411 portrayal catalogue. Extends <see cref="VectorPortrayalCatalogue"/>
/// with an adapter XSLT for the <c>mainRule</c> entry rule and no
/// multi-palette fallback.
/// </summary>
public sealed class S411PortrayalCatalogue : VectorPortrayalCatalogue
{
    private const string DefaultTopLevelRuleId = "mainRule";

    private bool _adapterLoaded;

    /// <summary>
    /// Creates an S-411 portrayal catalogue backed by the given provider.
    /// </summary>
    /// <param name="provider">The portrayal catalogue provider that supplies rule files and assets.</param>
    /// <exception cref="ArgumentNullException"><paramref name="provider"/> is <c>null</c>.</exception>
    public S411PortrayalCatalogue(PortrayalCatalogueProvider provider) : base(provider, "S-411") { }

    /// <summary>
    /// S-411 1.2.1 PC ships no day/dusk/night colour profiles with
    /// multi-palette fallback; only load explicitly named palettes.
    /// </summary>
    protected override async Task LoadPalettesAsync(Dictionary<PaletteType, ColorPalette> palettes, CancellationToken cancellationToken)
    {
        foreach (var item in Provider.Catalogue.ColorProfiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var paletteName = item.Description.Name;
            if (string.IsNullOrEmpty(paletteName))
                paletteName = Path.GetFileNameWithoutExtension(item.FileName);

            var paletteType = paletteName switch
            {
                var n when n.Contains("Day", StringComparison.OrdinalIgnoreCase) => PaletteType.Day,
                var n when n.Contains("Dusk", StringComparison.OrdinalIgnoreCase) => PaletteType.Dusk,
                var n when n.Contains("Night", StringComparison.OrdinalIgnoreCase) => PaletteType.Night,
                _ => (PaletteType?)null,
            };

            if (paletteType is null) continue;

            try
            {
                using var stream = await Provider.FetchAssetAsync(item, "ColorProfiles", cancellationToken).ConfigureAwait(false);
                var palette = ColorProfileReader.Read(stream, paletteName);
                palettes[paletteType.Value] = palette;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { }
        }
    }

    /// <summary>
    /// For the <c>mainRule</c>, substitutes the library's bundled adapter XSLT
    /// which produces the display-list dialect expected by this codebase's
    /// <c>Part9DisplayListReader</c>. All other rules delegate to base.
    /// </summary>
    public override ValueTask<XslCompiledTransform> GetCompiledRuleAsync(string ruleName, CancellationToken cancellationToken = default)
    {
        if (!_adapterLoaded && ruleName.Equals(DefaultTopLevelRuleId, StringComparison.OrdinalIgnoreCase))
        {
            CacheCompiledRule(ruleName, LoadAdapterRule());
            _adapterLoaded = true;
        }

        return base.GetCompiledRuleAsync(ruleName, cancellationToken);
    }

    /// <summary>
    /// Compiles the embedded adapter stylesheet. The WMO concentration/SoD
    /// colour tables are held inline in the adapter (issue #416) — mirrored
    /// from the bundled upstream <c>pc/Rules/seaice_wmo_*.xsl</c> files and
    /// guarded by the S411 parity xunit test — so no runtime <c>document()</c>
    /// resolution is required.
    /// </summary>
    private static XslCompiledTransform LoadAdapterRule()
    {
        var asm = typeof(S411PortrayalCatalogue).Assembly;
        const string resourceName = "EncDotNet.S100.Datasets.S411.Adapter.main.xsl";
        using var stream = asm.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                $"Embedded resource '{resourceName}' not found in {asm.GetName().Name}.");

        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit };
        using var reader = XmlReader.Create(stream, settings);

        var transform = new XslCompiledTransform();
        transform.Load(reader);
        return transform;
    }
}
