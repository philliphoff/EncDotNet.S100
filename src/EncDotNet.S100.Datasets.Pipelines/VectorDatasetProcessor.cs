using System.Xml.Linq;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Diagnostics;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Pipelines.Vector.Xslt;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Renderers.Skia.Scene;
using EncDotNet.S100.Rendering.Scene;
using EncDotNet.S100.Scripting;
using EncDotNet.S100.Validation;
using SkiaSharp;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// Abstract base class for the feature-based (vector) GML dataset processors:
/// parse → catalogue setup → portrayal → display-list rendering. The
/// portrayal engine is the one the catalogue's rule files call for (S-100
/// Part 9 XSLT or Part 9a Lua, chosen by <see cref="PortrayalEngineSelector"/>),
/// so a product draws with whichever catalogue it is given.
/// </summary>
/// <remarks>
/// <para>
/// Subclasses provide the spec-specific pieces (dataset parsing, features,
/// information types) via abstract/virtual members, and a
/// <see cref="PortrayalProfile"/> for the catalogue's entry rule, context
/// bindings and workarounds. The base handles the shared
/// pipeline orchestration, feature-info construction, enumeration and extent
/// computation.
/// </para>
/// <para>
/// Both engines read one <see cref="GmlPortrayalDataView"/> of
/// <see cref="Features"/> and <see cref="InformationTypes"/>, decorated by the
/// matched workarounds (hook H3) and filtered per render to leave out
/// <see cref="GetUndrawnFeatures"/>. An XSLT catalogue runs its entry rule
/// over the Part 9 §9-7 FeatureXML written from it (<see cref="FeatureXmlWriter"/>),
/// or over the dataset's <see cref="SourceDocument"/> when an input-form
/// workaround (H0) applies. A Lua catalogue runs its entry rule's
/// <c>PortrayalMain</c> over it through the Part 13 host functions, which
/// needs the Lua engine and the product's feature catalogue.
/// </para>
/// <para>
/// The profile's workarounds (<see cref="PortrayalProfile.Workarounds"/>,
/// design note §6) are matched once per catalogue, on the first render
/// (<see cref="MatchCatalogueWorkaroundsAsync"/>); the applied set is part of
/// the content scope that keys the instruction and tile caches.
/// </para>
/// </remarks>
/// <typeparam name="TFeature">
/// The concrete feature type constrained to <see cref="IS100Feature"/>.
/// </typeparam>
public abstract class VectorDatasetProcessor<TFeature> : IDatasetProcessor, IVectorPortrayalSource, IPortrayalWorkaroundSource, IHeadlessImageRenderer, IDisplayModeAwareDatasetProcessor, ILoadedDatasetProjection, IListedValueDefinitions, ICatalogueEditionProcessor
    where TFeature : class, IS100Feature
{
    private readonly PortrayalProfile _profile;
    private readonly ILuaEngine? _luaEngine;
    private readonly PortrayalCatalogueManager _catalogueManager;
    private readonly FeatureCatalogueManager? _featureCatalogueManager;
    private readonly CatalogueEditions? _catalogueEditions;
    private VectorPortrayalCatalogue? _catalogue;
    private PortrayalEngineSelection? _engine;
    private PortrayalWorkaroundSet? _workarounds;
    private LuaRuleExecutor? _luaExecutor;
    private IPortrayalDataView? _dataView;
    private readonly RenderViewSlot _luaView = new();
    private FeatureCatalogueDecoder? _decoder;
    private SpecRef _featureCatalogueRef;
    private SpecRef _portrayalCatalogueRef;
    private readonly string _fileName;
    private string? _contentHash;
    private string? _contentScope;
    private readonly IDisplayPlaneAuthorityProvider _authorityProvider;

    // Serializes portrayal builds for this processor. The build mutates
    // shared catalogue state (palette switch, ECDIS apply) and the asset
    // pre-warm, so concurrent renders (e.g. Day/Night while a tile request
    // is in flight) must not interleave. Mirrors the S-101 render gate.
    private readonly SemaphoreSlim _renderGate = new(1, 1);

    // Memoized raw (unpadded) WGS-84 envelope of all features, computed once
    // on first access. Features are immutable for this processor's lifetime,
    // so both the padded render extent (ComputeGeographicExtent) and the raw
    // Metadata.Extent derive from this single scan rather than re-walking
    // every coordinate on each render (issue #467, WS1).
    private RawEnvelope? _rawEnvelope;
    private DatasetMetadata? _metadata;

    /// <summary>
    /// Initializes the shared processor state. Called by subclass constructors,
    /// which then parse the dataset and call <see cref="SetDeclaredEdition"/>:
    /// the catalogues are chosen from the edition the dataset declares, so
    /// they are opened there, not here.
    /// </summary>
    /// <param name="profile">
    /// How the product's portrayal catalogue is opened and run: entry rule,
    /// context-parameter bindings and adapter wrapper.
    /// </param>
    /// <param name="catalogueManager">Supplies the product's portrayal catalogues.</param>
    /// <param name="featureCatalogueManager">
    /// Optional source of the product's feature catalogues, used to decode
    /// attribute values in feature info; <see langword="null"/> leaves them undecoded.
    /// </param>
    /// <param name="catalogueEditions">
    /// Chooses the bundled catalogue edition that draws the dataset
    /// (<see cref="CatalogueEdition"/>); <see langword="null"/> draws with the
    /// latest bundled edition.
    /// </param>
    /// <param name="fileName">Dataset file name (used in feature info).</param>
    /// <param name="authorityProvider">
    /// Resolves the default S-98 display plane for this dataset's content.
    /// Required — processors receive the provider via DI rather than reaching
    /// for a static singleton. The Mapsui-typed cross-dataset sort authority
    /// lives in the renderer package; the processor only needs the plane.
    /// </param>
    /// <param name="specName">Product specification name, e.g. <c>"S-124"</c>.</param>
    /// <param name="luaEngine">
    /// Runs a Lua catalogue's rules (S-100 Part 9a); <see langword="null"/>
    /// when the host has none, in which case a Lua catalogue can't draw.
    /// </param>
    protected VectorDatasetProcessor(
        PortrayalProfile profile,
        PortrayalCatalogueManager catalogueManager,
        FeatureCatalogueManager? featureCatalogueManager,
        CatalogueEditions? catalogueEditions,
        string fileName,
        IDisplayPlaneAuthorityProvider authorityProvider,
        string specName,
        ILuaEngine? luaEngine = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(catalogueManager);
        ArgumentNullException.ThrowIfNull(authorityProvider);
        ArgumentException.ThrowIfNullOrWhiteSpace(specName);
        _profile = profile;
        _luaEngine = luaEngine;
        _catalogueManager = catalogueManager;
        _featureCatalogueManager = featureCatalogueManager;
        _catalogueEditions = catalogueEditions;
        _fileName = fileName;
        _authorityProvider = authorityProvider;

        // Seed the spec with its canonical name and an unknown edition; the
        // declared edition is refined by SetDeclaredEdition once the subclass
        // has parsed the dataset, and the catalogues are chosen there.
        Spec = new SpecRef(specName, default);
    }

    /// <inheritdoc/>
    public SpecRef Spec { get; private set; }

    /// <inheritdoc/>
    public SpecVersionAssessment? VersionAssessment { get; private set; }

    /// <inheritdoc/>
    public AxisOrderAssessment? AxisOrder { get; private set; }

    /// <summary>
    /// Records the axis-order assessment the reader attached to the parsed
    /// dataset (issue #650). Subclasses call this once, from their
    /// constructor, after parsing the dataset.
    /// </summary>
    protected void SetAxisOrder(AxisOrderAssessment? axisOrder) => AxisOrder = axisOrder;

    /// <summary>
    /// Records the hash of the dataset's raw bytes (see
    /// <see cref="DatasetContentHash"/>), from which
    /// <see cref="VectorPortrayalResult.ContentScope"/> is built. Subclasses
    /// call this once, from their constructor, before parsing the dataset.
    /// Until it is called the dataset reports no content scope, so its layers
    /// bypass the warm tile disk cache.
    /// </summary>
    protected void SetContentHash(string contentHash) => _contentHash = contentHash;

    /// <summary>
    /// The bundled catalogue edition chosen to draw this dataset, the edition
    /// it declares, and why (the host's <see cref="CatalogueEditions"/> policy,
    /// or the latest edition when it set none). A custom catalogue registered
    /// for a kind draws instead of the chosen edition for that kind.
    /// <see cref="CatalogueEditionChoice.Edition"/> is <see langword="null"/>
    /// while the product bundles a single edition.
    /// </summary>
    public CatalogueEditionChoice CatalogueEdition { get; private set; } =
        new(null, null, CatalogueEditionReason.NotVersioned);

    // The content scope: the dataset bytes, its spec and the content hashes of
    // the feature and portrayal catalogues that draw it, so a cached tile is
    // never reused after a catalogue edition, pin or custom catalogue changes.
    private async ValueTask<string?> GetContentScopeAsync(CancellationToken cancellationToken)
    {
        if (_contentHash is null)
            return null;
        if (_contentScope is not null)
            return _contentScope;

        var fcHash = _featureCatalogueManager is null
            ? null
            : await _featureCatalogueManager.GetCatalogueHashAsync(_featureCatalogueRef, cancellationToken).ConfigureAwait(false);
        var pcHash = await _catalogueManager.GetCatalogueHashAsync(_portrayalCatalogueRef, cancellationToken).ConfigureAwait(false);
        var workarounds = await MatchCatalogueWorkaroundsAsync(cancellationToken).ConfigureAwait(false);
        var scope = $"ds:{_contentHash}|spec:{Spec}|fc:{fcHash ?? "none"}|pc:{pcHash ?? Catalogue.CatalogueRef.ToString()}";
        return _contentScope = workarounds.Key.Length == 0 ? scope : $"{scope}|wa:{workarounds.Key}";
    }

    /// <summary>
    /// Records the dataset's declared product-spec edition (parsed from the
    /// GML <c>productEdition</c> / application-schema namespace) and computes
    /// the <see cref="VersionAssessment"/> against the edition this build
    /// implements. Subclasses call this once, from their constructor, after
    /// parsing the dataset. Also emits the one-shot catalogue-resolution
    /// telemetry for this processor instance.
    /// </summary>
    /// <param name="declaredEdition">
    /// The declared edition string (e.g. <c>"2.0.0"</c>), or <c>null</c> when
    /// the dataset declares none.
    /// </param>
    protected void SetDeclaredEdition(string? declaredEdition)
    {
        if (!string.IsNullOrWhiteSpace(declaredEdition)
            && SpecVersion.TryParse(declaredEdition, out var edition))
        {
            Spec = new SpecRef(Spec.Name, edition);
        }

        // The catalogue edition that draws this dataset (Latest unless the
        // host set a policy), and the manager slots holding its catalogues.
        SpecVersion? declared = Spec.Edition == default ? null : Spec.Edition;
        var selection = _catalogueEditions?.Select(Spec.Name, declared)
            ?? CatalogueEditions.SelectLatest(Spec.Name, declared);
        CatalogueEdition = selection.Choice;
        _featureCatalogueRef = selection.FeatureCatalogue;
        _portrayalCatalogueRef = selection.PortrayalCatalogue;
        _catalogue = _profile.OpenCatalogue(_catalogueManager.GetProvider(_portrayalCatalogueRef), Spec.Name);
        _engine = null;
        _workarounds = null;
        _luaExecutor = null;
        _dataView = null;
        _decoder = _featureCatalogueManager?.GetDecoder(_featureCatalogueRef);
        _contentScope = null;

        VersionAssessment = SupportedSpecEditions.Assess(Spec, _catalogue.CatalogueRef);
        CatalogueResolutionDiagnostics.Report(this, Spec, _catalogue.CatalogueRef, "portrayal");
    }

    /// <summary>
    /// Human-readable product description for info strings (e.g.
    /// "Navigational Warnings", "Marine Aids to Navigation").
    /// </summary>
    protected abstract string ProductDescription { get; }

    /// <summary>The parsed features from the dataset.</summary>
    protected abstract IReadOnlyList<TFeature> Features { get; }

    /// <summary>
    /// The dataset's information types, which a Lua catalogue's rules reach
    /// through the Part 9a host API (S-100 Part 9a §9a-14). Empty by default;
    /// products with information types override it.
    /// </summary>
    protected virtual IReadOnlyList<IS100InformationType> InformationTypes => [];

    /// <summary>
    /// The key of the dataset's sub-layer (<see cref="VectorSubLayer.LayerKey"/>).
    /// Defaults to the product name, e.g. <c>"S-124"</c>.
    /// </summary>
    protected virtual string LayerKey => Spec.Name;

    /// <summary>
    /// Whether the renderer frames the dataset by its drawn layer's extent,
    /// with the feature-geometry extent only as a fallback
    /// (<see cref="VectorPortrayalResult.FallbackGeographicExtent"/>), instead
    /// of the padded feature-geometry extent
    /// (<see cref="VectorPortrayalResult.GeographicExtent"/>). Defaults to
    /// <see langword="false"/>.
    /// </summary>
    protected virtual bool FrameByDrawnExtent => false;

    /// <inheritdoc />
    /// <remarks>
    /// Each GML subclass wraps its resident, already-parsed model in the
    /// matching <see cref="LoadedDatasetData"/> variant (e.g.
    /// <c>new S125DatasetData(_dataset)</c>) — no second parse.
    /// </remarks>
    public abstract LoadedDatasetData CreateLoadedData();

    /// <summary>
    /// The dataset's source document, for a catalogue whose XSLT rules are
    /// written against the encoding rather than the Part 9 §9-7 FeatureXML
    /// (an input-form workaround, design note hook H0, such as S-411's), or
    /// <see langword="null"/> (the default) when the product keeps none.
    /// </summary>
    protected virtual XDocument? SourceDocument => null;

    /// <summary>
    /// The ids of the features a render with <paramref name="context"/> leaves
    /// out. They are left out of the data view both engines read
    /// (<see cref="FilteredPortrayalDataView"/>), so the rules never see them,
    /// and a pick on that render doesn't find them
    /// (<see cref="VectorPortrayalResult.DrawnFeatures"/>). The default is none;
    /// S-124 returns its hidden parts and S-412 the warnings not in force.
    /// </summary>
    /// <param name="context">The render context, if any.</param>
    protected virtual IReadOnlySet<string> GetUndrawnFeatures(RenderContext? context) => NoFeatures;

    /// <summary>No feature ids, for <see cref="GetUndrawnFeatures"/>.</summary>
    protected static IReadOnlySet<string> NoFeatures { get; } = new HashSet<string>(StringComparer.Ordinal);

    private DrawnFeatureFilter<TFeature> DrawnWith(RenderContext? context)
    {
        var undrawn = GetUndrawnFeatures(context);
        return new DrawnFeatureFilter<TFeature>(this, Features, featureRef => !undrawn.Contains(featureRef));
    }

    /// <summary>
    /// Minimum extent padding in degrees. Default is 0.01; override for
    /// specs that need wider padding (e.g. S-421 uses 0.05).
    /// </summary>
    protected virtual double MinExtentPadding => 0.01;

    /// <summary>
    /// Whether this product's datasets are sparse overlays a renderer may draw
    /// directly every frame (<see cref="VectorPortrayalResult.PreferLiveDrawing"/>).
    /// Off by default; a product turns it on only when every dataset it can
    /// produce is small.
    /// </summary>
    protected virtual bool PreferLiveDrawing => false;

    /// <summary>
    /// Builds feature references for the pick UI. Override to expose
    /// xlink/information references as navigable links.
    /// </summary>
    protected virtual IReadOnlyList<FeatureReference> BuildFeatureReferences(TFeature feature) => [];

    /// <summary>
    /// Builds the navigational warning message for a feature, when the
    /// product carries warnings. Returns <c>null</c> by default; S-124
    /// overrides this for <c>NavwarnPart</c> features.
    /// </summary>
    protected virtual NavigationalWarningInfo? BuildNavigationalWarning(TFeature feature) => null;

    /// <summary>
    /// Builds the pick sections of a feature (<see cref="FeatureInfo.Sections"/>):
    /// by default its navigational warning (<see cref="BuildNavigationalWarning"/>),
    /// when it has one. Override to add a product's own sections, such as
    /// S-123's radio information (<see cref="RadioServiceSection"/>).
    /// </summary>
    /// <param name="feature">The picked feature.</param>
    protected virtual IReadOnlyList<PickSection> BuildPickSections(TFeature feature) =>
        BuildNavigationalWarning(feature) is { } warning ? [new NavigationalWarningSection(warning)] : [];

    /// <summary>
    /// Called before the pipeline runs. Return a non-null info string to
    /// suppress rendering (the dataset contributes no portrayal for this
    /// context, e.g. S-411 hides when the time slider is before the issue
    /// date); the returned text becomes the dataset's status line.
    /// </summary>
    protected virtual string? GetSuppressionInfo(RenderContext? context) => null;

    /// <summary>
    /// Builds portrayal from a second source that is merged with the
    /// product's own catalogue output — e.g. S-125, whose own catalogue portrays
    /// only AtoN status indications, supplements it with the S-101 AtoN rules.
    /// Returns <see langword="null"/> (the default) when the product has no
    /// supplemental portrayal. Called under the render gate.
    /// </summary>
    /// <param name="context">The render context (palette, mariner settings, ECDIS display state).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    protected virtual Task<SupplementalPortrayal?> BuildSupplementalPortrayalAsync(
        RenderContext? context, CancellationToken cancellationToken) =>
        Task.FromResult<SupplementalPortrayal?>(null);

    /// <summary>
    /// Builds the sub-layer's legend (<see cref="VectorSubLayer.Legend"/>) from
    /// the catalogue's assets, in the palette the sub-layer is drawn in, or
    /// returns <see langword="null"/> (the default) for no legend. Called under
    /// the render gate after the portrayal, so the catalogue's display mode and
    /// palette are the ones just drawn with.
    /// </summary>
    /// <param name="instructions">The drawing instructions just emitted.</param>
    /// <param name="legend">A legend builder over the catalogue's palette, symbols and line styles.</param>
    protected virtual IReadOnlyList<LegendEntry>? BuildLegend(
        IReadOnlyList<DrawingInstruction> instructions, CatalogueLegendBuilder legend) => null;

    /// <summary>
    /// The one-line caption shown with the legend, or <see langword="null"/>
    /// (the default) for none.
    /// </summary>
    protected virtual string? LegendCaption => null;

    /// <summary>
    /// Drawing instructions and their pre-resolved assets from a supplemental
    /// portrayal source (see <see cref="BuildSupplementalPortrayalAsync"/>).
    /// </summary>
    /// <param name="Instructions">
    /// Instructions referencing this dataset's features; drawn before the
    /// product's own catalogue instructions (drawing priority still orders them).
    /// </param>
    /// <param name="Palette">
    /// Colour palette resolving the supplemental instructions' colour tokens;
    /// it replaces the product palette, so it must also cover the tokens the
    /// product's own instructions use.
    /// </param>
    /// <param name="SymbolSvg">Resolves a supplemental symbol name to SVG, or <see langword="null"/>.</param>
    /// <param name="LineStyle">Resolves a supplemental line-style name, or <see langword="null"/>.</param>
    /// <param name="AreaFill">Resolves a supplemental area-fill name, or <see langword="null"/>.</param>
    /// <param name="Info">Optional extra status line for the dataset info string.</param>
    protected sealed record SupplementalPortrayal(
        IReadOnlyList<DrawingInstruction> Instructions,
        ColorPalette Palette,
        Func<string, string?> SymbolSvg,
        Func<string, LineStyle?> LineStyle,
        Func<string, AreaFill?> AreaFill,
        string? Info = null);

    /// <summary>
    /// Runs the catalogue's selected engine and any supplemental portrayal,
    /// returning the merged instructions and asset resolvers. The product's
    /// own catalogue wins asset-name lookups; the supplemental source fills
    /// the rest.
    /// </summary>
    private async Task<PortrayalOutput> PortrayAsync(RenderContext? context, CancellationToken cancellationToken)
    {
        var catalogue = Catalogue;
        context?.EcdisDisplay?.ApplyTo(catalogue);
        catalogue.ViewingGroups.SetDatasetFilter(context?.ViewingGroups);
        ApplyDisplayMode(catalogue, context);
        await catalogue.SwitchPaletteAsync(context?.Palette ?? PaletteType.Day, cancellationToken).ConfigureAwait(false);

        var engine = _engine ??= _profile.SelectEngine(catalogue);
        var workarounds = await MatchCatalogueWorkaroundsAsync(cancellationToken).ConfigureAwait(false);
        IVectorRuleExecutor executor;
        IEnumerable<string> featureTypes;

        // The features a render leaves out (S-124's hidden parts, S-412's
        // warnings not in force) are left out of the data view, so neither
        // engine's rules see them.
        var undrawn = GetUndrawnFeatures(context);
        if (engine.Engine == PortrayalRuleType.Xslt)
        {
            var view = FilteredPortrayalDataView.Without(GetDataView(workarounds, null), undrawn);
            var featureSource = workarounds.CreateInput(new PortrayalInput(view, SourceDocument)) ?? new FeatureXmlWriter(view);
            executor = new XsltRuleExecutor(featureSource, catalogue, engine.EntryRule);
            featureTypes = featureSource.FeatureTypesPresent;
        }
        else
        {
            var featureCatalogue = _featureCatalogueManager?.GetCatalogue(_featureCatalogueRef) ?? throw new InvalidOperationException(
                $"The {Spec.Name} portrayal catalogue is a Lua catalogue (S-100 Part 9a), whose rules need the feature catalogue, but none is available.");
            _luaView.Current = FilteredPortrayalDataView.Without(GetDataView(workarounds, featureCatalogue), undrawn);
            executor = _luaExecutor ??= CreateLuaExecutor(catalogue, engine.EntryRule, featureCatalogue, workarounds);
            featureTypes = Features.Where(f => !undrawn.Contains(f.Id)).Select(f => f.FeatureType).Distinct(StringComparer.OrdinalIgnoreCase);
        }

        var portrayalLayer = await new PortrayalPipeline()
            .ProcessAsync(executor, catalogue, context?.Mariner ?? MarinerSettings.Default, cancellationToken)
            .ConfigureAwait(false);
        var instructions = ((IVectorLayer)portrayalLayer).Instructions;
        if (engine.Engine == PortrayalRuleType.Xslt)
        {
            // The Lua executor runs the instruction transforms (H5) itself.
            foreach (var transform in workarounds.CreateTransforms(GetDataView(workarounds, null)))
                instructions = transform.Transform(instructions);
        }

        var prewarm = await CataloguePreWarm.ForInstructionsAsync(catalogue, instructions, cancellationToken).ConfigureAwait(false);

        var supplemental = await BuildSupplementalPortrayalAsync(context, cancellationToken).ConfigureAwait(false);
        if (supplemental is null)
        {
            return new PortrayalOutput(
                instructions,
                catalogue.ActivePalette,
                prewarm.ResolveSymbolSvg,
                prewarm.ResolveLineStyle,
                prewarm.ResolveAreaFill,
                prewarm.ResolveSymbolTitle,
                name => prewarm.ResolveSymbol(name)?.Geometry,
                featureTypes,
                null);
        }

        var merged = new List<DrawingInstruction>(supplemental.Instructions.Count + instructions.Count);
        merged.AddRange(supplemental.Instructions);
        merged.AddRange(instructions);
        return new PortrayalOutput(
            merged,
            supplemental.Palette,
            name => prewarm.ResolveSymbolSvg(name) ?? supplemental.SymbolSvg(name),
            name => prewarm.ResolveLineStyle(name) ?? supplemental.LineStyle(name),
            name => prewarm.ResolveAreaFill(name) ?? supplemental.AreaFill(name),
            prewarm.ResolveSymbolTitle,
            name => prewarm.ResolveSymbol(name)?.Geometry,
            featureTypes,
            supplemental.Info);
    }

    /// <summary>
    /// The portrayal workarounds that shape the dataset's portrayal (design
    /// note §6), for diagnostics and the cache key. By default those matched
    /// for the product's catalogue (<see cref="MatchCatalogueWorkaroundsAsync"/>);
    /// a product with a supplemental pass over another catalogue (S-125)
    /// reports that pass's set too.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched set.</returns>
    /// <exception cref="PortrayalCatalogueLoadException">The catalogue has no single entry rule.</exception>
    public virtual ValueTask<PortrayalWorkaroundSet> GetPortrayalWorkaroundsAsync(CancellationToken cancellationToken = default) =>
        MatchCatalogueWorkaroundsAsync(cancellationToken);

    /// <summary>
    /// The workarounds matched for the catalogue that draws the dataset:
    /// matched once per catalogue, on first use, and applied to it (the H1
    /// overlay). Lists the applied workarounds and why the others don't apply.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched set.</returns>
    /// <exception cref="PortrayalCatalogueLoadException">The catalogue has no single entry rule.</exception>
    protected async ValueTask<PortrayalWorkaroundSet> MatchCatalogueWorkaroundsAsync(CancellationToken cancellationToken = default)
    {
        if (_workarounds is { } matched)
            return matched;

        var catalogue = Catalogue;
        var engine = _engine ??= _profile.SelectEngine(catalogue);
        // An XSLT catalogue doesn't load the feature catalogue (see GetDataView).
        var featureCatalogue = engine.Engine == PortrayalRuleType.Lua
            ? _featureCatalogueManager?.GetCatalogue(_featureCatalogueRef)
            : null;
        var set = await _profile.MatchWorkaroundsAsync(catalogue, featureCatalogue, cancellationToken).ConfigureAwait(false);
        // A catalogue swap (SetDeclaredEdition) during the match leaves the new
        // catalogue to match on its own first use.
        if (ReferenceEquals(catalogue, _catalogue))
            _workarounds = set;
        return set;
    }

    // The dataset's data view, after the workarounds' decorators, built once
    // per catalogue. The Lua engine needs association codes, which the GML
    // view resolves from the feature catalogue; FeatureXML writes only roles,
    // so an XSLT catalogue doesn't load the feature catalogue for it.
    private IPortrayalDataView GetDataView(PortrayalWorkaroundSet workarounds, FeatureCatalogue? associationBindings) =>
        _dataView ??= workarounds.Decorate(new GmlPortrayalDataView(Features, InformationTypes, associationBindings));

    // The Lua executor is built once per catalogue; each render's provider
    // reads the view that render set (filtered by its undrawn features).
    private LuaRuleExecutor CreateLuaExecutor(
        VectorPortrayalCatalogue catalogue, PortrayalRule entryRule, FeatureCatalogue featureCatalogue, PortrayalWorkaroundSet workarounds)
    {
        var luaEngine = _luaEngine ?? throw new InvalidOperationException(
            $"The {Spec.Name} portrayal catalogue is a Lua catalogue (S-100 Part 9a), but no Lua engine was supplied.");

        return new LuaRuleExecutor(
            luaEngine,
            catalogue,
            _luaView.CreateFactory(featureCatalogue, workarounds.PreludeScripts),
            Spec.Name,
            workarounds.ApplyContextParameters(_profile.ContextParameterBindings),
            transforms: workarounds.CreateTransforms(GetDataView(workarounds, featureCatalogue)),
            entryFileName: entryRule.FileName);
    }

    // Hands each render's view to the Lua providers the cached executor creates.
    private sealed class RenderViewSlot
    {
        public IPortrayalDataView? Current { get; set; }

        public ILuaDataProviderFactory CreateFactory(FeatureCatalogue featureCatalogue, IReadOnlyList<string> postLoadScripts) =>
            new Factory(this, featureCatalogue, postLoadScripts);

        private sealed class Factory(RenderViewSlot slot, FeatureCatalogue featureCatalogue, IReadOnlyList<string> postLoadScripts)
            : ILuaDataProviderFactory
        {
            public ILuaDataProvider Create(MarinerSettings mariner) =>
                new PortrayalLuaDataProviderFactory(
                    slot.Current ?? throw new InvalidOperationException("No data view was set for the render."),
                    featureCatalogue,
                    postLoadScripts).Create(mariner);
        }
    }

    private sealed record PortrayalOutput(
        IReadOnlyList<DrawingInstruction> Instructions,
        ColorPalette Palette,
        Func<string, string?> SymbolSvg,
        Func<string, LineStyle?> LineStyle,
        Func<string, AreaFill?> AreaFill,
        Func<string, string?> SymbolTitle,
        Func<string, SymbolGeometry?> SymbolGeometry,
        IEnumerable<string> FeatureTypes,
        string? SupplementalInfo);

    /// <summary>
    /// Appends spec-specific lines to the info string. Override to add
    /// counts like "Information types: N".
    /// </summary>
    protected virtual string BuildInfoSuffix() => string.Empty;

    /// <summary>The portrayal catalogue for this processor, chosen by <see cref="SetDeclaredEdition"/>.</summary>
    /// <exception cref="InvalidOperationException">The subclass hasn't called <see cref="SetDeclaredEdition"/> yet.</exception>
    protected VectorPortrayalCatalogue Catalogue => _catalogue
        ?? throw new InvalidOperationException($"{GetType().Name} must call SetDeclaredEdition from its constructor.");

    /// <summary>The feature catalogue decoder, if available.</summary>
    protected FeatureCatalogueDecoder? Decoder => _decoder;

    /// <inheritdoc />
    public string? ResolveListedValueDefinition(string attributeCode, string rawValue) =>
        _decoder?.ResolveListedValueDefinition(attributeCode, rawValue);

    /// <summary>The dataset file name.</summary>
    protected string FileName => _fileName;

    /// <inheritdoc/>
    public async Task<VectorPortrayalResult> BuildVectorPortrayalAsync(RenderContext? context = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await _renderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var suppressedInfo = GetSuppressionInfo(context);
            if (suppressedInfo is not null)
            {
                return new VectorPortrayalResult
                {
                    SubLayers = Array.Empty<VectorSubLayer>(),
                    Palette = Catalogue.ActivePalette,
                    GeometryProvider = new FeatureGeometryProvider<TFeature>(Features),
                    Product = Spec.Name,
                    Spec = Spec,
                    SourceDatasetId = _fileName,
                    Info = suppressedInfo,
                    GeographicExtent = ComputeGeographicExtent(),
                    DrawnFeatures = DrawnWith(context),
                };
            }

            var output = await PortrayAsync(context, cancellationToken).ConfigureAwait(false);
            var instructions = output.Instructions;

            Console.WriteLine($"[{Spec.Name.Replace("-", "")}] {_fileName}: {Features.Count} features, "
                + $"{instructions.Count} drawing instructions");

            var suffix = BuildInfoSuffix();
            var info = $"{Spec.Name} {ProductDescription} — {_fileName}\n"
                + $"Features: {Features.Count} ({string.Join(", ", output.FeatureTypes)})\n"
                + (suffix.Length > 0 ? suffix + "\n" : "")
                + (output.SupplementalInfo is { Length: > 0 } extra ? extra + "\n" : "")
                + $"Drawing instructions: {instructions.Count}";

            var subLayer = new VectorSubLayer
            {
                LayerKey = LayerKey,
                LayerName = $"{Spec.Name}: {_fileName}",
                Instructions = instructions,
                // S-98 cross-dataset plane assignment per design note §3 / §4.2.
                // PR-L1 ships default planes only — no IC override, no per-feature
                // filter (TBD-5). The plane is resolved through the active
                // default-plane authority via the injected provider.
                Plane = _authorityProvider.Current.GetDefaultPlane(Spec.Name),
                WithinPlanePriority = 0,
                Legend = BuildLegend(instructions, new CatalogueLegendBuilder(output.Palette, output.SymbolSvg, output.LineStyle, output.AreaFill)),
                LegendCaption = LegendCaption,
            };

            return new VectorPortrayalResult
            {
                SubLayers = new[] { subLayer },
                Palette = output.Palette,
                GeometryProvider = new FeatureGeometryProvider<TFeature>(Features),
                Product = Spec.Name,
                Spec = Spec,
                SourceDatasetId = _fileName,
                ContentScope = await GetContentScopeAsync(cancellationToken).ConfigureAwait(false),
                Info = info,
                SymbolScale = context?.SymbolScale ?? 1.0,
                TextScale = context?.TextScale ?? 1.0,
                SymbolProvider = output.SymbolSvg,
                SymbolTitleProvider = output.SymbolTitle,
                SymbolGeometryProvider = output.SymbolGeometry,
                CatalogueSymbols = new CatalogueSymbolSet(Catalogue),
                AreaFillProvider = output.AreaFill,
                LineStyleProvider = output.LineStyle,
                GeographicExtent = FrameByDrawnExtent ? null : ComputeGeographicExtent(),
                FallbackGeographicExtent = FrameByDrawnExtent ? ComputeGeographicExtent() : null,
                PreferLiveDrawing = PreferLiveDrawing,
                DrawnFeatures = DrawnWith(context),
            };
        }
        finally
        {
            _renderGate.Release();
        }
    }

    /// <summary>
    /// Renders this dataset to a standalone <see cref="SKBitmap"/> through the
    /// headless, backend-agnostic Skia vector core
    /// (<see cref="VectorSceneBuilder"/> → <see cref="SkiaDisplayListRenderer"/>),
    /// bypassing Mapsui entirely. This is the vector analogue of the direct-Skia
    /// coverage renderer and the basis for a headless tile-serving API.
    /// </summary>
    /// <param name="widthPixels">Output bitmap width in pixels.</param>
    /// <param name="heightPixels">Output bitmap height in pixels.</param>
    /// <param name="context">Optional render context (palette, symbol/text scale, ECDIS display settings).</param>
    /// <param name="background">Optional background fill; defaults to opaque white.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A newly allocated bitmap owned by the caller.</returns>
    /// <remarks>
    /// Tiled-symbol pattern area-fills are rasterised through
    /// <see cref="EncDotNet.S100.Renderers.Skia.SkiaSvgRasterizer.RasterizePatternTile"/> and tiled across
    /// the polygon, anchored to a global world-space origin so adjacent
    /// polygons sharing a pattern align seamlessly. Unlike the Mapsui path,
    /// the headless renderer does not perform NetTopologySuite
    /// priority-clipping of overlapping patterns or land-occlusion, so
    /// patterns may visibly bleed across opaque overlay fills. The viewport
    /// is auto-fitted to the dataset extent and padded to the output aspect
    /// ratio.
    /// </remarks>
    public async Task<SKBitmap> RenderHeadlessAsync(
        int widthPixels,
        int heightPixels,
        RenderContext? context = null,
        RgbaColor? background = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(widthPixels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(heightPixels);
        cancellationToken.ThrowIfCancellationRequested();

        var bg = background ?? new RgbaColor(255, 255, 255, 255);

        // Honour the same pre-render gate as the Mapsui path (e.g. S-411
        // time-window suppression). When the gate fires, the dataset
        // contributes no portrayal for this context, so emit a blank
        // background-filled bitmap rather than rendering stale content.
        if (GetSuppressionInfo(context) is not null)
            return HeadlessVectorRenderer.RenderBlank(widthPixels, heightPixels, bg);

        var output = await PortrayAsync(context, cancellationToken).ConfigureAwait(false);

        var geometryProvider = new FeatureGeometryProvider<TFeature>(Features);

        return HeadlessVectorRenderer.Render(
            output.Instructions,
            geometryProvider,
            output.Palette,
            symbolProvider: output.SymbolSvg,
            lineStyleProvider: output.LineStyle,
            symbolScale: context?.SymbolScale ?? 1.0,
            textScale: context?.TextScale ?? 1.0,
            widthPixels: widthPixels,
            heightPixels: heightPixels,
            background: bg,
            areaFillProvider: output.AreaFill,
            hiddenCategories: context?.HiddenInstructionCategories
                ?? DrawingInstructionCategory.None,
            basemap: context?.Basemap ?? BasemapKind.None,
            viewport: context?.Viewport);
    }

    /// <summary>
    /// Applies the context's explicit S-100 Part 9 §11.7 display-mode
    /// selection to the catalogue, when set and declared. Called after
    /// <see cref="EcdisDisplayExtensions.ApplyTo"/> so an explicit spec-native
    /// mode id (e.g. an S-411 concentration / stage-of-development /
    /// navigational selection) wins over the ECDIS-category-derived mode. A
    /// null or undeclared id leaves the catalogue's current mode untouched.
    /// </summary>
    private static void ApplyDisplayMode(VectorPortrayalCatalogue catalogue, RenderContext? context)
    {
        var modeId = context?.DisplayModeId;
        if (string.IsNullOrEmpty(modeId))
            return;

        var canonical = catalogue.DisplayModes.DeclaredModeIds
            .FirstOrDefault(id => string.Equals(id, modeId, StringComparison.OrdinalIgnoreCase));
        if (canonical is not null)
            catalogue.DisplayModes.SetActive(canonical);
    }

    /// <inheritdoc/>
    public IReadOnlyCollection<string> DeclaredDisplayModeIds => Catalogue.DisplayModes.DeclaredModeIds;

    /// <inheritdoc/>
    public FeatureInfo? GetFeatureInfo(string featureRef)
    {
        var feature = Features.FirstOrDefault(f =>
            string.Equals(f.Id, featureRef, StringComparison.OrdinalIgnoreCase));
        return feature is null ? null : BuildFeatureInfo(feature);
    }

    /// <inheritdoc/>
    public FeatureInfo? GetFeatureInfoAt(int ordinal)
    {
        if (ordinal < 0 || ordinal >= Features.Count)
            return null;
        return BuildFeatureInfo(Features[ordinal]);
    }

    /// <inheritdoc/>
    public S100FeatureGeometry? GetFeatureGeometryAt(int ordinal)
    {
        if (ordinal < 0 || ordinal >= Features.Count)
            return null;
        var feature = Features[ordinal];
        return new S100FeatureGeometry
        {
            Primitive = feature.GeometryType,
            Points = feature.Points,
            Curves = feature.Curves,
            ExteriorRing = feature.ExteriorRing,
            InteriorRings = feature.InteriorRings,
        };
    }

    /// <inheritdoc/>
    public virtual NavigationalWarningInfo? GetNavigationalWarningMessage() => null;

    /// <inheritdoc/>
    public IReadOnlyList<NavigationalWarningFeature> GetNavigationalWarnings()
    {
        List<NavigationalWarningFeature>? warnings = null;
        for (int i = 0; i < Features.Count; i++)
        {
            var feature = Features[i];
            if (BuildNavigationalWarning(feature) is { } warning)
                (warnings ??= []).Add(new NavigationalWarningFeature(feature.Id, i, warning));
        }
        return warnings ?? [];
    }

    /// <inheritdoc/>
    public IReadOnlyList<FeatureGeometryHit> HitTestFeatures(
        double latitude, double longitude, double radiusMeters) =>
        FeatureHitTester.HitTest(Features, latitude, longitude, radiusMeters);

    /// <inheritdoc/>
    public IEnumerable<FeatureSummary> EnumerateFeatures()
    {
        for (int i = 0; i < Features.Count; i++)
        {
            var feature = Features[i];
            yield return new FeatureSummary
            {
                FeatureRef = feature.Id,
                Ordinal = i,
                FeatureType = feature.FeatureType,
                FeatureTypeName = _decoder?.ResolveFeatureTypeName(feature.FeatureType),
            };
        }
    }

    /// <summary>
    /// Runs the product's normative rule pack
    /// (<see cref="ValidateDataset"/>) and appends the axis-order finding
    /// (<see cref="AxisOrderFindings"/>) for <see cref="AxisOrder"/>. The
    /// report is computed once and cached. Returns <c>null</c> when the
    /// product has no rule pack and the reader ran no axis-order check.
    /// </summary>
    public ValidationReport? Validate()
    {
        if (!_validationCached)
        {
            _validationReport = AxisOrderFindings.Append(ValidateDataset(), AxisOrder, Spec.Name);
            _validationCached = true;
        }

        return _validationReport;
    }

    private bool _validationCached;
    private ValidationReport? _validationReport;

    /// <summary>
    /// Runs the product's rule pack, or returns <c>null</c> when the product
    /// has none. Called once by <see cref="Validate"/>, which caches the
    /// result.
    /// </summary>
    /// <remarks>
    /// Overrides should typically delegate to
    /// <c>ValidationRunner.Run(...)</c> so that an
    /// <see cref="System.InvalidOperationException"/> from the typed
    /// projection (e.g. an empty dataset) surfaces as an empty report rather
    /// than propagating out of <see cref="Validate"/>.
    /// </remarks>
    protected virtual ValidationReport? ValidateDataset() => null;

    /// <summary>
    /// The context for the product's rule pack, with the feature catalogue's
    /// association bindings (<see cref="ValidationContext.AssociationBindings"/>)
    /// when the dataset declares the major edition the catalogue describes.
    /// Another major edition may bind other associations, so checking against
    /// it would report valid data.
    /// </summary>
    protected ValidationContext CreateValidationContext()
    {
        var catalogue = Spec.Edition == default ? null : _featureCatalogueManager?.GetCatalogue(_featureCatalogueRef);
        var describesDataset = catalogue is not null
            && SpecVersion.TryParse(catalogue.VersionNumber, out var edition)
            && edition.Major == Spec.Edition.Major;
        return new ValidationContext { AssociationBindings = describesDataset ? catalogue : null };
    }

    private FeatureInfo BuildFeatureInfo(TFeature feature)
    {
        var attributes = FeatureInfoBuilder.Build(
            feature.Attributes,
            _decoder);

        var references = BuildFeatureReferences(feature);

        return new FeatureInfo
        {
            FeatureRef = feature.Id,
            FeatureType = feature.FeatureType,
            FeatureTypeName = _decoder?.ResolveFeatureTypeName(feature.FeatureType),
            Attributes = attributes,
            References = references,
            Sections = BuildPickSections(feature),
        };
    }

    /// <summary>
    /// Computes the padded geographic extent (lat / lon degrees) of all
    /// features. The Mapsui renderer projects this to Spherical Mercator;
    /// keeping it Mapsui-free lets the headless path share the same bounds.
    /// Derives from the memoized raw envelope, so repeated renders do not
    /// re-scan every coordinate (issue #467, WS1).
    /// </summary>
    protected GeographicBounds ComputeGeographicExtent()
    {
        var env = _rawEnvelope ??= ComputeRawEnvelope();
        if (!env.Any) return new GeographicBounds(0, 0, 0, 0);

        var pad = MinExtentPadding;
        var latPad = Math.Max(pad, (env.MaxLat - env.MinLat) * 0.1);
        var lonPad = Math.Max(pad, (env.MaxLon - env.MinLon) * 0.1);
        return new GeographicBounds(
            env.MinLon - lonPad,
            env.MinLat - latPad,
            env.MaxLon + lonPad,
            env.MaxLat + latPad);
    }

    /// <inheritdoc/>
    public DatasetMetadata Metadata => _metadata ??= BuildMetadata();

    /// <summary>
    /// Builds the lightweight <see cref="DatasetMetadata"/> for this dataset
    /// from the already-parsed features — declared spec plus the raw
    /// (unpadded) geographic envelope. Shares the single feature scan with
    /// <see cref="ComputeGeographicExtent"/> so no extra parse or coordinate
    /// walk is incurred (issue #467, WS1).
    /// </summary>
    private DatasetMetadata BuildMetadata()
    {
        var env = _rawEnvelope ??= ComputeRawEnvelope();
        return new DatasetMetadata
        {
            Spec = Spec,
            Extent = env.Any
                ? new BoundingBox(env.MinLat, env.MinLon, env.MaxLat, env.MaxLon)
                : null,
            TimeCoverage = TimeCoverage,
        };
    }

    /// <summary>
    /// The time the dataset's content covers, for <see cref="Metadata"/>, or
    /// <c>null</c> (the default) for none. S-412 reports its warnings' span.
    /// </summary>
    protected virtual TimeCoverage? TimeCoverage => null;

    /// <summary>
    /// Scans every feature's coordinates once to produce the raw (unpadded)
    /// WGS-84 envelope. Memoized by callers into <see cref="_rawEnvelope"/>.
    /// </summary>
    private RawEnvelope ComputeRawEnvelope()
    {
        double minLon = double.MaxValue, minLat = double.MaxValue;
        double maxLon = double.MinValue, maxLat = double.MinValue;
        bool any = false;

        void Expand(double lat, double lon)
        {
            any = true;
            if (lat < minLat) minLat = lat;
            if (lat > maxLat) maxLat = lat;
            if (lon < minLon) minLon = lon;
            if (lon > maxLon) maxLon = lon;
        }

        foreach (var feature in Features)
        {
            foreach (var (lat, lon) in feature.Points) Expand(lat, lon);
            foreach (var curve in feature.Curves)
                foreach (var (lat, lon) in curve) Expand(lat, lon);
            foreach (var (lat, lon) in feature.ExteriorRing) Expand(lat, lon);
        }

        return new RawEnvelope(minLat, minLon, maxLat, maxLon, any);
    }

    /// <summary>
    /// Raw (unpadded) WGS-84 envelope of a dataset's features. <see cref="Any"/>
    /// is <see langword="false"/> when no feature carried coordinates. A
    /// reference type so the unsynchronized <c>??=</c> memoization publishes it
    /// via an atomic reference write — concurrent readers never observe a torn
    /// multi-field value (issue #467, WS1).
    /// </summary>
    private sealed record RawEnvelope(
        double MinLat, double MinLon, double MaxLat, double MaxLon, bool Any);
}
