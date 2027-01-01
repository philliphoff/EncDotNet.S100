using System.Globalization;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Scripting;

namespace EncDotNet.S100.Datasets.S102;

/// <summary>
/// S-102 portrayal catalogue that executes the bundled
/// <c>BathymetryCoverage.lua</c> rule (S-102 Edition 3.0.0, Annex B)
/// via an <see cref="ILuaEngine"/> and resolves the emitted colour
/// tokens against the bundled Day / Dusk / Night palettes
/// (<c>ColorProfiles/colorProfile.xml</c>, S-100 Part 9 §11).
/// </summary>
/// <remarks>
/// <para>
/// The bundled Lua rule emits one <c>CoverageColor:&lt;TOKEN&gt;;LookupEntry:&lt;label&gt;,&lt;min&gt;,&lt;max&gt;,&lt;interval&gt;</c>
/// instruction per depth band. The bands depend on the four S-102
/// context parameters supplied via <see cref="MarinerSettings"/>:
/// <c>FourShades</c>, <c>SafetyContour</c>, <c>ShallowContour</c>,
/// <c>DeepContour</c>. Invariants
/// (<c>ShallowContour ≤ SafetyContour ≤ DeepContour</c>) are clamped
/// rather than throwing — the viewer surface area is a settings panel
/// and bad inputs must not crash the render pipeline.
/// </para>
/// <para>
/// Cells whose depth equals <see cref="S102CoverageSource.FillValue"/>
/// resolve to the palette's <c>NODTA</c> token via
/// <see cref="CoverageColorScheme.NoDataColor"/>.
/// </para>
/// </remarks>
public class S102PortrayalCatalogue : ICoverageStyle, IPortrayalCatalogue
{
    // Last-resort fallback if the bundled colour profile cannot be
    // loaded. These are the sRGB values from the official S-102 Day
    // palette so that a renderer always has *some* spec-aligned colours
    // for the five depth tokens (and a grey for NoData). They are
    // only used when palette loading fails entirely.
    private static readonly Dictionary<string, string> FallbackDayTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DEPDW"] = "#C9EDFF",
        ["DEPMD"] = "#A7D9FB",
        ["DEPMS"] = "#82CAFF",
        ["DEPVS"] = "#61B7FF",
        ["DEPIT"] = "#58AF9C",
        ["NODTA"] = "#A3B4B7",
    };

    private const string ProductTag = "S-102";

    private readonly ILuaEngine _luaEngine;
    private readonly PortrayalCatalogueProvider _provider;
    private readonly IPortrayalAssetCache _cache;
    private string? _cachedLuaSource;

    /// <summary>
    /// Creates a catalogue backed by Lua script execution.
    /// </summary>
    /// <param name="luaEngine">The Lua engine used to run portrayal scripts.</param>
    /// <param name="provider">The portrayal catalogue provider that supplies script assets.</param>
    public S102PortrayalCatalogue(ILuaEngine luaEngine, PortrayalCatalogueProvider provider)
    {
        ArgumentNullException.ThrowIfNull(luaEngine);
        ArgumentNullException.ThrowIfNull(provider);
        _luaEngine = luaEngine;
        _provider = provider;
        _cache = provider.AssetCache;
    }

    /// <inheritdoc/>
    public SpecRef Spec => new("S-102", default);
    /// <inheritdoc/>
    /// <remarks>Always <c>3.0.0</c>, the edition of the bundled S-102 portrayal catalogue.</remarks>
    public string Edition => "3.0.0";

    /// <summary>The identity of the underlying portrayal catalogue XML, when available.</summary>
    public CatalogueRef? CatalogueRef => _provider.Catalogue.CatalogueRef;

    /// <inheritdoc/>
    public ColorPalette ActivePalette { get; private set; } = ColorPalette.Default;

    /// <summary>
    /// Controls whether NODATA cells (depth equal to
    /// <see cref="S102CoverageSource.FillValue"/>) are painted with the
    /// active palette's <c>NODTA</c> token.
    /// <para>
    /// When <c>true</c> (the default), <see cref="ResolveColorScheme"/>
    /// surfaces the resolved <c>NODTA</c> colour via
    /// <see cref="CoverageColorScheme.NoDataColor"/> so the renderer fills
    /// fill cells with an opaque grey — the correct behaviour for a
    /// standalone S-102 portrayal (S-102 Edition 3.0.0 Annex B).
    /// </para>
    /// <para>
    /// When <c>false</c>, <see cref="CoverageColorScheme.NoDataColor"/> is
    /// left <c>null</c> so the renderer leaves NODATA cells transparent.
    /// This is the correct behaviour when S-102 is overlaid on another
    /// layer (e.g. an S-101 ENC in the layered viewer): the un-surveyed
    /// remainder of the rectangular coverage extent must not obscure the
    /// underlying chart.
    /// </para>
    /// </summary>
    public bool RenderNoDataFill { get; init; } = true;

    /// <inheritdoc/>
    /// <remarks>
    /// The first call also loads the bundled <c>BathymetryCoverage.lua</c>
    /// rule, which <see cref="ResolveColorScheme"/> requires. When the
    /// requested palette is not available, the active palette is left
    /// unchanged.
    /// </remarks>
    public async ValueTask SwitchPaletteAsync(PaletteType type, CancellationToken cancellationToken = default)
    {
        await EnsurePalettesLoadedAsync(cancellationToken).ConfigureAwait(false);

        if (_cache.Palettes.TryGetValue(type, out var palette))
        {
            ActivePalette = palette;
            Portrayals.Diagnostics.PortrayalCacheMetrics.RecordHit(
                ProductTag, Portrayals.Diagnostics.PortrayalAssetKinds.Palette);
        }
        else
        {
            // No palette available for the requested mood — keep
            // whichever palette is currently active (Day, if loaded)
            // rather than wiping back to the empty Default.
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Runs the bundled Lua rule with the S-102 context parameters taken from
    /// <paramref name="settings"/> and converts the emitted depth bands into a
    /// colour scheme using the active palette. Never returns <c>null</c>.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <see cref="SwitchPaletteAsync"/> has not been called yet, so the Lua rule is not loaded.
    /// </exception>
    public CoverageColorScheme ResolveColorScheme(MarinerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        // Pre-warm contract: the dataset processor is responsible for
        // calling SwitchPaletteAsync (which awaits EnsurePalettesLoadedAsync
        // and the bundled Lua source) before invoking ResolveColorScheme.
        // This method now reads only from the in-memory cache.

        var (fourShades, safetyContour, shallowContour, deepContour) = ClampParameters(settings);

        using var lua = _luaEngine.CreateContext();

        var instructions = new List<string>();

        // The four S-102 PC context parameters
        // (S-102 Edition 3.0.0 §portrayal_catalogue.xml §context).
        var contextParams = new Dictionary<string, object?>
        {
            ["FourShades"] = fourShades,
            ["SafetyContour"] = safetyContour,
            ["ShallowContour"] = shallowContour,
            ["DeepContour"] = deepContour,
            ["SafetyDepth"] = settings.SafetyDepth.TotalMetres,
        };
        lua.SetGlobal("contextParameters", contextParams);

        // Stub featurePortrayal.AddInstructions that captures every
        // emitted drawing instruction; the script invokes it via
        // `featurePortrayal:AddInstructions(str)` (Lua method-call
        // sugar — translates to AddInstructions(obj, str)).
        lua.SetGlobal("_addInstructions",
            (Action<string>)(instr => instructions.Add(instr)));

        lua.Execute("""
            featurePortrayal = {}
            function featurePortrayal:AddInstructions(instr)
                _addInstructions(instr)
            end
            feature = { Code = 'BathymetryCoverage' }
            """);

        string luaSource = _cachedLuaSource
            ?? throw new InvalidOperationException(
                "S-102 portrayal catalogue Lua source has not been pre-warmed; " +
                "call SwitchPaletteAsync before ResolveColorScheme.");
        lua.Execute(luaSource);

        // Invoke BathymetryCoverage(feature, featurePortrayal, contextParameters)
        // with the three globals we set up above.
        lua.Execute("BathymetryCoverage(feature, featurePortrayal, contextParameters)");

        return ParseDrawingInstructions(instructions);
    }

    /// <inheritdoc/>
    /// <remarks>Always empty: the S-102 catalogue defines depth-band fills only.</remarks>
    public IReadOnlyList<ContourStyle> Contours => [];

    /// <summary>
    /// The S-102 safety contour: the depth isoline at the mariner's safety
    /// contour, traced from the grid (S-164 UserSelectedSafetyContour; S-98
    /// Part A §A-6.9.1 NOTE allows OEM safety contour functions). It is drawn
    /// as S-101 draws its safety contour (DEPARE03: solid, 0.64 mm,
    /// <c>DEPSC</c>), unlabelled, in the active palette.
    /// </summary>
    /// <remarks>
    /// The value is the safety contour the depth bands use, so the line runs
    /// along the boundary between the safe and unsafe shades. It is not
    /// adjusted for water level.
    /// </remarks>
    /// <param name="settings">The mariner settings.</param>
    /// <returns>The contour style, in metres.</returns>
    public ContourStyle SafetyContourStyle(MarinerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new ContourStyle
        {
            Value = ClampParameters(settings).Safety,
            Unit = "m",
            LineWidth = SafetyContourLineWidth,
            Color = ActivePalette.Resolve(SafetyContourColorToken),
        };
    }

    /// <summary>
    /// The border drawn along the limit of the S-102 data, where the
    /// grid's values give way to no-data and the S-101 depth areas and
    /// contours take over (S-98 Part A §A-6.9.1): a dashed 0.32 mm line in
    /// <c>CHGRD</c>, as S-101 draws an area boundary of lower importance.
    /// <see cref="ContourStyle.Value"/> is unused.
    /// </summary>
    public ContourStyle CoverageLimitStyle => new()
    {
        Value = 0.5,
        Unit = "1",
        LineWidth = CoverageLimitLineWidth,
        Color = ActivePalette.Resolve(CoverageLimitColorToken),
        DashPattern = [4, 3],
    };

    /// <summary>
    /// The legend of the depth shades: one swatch per band of
    /// <paramref name="scheme"/>, shallowest first, labelled with the band's
    /// name from <c>BathymetryCoverage.lua</c> and its depth range in metres,
    /// e.g. <c>"Shallow Water, 0–10 m"</c>. The ranges come from the Mariner
    /// settings contours the rule was run with.
    /// </summary>
    /// <param name="scheme">The colour scheme from <see cref="ResolveColorScheme"/>, in the palette it was drawn in.</param>
    public static IReadOnlyList<LegendEntry> BuildDepthLegend(CoverageColorScheme scheme)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        var labelled = new CoverageColorScheme
        {
            FieldName = scheme.FieldName,
            Bands = [.. scheme.Bands.Select(b => new ColorBand
            {
                MinValue = b.MinValue,
                MaxValue = b.MaxValue,
                Color = b.Color,
                LabelText = string.IsNullOrWhiteSpace(b.Label) ? null : LocalizableText.Join(", ", [b.Label, DepthRange(b.MinValue, b.MaxValue)]),
            })],
        };
        return LegendEntry.FromScheme(labelled);
    }

    /// <summary>
    /// The caption naming the Mariner setting the depth shades follow, e.g.
    /// <c>"Safety contour 10 m"</c>.
    /// </summary>
    /// <param name="settings">The mariner settings.</param>
    public static LocalizableText SafetyContourCaption(MarinerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return S102Text.Of("SafetyContourCaption", FormatMetres(ClampParameters(settings).Safety));
    }

    private static object DepthRange(float min, float max) =>
        (float.IsNegativeInfinity(min), float.IsPositiveInfinity(max)) switch
        {
            (true, true) => S102Text.Of("AllDepths"),
            (true, false) => $"< {FormatMetres(max)} m",
            (false, true) => $"\u2265 {FormatMetres(min)} m",
            _ => $"{FormatMetres(min)}\u2013{FormatMetres(max)} m",
        };

    private static string FormatMetres(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>The S-101 safety contour colour token (DEPARE03).</summary>
    public const string SafetyContourColorToken = "DEPSC";

    /// <summary>The coverage-limit border's colour token.</summary>
    public const string CoverageLimitColorToken = "CHGRD";

    // S-100 line widths are in units of 0.32 mm, one device-independent pixel.
    private const float SafetyContourLineWidth = 0.64f / 0.32f;
    private const float CoverageLimitLineWidth = 0.32f / 0.32f;

    // ── Palettes ───────────────────────────────────────────────────────

    /// <summary>
    /// Loads the bundled Day / Dusk / Night palettes from the S-102
    /// colour profile manifest (S-102 §Annex B; S-100 Part 9 §11). Mirrors
    /// the pattern used by <c>VectorPortrayalCatalogue.EnsurePalettesLoadedAsync</c>:
    /// scans <c>PortrayalCatalogue.ColorProfiles</c>, fetches each via
    /// <see cref="PortrayalCatalogueProvider.FetchAssetAsync(CatalogItem, string, System.Threading.CancellationToken)"/>
    /// from the conventional <c>ColorProfiles/</c> subdirectory, and
    /// stores parsed palettes on the shared
    /// <see cref="IPortrayalAssetCache"/>. The S-102 colour profile
    /// uses the multi-palette form
    /// (<c>&lt;palette name="Day|Dusk|Night"&gt;</c>) so a single
    /// manifest entry yields all three palettes.
    /// </summary>
    private async ValueTask EnsurePalettesLoadedAsync(CancellationToken cancellationToken)
    {
        // Pre-warm the bundled BathymetryCoverage.lua source alongside
        // the palettes so the synchronous ResolveColorScheme path can
        // execute without async I/O. NOTE: pairing palette + Lua warm
        // here keeps the catalogue's "ready for sync coverage colour
        // resolution" contract a single async call (SwitchPaletteAsync).
        if (_cachedLuaSource is null)
        {
            var ruleFile = _provider.Catalogue.RuleFiles
                .FirstOrDefault(r => r.FileName.Contains("BathymetryCoverage", StringComparison.OrdinalIgnoreCase));
            if (ruleFile is not null)
            {
                try
                {
                    using var stream = await _provider.FetchAssetAsync(ruleFile, cancellationToken).ConfigureAwait(false);
                    using var reader = new StreamReader(stream);
                    _cachedLuaSource = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Leave _cachedLuaSource null — ResolveColorScheme will throw
                    // a clear InvalidOperationException when invoked.
                }
            }
        }

        await PaletteLoadCoordinator.EnsureLoadedAsync(
            _cache, LoadPalettesIntoCacheAsync, ApplyDayPalette, cancellationToken).ConfigureAwait(false);
    }

    private void ApplyDayPalette()
    {
        if (ActivePalette.Colors.Count == 0 &&
            _cache.Palettes.TryGetValue(PaletteType.Day, out var dayPalette))
        {
            ActivePalette = dayPalette;
        }
    }

    private async ValueTask LoadPalettesIntoCacheAsync(CancellationToken cancellationToken)
    {
        foreach (var item in _provider.Catalogue.ColorProfiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var manifestName = item.Description.Name;
            if (string.IsNullOrEmpty(manifestName))
            {
                manifestName = Path.GetFileNameWithoutExtension(item.FileName);
            }

            var paletteType = manifestName switch
            {
                var n when n.Contains("Day", StringComparison.OrdinalIgnoreCase) => PaletteType.Day,
                var n when n.Contains("Dusk", StringComparison.OrdinalIgnoreCase) => PaletteType.Dusk,
                var n when n.Contains("Night", StringComparison.OrdinalIgnoreCase) => PaletteType.Night,
                _ => (PaletteType?)null,
            };

            if (paletteType is not null)
            {
                try
                {
                    using var stream = await _provider.FetchAssetAsync(item, "ColorProfiles", cancellationToken).ConfigureAwait(false);
                    var palette = ColorProfileReader.Read(stream, manifestName);
                    _cache.Palettes[paletteType.Value] = palette;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Skip gracefully — fall through to fallback colours
                    // at instruction-parse time.
                }
            }
            else
            {
                // Single manifest entry that contains multiple named
                // palettes (the S-102 layout). Try Day / Dusk / Night.
                foreach (var (type, name) in new[] { (PaletteType.Day, "Day"), (PaletteType.Dusk, "Dusk"), (PaletteType.Night, "Night") })
                {
                    if (_cache.Palettes.ContainsKey(type)) continue;
                    try
                    {
                        using var stream = await _provider.FetchAssetAsync(item, "ColorProfiles", cancellationToken).ConfigureAwait(false);
                        var palette = ColorProfileReader.Read(stream, name);
                        if (palette.Colors.Count > 0)
                        {
                            _cache.Palettes[type] = palette;
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // Skip gracefully.
                    }
                }
            }
        }
    }

    // ── Context parameters ─────────────────────────────────────────────

    /// <summary>
    /// Pulls the four S-102 context parameters from
    /// <see cref="MarinerSettings"/> and clamps them so the resulting
    /// band layout is monotonic (Shallow ≤ Safety ≤ Deep). Bad input
    /// is logged via <see cref="System.Diagnostics.Debug.WriteLine(string)"/>
    /// — we never throw because these values originate in viewer
    /// sliders where transient out-of-order states are normal.
    /// </summary>
    private static (bool FourShades, double Safety, double Shallow, double Deep) ClampParameters(MarinerSettings settings)
    {
        double safety = settings.SafetyContour.TotalMetres;
        double shallow = settings.ShallowContour.TotalMetres;
        double deep = settings.DeepContour.TotalMetres;

        bool clamped = false;
        if (shallow > safety)
        {
            shallow = safety;
            clamped = true;
        }
        if (deep < safety)
        {
            deep = safety;
            clamped = true;
        }

        if (clamped)
        {
            System.Diagnostics.Debug.WriteLine(
                $"[S-102 portrayal] Invariant Shallow ≤ Safety ≤ Deep violated " +
                $"(Shallow={settings.ShallowContour.TotalMetres}, Safety={settings.SafetyContour.TotalMetres}, " +
                $"Deep={settings.DeepContour.TotalMetres}); clamped to ({shallow}, {safety}, {deep}).");
        }

        return (settings.FourShades, safety, shallow, deep);
    }

    // ── Lua source ─────────────────────────────────────────────────────
    // Pre-warmed via EnsurePalettesLoadedAsync; ResolveColorScheme
    // reads _cachedLuaSource directly. The historical synchronous
    // GetLuaSource() helper has been removed.

    // ── Drawing-instruction parser ─────────────────────────────────────

    /// <summary>
    /// Parses the drawing instruction strings emitted by
    /// <c>BathymetryCoverage.lua</c> into a
    /// <see cref="CoverageColorScheme"/>.
    /// </summary>
    /// <remarks>
    /// Each emitted instruction is a semicolon-separated directive list, e.g.:
    /// <code>
    ///   CoverageColor:DEPVS,0;LookupEntry:Shallow Water,0,30,geLtInterval;CoverageFill:depth
    ///   CoverageColor:DEPIT,0;LookupEntry:Intertidal,,0,ltSemiInterval
    /// </code>
    /// <para>
    /// Empty <c>min</c> means the band extends to negative infinity
    /// (<c>ltSemiInterval</c> — drying / intertidal). Empty <c>max</c>
    /// means the band extends to positive infinity
    /// (<c>geSemiInterval</c> — deep water). The <c>≥ min … &lt; max</c>
    /// inequality used here matches the rule's <c>geLtInterval</c>
    /// semantics: a depth value exactly equal to <c>SafetyContour</c>
    /// falls in the band whose lower bound is <c>SafetyContour</c>.
    /// </para>
    /// <para>
    /// The active palette's <c>NODTA</c> token (if any) is surfaced via
    /// <see cref="CoverageColorScheme.NoDataColor"/> so the renderer
    /// can paint S-102 fill cells (<see cref="S102CoverageSource.FillValue"/>)
    /// rather than leaving them transparent.
    /// </para>
    /// </remarks>
    private CoverageColorScheme ParseDrawingInstructions(List<string> instructions)
    {
        var bands = new List<ColorBand>();
        string? fieldName = "depth";

        foreach (var instruction in instructions)
        {
            string? currentToken = null;
            string? label = null;
            float minValue = float.NegativeInfinity;
            float maxValue = float.PositiveInfinity;

            var directives = instruction.Split(';');
            foreach (var directive in directives)
            {
                var colonIdx = directive.IndexOf(':');
                if (colonIdx < 0) continue;

                var key = directive[..colonIdx];
                var value = directive[(colonIdx + 1)..];

                switch (key)
                {
                    case "CoverageColor":
                        {
                            // CoverageColor:TOKEN,transparency
                            var parts = value.Split(',');
                            currentToken = parts[0];
                            break;
                        }
                    case "LookupEntry":
                        {
                            // LookupEntry:label,min,max,intervalType
                            // min/max may be empty for semi-intervals.
                            var parts = value.Split(',');
                            label = parts.Length > 0 ? parts[0] : null;

                            if (parts.Length > 1 && !string.IsNullOrEmpty(parts[1]))
                                minValue = float.Parse(parts[1], CultureInfo.InvariantCulture);

                            if (parts.Length > 2 && !string.IsNullOrEmpty(parts[2]))
                                maxValue = float.Parse(parts[2], CultureInfo.InvariantCulture);

                            break;
                        }
                    case "CoverageFill":
                        {
                            fieldName = value;
                            break;
                        }
                }
            }

            if (currentToken is not null)
            {
                bands.Add(new ColorBand
                {
                    MinValue = minValue,
                    MaxValue = maxValue,
                    Color = ResolveColorToken(currentToken),
                    Label = label,
                });
            }
        }

        // Resolve NODTA via the active palette (Day-palette grey by
        // default in the bundled colour profile). If the palette has
        // not loaded for any reason, fall back to the S-102 Day NODTA.
        // When NODATA fill is disabled (layered/overlay rendering) leave
        // the no-data colour null so the renderer keeps fill cells
        // transparent and the underlying layer shows through.
        var noDataColor = RenderNoDataFill ? ResolveColorToken("NODTA") : null;

        return new CoverageColorScheme
        {
            FieldName = fieldName ?? "depth",
            Bands = bands,
            NoDataColor = noDataColor,
        };
    }

    private string ResolveColorToken(string token)
    {
        if (ActivePalette.TryResolve(token, out var hex))
            return hex;

        return FallbackDayTokens.TryGetValue(token, out var fallback) ? fallback : "#000000";
    }
}
