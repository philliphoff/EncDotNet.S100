using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;
using EncDotNet.S100.Portrayals;

namespace EncDotNet.S100.Datasets.S111;

/// <summary>
/// Portrayal catalogue for S-111 Surface Currents (Ed 2.0.0).
/// Loads the official IHO colour profile (Day/Dusk/Night) and the
/// surface-current speed-band table from the bundled portrayal
/// catalogue assets.
/// </summary>
/// <remarks>
/// <para>
/// Palettes are cached on the shared <see cref="IPortrayalAssetCache"/>
/// (PR-3 / PR-4 of the asset-caching audit). The parsed speed-band
/// table is cached on the catalogue instance itself rather than on the
/// shared cache: the table is the only consumer, the parser runs once
/// per catalogue lifetime, and a per-instance field avoids growing
/// <see cref="IPortrayalAssetCache"/>'s public surface for a
/// single-spec asset.
/// </para>
/// <para>
/// The speed-band table, symbol references and the three scale
/// constants are parsed from <c>Rules/select_arrow.xsl</c> via
/// <see cref="S111SpeedBandReader"/>; no spec-derived constants are
/// hard-coded in this catalogue.
/// </para>
/// </remarks>
public class S111PortrayalCatalogue : ICoverageStyle, IPortrayalCatalogue
{
    private readonly PortrayalCatalogueProvider _provider;
    private readonly IPortrayalAssetCache _cache;

    /// <summary>
    /// Per-instance cache of the parsed speed-band table. Sticky once
    /// <see cref="_bandsLoaded"/> flips to <c>true</c>. See the
    /// type-level remarks for the per-instance vs. shared-cache
    /// decision.
    /// </summary>
    private IReadOnlyList<S111SpeedBandReader.SpeedBand>? _bands;
    private bool _bandsLoaded;

    private const string SpeedFieldName = "surfaceCurrentSpeed";
    private const string DirectionFieldName = "surfaceCurrentDirection";
    private const string ProductTag = "S-111";

    /// <summary>
    /// Creates a catalogue backed by a real portrayal catalogue provider.
    /// Colours come from the bundled colour profile; speed bands from
    /// the bundled XSLT rules.
    /// </summary>
    public S111PortrayalCatalogue(PortrayalCatalogueProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _provider = provider;
        _cache = provider.AssetCache;
    }

    /// <inheritdoc/>
    public SpecRef Spec => new("S-111", default);
    /// <inheritdoc/>
    /// <remarks>Falls back to <c>2.0.0</c> when the catalogue does not declare a version.</remarks>
    public string Edition => _provider.Catalogue.Version ?? "2.0.0";

    /// <summary>The identity of the underlying portrayal catalogue XML, when available.</summary>
    public CatalogueRef? CatalogueRef => _provider.Catalogue.CatalogueRef;

    /// <inheritdoc/>
    public ColorPalette ActivePalette { get; private set; } = ColorPalette.Default;

    /// <inheritdoc/>
    /// <remarks>
    /// The first call also loads the speed-band table that
    /// <see cref="ResolveSymbolScheme"/> requires. When the requested palette
    /// is not available, falls back to the Day palette, then to any loaded
    /// palette, then to <see cref="ColorPalette.Default"/>.
    /// </remarks>
    public async ValueTask SwitchPaletteAsync(PaletteType type, CancellationToken cancellationToken = default)
    {
        await EnsurePalettesLoadedAsync(cancellationToken).ConfigureAwait(false);
        await EnsureSpeedBandsLoadedAsync(cancellationToken).ConfigureAwait(false);

        if (_cache.Palettes.TryGetValue(type, out var palette))
        {
            Portrayals.Diagnostics.PortrayalCacheMetrics.RecordHit(ProductTag, Portrayals.Diagnostics.PortrayalAssetKinds.Palette);
            ActivePalette = palette;
            return;
        }

        // Graceful fallback rather than throwing (issue #321): prefer Day, then
        // any loaded palette, then the built-in default.
        ActivePalette = _cache.Palettes.TryGetValue(PaletteType.Day, out var dayPalette)
            ? dayPalette
            : _cache.Palettes.Values.FirstOrDefault() ?? ColorPalette.Default;
    }

    /// <summary>
    /// Returns <c>null</c>: the bundled S-111 Edition 2.0.0 portrayal
    /// catalogue defines arrow symbology only — see
    /// <c>content/S111/2.0.0/pc/Rules/select_arrow.xsl</c>, which emits a
    /// <c>&lt;coverageInstruction&gt;</c> with per-band <c>&lt;symbol&gt;</c>
    /// elements and no <c>&lt;color&gt;</c> child. Overlaying a synthetic
    /// speed-band colour fill on top of S-101 ENC obscures the base
    /// chart, so this catalogue intentionally does not produce one.
    /// Renderers consult <see cref="ResolveSymbolScheme"/> instead.
    /// </summary>
    public CoverageColorScheme? ResolveColorScheme(MarinerSettings settings)
    {
        // Pre-warm contract: SwitchPaletteAsync warms palettes and the
        // speed-band table so this sync method runs on cached state.
        return null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Returns the arrow symbol bands from the bundled portrayal catalogue:
    /// symbols are selected by <c>surfaceCurrentSpeed</c> and rotated by
    /// <c>surfaceCurrentDirection</c>. Never returns <c>null</c>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// <see cref="SwitchPaletteAsync"/> has not been called yet, so the speed bands are not loaded.
    /// </exception>
    public CoverageSymbolScheme ResolveSymbolScheme(MarinerSettings settings)
    {
        var bands = _bands ?? throw new InvalidOperationException(
            "S-111 speed bands have not been pre-warmed; call SwitchPaletteAsync before ResolveSymbolScheme.");

        var symbolBands = new List<SymbolBand>(bands.Count);
        foreach (var band in bands)
        {
            symbolBands.Add(new SymbolBand
            {
                MinValue = band.Min,
                MaxValue = band.Max,
                SymbolRef = band.SymbolRef,
                ScaleByValue = band.ScaleByValue,
                ScaleFactor = band.ScaleFactor,
                Label = band.Label,
            });
        }

        return new CoverageSymbolScheme
        {
            ValueFieldName = SpeedFieldName,
            RotationFieldName = DirectionFieldName,
            Bands = symbolBands,
            NominalSymbolLengthMillimetres = NominalArrowLengthMillimetres,
            MaxSymbolToSpacingRatio = SymbolThinning.DefaultMaxSymbolToSpacingRatio,
        };
    }

    /// <summary>
    /// The length of a SCAROW arrow at scale 1: 10 mm. S-111 Ed 2.0.0 Figure 9-1
    /// (and Annex H Rule 1) puts the arrow's tip at y = -5 mm and its tail at
    /// y = +5 mm; the bundled SCAROW01–09 SVGs use the same path, and the
    /// catalogue's scale factors (0.40 / 0.20 × speed / 2.60) are
    /// <c>Href · min(max(Slow, S), Shigh) / Sref</c> (Eqn 9.1) divided by this
    /// <c>Href</c>. Thinning spaces arrows by this length times their scale.
    /// </summary>
    public const double NominalArrowLengthMillimetres = 10.0;

    /// <summary>
    /// The caption of the S-111 legend: the unit of the speed bands and how
    /// the arrows encode speed.
    /// </summary>
    public static LocalizableText LegendCaption { get; } = S111Text.Of("LegendCaption");

    /// <inheritdoc/>
    /// <remarks>Always empty: S-111 is portrayed with arrow symbols only.</remarks>
    public IReadOnlyList<ContourStyle> Contours => [];

    // ── Palettes ───────────────────────────────────────────────────────

    /// <summary>
    /// Eager-loads the Day/Dusk/Night palettes from the S-111 colour-profile
    /// asset into the shared <see cref="IPortrayalAssetCache.Palettes"/> on
    /// first access. Subsequent calls are a no-op thanks to the sticky
    /// <see cref="IPortrayalAssetCache.PalettesLoaded"/> flag.
    /// </summary>
    private ValueTask EnsurePalettesLoadedAsync(CancellationToken cancellationToken) =>
        PaletteLoadCoordinator.EnsureLoadedAsync(
            _cache, LoadPalettesIntoCacheAsync, ApplyDayPalette, cancellationToken);

    private void ApplyDayPalette()
    {
        if (ActivePalette.Colors.Count == 0
            && _cache.Palettes.TryGetValue(PaletteType.Day, out var dayPalette))
        {
            ActivePalette = dayPalette;
        }
    }

    private async ValueTask LoadPalettesIntoCacheAsync(CancellationToken cancellationToken)
    {
        var colorProfileItem = _provider.Catalogue.ColorProfiles.FirstOrDefault()
            ?? throw new InvalidOperationException("S-111 portrayal catalogue does not contain a color profile.");

        foreach (var (type, name) in new[]
        {
            (PaletteType.Day, "Day"),
            (PaletteType.Dusk, "Dusk"),
            (PaletteType.Night, "Night"),
        })
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = await _provider.FetchAssetAsync(colorProfileItem, "ColorProfiles", cancellationToken).ConfigureAwait(false);
            var palette = ColorProfileReader.Read(stream, name);
            if (palette.Colors.Count > 0)
            {
                _cache.Palettes[type] = palette;
            }
        }
    }

    // ── Speed bands ────────────────────────────────────────────────────

    /// <summary>
    /// Lazily parses the speed-band table from
    /// <c>Rules/select_arrow.xsl</c> on first access; sticky on
    /// <see cref="_bandsLoaded"/>.
    /// </summary>
    private async ValueTask<IReadOnlyList<S111SpeedBandReader.SpeedBand>> EnsureSpeedBandsLoadedAsync(CancellationToken cancellationToken)
    {
        if (_bandsLoaded && _bands is not null)
        {
            return _bands;
        }

        var ruleFile = _provider.Catalogue.RuleFiles
            .FirstOrDefault(r => r.FileName.Contains("select_arrow", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(
                "S-111 portrayal catalogue does not contain a select_arrow rule file.");

        using var stream = await _provider.FetchAssetAsync(ruleFile, cancellationToken).ConfigureAwait(false);
        _bands = S111SpeedBandReader.Read(stream);
        _bandsLoaded = true;
        return _bands;
    }

}
