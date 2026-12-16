using System.Diagnostics;
using System.Xml;
using System.Xml.Xsl;
using EncDotNet.S100.Core;
using EncDotNet.S100.Diagnostics;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Lua;

namespace EncDotNet.S100.Portrayals;

/// <summary>
/// The portrayal catalogue of every vector product (S-100 Part 9 §9-13): one
/// class for XSLT catalogues (Part 9) and Lua catalogues (Part 9a), whichever
/// encoding the dataset uses. It supplies the rules, palettes, symbols, line
/// styles and area fills from a <see cref="PortrayalCatalogueProvider"/>, and
/// <see cref="SelectEngine"/> picks the engine and entry rule the catalogue's
/// rule files call for.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Rules"/> is built from each rule file's <c>fileFormat</c>
/// (Part 9 §9-13.3.31), compared case-insensitively: the bundled catalogues
/// write <c>XSLT</c> and <c>LUA</c> where the standard lists <c>xslt</c> and
/// <c>lua</c>. A rule file whose format names no rule language falls back to
/// its extension (<c>.xsl</c>, <c>.xslt</c>, <c>.lua</c>).
/// </para>
/// <para>
/// Decoded assets are stored on the provider's
/// <see cref="PortrayalCatalogueProvider.AssetCache"/>, so two catalogues over
/// the same provider, or over providers that share a
/// <see cref="PortrayalCatalogueManager"/>-owned cache, pay each XSLT compile,
/// SVG read, line style, area fill, palette and Lua source decode once.
/// </para>
/// <para>
/// A product whose upstream catalogue needs adapting derives from this class
/// and overrides <see cref="GetCompiledRuleAsync"/> (to substitute an adapter
/// rule, as S-411 and S-128 do), <see cref="CreateXmlResolver"/> (to patch or
/// locate an <c>xsl:include</c>, as S-129 and S-412 do) or
/// <see cref="LoadPalettesAsync"/>.
/// </para>
/// </remarks>
public class VectorPortrayalCatalogue : IVectorPortrayalCatalogue
{
    private readonly PortrayalCatalogueProvider _provider;
    private readonly IPortrayalAssetCache _cache;

    private IReadOnlyList<PortrayalRule>? _rules;
    private IReadOnlyList<LuaContextParameter>? _contextParameters;

    /// <summary>
    /// Initializes a catalogue for <paramref name="product"/> backed by
    /// <paramref name="provider"/>.
    /// </summary>
    /// <param name="provider">Supplies the catalogue's rule files and assets.</param>
    /// <param name="product">The product specification the catalogue portrays, e.g. <c>"S-122"</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="provider"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="product"/> is empty.</exception>
    public VectorPortrayalCatalogue(PortrayalCatalogueProvider provider, string product)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(product);
        _provider = provider;
        _cache = provider.AssetCache;
        Spec = new SpecRef(product, default);
        DisplayModeMembership.Bind(DisplayModes, ViewingGroups, _provider.Catalogue);
    }

    /// <summary>Gets the underlying portrayal catalogue provider.</summary>
    protected PortrayalCatalogueProvider Provider => _provider;

    /// <summary>The product specification this catalogue portrays (edition unspecified).</summary>
    public SpecRef Spec { get; }

    /// <summary>Gets the edition of the portrayal catalogue.</summary>
    public string Edition => _provider.Catalogue.Version;

    /// <summary>
    /// The identity (name + version) of the underlying portrayal catalogue
    /// XML, when populated. Used to surface mismatches between the dataset's
    /// declared edition and the catalogue version actually resolved for it.
    /// </summary>
    public CatalogueRef? CatalogueRef => _provider.Catalogue.CatalogueRef;

    /// <summary>Gets the currently active color palette.</summary>
    public ColorPalette ActivePalette { get; private set; } = ColorPalette.Default;

    /// <inheritdoc/>
    /// <remarks>
    /// When the requested palette isn't in the catalogue (many upstream
    /// catalogues ship a Day profile only) or failed to load, this falls back
    /// to the Day palette, then to any palette that loaded, then to
    /// <see cref="ColorPalette.Default"/>, rather than throwing, so a
    /// colour-profile problem still yields a usable render (issue #321).
    /// </remarks>
    public async ValueTask SwitchPaletteAsync(PaletteType type, CancellationToken cancellationToken = default)
    {
        await EnsurePalettesLoadedAsync(cancellationToken).ConfigureAwait(false);

        if (_cache.Palettes.TryGetValue(type, out var palette))
        {
            Diagnostics.PortrayalCacheMetrics.RecordHit(Spec.Name, Diagnostics.PortrayalAssetKinds.Palette);
            ActivePalette = palette;
            return;
        }

        ActivePalette = _cache.Palettes.TryGetValue(PaletteType.Day, out var dayPalette)
            ? dayPalette
            : _cache.Palettes.Values.FirstOrDefault() ?? ColorPalette.Default;
    }

    /// <summary>Gets the controller for viewing group visibility.</summary>
    public ViewingGroupController ViewingGroups { get; } = new();

    /// <summary>Tracks the active S-100 Part 9 §11.7 display mode.</summary>
    public DisplayModeController DisplayModes { get; } = new();

    /// <summary>Controls which S-100 Part 9 §11.6 display planes are visible.</summary>
    public DisplayPlaneController DisplayPlanes { get; } = new();

    // ── Palettes ───────────────────────────────────────────────────────

    private ValueTask EnsurePalettesLoadedAsync(CancellationToken cancellationToken) =>
        PaletteLoadCoordinator.EnsureLoadedAsync(
            _cache,
            ct => new ValueTask(LoadPalettesAsync(((PortrayalAssetCache)_cache).PalettesDictionary, ct)),
            ApplyDayPalette,
            cancellationToken);

    private void ApplyDayPalette()
    {
        if (_cache.Palettes.TryGetValue(PaletteType.Day, out var dayPalette))
        {
            ActivePalette = dayPalette;
        }
    }

    /// <summary>
    /// Loads colour palettes from the catalogue's colour profiles (S-100
    /// Part 9 §9-13.3). A profile whose name says Day, Dusk or Night is read
    /// as that palette; any other profile is searched for all three. Override
    /// to change the strategy (S-411 skips the multi-palette fallback).
    /// </summary>
    /// <param name="palettes">The cache's palette slot, to fill.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    protected virtual async Task LoadPalettesAsync(Dictionary<PaletteType, ColorPalette> palettes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(palettes);
        foreach (var item in _provider.Catalogue.ColorProfiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var paletteName = item.Description.Name;
            if (string.IsNullOrEmpty(paletteName))
            {
                paletteName = Path.GetFileNameWithoutExtension(item.FileName);
            }

            var paletteType = paletteName switch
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
                    var palette = ColorProfileReader.Read(stream, paletteName);
                    palettes[paletteType.Value] = palette;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Skip gracefully.
                }
            }
            else
            {
                // The file may contain several palettes (Day, Dusk, Night).
                foreach (var (type, name) in new[] { (PaletteType.Day, "Day"), (PaletteType.Dusk, "Dusk"), (PaletteType.Night, "Night") })
                {
                    if (palettes.ContainsKey(type)) continue;
                    try
                    {
                        using var stream = await _provider.FetchAssetAsync(item, "ColorProfiles", cancellationToken).ConfigureAwait(false);
                        var palette = ColorProfileReader.Read(stream, name);
                        if (palette.Colors.Count > 0)
                        {
                            palettes[type] = palette;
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

    // ── Rules ──────────────────────────────────────────────────────────

    /// <summary>
    /// Every rule file of the catalogue (S-100 Part 9 §9-13.3.28), in
    /// declaration order, with its rule language and whether it is a
    /// top-level template.
    /// </summary>
    /// <exception cref="PortrayalCatalogueLoadException">
    /// A rule file's <c>fileFormat</c> and extension name no rule language.
    /// </exception>
    public IReadOnlyList<PortrayalRule> Rules => _rules ??= BuildRules();

    /// <summary>
    /// Chooses the engine and entry rule for this catalogue (see
    /// <see cref="PortrayalEngineSelector.Select"/>).
    /// </summary>
    /// <param name="defaultEntryRule">
    /// The product's default entry rule (<c>PortrayalProfile.EntryRule</c>),
    /// or <see langword="null"/>.
    /// </param>
    /// <returns>The engine and entry rule.</returns>
    /// <exception cref="PortrayalCatalogueLoadException">
    /// The catalogue mixes Lua and XSLT rule files or has no single entry rule.
    /// </exception>
    public PortrayalEngineSelection SelectEngine(string? defaultEntryRule = null) =>
        PortrayalEngineSelector.Select(Rules, defaultEntryRule);

    private IReadOnlyList<PortrayalRule> BuildRules()
    {
        var rules = new List<PortrayalRule>(_provider.Catalogue.RuleFiles.Count);
        foreach (var ruleFile in _provider.Catalogue.RuleFiles)
        {
            if (!PortrayalEngineSelector.TryParseFileFormat(ruleFile.FileFormat, out var type)
                && !TryInferFromExtension(ruleFile.FileName, out type))
            {
                throw new PortrayalCatalogueLoadException(
                    $"Rule file '{ruleFile.Id}' ({ruleFile.FileName}) has fileFormat '{ruleFile.FileFormat}', "
                    + "which is neither 'xslt' nor 'lua' (S-100 Part 9 §9-13.3.31).");
            }

            rules.Add(new PortrayalRule
            {
                Name = ruleFile.Id,
                FileName = ruleFile.FileName,
                Type = type,
                IsTopLevel = ruleFile.RuleType.Equals("TopLevelTemplate", StringComparison.OrdinalIgnoreCase),
            });
        }

        return rules;
    }

    private static bool TryInferFromExtension(string fileName, out PortrayalRuleType type)
    {
        var extension = Path.GetExtension(fileName);
        if (extension.Equals(".lua", StringComparison.OrdinalIgnoreCase))
        {
            type = PortrayalRuleType.Lua;
            return true;
        }

        if (extension.Equals(".xsl", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".xslt", StringComparison.OrdinalIgnoreCase))
        {
            type = PortrayalRuleType.Xslt;
            return true;
        }

        type = default;
        return false;
    }

    // ── XSLT ───────────────────────────────────────────────────────────

    /// <summary>
    /// Returns the compiled XSLT transform for the given rule name, loading
    /// and caching it on first access. Override to intercept specific rules
    /// (e.g. inject an adapter transform).
    /// </summary>
    /// <param name="ruleName">The rule identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The compiled XSLT transform.</returns>
    /// <exception cref="PortrayalAssetNotFoundException">No such rule in the catalogue.</exception>
    public virtual async ValueTask<XslCompiledTransform> GetCompiledRuleAsync(string ruleName, CancellationToken cancellationToken = default)
    {
        if (_cache.CompiledXslt.TryGetValue(ruleName, out var cached))
        {
            Diagnostics.PortrayalCacheMetrics.RecordHit(Spec.Name, Diagnostics.PortrayalAssetKinds.Xslt);
            return cached;
        }

        Diagnostics.PortrayalCacheMetrics.RecordMiss(Spec.Name, Diagnostics.PortrayalAssetKinds.Xslt);
        var ruleFile = _provider.Catalogue.RuleFiles
            .FirstOrDefault(r => r.Id.Equals(ruleName, StringComparison.OrdinalIgnoreCase))
            ?? throw new PortrayalAssetNotFoundException(PortrayalAssetKind.Rule, ruleName);

        var transform = await LoadXsltRuleAsync(ruleFile, cancellationToken).ConfigureAwait(false);
        _cache.CompiledXslt[ruleName] = transform;
        return transform;
    }

    /// <summary>
    /// Caches a compiled transform under the given rule name. Useful for
    /// subclasses that load adapter rules from embedded resources.
    /// </summary>
    /// <param name="ruleName">The rule identifier the transform answers for.</param>
    /// <param name="transform">The compiled transform.</param>
    protected void CacheCompiledRule(string ruleName, XslCompiledTransform transform)
    {
        _cache.CompiledXslt[ruleName] = transform;
    }

    /// <summary>
    /// Loads and compiles an XSLT rule file with telemetry.
    /// </summary>
    /// <remarks>
    /// Pre-fetches every registered rule file's bytes into a memory dict
    /// before invoking <see cref="XslCompiledTransform.Load(XmlReader, XsltSettings, XmlResolver)"/>,
    /// because <see cref="XmlResolver.GetEntity(Uri, string?, Type?)"/> is
    /// a synchronous .NET API contract during XSLT compile and we cannot
    /// await inside it. The pre-fetch is bounded to the (small) set of
    /// declared rule files; <see cref="FetchRuleFallbackXmlResolver"/>
    /// handles the unregistered-include case via a documented sync bridge.
    /// </remarks>
    protected async Task<XslCompiledTransform> LoadXsltRuleAsync(RuleFile ruleFile, CancellationToken cancellationToken)
    {
        using var activity = Diagnostics.Telemetry.ActivitySource.StartActivity("s100.xslt.compile");
        activity?.SetTag(TelemetryTags.XsltRule, ruleFile.Id);
        var start = Stopwatch.GetTimestamp();

        var primaryBytes = await ReadAllBytesAsync(ruleFile, cancellationToken).ConfigureAwait(false);
        var registeredBytes = await PrefetchRuleFilesAsync(ruleFile, primaryBytes, cancellationToken).ConfigureAwait(false);
        var transform = Compile(primaryBytes, ruleFile.FileName, registeredBytes);

        var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        activity?.SetTag("s100.xslt.compile.duration_ms", elapsedMs);

        return transform;
    }

    /// <summary>
    /// Compiles an adapter stylesheet that is not part of the catalogue
    /// against the catalogue's rule files, so the adapter can
    /// <c>xsl:import</c> or <c>xsl:include</c> them by file name (for example
    /// <c>&lt;xsl:import href="main.xsl"/&gt;</c>). Lets a subclass wrap an
    /// upstream rule without editing the bundled catalogue.
    /// </summary>
    /// <param name="adapter">The adapter stylesheet.</param>
    /// <param name="adapterFileName">
    /// The adapter's file name, used as its base URI; it must not collide
    /// with a catalogue rule file name.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The compiled adapter.</returns>
    protected async Task<XslCompiledTransform> LoadAdapterXsltAsync(
        Stream adapter,
        string adapterFileName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(adapter);

        using var activity = Diagnostics.Telemetry.ActivitySource.StartActivity("s100.xslt.compile");
        activity?.SetTag(TelemetryTags.XsltRule, adapterFileName);

        using var ms = new MemoryStream();
        await adapter.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        var registeredBytes = await PrefetchRuleFilesAsync(null, null, cancellationToken).ConfigureAwait(false);
        return Compile(ms.ToArray(), adapterFileName, registeredBytes);
    }

    // Pre-fetch every registered rule file so AssetSourceXmlResolver can
    // serve xsl:include / xsl:import lookups synchronously from memory.
    private async Task<Dictionary<string, byte[]>> PrefetchRuleFilesAsync(
        RuleFile? primary,
        byte[]? primaryBytes,
        CancellationToken cancellationToken)
    {
        var registeredBytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var rf in _provider.Catalogue.RuleFiles)
        {
            if (registeredBytes.ContainsKey(rf.FileName)) continue;
            if (primary is not null && string.Equals(rf.Id, primary.Id, StringComparison.OrdinalIgnoreCase))
            {
                registeredBytes[rf.FileName] = primaryBytes!;
                continue;
            }
            try
            {
                registeredBytes[rf.FileName] = await ReadAllBytesAsync(rf, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort pre-warm: a missing sibling rule file is left
                // for the resolver's unregistered-fallback path.
            }
        }

        return registeredBytes;
    }

    private XslCompiledTransform Compile(byte[] stylesheet, string fileName, IReadOnlyDictionary<string, byte[]> registeredBytes)
    {
        var resolver = CreateXmlResolver(registeredBytes);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
        };

        using var stream = new MemoryStream(stylesheet, writable: false);
        using var reader = XmlReader.Create(stream, settings, fileName);

        var transform = new XslCompiledTransform();
        transform.Load(reader, XsltSettings.TrustedXslt, resolver);
        return transform;
    }

    private async Task<byte[]> ReadAllBytesAsync(RuleFile ruleFile, CancellationToken cancellationToken)
    {
        using var stream = await _provider.FetchAssetAsync(ruleFile, cancellationToken).ConfigureAwait(false);
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        return ms.ToArray();
    }

    /// <summary>
    /// Creates an <see cref="XmlResolver"/> used to resolve
    /// <c>xsl:include</c>/<c>xsl:import</c> URIs during XSLT compilation.
    /// </summary>
    /// <remarks>
    /// The default implementation resolves file names against the pre-fetched
    /// rule-file bytes, then fetches an unregistered sub-template from the
    /// catalogue's <c>Rules/</c> folder
    /// (<see cref="FetchRuleFallbackXmlResolver"/>). Override to patch an
    /// include or resolve it elsewhere.
    /// </remarks>
    /// <param name="registeredBytes">The pre-fetched bytes of every registered rule file, by file name.</param>
    protected virtual XmlResolver CreateXmlResolver(IReadOnlyDictionary<string, byte[]> registeredBytes)
    {
        return new FetchRuleFallbackXmlResolver(_provider, registeredBytes);
    }

    // ── Lua ────────────────────────────────────────────────────────────

    /// <summary>
    /// The context parameters the catalogue declares (S-100 Part 9
    /// §9-13.3.22), projected onto the Core <see cref="LuaContextParameter"/>
    /// type for the Lua executor. XSLT rules don't read them.
    /// </summary>
    public IReadOnlyList<LuaContextParameter> ContextParameters =>
        _contextParameters ??= [.. _provider.Catalogue.ContextParameters
            .Select(cp => new LuaContextParameter(cp.Id, cp.Type, cp.Default))];

    /// <summary>
    /// Returns the file name of every Lua rule file the catalogue declares
    /// (e.g. <c>main.lua</c>, <c>S100Scripting.lua</c>); empty for an XSLT
    /// catalogue.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token (unused; the list is in memory).</param>
    public ValueTask<IReadOnlyList<string>> GetLuaSourceNamesAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> names = Rules
            .Where(r => r.Type == PortrayalRuleType.Lua)
            .Select(r => r.FileName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new ValueTask<IReadOnlyList<string>>(names);
    }

    /// <summary>
    /// Returns the raw Lua source for the given bare file name inside the
    /// catalogue's <c>Rules/</c> folder (e.g. <c>"main.lua"</c>), caching the
    /// decoded string so later reads do not re-open the underlying
    /// <see cref="IAssetSource"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Returns <see langword="null"/> (and caches <see langword="null"/>) if
    /// the file cannot be fetched, so the module loader's "missing module →
    /// null" contract holds without retrying failed lookups on every
    /// <c>require()</c> call.
    /// </para>
    /// <para>
    /// Only the immutable source string is cached; the Lua state is built per
    /// execution to keep the sandbox isolated (S-100 Part 9a).
    /// </para>
    /// </remarks>
    /// <param name="fileName">The bare file name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="ArgumentException"><paramref name="fileName"/> is empty.</exception>
    public ValueTask<string?> GetLuaSourceAsync(string fileName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);

        if (_cache.LuaSources.TryGetValue(fileName, out var cached))
        {
            Diagnostics.PortrayalCacheMetrics.RecordLuaSourceHit(Spec.Name);
            return new ValueTask<string?>(cached);
        }

        return new ValueTask<string?>(LoadLuaSourceAsync(fileName, cancellationToken));
    }

    private async Task<string?> LoadLuaSourceAsync(string fileName, CancellationToken cancellationToken)
    {
        Diagnostics.PortrayalCacheMetrics.RecordLuaSourceMiss(Spec.Name);
        string? source;
        try
        {
            using var stream = await _provider.FetchRuleAsync(fileName, cancellationToken).ConfigureAwait(false);
            using var reader = new StreamReader(stream);
            source = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            source = null;
        }

        _cache.LuaSources[fileName] = source;
        return source;
    }

    // ── Symbols ────────────────────────────────────────────────────────

    private IReadOnlyCollection<string>? _symbolNames;

    /// <inheritdoc/>
    public IReadOnlyCollection<string> SymbolNames => _symbolNames ??= _provider.Catalogue.Symbols
        .Select(s => s.Id)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    /// <summary>
    /// Returns the SVG symbol with the given name, loading and caching it
    /// on first access.
    /// </summary>
    /// <exception cref="PortrayalAssetNotFoundException">No such symbol in the catalogue.</exception>
    public ValueTask<SvgSymbol> GetSymbolAsync(string symbolName, CancellationToken cancellationToken = default)
    {
        if (_cache.Symbols.TryGetValue(symbolName, out var cached))
        {
            Diagnostics.PortrayalCacheMetrics.RecordHit(Spec.Name, Diagnostics.PortrayalAssetKinds.Svg);
            return new ValueTask<SvgSymbol>(cached);
        }

        return new ValueTask<SvgSymbol>(LoadSymbolAsync(symbolName, cancellationToken));
    }

    private async Task<SvgSymbol> LoadSymbolAsync(string symbolName, CancellationToken cancellationToken)
    {
        Diagnostics.PortrayalCacheMetrics.RecordMiss(Spec.Name, Diagnostics.PortrayalAssetKinds.Svg);
        var catalogItem = _provider.Catalogue.Symbols
            .FirstOrDefault(s => s.Id.Equals(symbolName, StringComparison.OrdinalIgnoreCase))
            ?? throw new PortrayalAssetNotFoundException(PortrayalAssetKind.Symbol, symbolName);

        using var stream = await _provider.FetchAssetAsync(catalogItem, "Symbols", cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream);
        var svgContent = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);

        var symbol = new SvgSymbol
        {
            Name = symbolName,
            SvgContent = svgContent,
            Title = catalogItem.Description.Summary,
        };

        _cache.Symbols[symbolName] = symbol;
        return symbol;
    }

    // ── Line styles ────────────────────────────────────────────────────

    /// <summary>
    /// Returns the line style with the given name, loading and caching it
    /// on first access.
    /// </summary>
    /// <exception cref="PortrayalAssetNotFoundException">No such line style in the catalogue.</exception>
    public ValueTask<LineStyle> GetLineStyleAsync(string name, CancellationToken cancellationToken = default)
    {
        if (_cache.LineStyles.TryGetValue(name, out var cached))
        {
            Diagnostics.PortrayalCacheMetrics.RecordHit(Spec.Name, Diagnostics.PortrayalAssetKinds.LineStyle);
            return new ValueTask<LineStyle>(cached);
        }

        return new ValueTask<LineStyle>(LoadLineStyleAsync(name, cancellationToken));
    }

    private async Task<LineStyle> LoadLineStyleAsync(string name, CancellationToken cancellationToken)
    {
        Diagnostics.PortrayalCacheMetrics.RecordMiss(Spec.Name, Diagnostics.PortrayalAssetKinds.LineStyle);
        var catalogItem = _provider.Catalogue.LineStyles
            .FirstOrDefault(s => s.Id.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new PortrayalAssetNotFoundException(PortrayalAssetKind.LineStyle, name);

        using var stream = await _provider.FetchAssetAsync(catalogItem, "LineStyles", cancellationToken).ConfigureAwait(false);
        var style = LineStyleReader.Read(stream, name);

        _cache.LineStyles[name] = style;
        return style;
    }

    // ── Area fills ─────────────────────────────────────────────────────

    /// <summary>
    /// Returns the area fill with the given name, loading and caching it
    /// on first access.
    /// </summary>
    /// <exception cref="PortrayalAssetNotFoundException">No such area fill in the catalogue.</exception>
    public ValueTask<AreaFill> GetAreaFillAsync(string name, CancellationToken cancellationToken = default)
    {
        if (_cache.AreaFills.TryGetValue(name, out var cached))
        {
            Diagnostics.PortrayalCacheMetrics.RecordHit(Spec.Name, Diagnostics.PortrayalAssetKinds.AreaFill);
            return new ValueTask<AreaFill>(cached);
        }

        return new ValueTask<AreaFill>(LoadAreaFillAsync(name, cancellationToken));
    }

    private async Task<AreaFill> LoadAreaFillAsync(string name, CancellationToken cancellationToken)
    {
        Diagnostics.PortrayalCacheMetrics.RecordMiss(Spec.Name, Diagnostics.PortrayalAssetKinds.AreaFill);
        var catalogItem = _provider.Catalogue.AreaFills
            .FirstOrDefault(s => s.Id.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new PortrayalAssetNotFoundException(PortrayalAssetKind.AreaFill, name);

        using var stream = await _provider.FetchAssetAsync(catalogItem, "AreaFills", cancellationToken).ConfigureAwait(false);
        var fill = AreaFillReader.Read(stream, name);

        _cache.AreaFills[name] = fill;
        return fill;
    }

    // ── XML Resolver ──────────────────────────────────────────────────

    /// <summary>
    /// Default <see cref="XmlResolver"/> that resolves <c>xsl:include</c>/
    /// <c>xsl:import</c> URIs against the pre-fetched rule-file bytes.
    /// </summary>
    /// <remarks>
    /// <see cref="XmlResolver.GetEntity(Uri, string?, Type?)"/> is invoked
    /// synchronously by <see cref="XslCompiledTransform.Load(XmlReader, XsltSettings, XmlResolver)"/>
    /// — a .NET API contract we don't own. The base resolver therefore
    /// reads from a memory dict that <see cref="LoadXsltRuleAsync"/>
    /// pre-fetched on the async hot path; no sync I/O happens here.
    /// </remarks>
    protected class AssetSourceXmlResolver : XmlResolver
    {
        private readonly PortrayalCatalogueProvider _provider;
        private readonly IReadOnlyDictionary<string, byte[]> _registeredBytes;

        /// <summary>Creates a resolver backed by the given provider and pre-fetched rule bytes.</summary>
        public AssetSourceXmlResolver(PortrayalCatalogueProvider provider, IReadOnlyDictionary<string, byte[]> registeredBytes)
        {
            _provider = provider;
            _registeredBytes = registeredBytes;
        }

        /// <summary>Gets the underlying provider (for subclass use).</summary>
        protected PortrayalCatalogueProvider Provider => _provider;

        /// <inheritdoc/>
        public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            var fileName = Path.GetFileName(absoluteUri.LocalPath);

            if (_registeredBytes.TryGetValue(fileName, out var bytes))
            {
                return new MemoryStream(bytes, writable: false);
            }

            return ResolveUnregistered(absoluteUri, fileName);
        }

        /// <summary>
        /// Called when the requested file is not a registered rule file.
        /// Returns <see langword="null"/> by default. Override to provide
        /// fallback resolution (e.g. via <see cref="PortrayalCatalogueProvider.FetchRuleAsync"/>).
        /// </summary>
        protected virtual object? ResolveUnregistered(Uri absoluteUri, string fileName)
        {
            return null;
        }
    }

    /// <summary>
    /// Resolver that falls back to <see cref="PortrayalCatalogueProvider.FetchRuleAsync"/>
    /// for unregistered sub-templates: upstream catalogues (S-125, S-201,
    /// S-411, S-421) <c>xsl:include</c> sub-templates they don't list as rule
    /// files. It is the default resolver (<see cref="CreateXmlResolver"/>).
    /// </summary>
    protected sealed class FetchRuleFallbackXmlResolver : AssetSourceXmlResolver
    {
        /// <summary>Creates a resolver with fetch-rule fallback.</summary>
        public FetchRuleFallbackXmlResolver(PortrayalCatalogueProvider provider, IReadOnlyDictionary<string, byte[]> registeredBytes)
            : base(provider, registeredBytes)
        {
        }

        /// <inheritdoc/>
        protected override object? ResolveUnregistered(Uri absoluteUri, string fileName)
        {
            try
            {
                // SYNC BRIDGE: XmlResolver.GetEntity is a synchronous .NET
                // API contract invoked during XSLT compile. The unregistered
                // sub-template names aren't known up front (the rule file
                // list doesn't include them), so we cannot pre-warm this
                // path the way LoadXsltRuleAsync pre-warms registered rules.
                // The bridge is bounded to one-time XSLT cold-compile lookups
                // per rule, and there is no async equivalent in the BCL.
                return Provider.FetchRuleAsync(fileName).GetAwaiter().GetResult();
            }
            catch (FileNotFoundException)
            {
                return null;
            }
        }
    }
}
