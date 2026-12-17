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
/// An upstream catalogue that needs adapting is not subclassed or edited: a
/// portrayal workaround (<see cref="PortrayalWorkaround"/>, design note §6)
/// serves adapter files above the upstream ones through
/// <see cref="ApplyOverlay"/> (hook H1), or adapts what the rules read and
/// emit through the other hooks.
/// </para>
/// <para>
/// XSLT includes and imports resolve the same way for every catalogue: by
/// file name against the declared rule files (case-insensitively, since
/// upstream includes often differ in case), then by their path under
/// <c>Rules/</c> (S-129's <c>./templates/…</c>), then by file name from
/// <c>Rules/</c> for sub-templates a catalogue doesn't declare (S-125, S-201,
/// S-411, S-421). A file system or ZIP catalogue whose declared names differ
/// in case from its files resolves them too
/// (<see cref="PortrayalCatalogueProvider.FetchRuleAsync"/>).
/// </para>
/// </remarks>
public sealed class VectorPortrayalCatalogue : IVectorPortrayalCatalogue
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
        Document = _provider.Catalogue;
        _displayModeBinding = DisplayModeMembership.Bind(DisplayModes, ViewingGroups, Document);
    }

    // The handler that keeps ViewingGroups in step with DisplayModes for Document.
    private Action _displayModeBinding;

    /// <summary>
    /// The catalogue document whose viewing groups, foundation mode,
    /// viewing-group layers and display modes (S-100 Part 9 §9-13.3.12 to
    /// §9-13.3.18) the catalogue's display modes resolve against: the
    /// upstream <c>portrayal_catalogue.xml</c>, or, after
    /// <see cref="ApplyOverlay"/> with a <see cref="CatalogueOverlay.Document"/>,
    /// the upstream one with those sections taken from the overlay.
    /// </summary>
    public PortrayalCatalogue Document { get; private set; }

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
    /// as that palette; any other profile is searched for all three.
    /// </summary>
    /// <param name="palettes">The cache's palette slot, to fill.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private async Task LoadPalettesAsync(Dictionary<PaletteType, ColorPalette> palettes, CancellationToken cancellationToken)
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

    private CatalogueOverlay _overlay = CatalogueOverlay.Empty;

    /// <summary>
    /// The files served above the upstream catalogue files (hook H1), or
    /// <see cref="CatalogueOverlay.Empty"/>.
    /// </summary>
    public CatalogueOverlay Overlay => _overlay;

    /// <summary>
    /// Serves <paramref name="overlay"/>'s files above the upstream catalogue
    /// files (design note §6, hook H1): a rule file or include of the same name
    /// is read from the overlay, an overlay file that names a rule
    /// (<see cref="CatalogueOverlayEntry.RuleId"/>) is compiled for that rule,
    /// and upstream files stay reachable by their own names. Call it once, at
    /// catalogue load, before the first rule is compiled. Compiled rules are
    /// cached under the overlay's <see cref="CatalogueOverlay.Key"/>, so
    /// catalogues over the same asset cache with different overlays don't
    /// share them.
    /// </summary>
    /// <remarks>
    /// An overlay with a <see cref="CatalogueOverlay.Document"/> replaces the
    /// catalogue's viewing groups, foundation mode, viewing-group layers and
    /// display modes (Part 9 §9-13.3.12 to §9-13.3.18) with the overlay's, in
    /// <see cref="Document"/>, and rebinds <see cref="DisplayModes"/> to
    /// <see cref="ViewingGroups"/> over them, keeping the active mode. Rule
    /// files, assets and context parameters are still those of the upstream
    /// document: the engine and entry rule are chosen before workarounds are
    /// matched.
    /// </remarks>
    /// <param name="overlay">The overlay, usually <see cref="PortrayalWorkaroundSet.Overlay"/>.</param>
    public void ApplyOverlay(CatalogueOverlay overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        _overlay = overlay;

        var document = overlay.Document is { } replacement
            ? _provider.Catalogue.WithDisplayGrouping(replacement)
            : _provider.Catalogue;
        if (ReferenceEquals(document, Document))
            return;

        DisplayModes.Changed -= _displayModeBinding;
        Document = document;
        _displayModeBinding = DisplayModeMembership.Bind(DisplayModes, ViewingGroups, document);
    }

    /// <summary>
    /// Reads the upstream bytes of the catalogue document,
    /// <c>portrayal_catalogue.xml</c> (S-100 Part 9 §9-13.2), never an
    /// overlay, for a workaround's defect check or overlay.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The bytes.</returns>
    public async ValueTask<byte[]> ReadCatalogueDocumentAsync(CancellationToken cancellationToken = default)
    {
        using var stream = await _provider.OpenCatalogueXmlAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }

    /// <summary>
    /// Reads the upstream bytes of a rule file under <c>Rules/</c> (never an
    /// overlay file), for a workaround's defect check.
    /// </summary>
    /// <param name="fileName">The file name, or a path under <c>Rules/</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The bytes, or <see langword="null"/> when the catalogue has no such file.</returns>
    public async ValueTask<byte[]?> ReadRuleFileAsync(string fileName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        try
        {
            using var stream = await _provider.FetchRuleAsync(RulePath(fileName), cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            return buffer.ToArray();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    // A bare name is under Rules/; a relative path is given from the catalogue root.
    private static string RulePath(string fileName) =>
        fileName.Contains('/') || fileName.Contains('\\') ? "Rules/" + fileName.Replace('\\', '/') : fileName;

    /// <summary>
    /// Returns the compiled XSLT transform for the given rule name, loading
    /// and caching it on first access, from the overlay when it serves the
    /// rule (<see cref="ApplyOverlay"/>).
    /// </summary>
    /// <param name="ruleName">The rule identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The compiled XSLT transform.</returns>
    /// <exception cref="PortrayalAssetNotFoundException">No such rule in the catalogue.</exception>
    public async ValueTask<XslCompiledTransform> GetCompiledRuleAsync(string ruleName, CancellationToken cancellationToken = default)
    {
        var overlay = _overlay;
        var cacheKey = overlay.IsEmpty ? ruleName : $"{ruleName}|overlay:{overlay.Key}";
        if (_cache.CompiledXslt.TryGetValue(cacheKey, out var cached))
        {
            Diagnostics.PortrayalCacheMetrics.RecordHit(Spec.Name, Diagnostics.PortrayalAssetKinds.Xslt);
            return cached;
        }

        Diagnostics.PortrayalCacheMetrics.RecordMiss(Spec.Name, Diagnostics.PortrayalAssetKinds.Xslt);
        using var activity = Diagnostics.Telemetry.ActivitySource.StartActivity("s100.xslt.compile");
        activity?.SetTag(TelemetryTags.XsltRule, ruleName);
        var start = Stopwatch.GetTimestamp();

        string fileName;
        byte[] stylesheet;
        if (overlay.TryGetRuleFile(ruleName, out var redirected))
        {
            fileName = redirected;
            stylesheet = overlay.Files[redirected];
        }
        else
        {
            var ruleFile = _provider.Catalogue.RuleFiles
                .FirstOrDefault(r => r.Id.Equals(ruleName, StringComparison.OrdinalIgnoreCase))
                ?? throw new PortrayalAssetNotFoundException(PortrayalAssetKind.Rule, ruleName);
            fileName = ruleFile.FileName;
            stylesheet = overlay.Files.TryGetValue(fileName, out var replaced)
                ? replaced
                : await ReadAllBytesAsync(ruleFile, cancellationToken).ConfigureAwait(false);
        }

        var registeredBytes = await PrefetchRuleFilesAsync(fileName, stylesheet, overlay, cancellationToken).ConfigureAwait(false);
        var transform = Compile(stylesheet, fileName, registeredBytes);
        activity?.SetTag("s100.xslt.compile.duration_ms", Stopwatch.GetElapsedTime(start).TotalMilliseconds);

        _cache.CompiledXslt[cacheKey] = transform;
        return transform;
    }

    // Pre-fetch every registered rule file, then lay the overlay over them, so
    // the resolver can serve xsl:include / xsl:import lookups synchronously
    // from memory (XmlResolver.GetEntity is a synchronous .NET API contract
    // invoked during XSLT compile, so it can't await).
    private async Task<Dictionary<string, byte[]>> PrefetchRuleFilesAsync(
        string primaryFileName,
        byte[] primaryBytes,
        CatalogueOverlay overlay,
        CancellationToken cancellationToken)
    {
        var registeredBytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var rf in _provider.Catalogue.RuleFiles)
        {
            if (registeredBytes.ContainsKey(rf.FileName)) continue;
            if (string.Equals(rf.FileName, primaryFileName, StringComparison.OrdinalIgnoreCase))
            {
                registeredBytes[rf.FileName] = primaryBytes;
                continue;
            }
            try
            {
                registeredBytes[rf.FileName] = await ReadAllBytesAsync(rf, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Best-effort pre-warm: a missing sibling rule file is left
                // for the resolver's unregistered-fallback path.
            }
        }

        foreach (var (name, bytes) in overlay.Files)
            registeredBytes[name] = bytes;

        return registeredBytes;
    }

    private XslCompiledTransform Compile(byte[] stylesheet, string fileName, IReadOnlyDictionary<string, byte[]> registeredBytes)
    {
        var resolver = new RuleXmlResolver(_provider, registeredBytes);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
        };

        using var stream = new MemoryStream(stylesheet, writable: false);
        using var reader = XmlReader.Create(stream, settings, new Uri(RuleXmlResolver.RulesRoot, fileName).AbsoluteUri);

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
    /// Resolves <c>xsl:include</c> / <c>xsl:import</c> during XSLT compile,
    /// the same way for every catalogue (see the class remarks).
    /// </summary>
    /// <remarks>
    /// Every stylesheet is compiled with a base URI under
    /// <see cref="RulesRoot"/>, so an include resolves to its path under the
    /// catalogue's <c>Rules/</c> folder, including sub-folders
    /// (<c>./templates/SimpleLineTemplate.xsl</c>). Declared rule files and
    /// overlay files are served from the bytes pre-fetched on the async path;
    /// <see cref="XmlResolver.GetEntity(Uri, string?, Type?)"/> is a
    /// synchronous .NET API contract, so a file the catalogue doesn't declare
    /// is fetched through a bounded sync bridge, once per cold compile.
    /// </remarks>
    private sealed class RuleXmlResolver(PortrayalCatalogueProvider provider, IReadOnlyDictionary<string, byte[]> registeredBytes) : XmlResolver
    {
        /// <summary>The base URI of the catalogue's <c>Rules/</c> folder during compile.</summary>
        public static readonly Uri RulesRoot = new("s100-portrayal://catalogue/Rules/");

        public override Uri ResolveUri(Uri? baseUri, string? relativeUri)
        {
            if (baseUri is null || !baseUri.IsAbsoluteUri)
                baseUri = baseUri is null ? RulesRoot : new Uri(RulesRoot, baseUri.OriginalString);
            return new Uri(baseUri, relativeUri ?? string.Empty);
        }

        public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            ArgumentNullException.ThrowIfNull(absoluteUri);
            var path = Uri.UnescapeDataString(absoluteUri.AbsolutePath);
            var fileName = Path.GetFileName(path);

            if (registeredBytes.TryGetValue(fileName, out var bytes))
                return new MemoryStream(bytes, writable: false);

            // The path under Rules/ (a sub-folder include such as S-129's
            // templates/), then the bare file name from Rules/.
            var rulesPath = RulesRoot.AbsolutePath;
            if (string.Equals(absoluteUri.Scheme, RulesRoot.Scheme, StringComparison.Ordinal)
                && path.StartsWith(rulesPath, StringComparison.OrdinalIgnoreCase)
                && path.Length > rulesPath.Length
                && path[rulesPath.Length..] is var relative
                && relative.Contains('/')
                && Fetch("Rules/" + relative) is { } nested)
            {
                return nested;
            }

            return Fetch(fileName);
        }

        private Stream? Fetch(string path)
        {
            try
            {
                // SYNC BRIDGE: XmlResolver.GetEntity is a synchronous .NET API
                // contract invoked during XSLT compile. Undeclared sub-template
                // names aren't known up front, so this path can't be pre-warmed
                // like the declared rule files; it runs once per cold compile.
                return provider.FetchRuleAsync(path).GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
        }
    }
}
