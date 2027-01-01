using System.Text;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Features;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Caching;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Xslt;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Renderers.Skia.Scene;
using EncDotNet.S100.Rendering.Scene;
using EncDotNet.S100.Scripting;
using EncDotNet.S100.Validation;
using SkiaSharp;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// <see cref="IDatasetProcessor"/> for IHO S-101 Electronic Navigational Chart
/// cells (S-100 Part 10a ISO 8211 encoding), portrayed through the S-101
/// Part 9A Lua portrayal catalogue. Also serves S-401 Inland ENC, which shares
/// the encoding and portrayal model, by constructing it with
/// <c>spec: "S-401"</c> so it resolves the S-401 catalogues.
/// </summary>
/// <remarks>
/// <para>
/// Normally created through the <see cref="S100Products.S101"/> /
/// <see cref="S100Products.S401"/> registrations, or through
/// a <c>DatasetPipelineFactory.CreateS101ProcessorWithUpdates</c> overload to fold
/// a base cell's in-set sequential updates in before portrayal (the outcome is
/// reported by <see cref="UpdateReport"/>).
/// </para>
/// <para>
/// Renders are serialized per processor, and the unfiltered Lua rule output
/// is cached by the inputs that change it, so a display-category, viewing-group
/// or display-plane change only re-filters it. A host may inject a shared
/// <see cref="IPortrayalInstructionCache"/> so a freshly opened processor for a
/// previously portrayed cell can skip the Lua run; otherwise a per-processor
/// in-memory cache is used.
/// </para>
/// </remarks>
public sealed class S101DatasetProcessor : IDatasetProcessor, IDepthAdjustableProcessor, IVectorPortrayalSource, IVectorCellSummary, IHeadlessImageRenderer, ILoadedDatasetProjection, IChartDepthCell, IClearanceAdjustmentSource, IRuleTraceSource, IDateDependentDatasetProcessor, ICatalogueEditionProcessor, IPortrayalWorkaroundSource
{
    private readonly S101Dataset _dataset;
    private readonly S101UpdateReport? _updateReport;
    private readonly PortrayalCatalogueProvider _provider;
    private readonly VectorPortrayalCatalogue _catalogue;
    private readonly PortrayalCatalogueManager _catalogueManager;
    private readonly ILuaEngine _luaEngine;
    private readonly FeatureCatalogueManager _featureCatalogueManager;
    private readonly string _fileName;

    // Resolves the textual content of external text files named by
    // `fileReference` attributes (S-101 FC, alias TXTDSC / NTXTDS) from the
    // dataset's exchange-set asset source, so the pick / object-info path can
    // surface the referenced text (e.g. Caution Area, Tidal Stream Panel
    // Data). Null when the dataset was opened from a bare stream with no
    // resolvable support-file location.
    private readonly Func<string, string?>? _externalTextResolver;

    // Deterministic per-dataset scope prepended to the portrayal cache key when
    // forming the (Mapsui-side) pattern-clip cache key. Encodes dataset content
    // (SHA-256) + name + edition + CRS so the resulting clip key is globally
    // unique and self-invalidating. The Mapsui renderer appends its own
    // algorithm / serialization-format qualifiers. Constant for the lifetime of
    // this processor.
    private readonly string _patternClipScope;

    // Lowercase hex SHA-256 of the raw dataset bytes (including any applied
    // updates), used as the dataset-scoped prefix in the process-shared
    // pattern-clip cache scope key. Computed once during ctor.
    private readonly string _datasetContentHash;

    private Dictionary<long, EncDotNet.S100.Pipelines.Vector.Feature>? _featureIndex;
    private (CellRank? Rank, IReadOnlyList<CoverageArea> Coverage)? _cellExtent;
    private VectorCellSummary? _cellSummary;
    private IReadOnlyList<SoundingDatumArea>? _soundingDatums;
    private IReadOnlyList<SoundingDatumArea>? _dataDatums;
    private Dictionary<long, S101FeatureRecord>? _featureRecords;
    private FeatureCatalogueDecoder? _decoder;
    private bool _decoderLoaded;
    private ValidationReport? _validationReport;
    private bool _validationCached;

    // Serializes RenderAsync. The processor holds a single long-lived
    // S-101 portrayal catalogue whose palette / display-mode / viewing-
    // group / display-plane state is mutated at the top of every render
    // and then read throughout the pipeline and renderer. The viewer
    // fires re-renders re-entrantly (fire-and-forget) on settings
    // changes, so renders must not overlap on that shared state or on
    // the portrayal-instruction cache below.
    private readonly SemaphoreSlim _renderGate = new(1, 1);

    // Recommendation #1: single-entry cache of the unfiltered Lua rule output,
    // keyed by the inputs that actually change it (see
    // BuildRuleOutputCacheKey); display filters are re-applied per render.
    // Guarded by _renderGate.
    private string? _cachedPortrayalKey;

    // Chart-wide water level adjustment (#1132): the adjusted display lists
    // most recently used first, keyed by the rule key and the adjustment, so
    // two maps at two times (split map step 3) each keep theirs and the depth
    // re-portrayal doesn't re-run on every render. Memory only; guarded by
    // _renderGate.
    private readonly List<(string Key, S101DepthAdjustmentPortrayal.Result? Result)> _adjustedPortrayals = [];

    // The adjusted display list last drawn, or null when the last draw was
    // charted: what ClearancesIn counts.
    private volatile S101DepthAdjustmentPortrayal.Result? _lastAdjusted;

    /// <summary>How many adjusted display lists <see cref="_adjustedPortrayals"/> keeps.</summary>
    internal const int AdjustedPortrayalCapacity = 4;

    private IReadOnlyList<DrawingInstruction>? _cachedPortrayalInstructions;

    // Cross-load cache of the unfiltered rule output. The
    // single-slot _cachedPortrayalInstructions above only helps re-renders of
    // this already-open processor; this shared cache (an InMemory LRU by
    // default, or a process-global DiskPortrayalInstructionCache when the host
    // injects one) lets a *fresh* processor for a previously-portrayed cell skip
    // the multi-second MoonSharp Part 9A Lua run entirely. The key is fully
    // qualified with the portrayal-content hash (see GetPortrayalContentHashAsync) so
    // a change to the dataset bytes, the feature / portrayal catalogue content
    // (including CLI / settings overrides and bundled Lua rules), or the
    // pipeline / VM assemblies yields a miss and a recompute. Guarded by
    // _renderGate.
    private readonly IPortrayalInstructionCache _instructionCache;

    // Distinct time intervals of the cached charted rule output
    // (IDateDependentDatasetProcessor). They depend on the mariner settings
    // only, not on a map's time or water level.
    private volatile IReadOnlyList<PortrayalTimeInterval> _portrayalTimeIntervals = [];

    // Each feature's highest drawing priority in the charted rule output under
    // the display settings, before a map's time filter or water level: what a
    // host without a render result reads (identify, Object Information opened
    // by reference). A render's own priorities go with its result
    // (DrawnFeatures). Null until portrayed.
    private volatile IReadOnlyDictionary<string, int>? _chartedDrawingPriorities;

    // Memoized portrayal-content hash forming the cross-load instruction-cache
    // key prefix (and strengthening the pattern-clip key). Computed once on
    // first render and reused; constant for the lifetime of this processor.
    private string? _portrayalContentHash;

    // Bump when the portrayal-content hash composition changes (e.g. a new
    // input is folded in) so previously persisted instruction-cache entries are
    // treated as stale rather than reused under a now-incompatible key.
    private const int PortrayalContentFormatVersion = 2;

    /// <inheritdoc />
    public IReadOnlyList<PortrayalTimeInterval> PortrayalTimeIntervals => _portrayalTimeIntervals;

    /// <summary>
    /// Number of renders served from the portrayal-instruction cache
    /// (the ~2.4 s Lua pipeline was skipped). Exposed for tests.
    /// </summary>
    internal int PortrayalCacheHits { get; private set; }

    /// <summary>
    /// Number of renders that ran the full portrayal pipeline (cache
    /// miss). Exposed for tests.
    /// </summary>
    internal int PortrayalCacheMisses { get; private set; }

    /// <summary>
    /// Number of renders whose post-pipeline instruction list was served from
    /// the shared cross-load instruction cache (the MoonSharp Part 9A Lua run
    /// was skipped — e.g. a fresh processor re-opening a previously-portrayed
    /// cell). Exposed for tests.
    /// </summary>
    internal long SharedInstructionCacheHits => _instructionCache.Hits;

    /// <summary>
    /// Number of times the water level adjustment re-portrayed the depth
    /// features (S-98 Appendix D), that is renders whose adjusted display list
    /// wasn't cached. Exposed for tests.
    /// </summary>
    internal int DepthAdjustmentPasses { get; private set; }

    // Canonical "no filter" ECDIS state used when a render supplies no
    // EcdisDisplay. Category.All maps to a null display mode (every
    // viewing group visible) with no hidden VGs or planes, matching the
    // fresh-catalogue default — so normalizing null to this changes no
    // behaviour but keeps catalogue state a deterministic function of
    // the cache key.
    private static readonly EcdisDisplaySettings UnfilteredEcdisDisplay =
        new() { Category = EcdisDisplayCategory.All };

    /// <summary>
    /// Default catalogue spec for this processor: S-101 ENC.
    /// </summary>
    internal const string DefaultSpec = "S-101";

    /// <summary>
    /// The product spec whose Feature/Portrayal Catalogues this processor
    /// resolves, and which it stamps on its portrayal output. S-401 (inland
    /// ENC) shares the S-100 Part 10a ISO 8211 encoding and the Part 9A Lua
    /// portrayal model with S-101, so it reuses this processor with its own
    /// catalogues rather than cloning the pipeline.
    /// </summary>
    private readonly string _catalogueSpec;

    // The product's portrayal profile (its workarounds), and the set matched
    // for the catalogue on first use: the S-101 workarounds match without
    // reading the catalogue (S101PortrayalWorkarounds), so synchronously.
    private readonly PortrayalProfile _profile;
    private PortrayalWorkaroundSet? _workarounds;

    /// <summary>
    /// Lower-case, hyphen-free spec used to prefix this processor's vector
    /// sub-layer keys (<c>s101.areas</c> / <c>s101.linework</c> for S-101,
    /// <c>s401.*</c> for inland ENC).
    /// </summary>
    private string LayerKeyPrefix =>
        _catalogueSpec.Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();

    /// <inheritdoc/>
    public SpecRef Spec { get; }

    /// <summary>
    /// The bundled catalogue edition chosen to draw this chart, the edition it
    /// declares, and why (the host's <see cref="CatalogueEditions"/> policy, or
    /// the latest edition when it set none). A custom catalogue registered for
    /// a kind draws instead of the chosen edition for that kind.
    /// </summary>
    public CatalogueEditionChoice CatalogueEdition { get; }

    /// <summary>
    /// How many attribute values the chart's own edition defines and the
    /// edition that draws it doesn't, for a chart converted forward
    /// (<see cref="CatalogueEditionChoice.IsConverted"/>): values such as
    /// <c>categoryOfRestrictedArea</c> 21, which S-101 FC 2.1.0 removed, that
    /// the portrayal leaves out (design note <c>catalogue-versions-ux.md</c>
    /// D7, D9). 0 when the chart isn't converted or its edition's catalogue
    /// isn't bundled. Counted on first read, over every feature and
    /// information record; the pick report marks each such value
    /// <see cref="PickAttribute.IsNotInEdition"/>.
    /// </summary>
    public int ValuesNotInEdition =>
        LazyInitializer.EnsureInitialized(ref _valuesNotInEdition, () => new Lazy<int>(CountValuesNotInEdition)).Value;

    private Lazy<int>? _valuesNotInEdition;

    private int CountValuesNotInEdition()
    {
        EnsureDecoder();
        return _decoder is { } decoder && ChartEditionDecoder() is { } chart
            ? S101PickReport.CountNotInEdition(_dataset.Document, decoder, chart)
            : 0;
    }

    // The FeatureCatalogueManager / PortrayalCatalogueManager slots the chosen
    // catalogues are read from (CatalogueEditions.Select).
    private readonly SpecRef _featureCatalogueRef;
    private readonly SpecRef _portrayalCatalogueRef;

    private DatasetMetadata? _metadata;

    /// <inheritdoc/>
    /// <remarks>
    /// Derived once from the already-parsed <see cref="S101Dataset"/> (folding
    /// its spatial records into the extent); no second parse is incurred
    /// (issue #467, WS1).
    /// </remarks>
    public DatasetMetadata Metadata => _metadata ??= _dataset.ReadMetadata();

    /// <inheritdoc />
    public LoadedDatasetData CreateLoadedData() =>
        new S101DatasetData(_dataset, _externalTextResolver)
        {
            Alerts = AlertPortrayal,
            DrawingPriority = ChartedDrawingPriority,
        };

    /// <inheritdoc />
    public Task<LuaFeatureTrace?> TraceFeatureAsync(
        string featureReference, ILuaEngine traceEngine, MarinerSettings mariner, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(traceEngine);
        ArgumentNullException.ThrowIfNull(mariner);
        if (_featureCatalogueManager.GetCatalogue(_featureCatalogueRef) is not { } fc)
            return Task.FromResult<LuaFeatureTrace?>(null);

        // Its own executor and Lua state: the render path's state and caches
        // are left alone, and the catalogue is only read for its rule text.
        var executor = S101LuaPortrayal.CreateRuleExecutor(_luaEngine, _dataset, _catalogue, fc, workarounds: Workarounds(fc));
        return RuleTrace.TraceAsync(
            ct => executor.OpenTraceSessionAsync(traceEngine, mariner, ct), featureReference, cancellationToken);
    }

    // The rule executor for the engine the catalogue's rule files call for
    // (S-100 Part 9 / Part 9a): the S-101 Lua executor for the bundled
    // catalogues, the XSLT executor over the Part 9 FeatureXML of the S-101 data view otherwise.
    private IVectorRuleExecutor CreateRuleExecutor(FeatureCatalogue featureCatalogue)
    {
        var selection = _catalogue.SelectEngine();
        var workarounds = Workarounds(featureCatalogue);
        return selection.Engine == PortrayalRuleType.Lua
            ? S101LuaPortrayal.CreateRuleExecutor(_luaEngine, _dataset, _catalogue, featureCatalogue, workarounds: workarounds)
            : new XsltRuleExecutor(
                new FeatureXmlWriter(workarounds.Decorate(new S101PortrayalDataView(_dataset, featureCatalogue))),
                _catalogue,
                selection.EntryRule);
    }

    // The profile's workarounds, matched once against the catalogue (design
    // note §6). The S-101 ones read no catalogue file, so they match synchronously.
    private PortrayalWorkaroundSet Workarounds(FeatureCatalogue featureCatalogue)
    {
        if (_workarounds is { } matched)
            return matched;

        var set = PortrayalWorkaroundSet.Match(_profile.Workarounds, PortrayalWorkaroundContext.For(_catalogue, featureCatalogue, _profile.EntryRule));
        _catalogue.ApplyOverlay(set.Overlay);
        return _workarounds = set;
    }

    /// <inheritdoc/>
    public ValueTask<PortrayalWorkaroundSet> GetPortrayalWorkaroundsAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(_featureCatalogueManager.GetCatalogue(_featureCatalogueRef) is { } fc
            ? Workarounds(fc)
            : PortrayalWorkaroundSet.Empty);

    private bool IsLuaCatalogue => _catalogue.SelectEngine().Engine == PortrayalRuleType.Lua;

    private S101AlertPortrayal? _alertPortrayal;

    // One per processor, shared by every payload: it keeps a Lua state per
    // set of route-check depths (#1127).
    private S101AlertPortrayal? AlertPortrayal
    {
        get
        {
            if (_alertPortrayal is null && _featureCatalogueManager.GetCatalogue(_featureCatalogueRef) is { } fc)
            {
                Interlocked.CompareExchange(ref _alertPortrayal, new S101AlertPortrayal(_luaEngine, _dataset, _catalogue, fc), null);
            }

            return _alertPortrayal;
        }
    }

    /// <inheritdoc/>
    public SpecVersionAssessment? VersionAssessment { get; }

    /// <summary>
    /// Outcome of applying sequential updates when this processor was constructed
    /// for a base cell plus in-set update files; otherwise <see langword="null"/>.
    /// </summary>
    public S101UpdateReport? UpdateReport => _updateReport;

    /// <summary>
    /// Initializes a new <see cref="S101DatasetProcessor"/> by reading and
    /// parsing the ISO 8211 cell at <paramref name="path"/>. External text files
    /// the cell references are resolved relative to the cell's folder,
    /// including a sibling <c>SUPPORT_FILES</c> folder in an S-100 exchange-set
    /// layout.
    /// </summary>
    /// <param name="path">Path to the ISO 8211 cell file.</param>
    /// <param name="catalogueManager">Supplies the portrayal catalogue for <paramref name="spec"/>.</param>
    /// <param name="luaEngine">Lua engine that executes the portrayal catalogue's rules.</param>
    /// <param name="featureCatalogueManager">
    /// Supplies the feature catalogue used to decode feature and attribute
    /// names in feature info.
    /// </param>
    /// <param name="sharedInstructionCache">
    /// Optional cross-processor cache of portrayal drawing instructions;
    /// <see langword="null"/> uses a per-processor in-memory cache.
    /// </param>
    /// <param name="spec">
    /// The product whose catalogues portray the cell: <c>"S-101"</c> (default)
    /// or <c>"S-401"</c> for inland ENC.
    /// </param>
    /// <param name="catalogueEditions">
    /// Chooses the bundled catalogue edition that draws the cell; see
    /// <see cref="CatalogueEdition"/>. <see langword="null"/> draws with the
    /// latest bundled edition.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="spec"/> is <see langword="null"/> or empty.</exception>
    public S101DatasetProcessor(
        string path,
        PortrayalCatalogueManager catalogueManager,
        ILuaEngine luaEngine,
        FeatureCatalogueManager featureCatalogueManager,
        IPortrayalInstructionCache? sharedInstructionCache = null,
        string spec = DefaultSpec,
        CatalogueEditions? catalogueEditions = null)
        : this(File.OpenRead(path), Path.GetFileName(path), catalogueManager, luaEngine, featureCatalogueManager, sharedInstructionCache, CreateFileSystemResolver(path), spec, catalogueEditions)
    {
    }

    /// <summary>
    /// Initializes a new <see cref="S101DatasetProcessor"/> by reading
    /// the ISO 8211 dataset <paramref name="relativePath"/> from
    /// <paramref name="source"/>. Used by exchange-set bulk loading.
    /// </summary>
    public S101DatasetProcessor(
        IAssetSource source,
        string relativePath,
        PortrayalCatalogueManager catalogueManager,
        ILuaEngine luaEngine,
        FeatureCatalogueManager featureCatalogueManager,
        IPortrayalInstructionCache? sharedInstructionCache = null,
        IReadOnlyDictionary<string, string>? supportFiles = null,
        string spec = DefaultSpec,
        CatalogueEditions? catalogueEditions = null)
        : this(
            AssetSourceHelpers.OpenSeekable(source, relativePath),
            AssetSourceHelpers.GetFileName(relativePath),
            catalogueManager,
            luaEngine,
            featureCatalogueManager,
            sharedInstructionCache,
            new ExternalTextFileResolver(source, relativePath, supportFiles).AsDelegate(),
            spec,
            catalogueEditions)
    {
    }

    /// <summary>
    /// Initializes a new <see cref="S101DatasetProcessor"/> for a base cell at
    /// <paramref name="baseRelativePath"/> with the sequential update files at
    /// <paramref name="updateRelativePaths"/> applied (best-effort) before
    /// portrayal. Used by exchange-set bulk loading to collapse a cell and its
    /// in-set updates into a single up-to-date dataset; the apply outcome is
    /// exposed via <see cref="UpdateReport"/>. S-101 / S-100 Part 10a.
    /// </summary>
    public S101DatasetProcessor(
        IAssetSource source,
        string baseRelativePath,
        IReadOnlyList<string> updateRelativePaths,
        PortrayalCatalogueManager catalogueManager,
        ILuaEngine luaEngine,
        FeatureCatalogueManager featureCatalogueManager,
        IPortrayalInstructionCache? sharedInstructionCache = null,
        IReadOnlyDictionary<string, string>? supportFiles = null,
        string spec = DefaultSpec,
        CatalogueEditions? catalogueEditions = null)
        : this(
            PrepareWithUpdates(source, baseRelativePath, updateRelativePaths),
            AssetSourceHelpers.GetFileName(baseRelativePath),
            catalogueManager,
            luaEngine,
            featureCatalogueManager,
            sharedInstructionCache,
            new ExternalTextFileResolver(source, baseRelativePath, supportFiles).AsDelegate(),
            spec,
            catalogueEditions)
    {
    }

    private S101DatasetProcessor(
        Stream datasetStream,
        string fileName,
        PortrayalCatalogueManager catalogueManager,
        ILuaEngine luaEngine,
        FeatureCatalogueManager featureCatalogueManager,
        IPortrayalInstructionCache? sharedInstructionCache,
        Func<string, string?>? externalTextResolver = null,
        string spec = DefaultSpec,
        CatalogueEditions? catalogueEditions = null)
        : this(
            PrepareFromStream(datasetStream),
            fileName,
            catalogueManager,
            luaEngine,
            featureCatalogueManager,
            sharedInstructionCache,
            externalTextResolver,
            spec,
            catalogueEditions)
    {
    }

    private S101DatasetProcessor(
        PreparedDataset prepared,
        string fileName,
        PortrayalCatalogueManager catalogueManager,
        ILuaEngine luaEngine,
        FeatureCatalogueManager featureCatalogueManager,
        IPortrayalInstructionCache? sharedInstructionCache,
        Func<string, string?>? externalTextResolver = null,
        string spec = DefaultSpec,
        CatalogueEditions? catalogueEditions = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(spec);
        _fileName = fileName;
        _luaEngine = luaEngine;
        _catalogueSpec = spec;
        _profile = string.Equals(spec, "S-401", StringComparison.Ordinal) ? PortrayalProfiles.S401 : PortrayalProfiles.S101;
        _catalogueManager = catalogueManager;
        _externalTextResolver = externalTextResolver;

        _dataset = prepared.Dataset;
        _updateReport = prepared.Report;

        // S-101 declares its product-spec edition in the ISO 8211 dataset
        // identification (PRED subfield); surface it so the pipeline can warn
        // on a version mismatch with the edition this build implements.
        var declaredEdition = _dataset.Document.Identification?.ProductSpecificationEdition;
        Spec = !string.IsNullOrWhiteSpace(declaredEdition)
            && SpecVersion.TryParse(declaredEdition, out var s101Edition)
            ? new SpecRef(_catalogueSpec, s101Edition)
            : new SpecRef(_catalogueSpec, default);

        // The catalogue edition that draws this chart (Latest unless the host
        // set a policy), and the manager slots holding its catalogues.
        SpecVersion? declared = Spec.Edition == default ? null : Spec.Edition;
        var selection = catalogueEditions?.Select(_catalogueSpec, declared)
            ?? CatalogueEditions.SelectLatest(_catalogueSpec, declared);
        CatalogueEdition = selection.Choice;
        _featureCatalogueRef = selection.FeatureCatalogue;
        _portrayalCatalogueRef = selection.PortrayalCatalogue;
        _provider = catalogueManager.GetProvider(_portrayalCatalogueRef);
        _catalogue = _profile.OpenCatalogue(_provider, _catalogueSpec);

        // Content-addressed hash of the raw dataset bytes (including any applied
        // updates), used as the dataset scope prefix in the pattern-clip cache
        // key. One SHA-256 pass in PrepareFromStream / PrepareWithUpdates.
        _datasetContentHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(prepared.ScopeBytes)).ToLowerInvariant();
        _patternClipScope = BuildDatasetScopeKey(_datasetContentHash, _dataset);

        // When a shared instruction cache is injected use it (persistent,
        // cross-cell, process-global); otherwise fall back to a bounded
        // per-processor in-memory LRU so the cross-load behaviour is exercised
        // even without a host-supplied disk cache.
        _instructionCache = sharedInstructionCache ?? new InMemoryPortrayalInstructionCache();

        _featureCatalogueManager = featureCatalogueManager;

        Diagnostics.CatalogueResolutionDiagnostics.Report(this, Spec, _catalogue.CatalogueRef, "portrayal");
        VersionAssessment = SupportedSpecEditions.Assess(Spec, _catalogue.CatalogueRef);
    }

    /// <summary>A parsed dataset paired with the bytes used for the cache scope key and an optional update report.</summary>
    private readonly record struct PreparedDataset(S101Dataset Dataset, byte[] ScopeBytes, S101UpdateReport? Report);

    /// <summary>
    /// Buffers and parses a single dataset stream (no updates). S-101 cells are
    /// small enough that buffering the raw bytes for content hashing is cheap.
    /// </summary>
    private static PreparedDataset PrepareFromStream(Stream datasetStream)
    {
        ArgumentNullException.ThrowIfNull(datasetStream);
        byte[] datasetBytes;
        using (datasetStream)
        {
            datasetBytes = ReadAllBytes(datasetStream);
        }
        var dataset = S101Dataset.Open(new MemoryStream(datasetBytes, writable: false));
        return new PreparedDataset(dataset, datasetBytes, Report: null);
    }

    /// <summary>
    /// Reads a base cell plus its update files from <paramref name="source"/> and
    /// applies them (best-effort) into a single up-to-date dataset. A file that
    /// fails to read, or an invalid / non-contiguous update, is recorded in the
    /// returned report and never aborts the load.
    /// </summary>
    private static PreparedDataset PrepareWithUpdates(
        IAssetSource source,
        string baseRelativePath,
        IReadOnlyList<string> updateRelativePaths)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(baseRelativePath);
        ArgumentNullException.ThrowIfNull(updateRelativePaths);

        var baseBytes = ReadAsset(source, baseRelativePath);
        var baseDocument = S101Dataset.Open(new MemoryStream(baseBytes, writable: false)).Document;

        var scopeStream = new MemoryStream();
        scopeStream.Write(baseBytes, 0, baseBytes.Length);

        var readMessages = new List<S101UpdateMessage>();
        var updates = new List<S101Document>(updateRelativePaths.Count);
        foreach (var updatePath in updateRelativePaths)
        {
            try
            {
                var updateBytes = ReadAsset(source, updatePath);
                scopeStream.Write(updateBytes, 0, updateBytes.Length);
                updates.Add(S101Dataset.Open(new MemoryStream(updateBytes, writable: false)).Document);
            }
            catch (Exception ex)
            {
                readMessages.Add(new S101UpdateMessage(
                    S101UpdateSeverity.Error,
                    $"Failed to read update '{AssetSourceHelpers.GetFileName(updatePath)}': {ex.Message}."));
            }
        }

        updates.Sort((a, b) => a.Identification.UpdateNumber.CompareTo(b.Identification.UpdateNumber));

        var merged = S101UpdateApplicator.Apply(baseDocument, updates, out var report);

        if (readMessages.Count > 0)
        {
            report = new S101UpdateReport
            {
                BaseUpdateNumber = report.BaseUpdateNumber,
                AppliedThroughUpdateNumber = report.AppliedThroughUpdateNumber,
                Inserted = report.Inserted,
                Deleted = report.Deleted,
                Modified = report.Modified,
                Messages = [.. readMessages, .. report.Messages],
            };
        }

        return new PreparedDataset(S101Dataset.FromDocument(merged), scopeStream.ToArray(), report);
    }

    private static byte[] ReadAsset(IAssetSource source, string relativePath)
    {
        using var stream = AssetSourceHelpers.OpenSeekable(source, relativePath);
        return ReadAllBytes(stream);
    }

    /// <summary>
    /// Builds an external-text resolver for a loose dataset file on the local
    /// file system so support text files named by <c>fileReference</c>
    /// attributes resolve. The resolver is normally rooted at the dataset's own
    /// directory; when the dataset sits in the S100_ROOT exchange-set layout
    /// (S-100 Edition 5.2.1 Part 17) — a <c>DATASET_FILES</c> folder with a
    /// sibling <c>SUPPORT_FILES</c> folder — it is rooted one level up so the
    /// sibling support directory is reachable. Returns <c>null</c> when the path
    /// has no directory component.
    /// </summary>
    private static Func<string, string?>? CreateFileSystemResolver(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (string.IsNullOrEmpty(directory))
            return null;

        // S100_ROOT layout keeps referenced text files in a SUPPORT_FILES folder
        // that is a sibling of the DATASET_FILES folder holding the cell. Root the
        // asset source at the parent so that sibling is in scope, and record the
        // dataset's path relative to that parent.
        var parent = Path.GetDirectoryName(directory);
        if (!string.IsNullOrEmpty(parent)
            && (Directory.Exists(Path.Combine(parent, "SUPPORT_FILES"))
                || Directory.Exists(Path.Combine(parent, "support"))))
        {
            var rootedSource = FileSystemAssetSource.Create(parent);
            var relativePath = Path.GetFileName(directory) + "/" + Path.GetFileName(path);
            return new ExternalTextFileResolver(rootedSource, relativePath).AsDelegate();
        }

        var source = FileSystemAssetSource.Create(directory);
        return new ExternalTextFileResolver(source, Path.GetFileName(path)).AsDelegate();
    }

    /// <summary>
    /// Reads <paramref name="stream"/> to its end into a byte array. Used to
    /// snapshot the dataset bytes for parsing and content hashing.
    /// </summary>
    private static byte[] ReadAllBytes(Stream stream)
    {
        if (stream is MemoryStream existing)
            return existing.ToArray();

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>
    /// Builds the deterministic per-dataset scope that, prefixed to the
    /// portrayal cache key, qualifies the (Mapsui-side) pattern-clip cache key
    /// with this dataset's content identity so it is unique per cell and
    /// self-invalidating on content change.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The pattern-fill priority clip geometry is a pure function of the dataset
    /// geometry and the clip parameters (it is palette-independent — the palette
    /// only recolours tiles applied after clipping). This scope encodes the
    /// content-identity portion that the renderer cannot know:
    /// </para>
    /// <list type="bullet">
    /// <item>the SHA-256 of the raw dataset bytes (content identity);</item>
    /// <item>the S-101 product-specification edition and dataset name from the
    /// DSID record (belt-and-suspenders alongside the content hash);</item>
    /// <item>the rendering CRS (EPSG:3857, the renderer's fixed projection).</item>
    /// </list>
    /// <para>
    /// The Mapsui renderer appends the clip algorithm parameters and the
    /// serialization format-version stamp before consulting its pattern-clip
    /// cache, so any change to dataset content, clip parameters, the CRS, or the
    /// cache / serialization format yields a cache miss (recompute) and persisted
    /// geometry can never be reused incorrectly.
    /// </para>
    /// </remarks>
    internal static string BuildDatasetScopeKey(byte[] datasetBytes, S101Dataset dataset)
    {
        ArgumentNullException.ThrowIfNull(datasetBytes);
        ArgumentNullException.ThrowIfNull(dataset);

        var contentHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(datasetBytes)).ToLowerInvariant();
        return BuildDatasetScopeKey(contentHash, dataset);
    }

    /// <summary>
    /// Overload that consumes an already-computed lowercase hex content
    /// hash, so the ctor can share a single SHA-256 pass with the line-LOD
    /// cache key rather than hashing the raw bytes twice.
    /// </summary>
    internal static string BuildDatasetScopeKey(string contentHashHex, S101Dataset dataset)
    {
        ArgumentException.ThrowIfNullOrEmpty(contentHashHex);
        ArgumentNullException.ThrowIfNull(dataset);

        var id = dataset.Document.Identification;
        var sb = new StringBuilder();
        sb.Append("ds:").Append(contentHashHex);
        sb.Append("|name:").Append(id.DatasetName);
        sb.Append("|ed:").Append(id.ProductSpecificationEdition);
        sb.Append("|crs:EPSG:3857");
        return sb.ToString();
    }

    /// <summary>
    /// Computes (once, then memoizes) the strong content hash that prefixes the
    /// cross-load instruction-cache key and strengthens the pattern-clip key.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The hash must change whenever <em>anything</em> that can alter the
    /// post-pipeline drawing-instruction list changes, so a persisted entry is
    /// never reused incorrectly. It hashes <em>actual resolved content</em>
    /// rather than declared version strings (which an override can change without
    /// bumping). It folds in:
    /// </para>
    /// <list type="bullet">
    /// <item>the per-dataset scope (<see cref="_patternClipScope"/>): SHA-256 of
    /// the dataset bytes plus name / edition / CRS;</item>
    /// <item>the Feature Catalogue content hash
    /// (<see cref="ICatalogueProvider{T}.GetCatalogueHashAsync"/>) — the raw FC
    /// XML bytes, capturing CLI / settings FC overrides;</item>
    /// <item>the Portrayal Catalogue content hash — the PC XML plus every
    /// referenced rule and asset file. This subsumes the catalogue's structural
    /// metadata (rule files, viewing groups, display modes / planes,
    /// context-parameter defaults — all present in the PC XML) and the Lua rule
    /// sources (the rule files themselves), so no catalogue structure is
    /// re-derived here;</item>
    /// <item>the module version ids of every assembly whose code turns those
    /// bytes into the instruction list (pipeline, Portrayals, Features, the
    /// S-101 executor, this processor, and the Lua engine) — captures
    /// behavioural changes even when the catalogue files are byte-identical;</item>
    /// <item>the serializer and content format-version stamps.</item>
    /// </list>
    /// <para>
    /// This assumes the S-101 portrayal rules are Lua-only (true for the bundled
    /// catalogue): the instruction list is then independent of palette and
    /// symbol / text scale, which the renderer applies afterwards. An XSLT rule
    /// would make the list palette-dependent; the PC content hash would change
    /// for such a catalogue, but if an XSLT S-101 catalogue is ever introduced
    /// the palette must also be added to the per-render key (bump
    /// <see cref="PortrayalContentFormatVersion"/>).
    /// </para>
    /// <para>
    /// The catalogue hashes are memoized once-per-spec by their managers, so a
    /// second processor for the same spec recomputes this hash cheaply. The
    /// result is memoized for this processor's lifetime.
    /// </para>
    /// </remarks>
    private async ValueTask<string> GetPortrayalContentHashAsync(CancellationToken cancellationToken)
    {
        if (_portrayalContentHash is not null)
            return _portrayalContentHash;

        var c = System.Globalization.CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("pcf:").Append(PortrayalContentFormatVersion.ToString(c));
        sb.Append("|dlfmt:").Append(DrawingInstructionSerializer.FormatVersion.ToString(c));
        sb.Append("|scope:").Append(_patternClipScope);
        sb.Append("|fc:").Append(
            await _featureCatalogueManager.GetCatalogueHashAsync(_featureCatalogueRef, cancellationToken).ConfigureAwait(false) ?? "none");
        sb.Append("|pc:").Append(
            await _catalogueManager.GetCatalogueHashAsync(_portrayalCatalogueRef, cancellationToken).ConfigureAwait(false) ?? "none");

        sb.Append("|asm:");
        AppendModuleVersion(sb, typeof(PortrayalPipeline).Assembly);          // Core (pipeline)
        AppendModuleVersion(sb, typeof(PortrayalCatalogue).Assembly);         // Portrayals (PC parse / asset load)
        AppendModuleVersion(sb, typeof(FeatureCatalogue).Assembly);           // Features (FC decode)
        AppendModuleVersion(sb, typeof(S101LuaPortrayal).Assembly);        // Datasets.S101 (executor)
        AppendModuleVersion(sb, typeof(S101DatasetProcessor).Assembly);       // Datasets.Pipelines (this)
        AppendModuleVersion(sb, _luaEngine.GetType().Assembly);               // Lua engine: each engine keeps its own entries

        // The applied portrayal workarounds (design note §6).
        var workarounds = await GetPortrayalWorkaroundsAsync(cancellationToken).ConfigureAwait(false);
        if (workarounds.Key.Length > 0)
            sb.Append("|wa:").Append(workarounds.Key);

        _portrayalContentHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))
            .ToLowerInvariant();
        return _portrayalContentHash;
    }

    /// <summary>
    /// Appends a deterministic per-assembly content stamp. Uses the module
    /// version id (a build-input hash under deterministic builds, so it changes
    /// when the assembly's compiled content changes), falling back to the
    /// assembly's full name when the MVID is unavailable.
    /// </summary>
    internal static void AppendModuleVersion(StringBuilder sb, System.Reflection.Assembly assembly)
    {
        try
        {
            sb.Append(assembly.ManifestModule.ModuleVersionId.ToString("N")).Append(',');
        }
        catch
        {
            sb.Append(assembly.FullName ?? "unknown").Append(',');
        }
    }

    /// <inheritdoc/>
    public async Task<VectorPortrayalResult> BuildVectorPortrayalAsync(RenderContext? context = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Serialize against re-entrant renders that share the long-lived
        // catalogue state and the portrayal-instruction cache. Everything that
        // reads mutable catalogue state (palette switch, ECDIS apply, Lua
        // pipeline, asset pre-warm) is snapshotted here so the returned result
        // is safe to convert to Mapsui layers off the gate.
        await _renderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await BuildVectorPortrayalCoreAsync(context, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _renderGate.Release();
        }
    }

    /// <summary>
    /// Renders this S-101 cell to a standalone <see cref="SKBitmap"/> through the
    /// headless, backend-agnostic Skia vector core
    /// (<see cref="VectorSceneBuilder"/> → <see cref="SkiaDisplayListRenderer"/>),
    /// bypassing Mapsui entirely. This is the vector analogue of the direct-Skia
    /// coverage renderer and the basis for a headless tile-serving API.
    /// </summary>
    /// <param name="widthPixels">Output bitmap width in pixels.</param>
    /// <param name="heightPixels">Output bitmap height in pixels.</param>
    /// <param name="context">Optional render context (palette, symbol/text scale, ECDIS display, mariner settings).</param>
    /// <param name="background">Optional background fill; defaults to opaque white.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A newly allocated bitmap owned by the caller.</returns>
    /// <remarks>
    /// Tiled-symbol pattern area-fills (e.g. shallow-water diamonds,
    /// quality-of-bathymetry overlays) are rasterised through
    /// <see cref="EncDotNet.S100.Renderers.Skia.SkiaSvgRasterizer.RasterizePatternTile"/> and tiled across
    /// the polygon, anchored to a global world-space origin so adjacent
    /// polygons sharing a pattern align seamlessly. Unlike the Mapsui path,
    /// the headless renderer does not perform NetTopologySuite
    /// priority-clipping of overlapping patterns or land-occlusion, so
    /// patterns may visibly bleed across opaque overlay fills. Use
    /// <see cref="BuildVectorPortrayalAsync"/> (the Mapsui path) for full pattern-fill
    /// fidelity. Unlike that path, this produces a single bitmap (no S-102
    /// interleave split) and draw order follows the shared core's S-100
    /// Part 9 ordering.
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

        // Hold the render gate across portrayal prep AND symbol/line-style asset
        // resolution: the providers close over the mutable catalogue palette /
        // ECDIS state, so a concurrent render must not mutate it mid-build.
        await _renderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var mariner = context?.Mariner ?? MarinerSettings.Default;
            var fc = _featureCatalogueManager.GetCatalogue(_featureCatalogueRef)
                ?? throw new InvalidOperationException(
                    $"{_catalogueSpec} feature catalogue is required to render the dataset but none was provided.");

            var s101Cat = _catalogue;
            await s101Cat.SwitchPaletteAsync(context?.Palette ?? PaletteType.Day, cancellationToken).ConfigureAwait(false);
            (context?.EcdisDisplay ?? UnfilteredEcdisDisplay).ApplyTo(s101Cat);
            var palette = s101Cat.ActivePalette;

            var portrayalLayer = await new PortrayalPipeline()
                .ProcessAsync(CreateRuleExecutor(fc), s101Cat, mariner, cancellationToken)
                .ConfigureAwait(false);
            var prepared = ((IVectorLayer)portrayalLayer).Instructions;
            if (context?.SafetyContourHalo == true)
                prepared = SafetyContourHalo.Apply(prepared);

            var geometryProvider = new FeatureGeometryProvider<Feature>(new S101VectorSource(_dataset).GetFeatures());

            var prewarm = await CataloguePreWarm.ForInstructionsAsync(s101Cat, prepared, cancellationToken).ConfigureAwait(false);

            return HeadlessVectorRenderer.Render(
                prepared,
                geometryProvider,
                palette,
                symbolProvider: name => prewarm.ResolveSymbolSvg(name),
                lineStyleProvider: name => prewarm.ResolveLineStyle(name),
                symbolScale: context?.SymbolScale ?? 1.0,
                textScale: context?.TextScale ?? 1.0,
                widthPixels: widthPixels,
                heightPixels: heightPixels,
                background: background ?? new RgbaColor(255, 255, 255, 255),
                areaFillProvider: name => prewarm.ResolveAreaFill(name),
                hiddenCategories: context?.HiddenInstructionCategories
                    ?? DrawingInstructionCategory.None,
                basemap: context?.Basemap ?? BasemapKind.None,
                viewport: context?.Viewport);
        }
        finally
        {
            _renderGate.Release();
        }
    }

    private async Task<VectorPortrayalResult> BuildVectorPortrayalCoreAsync(RenderContext? context, CancellationToken cancellationToken)
    {
        var mariner = context?.Mariner ?? MarinerSettings.Default;

        var fc = _featureCatalogueManager.GetCatalogue(_featureCatalogueRef)
            ?? throw new InvalidOperationException(
                $"{_catalogueSpec} feature catalogue is required to render the dataset but none was provided.");

        Console.WriteLine("[S101] Starting Part 9 vector portrayal pipeline...");

        // Build the S-101 portrayal catalogue and switch palette before the
        // pipeline runs so XSLT rules (if any) see the active colour profile.
        var s101Cat = _catalogue;
        var paletteType = context?.Palette ?? PaletteType.Day;
        await s101Cat.SwitchPaletteAsync(paletteType, cancellationToken).ConfigureAwait(false);

        // Normalize null ECDIS display to the canonical unfiltered state
        // and always apply it, so the catalogue's display-mode / viewing-
        // group / display-plane state is a deterministic function of the
        // settings value — a precondition for keying the cache on it.
        var ecdisSettings = context?.EcdisDisplay ?? UnfilteredEcdisDisplay;
        ecdisSettings.ApplyTo(s101Cat);
        var palette = s101Cat.ActivePalette;
        Console.WriteLine($"[S101] Loaded {paletteType} palette with {palette.Colors.Count} colors");

        // Recommendation #1: the Lua rule output depends only on the mariner
        // settings — NOT on palette or symbol / text scale, which are applied
        // later in the renderer, nor on the ECDIS display category, viewing
        // groups or display planes, which only filter it. Reuse the cached
        // unfiltered list when the mariner settings are unchanged (a palette
        // switch, or a display toggle such as hiding rocks), skipping the Lua
        // pipeline, and re-apply the filters. Guarded by _renderGate (held for
        // this whole render).
        var ruleKey = BuildRuleOutputCacheKey(
            mariner,
            VectorPipeline.RuleOutputDependsOnDisplayMode(s101Cat) ? s101Cat.DisplayModes.ActiveDisplayModeId ?? string.Empty : null);
        IReadOnlyList<DrawingInstruction> unfiltered;
        if (_cachedPortrayalInstructions is not null
            && string.Equals(_cachedPortrayalKey, ruleKey, StringComparison.Ordinal))
        {
            unfiltered = _cachedPortrayalInstructions;
            PortrayalCacheHits++;
        }
        else
        {
            // Cross-load cache: a fresh processor for a previously-portrayed
            // cell can reuse the persisted rule output and skip the
            // multi-second MoonSharp Part 9A Lua run. The key folds the
            // portrayal-content hash (dataset + FC/PC content + assemblies) into
            // the rule key so it self-invalidates on any change.
            var instructionKey = $"{await GetPortrayalContentHashAsync(cancellationToken).ConfigureAwait(false)}|{ruleKey}";
            unfiltered = await _instructionCache.GetOrComputeAsync(instructionKey, async ct =>
            {
                // Drive the VectorPipeline with the engine the catalogue's
                // rule files call for: the bundled catalogues are Lua (Part 9a).
                return await new VectorPipeline(CreateRuleExecutor(fc))
                    .ExecuteRulesAsync(mariner, ct)
                    .ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
            _cachedPortrayalKey = ruleKey;
            _cachedPortrayalInstructions = unfiltered;
            _portrayalTimeIntervals = PortrayalTimeFilter.Intervals(unfiltered);
            PortrayalCacheMisses++;
        }

        var charted = unfiltered;

        // S-98 Appendix D: with a water level adjustment, the depth features
        // in its footprint are re-portrayed with the water level added. The
        // charted list above stays cached; the adjusted one is memory-only
        // and keyed on the adjustment, so scrubbing back reuses it.
        S101DepthAdjustmentPortrayal.Result? adjusted = null;
        // The re-portrayal opens Lua sessions, so it needs a Lua catalogue.
        if (context?.DepthAdjustment is { } depthAdjustment && IsLuaCatalogue)
        {
            _featureIndex ??= BuildFeatureIndex();
            var adjustedKey = $"{ruleKey}|{depthAdjustment.Key}";
            var cachedAt = _adjustedPortrayals.FindIndex(e => string.Equals(e.Key, adjustedKey, StringComparison.Ordinal));
            if (cachedAt >= 0)
            {
                var cachedAdjustment = _adjustedPortrayals[cachedAt];
                _adjustedPortrayals.RemoveAt(cachedAt);
                _adjustedPortrayals.Insert(0, cachedAdjustment);
                adjusted = cachedAdjustment.Result;
            }
            else
            {
                adjusted = await S101DepthAdjustmentPortrayal.ApplyAsync(
                    unfiltered,
                    _featureIndex,
                    depthAdjustment,
                    (lat, lon) => SoundingDatumAt(lat, lon) ?? SoundingDatum,
                    (shift, ct) => S101LuaPortrayal.CreateRuleExecutor(_luaEngine, _dataset, s101Cat, fc, shift, Workarounds(fc)).OpenSessionAsync(mariner, ct),
                    ClearancesOf,
                    (lat, lon) => SoundingDatumResolver.At(DataDatumAreas, lat, lon),
                    cancellationToken).ConfigureAwait(false);
                DepthAdjustmentPasses++;
                _adjustedPortrayals.Insert(0, (adjustedKey, adjusted));
                if (_adjustedPortrayals.Count > AdjustedPortrayalCapacity)
                    _adjustedPortrayals.RemoveAt(_adjustedPortrayals.Count - 1);
            }

            if (adjusted is not null)
                unfiltered = adjusted.Instructions;
        }

        _lastAdjusted = adjusted;

        // S-100 Part 9 timeValid: leave out what isn't drawn at the view
        // time. The cached list keeps every instruction, so moving the view
        // time never re-runs the Lua rules.
        var displayed = VectorPipeline.ApplyDisplayFilters(unfiltered, s101Cat);
        var timeIntervals = ReferenceEquals(unfiltered, charted)
            ? _portrayalTimeIntervals
            : PortrayalTimeFilter.Intervals(unfiltered);
        var prepared = PortrayalTimeFilter.Apply(displayed, context?.PortrayalTime);
        // AML CLB drawn over the chart: the safety contour keeps its weight
        // and gains a halo (AML design handoff decision 22).
        if (context?.SafetyContourHalo == true)
            prepared = SafetyContourHalo.Apply(prepared);
        Console.WriteLine($"[S101] {prepared.Count} of {unfiltered.Count} drawing instructions shown");
        var drawingPriorities = DrawingPriorities(prepared);

        // The fallback a host without this result reads: the charted list
        // under the display settings, which no map's time or water level
        // changes. It is the same list as this render's when neither applied.
        _chartedDrawingPriorities = ReferenceEquals(unfiltered, charted) && ReferenceEquals(prepared, displayed)
            ? drawingPriorities
            : DrawingPriorities(VectorPipeline.ApplyDisplayFilters(charted, s101Cat));

        // S-98 R-101-102-A (Annex A §A-6.9.1): S-102 must render between
        // S-101 area fills and S-101 line work / points / text. We split
        // the S-101 display list along the AreaInstruction boundary into
        // two sub-layers so the Mapsui renderer's LayerStackBuilder can
        // interleave S-102. Splitting here (in the processor) keeps the
        // type pre-filter Mapsui-free; the renderer rasterises each slice.
        var areaInstructions = prepared.Where(i => i is AreaInstruction).ToList();
        var otherInstructions = prepared.Where(i => i is not AreaInstruction).ToList();

        var sourceFeatures = new S101VectorSource(_dataset).GetFeatures().ToList();
        IFeatureGeometryProvider geometryProvider = new FeatureGeometryProvider<Feature>(sourceFeatures);
        if (adjusted is { Geometry.Count: > 0 })
            geometryProvider = new OverlayGeometryProvider(geometryProvider, adjusted.Geometry);
        var summary = CellSummary;


        // Mapsui-free pattern-clip cache identity: the per-dataset scope
        // (content hash + name + edition + CRS) qualified by the portrayal-
        // content hash, the rule key and which area fills are visible (the
        // clip's only inputs). The Mapsui renderer appends
        // its own clip-algorithm / serialization-format qualifiers before
        // consulting the actual pattern-clip cache it owns.
        var patternClipKey = adjusted is not null ? null : $"{_patternClipScope}|{await GetPortrayalContentHashAsync(cancellationToken).ConfigureAwait(false)}|{ruleKey}|areas:{BuildVisibleAreaSignature(unfiltered, prepared)}";

        var prewarm = await CataloguePreWarm.ForInstructionsAsync(s101Cat, prepared, cancellationToken).ConfigureAwait(false);

        // PR-L2 R-101-102-B: feature tags (S-101 feature-type code and, for
        // DepthContour, the VALDCO depth value) the Mapsui renderer copies onto
        // each built IFeature so the S-98 rule engine can suppress depth
        // features without re-running portrayal. See S98DefaultRules.
        _featureIndex ??= BuildFeatureIndex();
        var featureTags = BuildFeatureTags(_featureIndex.Values);
        if (adjusted is { SourceIds.Count: > 0 })
        {
            var withSplit = new Dictionary<long, VectorFeatureTag>(featureTags);
            foreach (var (synthetic, source) in adjusted.SourceIds)
            {
                if (featureTags.TryGetValue(source, out var tag))
                    withSplit[synthetic] = tag;
            }

            featureTags = withSplit;
        }

        // Out-of-scale-band declutter cutoff (S-101 DataCoverage /
        // minimumDisplayScale, FC §3.1.1): the most-permissive denominator the
        // Mapsui renderer multiplies into a maximum visible resolution and
        // clamps onto the line-work styles. Honour the mariner's
        // IgnoreScaleMinimum override (disables the cap, consistent with SCAMIN).
        var cellMinimumDisplayScale = summary.MinimumDisplayScale;
        var outOfBandMinDisplayScale = mariner.IgnoreScaleMinimum
            ? (int?)null
            : cellMinimumDisplayScale;

        Console.WriteLine($"[S101-Lua] Prepared {areaInstructions.Count} area + {otherInstructions.Count} non-area instructions");

        return new VectorPortrayalResult
        {
            SubLayers = new[]
            {
                // Area fills land on the deepest base-chart plane so
                // S-102 (Bathymetry, 10) can sit on top of them. Pattern
                // fills live here, so this sub-layer carries the clip key.
                new VectorSubLayer
                {
                    LayerKey = $"{LayerKeyPrefix}.areas",
                    LayerName = $"{_catalogueSpec} (areas): {_fileName}",
                    Instructions = areaInstructions,
                    Plane = S98DisplayPlane.BaseChartUnder,
                    WithinPlanePriority = 0,
                    SourceFeatureType = "area",
                    PatternClipCacheKey = patternClipKey,
                    ApplyOutOfBandCap = false,
                },
                // Line work, points, symbols, and text remain on the
                // base-chart "over" plane (above Bathymetry); these carry
                // the out-of-scale-band declutter cap and no pattern fills.
                new VectorSubLayer
                {
                    LayerKey = $"{LayerKeyPrefix}.linework",
                    LayerName = $"{_catalogueSpec} (lines): {_fileName}",
                    Instructions = otherInstructions,
                    Plane = S98DisplayPlane.BaseChartOver,
                    WithinPlanePriority = 0,
                    SourceFeatureType = "linework",
                    PatternClipCacheKey = null,
                    ApplyOutOfBandCap = true,
                },
            },
            Palette = palette,
            GeometryProvider = geometryProvider,
            Product = _catalogueSpec,
            Spec = new SpecRef(_catalogueSpec, default),
            SourceDatasetId = _fileName,
            // Dataset bytes (with updates), FC/PC content and the portrayal
            // assemblies: everything the scene depends on beyond the
            // instructions and the renderer's style state.
            // An adjusted scene changes with every water level, so it stays
            // out of the tile disk cache (null scope bypasses it).
            ContentScope = adjusted is not null ? null : await GetPortrayalContentHashAsync(cancellationToken).ConfigureAwait(false),
            Summary = new PortrayalSummary { FeatureCount = _dataset.FeatureCount },
            SymbolScale = context?.SymbolScale ?? 1.0,
            TextScale = context?.TextScale ?? 1.0,
            SymbolProvider = name => prewarm.ResolveSymbolSvg(name),
            SymbolTitleProvider = name => prewarm.ResolveSymbolTitle(name),
            SymbolGeometryProvider = name => prewarm.ResolveSymbol(name)?.Geometry,
            CatalogueSymbols = new CatalogueSymbolSet(s101Cat),
            AreaFillProvider = name => prewarm.ResolveAreaFill(name),
            LineStyleProvider = name => prewarm.ResolveLineStyle(name),
            LayerNames = new[] { $"{LayerKeyPrefix}.areas", $"{LayerKeyPrefix}.linework" },
            FeatureTags = featureTags,
            OutOfBandMinDisplayScale = outOfBandMinDisplayScale,
            CellMinimumDisplayScale = cellMinimumDisplayScale,
            CellMaximumDisplayScale = summary.MaximumDisplayScale,
            CoverageAreas = summary.CoverageAreas,
            DrawnFeatures = new DrawnFeatureInfo(this, drawingPriorities, adjusted),
            PortrayalTimeIntervals = timeIntervals,
        };
    }

    /// <summary>
    /// Builds the Mapsui-free feature-tag map (feature id → tag) the renderer
    /// copies onto built features for S-98 depth-feature suppression. Carries
    /// the feature-type code and, for <c>DepthContour</c>, the numeric VALDCO
    /// depth value (preserving the MSC.232(82) §5.8 safety-contour exception).
    /// </summary>
    private static IReadOnlyDictionary<long, VectorFeatureTag> BuildFeatureTags(
        IEnumerable<EncDotNet.S100.Pipelines.Vector.Feature> features)
    {
        var tags = new Dictionary<long, VectorFeatureTag>();
        foreach (var feature in features)
        {
            object? depthValue = null;
            if (string.Equals(feature.FeatureType, "DepthContour", StringComparison.Ordinal) &&
                feature.Attributes.TryGetValue("valueOfDepthContour", out var depthRaw) &&
                depthRaw is not null)
            {
                depthValue = depthRaw;
            }

            tags[feature.Id] = new VectorFeatureTag(feature.FeatureType, depthValue);
        }

        return tags;
    }

    /// <summary>
    /// Builds the cache key for the <em>unfiltered</em> rule output
    /// (<see cref="VectorPipeline.ExecuteRulesAsync"/>): every
    /// <see cref="MarinerSettings"/> field, plus the display mode only when the
    /// catalogue's rules can see it (<paramref name="displayModeId"/> non-null,
    /// see <see cref="VectorPipeline.RuleOutputDependsOnDisplayMode"/>).
    /// </summary>
    /// <remarks>
    /// The display category, hidden viewing groups and hidden display planes
    /// are left out: they only filter the rule output, so changing them reuses
    /// the cached list instead of running the Part 9A Lua rules again. Palette
    /// and symbol / text scale are left out too: the Lua rules emit colour
    /// tokens and nominal sizes that the renderer resolves afterwards.
    /// </remarks>
    /// <param name="mariner">Mariner display preferences.</param>
    /// <param name="displayModeId">
    /// The active display mode when the rule output depends on it, otherwise
    /// <see langword="null"/>.
    /// </param>
    internal static string BuildRuleOutputCacheKey(MarinerSettings mariner, string? displayModeId)
    {
        ArgumentNullException.ThrowIfNull(mariner);

        var sb = new StringBuilder("rules;");
        AppendMarinerKey(sb, mariner);
        if (displayModeId is not null)
            sb.Append(";mode:").Append(displayModeId);
        return sb.ToString();
    }

    /// <summary>
    /// Identifies which area instructions of a cached rule output are visible,
    /// as a lowercase hex SHA-256 over their positions in
    /// <paramref name="unfiltered"/>. The pattern priority-clip only reads area
    /// fills (patterns, and the opaque solid fills that occlude them), so keying
    /// the clip cache on this signature lets a display toggle that leaves every
    /// area as it was (hiding rocks, text or other point and line content) reuse
    /// the clipped geometry.
    /// </summary>
    /// <param name="unfiltered">The rule output, from <see cref="VectorPipeline.ExecuteRulesAsync"/>.</param>
    /// <param name="visible">
    /// <paramref name="unfiltered"/> after <see cref="VectorPipeline.ApplyDisplayFilters"/>:
    /// the same instruction objects, in the same order.
    /// </param>
    internal static string BuildVisibleAreaSignature(
        IReadOnlyList<DrawingInstruction> unfiltered,
        IReadOnlyList<DrawingInstruction> visible)
    {
        ArgumentNullException.ThrowIfNull(unfiltered);
        ArgumentNullException.ThrowIfNull(visible);

        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(
            System.Security.Cryptography.HashAlgorithmName.SHA256);
        Span<byte> buffer = stackalloc byte[sizeof(int)];
        var next = 0;
        for (var i = 0; i < unfiltered.Count; i++)
        {
            var instruction = unfiltered[i];
            if (next >= visible.Count || !ReferenceEquals(visible[next], instruction))
                continue;

            next++;
            if (instruction is AreaInstruction)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(buffer, i);
                hash.AppendData(buffer);
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static void AppendMarinerKey(StringBuilder sb, MarinerSettings mariner)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        sb.Append("m:");
        sb.Append(mariner.SafetyContour.TotalMetres.ToString(c)).Append('|');
        sb.Append(mariner.SafetyDepth.TotalMetres.ToString(c)).Append('|');
        sb.Append(mariner.ShallowContour.TotalMetres.ToString(c)).Append('|');
        sb.Append(mariner.DeepContour.TotalMetres.ToString(c)).Append('|');
        sb.Append((int)mariner.DepthUnit).Append('|');
        sb.Append(mariner.FourShades ? '1' : '0');
        sb.Append(mariner.ShallowWaterDangers ? '1' : '0');
        sb.Append(mariner.PlainBoundaries ? '1' : '0');
        sb.Append(mariner.SimplifiedSymbols ? '1' : '0');
        sb.Append(mariner.FullLightLines ? '1' : '0');
        sb.Append(mariner.RadarOverlay ? '1' : '0');
        sb.Append(mariner.IgnoreScaleMinimum ? '1' : '0');
        sb.Append('|').Append(mariner.PreferredLanguages.ToString());
        sb.Append('|').Append(mariner.SafetyHeight.TotalMetres.ToString(c));
    }

    /// <summary>
    /// Resolves the cell's out-of-scale-band cutoff as the most-permissive
    /// (largest) <c>minimumDisplayScale</c> denominator across the
    /// <c>DataCoverage</c> features (S-101 FC §3.1.1 — the smallest scale, i.e.
    /// largest denominator, at which the cell is intended to be displayed).
    /// Detail features become invisible once the viewport is zoomed out beyond
    /// this band. Mapsui-free: the renderer multiplies this denominator by its
    /// denominator-to-resolution constant to obtain the maximum visible
    /// resolution it clamps onto the styles.
    /// </summary>
    /// <param name="features">The dataset's vector features.</param>
    /// <returns>
    /// The largest usable <c>minimumDisplayScale</c> denominator, or
    /// <see langword="null"/> when no <c>DataCoverage</c> feature carries one.
    /// When several <c>DataCoverage</c> features declare different bands, the
    /// most permissive (largest denominator) is used so detail stays visible
    /// wherever any coverage region still permits it. A coverage whose
    /// declared pair is inverted (minimum finer than maximum) is normalised
    /// first via <see cref="DisplayScaleRange.FromDeclared"/>.
    /// </returns>
    internal static int? ResolveOutOfBandMinDisplayScale(
        IEnumerable<EncDotNet.S100.Pipelines.Vector.Feature> features)
    {
        ArgumentNullException.ThrowIfNull(features);

        int? minDisplayScale = null;
        foreach (var feature in features)
        {
            if (!string.Equals(feature.FeatureType, "DataCoverage", StringComparison.Ordinal))
                continue;

            var window = DisplayScaleRange.FromDeclared(
                ParseDenominator(feature, "minimumDisplayScale"),
                ParseDenominator(feature, "maximumDisplayScale"));
            if (window.Minimum is not int denom)
                continue;

            minDisplayScale = minDisplayScale is null ? denom : Math.Max(minDisplayScale.Value, denom);
        }

        return minDisplayScale;
    }

    /// <summary>
    /// Resolves the cell's finest intended display scale as the smallest
    /// <c>maximumDisplayScale</c> denominator across the <c>DataCoverage</c>
    /// features (S-101 FC §3.1.1), each coverage's pair normalised first via
    /// <see cref="DisplayScaleRange.FromDeclared"/>. It breaks ties between
    /// overlapping cells of the same minimum display scale (see
    /// <see cref="CellScaleRanking"/>).
    /// </summary>
    /// <param name="features">The dataset's vector features.</param>
    /// <returns>
    /// The smallest usable <c>maximumDisplayScale</c> denominator, or
    /// <see langword="null"/> when no <c>DataCoverage</c> feature carries one.
    /// </returns>
    internal static int? ResolveCellMaximumDisplayScale(
        IEnumerable<EncDotNet.S100.Pipelines.Vector.Feature> features)
    {
        ArgumentNullException.ThrowIfNull(features);

        int? maxDisplayScale = null;
        foreach (var feature in features)
        {
            if (!string.Equals(feature.FeatureType, "DataCoverage", StringComparison.Ordinal))
                continue;

            var window = DisplayScaleRange.FromDeclared(
                ParseDenominator(feature, "minimumDisplayScale"),
                ParseDenominator(feature, "maximumDisplayScale"));
            if (window.Maximum is not int denom)
                continue;

            maxDisplayScale = maxDisplayScale is null ? denom : Math.Min(maxDisplayScale.Value, denom);
        }

        return maxDisplayScale;
    }

    /// <summary>
    /// Resolves the cell's optimum display scale as the smallest
    /// <c>optimumDisplayScale</c> denominator across the <c>DataCoverage</c>
    /// features (S-101 FC §3.1.1). A cell converted from S-57 carries its
    /// compilation scale here (S-65 Annex B §2.2.6) and no minimum display
    /// scale, so it is ranked by it (see <see cref="CellScaleRanking"/>); an
    /// <c>M_CSCL</c> cut gives its pieces coarser values, so the smallest is the
    /// cell's own.
    /// </summary>
    /// <param name="features">The dataset's vector features.</param>
    /// <returns>
    /// The smallest positive <c>optimumDisplayScale</c> denominator, or
    /// <see langword="null"/> when no <c>DataCoverage</c> feature carries one.
    /// </returns>
    internal static int? ResolveCellOptimumDisplayScale(
        IEnumerable<EncDotNet.S100.Pipelines.Vector.Feature> features)
    {
        ArgumentNullException.ThrowIfNull(features);

        int? optimum = null;
        foreach (var feature in features)
        {
            if (string.Equals(feature.FeatureType, "DataCoverage", StringComparison.Ordinal)
                && ParseDenominator(feature, "optimumDisplayScale") is int denom)
            {
                optimum = optimum is null ? denom : Math.Min(optimum.Value, denom);
            }
        }

        return optimum;
    }

    /// <summary>
    /// The cell's rank among overlapping cells (see <see cref="CellScaleRanking"/>):
    /// <paramref name="compilationScale"/> when known, otherwise the cell's
    /// minimum display scale with its maximum display scale as the tie-break,
    /// otherwise its optimum display scale (a cell converted from S-57).
    /// </summary>
    internal static CellRank? ResolveCellRank(
        IReadOnlyCollection<EncDotNet.S100.Pipelines.Vector.Feature> features, int? compilationScale = null) =>
        CellScaleRanking.Rank(
            compilationScale,
            ResolveOutOfBandMinDisplayScale(features),
            ResolveCellMaximumDisplayScale(features),
            ResolveCellOptimumDisplayScale(features));

    private static int? ParseDenominator(EncDotNet.S100.Pipelines.Vector.Feature feature, string attribute)
    {
        if (!feature.Attributes.TryGetValue(attribute, out var raw) || raw is null)
            return null;

        return int.TryParse(raw.ToString(), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var denom) && denom > 0
            ? denom
            : null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Reports the feature as the charted display list draws it, with no
    /// map's time filter or water level adjustment. The report of what one
    /// render drew is that render's <see cref="VectorPortrayalResult.DrawnFeatures"/>.
    /// </remarks>
    public FeatureInfo? GetFeatureInfo(string featureRef) =>
        FeatureAt(featureRef) is { } feature
            ? BuildFeatureInfo(feature, _chartedDrawingPriorities, adjustment: null)
            : null;

    /// <summary>
    /// Samples the nearest charted S-101 <c>Sounding</c> (per-point depth) to a
    /// WGS-84 location for depth assimilation, or <c>null</c> when the dataset
    /// contains no soundings. Delegates to
    /// <see cref="S101SoundingSampler.SampleNearest"/> (S-101 multipoint spatial
    /// records, S-100 Part 10a §10a-6).
    /// </summary>
    /// <param name="latitude">Latitude in decimal degrees (WGS-84).</param>
    /// <param name="longitude">Longitude in decimal degrees (WGS-84).</param>
    /// <returns>The nearest sounding sample, or <c>null</c>.</returns>
    public S101SoundingSample? SampleNearestSounding(double latitude, double longitude)
        => S101SoundingSampler.SampleNearest(_dataset.Document, latitude, longitude);

    /// <inheritdoc/>
    public int? SoundingDatumAt(double latitude, double longitude) =>
        SoundingDatumResolver.At(SoundingDatumAreas, latitude, longitude);

    /// <inheritdoc/>
    public int? SoundingDatum => SoundingDatumResolver.Predominant(SoundingDatumAreas);

    // The VerticalDatumOfData areas: the datum of heights and clearances
    // encoded as attributes (S-101 §5.1 note).
    private IReadOnlyList<SoundingDatumArea> DataDatumAreas
    {
        get
        {
            if (_dataDatums is { } areas)
                return areas;

            _featureIndex ??= BuildFeatureIndex();
            areas = SoundingDatumResolver.Resolve(_featureIndex.Values, SoundingDatumResolver.VerticalDatumOfDataFeatureType);
            _dataDatums = areas;
            return areas;
        }
    }

    /// <inheritdoc/>
    public ClearanceAdjustmentCounts ClearancesIn(BoundingBox view)
    {
        if (_lastAdjusted is not { Clearances.Count: > 0 } adjusted || _featureIndex is not { } index)
            return ClearanceAdjustmentCounts.None;

        var adjustedCount = 0;
        var notAdjusted = new Dictionary<ClearanceAdjustmentStatus, int>();
        foreach (var (id, rows) in adjusted.Clearances)
        {
            if (!index.TryGetValue(id, out var feature)
                || !feature.Coordinates.Any(p => p.Latitude >= view.SouthLatitude && p.Latitude <= view.NorthLatitude
                    && p.Longitude >= view.WestLongitude && p.Longitude <= view.EastLongitude))
            {
                continue;
            }

            foreach (var row in rows)
            {
                if (row.Status == ClearanceAdjustmentStatus.Adjusted)
                    adjustedCount++;
                else
                    notAdjusted[row.Status] = notAdjusted.GetValueOrDefault(row.Status) + 1;
            }
        }

        return new ClearanceAdjustmentCounts(adjustedCount, notAdjusted);
    }

    // A feature's vertical clearances from its record, keeping the complex
    // attribute structure; null for a feature without one.
    private S101DepthAdjustmentPortrayal.FeatureClearances? ClearancesOf(EncDotNet.S100.Pipelines.Vector.Feature feature)
    {
        if (FeatureRecord(feature.Id) is not { } record)
            return null;

        var clearances = S101VerticalClearances.Read(_dataset.Document, record);
        return clearances.Count == 0
            ? null
            : new S101DepthAdjustmentPortrayal.FeatureClearances(clearances, S101VerticalClearances.FeatureVerticalDatum(_dataset.Document, record));
    }

    private IReadOnlyList<SoundingDatumArea> SoundingDatumAreas
    {
        get
        {
            if (_soundingDatums is { } areas)
                return areas;

            _featureIndex ??= BuildFeatureIndex();
            areas = SoundingDatumResolver.Resolve(_featureIndex.Values);
            _soundingDatums = areas;
            return areas;
        }
    }

    /// <summary>
    /// The cell's scale rank against overlapping cells (see
    /// <see cref="CellScaleRanking"/>): the most permissive <c>DataCoverage</c>
    /// minimum display scale, the same rank the display uses to hide a coarser
    /// cell under a finer one. Smaller is finer; <see langword="null"/> when the
    /// cell declares none.
    /// </summary>
    public CellRank? CellRank => CellExtent.Rank;

    /// <inheritdoc/>
    /// <remarks>
    /// The most permissive <c>DataCoverage.minimumDisplayScale</c> and finest
    /// <c>maximumDisplayScale</c> (S-101 FC §3.1.1) and the <c>DataCoverage</c>
    /// areas; S-101 declares no compilation scale.
    /// </remarks>
    public VectorCellSummary CellSummary
    {
        get
        {
            if (_cellSummary is { } summary)
                return summary;

            _featureIndex ??= BuildFeatureIndex();
            summary = new VectorCellSummary(
                ResolveOutOfBandMinDisplayScale(_featureIndex.Values),
                ResolveCellMaximumDisplayScale(_featureIndex.Values),
                CompilationScale: null,
                CoverageAreaResolver.Resolve(new S101VectorSource(_dataset).GetFeatures().ToList()));
            _cellSummary = summary;
            return summary;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// DSID <c>DSED</c> (its leading whole number), the dataset reference date,
    /// and the last update applied (<see cref="UpdateReport"/>) or else the
    /// update number in the file name.
    /// </remarks>
    public ChartCellEdition? Edition =>
        _dataset.Document.Identification is { EditionNumber: int edition } id
            ? new ChartCellEdition(
                edition,
                _updateReport?.AppliedThroughUpdateNumber ?? id.UpdateNumber,
                ChartCellEditions.Date(id.DatasetReferenceDate))
            : null;

    /// <inheritdoc/>
    /// <remarks>The finest <c>DataCoverage.maximumDisplayScale</c>.</remarks>
    public int? CompilationScale => Metadata.DisplayScale?.Maximum;

    /// <summary>
    /// Whether the cell's <c>DataCoverage</c> contains a WGS-84 point. A cell
    /// that declares no coverage is treated as covering every point.
    /// </summary>
    /// <param name="latitude">Latitude in decimal degrees (WGS-84).</param>
    /// <param name="longitude">Longitude in decimal degrees (WGS-84).</param>
    /// <returns><see langword="true"/> when the cell covers the point.</returns>
    public bool CoversPoint(double latitude, double longitude)
    {
        var coverage = CellExtent.Coverage;
        if (coverage.Count == 0)
            return true;

        foreach (var area in coverage)
        {
            if (area.Contains(latitude, longitude))
                return true;
        }

        return false;
    }

    private (CellRank? Rank, IReadOnlyList<CoverageArea> Coverage) CellExtent
    {
        get
        {
            if (_cellExtent is { } extent)
                return extent;

            _featureIndex ??= BuildFeatureIndex();
            extent = (
                ResolveCellRank(_featureIndex.Values),
                CoverageAreaResolver.Resolve(_featureIndex.Values));
            _cellExtent = extent;
            return extent;
        }
    }

    /// <inheritdoc/>
    /// <remarks>As <see cref="GetFeatureInfo(string)"/>: the charted report, not one render's.</remarks>
    public FeatureInfo? GetFeatureInfoAt(int ordinal) =>
        FeatureAt(ordinal) is { } feature
            ? BuildFeatureInfo(feature, _chartedDrawingPriorities, adjustment: null)
            : null;

    /// <inheritdoc/>
    public IReadOnlyList<FeatureGeometryHit> HitTestFeatures(
        double latitude, double longitude, double radiusMeters)
    {
        // Enumerate the same insertion-ordered feature index GetFeatureInfoAt
        // indexes, so each hit's Ordinal round-trips to the same feature.
        _featureIndex ??= BuildFeatureIndex();
        return FeatureHitTester.HitTest(_featureIndex.Values, latitude, longitude, radiusMeters);
    }

    private void EnsureDecoder()
    {
        if (!_decoderLoaded)
        {
            // Validation and feature info decode with S-101's catalogue; an
            // S-101 chart uses the edition that draws it.
            _decoder = _featureCatalogueManager.GetDecoder(
                string.Equals(_catalogueSpec, DefaultSpec, StringComparison.Ordinal)
                    ? _featureCatalogueRef
                    : new SpecRef(DefaultSpec, default));
            _decoderLoaded = true;
        }
    }

    // Validation checks the chart against the feature catalogue of its own
    // edition (CatalogueEditions.ValidationFeatureCatalogue), not the one that
    // draws it: a converted 2.0 chart keeps its 2.0 classes and values.
    private FeatureCatalogueDecoder? ValidationDecoder()
    {
        EnsureDecoder();
        if (!CatalogueEdition.IsConverted)
            return _decoder;
        if (CatalogueEditions.ValidationFeatureCatalogue(_catalogueSpec, CatalogueEdition.Declared) == _featureCatalogueRef)
            return _decoder;
        try
        {
            return CatalogueEditions.ValidationDecoder(_featureCatalogueManager, _catalogueSpec, CatalogueEdition.Declared) ?? _decoder;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or System.Xml.XmlException)
        {
            return _decoder;
        }
    }

    /// <summary>
    /// Runs the V-4 S-101 validation rule pack
    /// (<see cref="S101DatasetRules.Default"/>) against the parsed
    /// document, returning the resulting <see cref="ValidationReport"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Implements the processor integration shape defined by
    /// <c>docs/design/enc-validation-checks.md</c>: the document is
    /// projected through the spec-vocabulary
    /// <see cref="S101DatasetView"/> façade (design §3.1, option (b))
    /// using the bundled <see cref="FeatureCatalogueDecoder"/> for
    /// FC-conformance rules, then handed to the cached default rule
    /// set. The report is cached on first call; subsequent calls
    /// return the same instance (design §9.4).
    /// </para>
    /// <para>
    /// When no S-101 Feature Catalogue is available the façade is
    /// built without a decoder; rules requiring catalogue lookup
    /// (for example <c>S158-100-100_0004</c>, <c>S158-100-100_0005</c>) degrade to no-ops per
    /// design §8.1. Reader-level parse failures occur in the
    /// constructor and never reach this method; the
    /// <c>S101-PROJ-PARSE</c> rule is a documented placeholder for
    /// future reader diagnostics (design §5.2 Stance A).
    /// </para>
    /// </remarks>
    public ValidationReport? Validate() => Validate(context: null);

    /// <summary>
    /// Runs <see cref="S101DatasetRules.Default"/> with <paramref name="context"/>,
    /// for example one whose <see cref="ValidationContext.Services"/> carries
    /// the <see cref="S101DatasetFiles"/> the cell was read from, so the
    /// S-158:101 update, exchange-set and encoding checks run. The processor
    /// doesn't keep the files' bytes itself. Only the report without a context
    /// is cached.
    /// </summary>
    /// <param name="context">The validation context, or <see langword="null"/> for the default.</param>
    /// <returns>The report, or <see langword="null"/> for an S-401 cell, which has no rule pack.</returns>
    public ValidationReport? Validate(ValidationContext? context)
    {
        // The bundled rule pack asserts S-101 normative clauses (its findings
        // carry S-158:101 check ids), so it must not be run against an S-401
        // inland cell read through this same processor: the products share an
        // encoding, not a rule set. Returning null is the contract's "no rule
        // pack for this spec" answer (distinct from an empty report, which
        // means "rules ran and found nothing") and is what the CLI reports as
        // "no rules available". An S-401 pack can be built from the IEHG
        // S-158:401 validation checks when those leave draft.
        if (!string.Equals(_catalogueSpec, DefaultSpec, StringComparison.Ordinal))
            return null;

        if (context is not null)
            return S101DatasetRules.Default.Run(S101DatasetView.From(_dataset.Document, ValidationDecoder()), context);

        if (!_validationCached)
        {
            var view = S101DatasetView.From(_dataset.Document, ValidationDecoder());
            _validationReport = S101DatasetRules.Default.Run(view);
            _validationCached = true;
        }
        return _validationReport;
    }

    /// <summary>
    /// Each feature's highest drawing priority among <paramref name="instructions"/>,
    /// keyed by feature reference.
    /// </summary>
    internal static IReadOnlyDictionary<string, int> DrawingPriorities(IEnumerable<DrawingInstruction> instructions)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var instruction in instructions)
        {
            if (string.IsNullOrEmpty(instruction.FeatureReference))
                continue;
            if (!result.TryGetValue(instruction.FeatureReference, out var priority) || instruction.DrawingPriority > priority)
                result[instruction.FeatureReference] = instruction.DrawingPriority;
        }

        return result;
    }

    // The feature's drawing priority in the charted display list, or null.
    private int? ChartedDrawingPriority(string featureRef) =>
        _chartedDrawingPriorities is { } priorities && priorities.TryGetValue(featureRef, out var priority) ? priority : null;

    private S101FeatureRecord? FeatureRecord(long featureId)
    {
        _featureRecords ??= _dataset.Document.Features
            .GroupBy(f => (long)f.RecordId)
            .ToDictionary(g => g.Key, g => g.First());
        return _featureRecords.GetValueOrDefault(featureId);
    }

    // The pick report of a feature as a render drew it: the drawing priorities
    // of its display list, and the water level adjustment it applied, if any.
    private FeatureInfo BuildFeatureInfo(
        EncDotNet.S100.Pipelines.Vector.Feature feature,
        IReadOnlyDictionary<string, int>? drawingPriorities,
        S101DepthAdjustmentPortrayal.Result? adjustment)
    {
        // Read the attributes from the feature record, not the portrayal's
        // attribute dictionary, which keeps one value per code (#1156), and
        // follow its information and feature associations (#1157).
        var record = FeatureRecord(feature.Id);
        var document = _dataset.Document;
        var chartDecoder = ChartEditionDecoder();
        IReadOnlyList<PickAttribute> attributes = record is not null
            ? [.. S101PickReport.Attributes(document, record.Attributes, _decoder, chartDecoder),
               .. S101PickReport.InformationRows(document, record, _decoder, chartDecoder)]
            : FeatureInfoBuilder.BuildFlat(
                feature.Attributes.Select(kv =>
                    new KeyValuePair<string, string?>(kv.Key, kv.Value?.ToString())),
                _decoder);
        var references = record is not null
            ? S101PickReport.FeatureReferences(document, record, id => FeatureRecord(id), _decoder)
            : [];

        // Resolve any `fileReference` attribute (S-101 FC; alias TXTDSC /
        // NTXTDS) to the textual content of the external file it names,
        // co-located in the dataset's exchange set, so the pick / object-info
        // path can surface it (e.g. Caution Area, Tidal Stream Panel Data).
        if (_externalTextResolver is not null)
            attributes = FeatureInfoBuilder.ResolveFileReferences(attributes, _externalTextResolver);

        // S-98 Appendix D-3 / S-164 WLAFeatureInformation: a depth feature the
        // drawn chart adjusted says by how much and what it now shows.
        if (adjustment is not null)
            attributes = [.. attributes, .. AdjustmentRows(adjustment, feature)];

        var featureRef = feature.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var edition = EditionInfo(feature.FeatureType, chartDecoder);
        return new FeatureInfo
        {
            FeatureRef = featureRef,
            FeatureType = feature.FeatureType,
            FeatureTypeName = _decoder?.ResolveFeatureTypeName(edition?.ConvertedFromType is not null
                ? DrawnFeatureType(feature.FeatureType)
                : feature.FeatureType),
            Edition = edition,
            Attributes = attributes,
            References = references,
            DrawingPriority = drawingPriorities is not null && drawingPriorities.TryGetValue(featureRef, out var priority) ? priority : null,
            Geometry = ((IS100Feature)feature).GeometryType,
        };
    }

    // The edition that drew the cell, for a product bundled at several
    // editions, and what converting it changed (catalogue-versions-ux.md D10).
    private FeatureEditionInfo? EditionInfo(string featureType, FeatureCatalogueDecoder? chartDecoder)
    {
        if (!CatalogueEditions.VersionedProducts.Contains(_catalogueSpec) || CatalogueEdition.Edition is not { } drawnWith)
            return null;

        var chartEdition = CatalogueEdition.Declared is { } declared && declared != drawnWith ? declared : (SpecVersion?)null;
        var drawnType = DrawnFeatureType(featureType);
        return string.Equals(drawnType, featureType, StringComparison.Ordinal)
            ? new FeatureEditionInfo(drawnWith, chartEdition)
            : new FeatureEditionInfo(drawnWith, chartEdition, featureType, chartDecoder?.ResolveFeatureTypeName(featureType));
    }

    // The type the drawing catalogue portrays a feature as: a type an earlier
    // edition named differently becomes the one that replaced it, as the Lua
    // data provider presents it (S101LegacyFeatureNames).
    private string DrawnFeatureType(string featureType)
    {
        if (_decoder is not { } decoder || decoder.ResolveFeatureTypeName(featureType) is not null)
            return featureType;
        var drawn = S101LegacyFeatureNames.Normalize(featureType, isDefined: code => decoder.ResolveFeatureTypeName(code) is not null);
        return decoder.ResolveFeatureTypeName(drawn) is not null ? drawn : featureType;
    }

    // The bundled catalogue of the edition the cell was made for when an
    // edition after it draws the cell, so values only it defines stay in the
    // pick report; null when the cell isn't converted or that edition isn't bundled.
    private FeatureCatalogueDecoder? ChartEditionDecoder()
    {
        if (!CatalogueEdition.IsConverted
            || CatalogueEditions.ValidationFeatureCatalogue(_catalogueSpec, CatalogueEdition.Declared).Edition == default)
        {
            return null;
        }

        try
        {
            return CatalogueEditions.ValidationDecoder(_featureCatalogueManager, _catalogueSpec, CatalogueEdition.Declared);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or System.Xml.XmlException)
        {
            return null;
        }
    }

    // What the water level does to each vertical clearance (clearance water
    // level adjustment §2.7): the water level on its datum, the water level
    // above the clearance datum and the clearance at it, or why it isn't
    // adjusted.
    private static IEnumerable<PickAttribute> ClearanceRows(IReadOnlyList<S101ClearanceAdjustment.Row> rows)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        static LocalizableText Datum(int? code) =>
            (code is { } d ? VerticalDatums.GetText(d) : null) ?? PickText.Of("Clearance_UndeclaredDatum");
        static string Signed(double metres) => metres.ToString("+0.0;-0.0;0.0", System.Globalization.CultureInfo.InvariantCulture);

        foreach (var row in rows)
        {
            var code = row.Clearance.AttributeCode;
            if (row.WaterLevel is { } level)
            {
                yield return new PickAttribute
                {
                    Code = $"waterLevelAdjustment.{code}.waterLevel",
                    NameText = PickText.Of("Clearance_WaterLevel"),
                    RawValue = level.HeightMeters.ToString("0.0#", c),
                    ValueText = level.UncertaintyMeters is { } u
                        ? PickText.Of("Clearance_AboveDatumWithUncertainty", Signed(level.HeightMeters), Datum(level.VerticalDatum), u.ToString("0.0#", c))
                        : PickText.Of("Clearance_AboveDatum", Signed(level.HeightMeters), Datum(level.VerticalDatum)),
                };
            }

            if (row.Status != ClearanceAdjustmentStatus.Adjusted || row.AboveClearanceDatum is not { } above)
            {
                var reason = ClearanceAdjustmentText.GetText(row.Status);
                yield return new PickAttribute
                {
                    Code = $"waterLevelAdjustment.{code}",
                    NameText = PickText.Of("Clearance_Adjusted"),
                    RawValue = row.Status.ToString(),
                    ValueText = row.Clearance.ValueMeters is { } value
                        ? PickText.Of("Clearance_NotAdjustedCharted", reason, value.ToString("0.0#", c))
                        : PickText.Of("Clearance_NotAdjusted", reason),
                };
                continue;
            }

            if (row.WaterLevel is { } wl && Math.Abs(wl.HeightMeters - above) > 0.05)
            {
                yield return new PickAttribute
                {
                    Code = $"waterLevelAdjustment.{code}.aboveClearanceDatum",
                    NameText = PickText.Of("Clearance_AboveClearanceDatum"),
                    RawValue = above.ToString("0.0", c),
                    ValueText = PickText.Of("Clearance_HighestAboveDatum", Signed(above), Datum(row.Datum.VerticalDatum)),
                };
            }

            if (row.AdjustedMeters is { } adjusted && row.Clearance.ValueMeters is { } chartedValue)
            {
                yield return new PickAttribute
                {
                    Code = $"waterLevelAdjustment.{code}",
                    NameText = PickText.Of("Clearance_Adjusted"),
                    RawValue = adjusted.ToString("0.0#", c),
                    ValueText = Combined(row.Clearance.UncertaintyMeters, row.WaterLevel?.UncertaintyMeters) is { } sigma
                        ? PickText.Of("Adjusted_ChartedWithUncertainty", adjusted.ToString("0.0#", c), sigma.ToString("0.0#", c), chartedValue.ToString("0.0#", c))
                        : PickText.Of("Adjusted_Charted", adjusted.ToString("0.0#", c), chartedValue.ToString("0.0#", c)),
                };
            }
        }
    }

    // Independent uncertainties combine as the root of the sum of squares
    // (chart-wide water level adjustment §3.3); null when neither is known.
    private static double? Combined(double? a, double? b) =>
        a is null && b is null ? null : Math.Sqrt(((a ?? 0) * (a ?? 0)) + ((b ?? 0) * (b ?? 0)));

    private static IEnumerable<PickAttribute> AdjustmentRows(S101DepthAdjustmentPortrayal.Result drawn, EncDotNet.S100.Pipelines.Vector.Feature feature)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        if (drawn.Clearances.TryGetValue(feature.Id, out var clearances))
        {
            foreach (var row in ClearanceRows(clearances))
                yield return row;
        }

        if (drawn.AdjustedSoundings.Contains(feature.Id))
        {
            yield return new PickAttribute
            {
                Code = "waterLevelAdjustment",
                NameText = PickText.Of("Adjusted_WaterLevelAdjustment"),
                RawValue = "sounding",
                ValueText = PickText.Of("Adjusted_Soundings"),
            };
            yield break;
        }

        if (!drawn.Heights.TryGetValue(feature.Id, out var h))
            yield break;

        yield return new PickAttribute
        {
            Code = "waterLevelAdjustment",
            NameText = PickText.Of("Clearance_WaterLevel"),
            RawValue = h.ToString("0.0", c),
            ValueText = PickText.Of("Adjusted_LowestWaterLevel", h.ToString("+0.0;-0.0;0.0", c)),
        };
        foreach (var attribute in S101VerticalShift.DepthAttributes)
        {
            if (feature.Attributes.TryGetValue(attribute, out var raw)
                && raw is not null
                && double.TryParse(raw.ToString(), System.Globalization.NumberStyles.Float, c, out var charted))
            {
                yield return new PickAttribute
                {
                    Code = "adjusted." + attribute,
                    NameText = PickText.Of("Adjusted_Attribute", attribute),
                    RawValue = (charted + h).ToString("0.0#", c),
                    ValueText = PickText.Of("Adjusted_Charted", (charted + h).ToString("0.0#", c), charted.ToString("0.0#", c)),
                };
            }
        }
    }

    /// <inheritdoc/>
    public IEnumerable<FeatureSummary> EnumerateFeatures()
    {
        _featureIndex ??= BuildFeatureIndex();
        EnsureDecoder();

        int i = 0;
        foreach (var feature in _featureIndex.Values)
        {
            yield return new FeatureSummary
            {
                FeatureRef = feature.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Ordinal = i++,
                FeatureType = feature.FeatureType,
                FeatureTypeName = _decoder?.ResolveFeatureTypeName(feature.FeatureType),
            };
        }
    }

    /// <summary>
    /// The pick report as one render drew it (<see cref="VectorPortrayalResult.DrawnFeatures"/>):
    /// that render's drawing priorities and water level adjustment, so a pick
    /// in a map reports what that map drew even when another map rendered the
    /// cell since.
    /// </summary>
    private sealed class DrawnFeatureInfo(
        S101DatasetProcessor owner,
        IReadOnlyDictionary<string, int> drawingPriorities,
        S101DepthAdjustmentPortrayal.Result? adjustment) : IDrawnFeatureInfoSource
    {
        /// <inheritdoc />
        public IReadOnlyList<FeatureGeometryHit> HitTestFeatures(double latitude, double longitude, double radiusMeters) =>
            owner.HitTestFeatures(latitude, longitude, radiusMeters);

        /// <inheritdoc />
        public S100FeatureGeometry? GetFeatureGeometryAt(int ordinal) =>
            ((IDatasetProcessor)owner).GetFeatureGeometryAt(ordinal);

        /// <inheritdoc />
        public FeatureInfo? GetFeatureInfo(string featureRef) =>
            owner.FeatureAt(featureRef) is { } feature
                ? owner.BuildFeatureInfo(feature, drawingPriorities, adjustment)
                : null;

        /// <inheritdoc />
        public FeatureInfo? GetFeatureInfoAt(int ordinal) =>
            owner.FeatureAt(ordinal) is { } feature
                ? owner.BuildFeatureInfo(feature, drawingPriorities, adjustment)
                : null;
    }

    private EncDotNet.S100.Pipelines.Vector.Feature? FeatureAt(string featureRef)
    {
        if (!long.TryParse(featureRef, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var featureId))
            return null;

        _featureIndex ??= BuildFeatureIndex();
        if (!_featureIndex.TryGetValue(featureId, out var feature))
            return null;

        EnsureDecoder();
        return feature;
    }

    private EncDotNet.S100.Pipelines.Vector.Feature? FeatureAt(int ordinal)
    {
        _featureIndex ??= BuildFeatureIndex();
        if (ordinal < 0 || ordinal >= _featureIndex.Count)
            return null;

        EnsureDecoder();
        // Dictionary preserves insertion order; the ordinal matches
        // EnumerateFeatures' enumeration position.
        return System.Linq.Enumerable.ElementAt(_featureIndex.Values, ordinal);
    }

    private Dictionary<long, EncDotNet.S100.Pipelines.Vector.Feature> BuildFeatureIndex()
    {
        var vectorSource = new S101VectorSource(_dataset);
        var features = vectorSource.GetFeatures();
        var index = new Dictionary<long, EncDotNet.S100.Pipelines.Vector.Feature>(features.Count);
        foreach (var f in features)
            index[f.Id] = f;
        return index;
    }
}

/// <summary>Feature geometry with some ids answered from a fixed map (split depth features, #1132).</summary>
internal sealed class OverlayGeometryProvider(IFeatureGeometryProvider inner, IReadOnlyDictionary<long, FeatureGeometry> overlay) : IFeatureGeometryProvider
{
    /// <inheritdoc />
    public FeatureGeometry? GetGeometry(string featureReference) =>
        long.TryParse(featureReference, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var id)
        && overlay.TryGetValue(id, out var geometry)
            ? geometry
            : inner.GetGeometry(featureReference);
}
