using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Datasets.S131;
using EncDotNet.S100.Datasets.S131.DataModel;
using EncDotNet.S100.Datasets.S131.Validation;
using EncDotNet.S100.Features;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Scripting;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// <see cref="IDatasetProcessor"/> for IHO S-131 Marine Harbour
/// Infrastructure GML datasets. Drives the S-100 Part 9A Lua portrayal
/// pipeline (the same engine used by S-101), combining GML data reading
/// with Lua-based portrayal — a first in this codebase.
/// </summary>
/// <remarks>
/// <para>
/// S-131 Edition 2.0.0 (feature and portrayal catalogues). Application
/// namespace <c>http://www.iho.int/S131/2.0</c> (<c>http://www.iho.int/S131/1.0</c>
/// in Edition 1.0.0) over the S-100 GML 5.0 profile.
/// </para>
/// <para>
/// Unlike the other GML-encoded products (S-122, S-124, S-125, S-127, S-128,
/// S-411, S-421) which extend <see cref="GmlDatasetProcessorBase{TFeature}"/>
/// for XSLT portrayal, S-131 uses a custom processor because its portrayal
/// catalogue is Lua-based (Part 9A), requiring the same pipeline shape as
/// <see cref="S101DatasetProcessor"/>.
/// </para>
/// </remarks>
public sealed class S131DatasetProcessor : IDatasetProcessor, IVectorPortrayalSource, ILoadedDatasetProjection, ICatalogueEditionProcessor
{
    private readonly S131Dataset _dataset;
    private readonly PortrayalCatalogueManager _catalogueManager;
    private readonly PortrayalCatalogueProvider _provider;
    private readonly SpecRef _featureCatalogueRef;
    private readonly SpecRef _portrayalCatalogueRef;
    private readonly S131PortrayalCatalogue _catalogue;
    private readonly ILuaEngine _luaEngine;
    private readonly FeatureCatalogueManager _featureCatalogueManager;
    private readonly string _fileName;
    private readonly string _datasetContentHash;
    private string? _contentScope;
    private readonly SemaphoreSlim _renderGate = new(1, 1);
    private FeatureCatalogueDecoder? _decoder;
    private bool _decoderLoaded;
    private ValidationReport? _validationReport;
    private bool _validationCached;

    /// <inheritdoc/>
    public SpecRef Spec { get; }

    /// <inheritdoc />
    public LoadedDatasetData CreateLoadedData() => new S131DatasetData(_dataset);

    /// <inheritdoc/>
    public SpecVersionAssessment? VersionAssessment { get; }

    /// <inheritdoc/>
    public CatalogueEditionChoice CatalogueEdition { get; }

    /// <inheritdoc/>
    public EncDotNet.S100.DataModel.AxisOrderAssessment? AxisOrder => _dataset.AxisOrder;

    /// <summary>
    /// Initializes a new <see cref="S131DatasetProcessor"/> from a file path.
    /// </summary>
    /// <param name="path">Path to the S-131 GML dataset file.</param>
    /// <param name="catalogueManager">Supplies the S-131 portrayal catalogues.</param>
    /// <param name="luaEngine">Lua engine that executes the portrayal catalogue's rules.</param>
    /// <param name="featureCatalogueManager">Supplies the S-131 feature catalogues.</param>
    /// <param name="catalogueEditions">
    /// Chooses the bundled catalogue edition that draws the dataset, from the
    /// edition it declares; see <see cref="CatalogueEdition"/>.
    /// <see langword="null"/> draws with the latest bundled edition.
    /// </param>
    public S131DatasetProcessor(
        string path,
        PortrayalCatalogueManager catalogueManager,
        ILuaEngine luaEngine,
        FeatureCatalogueManager featureCatalogueManager,
        CatalogueEditions? catalogueEditions = null)
        : this(File.OpenRead(path), Path.GetFileName(path), catalogueManager, luaEngine, featureCatalogueManager, catalogueEditions)
    {
    }

    /// <summary>
    /// Initializes a new <see cref="S131DatasetProcessor"/> by reading the
    /// dataset file <paramref name="relativePath"/> from
    /// <paramref name="source"/>. Used by exchange-set bulk loading.
    /// </summary>
    public S131DatasetProcessor(
        IAssetSource source,
        string relativePath,
        PortrayalCatalogueManager catalogueManager,
        ILuaEngine luaEngine,
        FeatureCatalogueManager featureCatalogueManager,
        CatalogueEditions? catalogueEditions = null)
        : this(
            AssetSourceHelpers.OpenSeekable(source, relativePath),
            AssetSourceHelpers.GetFileName(relativePath),
            catalogueManager,
            luaEngine,
            featureCatalogueManager,
            catalogueEditions)
    {
    }

    private S131DatasetProcessor(
        Stream datasetStream,
        string fileName,
        PortrayalCatalogueManager catalogueManager,
        ILuaEngine luaEngine,
        FeatureCatalogueManager featureCatalogueManager,
        CatalogueEditions? catalogueEditions)
    {
        ArgumentNullException.ThrowIfNull(datasetStream);
        _fileName = fileName;
        _luaEngine = luaEngine;
        _catalogueManager = catalogueManager;
        _datasetContentHash = DatasetContentHash.HashAndRewind(ref datasetStream);
        using (datasetStream)
        {
            _dataset = S131Dataset.Open(datasetStream);
        }
        _featureCatalogueManager = featureCatalogueManager;

        // S-131 declares its edition in the GML DatasetIdentificationInformation
        // (productEdition); surface it so the pipeline can warn on a mismatch
        // with the edition this build implements. S-131 PC Ed 2.0.0.
        Spec = !string.IsNullOrWhiteSpace(_dataset.DeclaredEdition)
            && SpecVersion.TryParse(_dataset.DeclaredEdition, out var s131Edition)
            ? new SpecRef("S-131", s131Edition)
            : new SpecRef("S-131", default);

        // The catalogue edition that draws this dataset (Latest unless the
        // host set a policy), and the manager slots holding its catalogues.
        SpecVersion? declared = Spec.Edition == default ? null : Spec.Edition;
        var selection = catalogueEditions?.Select(Spec.Name, declared)
            ?? CatalogueEditions.SelectLatest(Spec.Name, declared);
        CatalogueEdition = selection.Choice;
        _featureCatalogueRef = selection.FeatureCatalogue;
        _portrayalCatalogueRef = selection.PortrayalCatalogue;
        _provider = catalogueManager.GetProvider(_portrayalCatalogueRef);
        _catalogue = new S131PortrayalCatalogue(_provider, _luaEngine);

        Diagnostics.CatalogueResolutionDiagnostics.Report(this, Spec, _catalogue.CatalogueRef, "portrayal");
        VersionAssessment = SupportedSpecEditions.Assess(Spec, _catalogue.CatalogueRef);
    }

    // The content scope: the dataset bytes, its spec and the content hashes of
    // the feature and portrayal catalogues that draw it (the S-101 processor's
    // instruction-cache key does the same), so a cached tile is never reused
    // after a catalogue edition, pin or custom catalogue changes.
    private async ValueTask<string> GetContentScopeAsync(CancellationToken cancellationToken)
    {
        if (_contentScope is not null)
            return _contentScope;
        var fcHash = await _featureCatalogueManager.GetCatalogueHashAsync(_featureCatalogueRef, cancellationToken).ConfigureAwait(false);
        var pcHash = await _catalogueManager.GetCatalogueHashAsync(_portrayalCatalogueRef, cancellationToken).ConfigureAwait(false);
        return _contentScope = $"ds:{_datasetContentHash}|spec:{Spec}|fc:{fcHash ?? "none"}|pc:{pcHash ?? _catalogue.CatalogueRef.ToString()}";
    }

    /// <inheritdoc/>
    public async Task<VectorPortrayalResult> BuildVectorPortrayalAsync(RenderContext? context = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Serialize against re-entrant renders sharing the long-lived catalogue
        // palette / ECDIS state; snapshot everything so the result is safe to
        // convert to Mapsui layers off the gate.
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

    private async Task<VectorPortrayalResult> BuildVectorPortrayalCoreAsync(RenderContext? context, CancellationToken cancellationToken)
    {
        var mariner = context?.Mariner ?? MarinerSettings.Default;

        var fc = _featureCatalogueManager.GetCatalogue(_featureCatalogueRef)
            ?? throw new InvalidOperationException(
                "S-131 feature catalogue is required to render the dataset but none was provided.");

        Console.WriteLine("[S131] Starting Part 9A Lua portrayal pipeline (GML+Lua)...");

        // Set up palette
        var paletteType = context?.Palette ?? PaletteType.Day;
        await _catalogue.SwitchPaletteAsync(paletteType, cancellationToken).ConfigureAwait(false);
        context?.EcdisDisplay?.ApplyTo(_catalogue);
        var palette = _catalogue.ActivePalette;

        // Run the Lua portrayal pipeline. S-131 is Lua-only — its portrayal
        // catalogue contains no XSLT rules — so the VectorPipeline's XSLT stage
        // selects zero rules and the XsltRuleExecutor short-circuits before
        // touching the feature source. We therefore pass the real GML feature
        // source (consistent with every other feature product); the central
        // gate, not a bespoke empty source, is what avoids the FeatureXML cost.
        // All drawing instructions come from the Lua executor (Stage 4).
        var executor = new S131LuaRuleExecutor(_luaEngine, _dataset, _catalogue, fc);
        var featureSource = new GmlFeatureXmlSource<S131Feature>(_dataset.Features);
        var pipeline = new PortrayalPipeline(executor);
        var portrayalLayer = await pipeline.ProcessAsync(
                featureSource, _catalogue, mariner: mariner, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var prepared = ((IVectorLayer)portrayalLayer).Instructions;

        var prewarm = await CataloguePreWarm.ForInstructionsAsync(_catalogue, prepared, cancellationToken).ConfigureAwait(false);

        var geometryProvider = new FeatureGeometryProvider<S131Feature>(_dataset.Features);
        Console.WriteLine($"[S131] Prepared {prepared.Count} instructions");

        var info = $"{_fileName} — {_dataset.Features.Count} features, " +
                   $"{_dataset.InformationTypes.Count} info types, " +
                   $"{prepared.Count} instructions";

        return new VectorPortrayalResult
        {
            // S-131 (Marine Harbour Infrastructure) is out of S-98
            // Annex A Table 1-1 scope, so default plane derives from
            // MSC.530(106)/Rev.1 §App.2 layer 6 (catch-all overlays).
            SubLayers = new[]
            {
                new VectorSubLayer
                {
                    LayerKey = "s131.main",
                    LayerName = $"S-131: {_fileName}",
                    Instructions = prepared,
                    Plane = S98DisplayPlane.OtherChartOverlays,
                    WithinPlanePriority = 0,
                },
            },
            Palette = palette,
            GeometryProvider = geometryProvider,
            Product = "S-131",
            Spec = new SpecRef("S-131", default),
            SourceDatasetId = _fileName,
            ContentScope = await GetContentScopeAsync(cancellationToken).ConfigureAwait(false),
            Info = info,
            SymbolScale = context?.SymbolScale ?? 1.0,
            TextScale = context?.TextScale ?? 1.0,
            SymbolProvider = name => prewarm.ResolveSymbolSvg(name),
            SymbolTitleProvider = name => prewarm.ResolveSymbolTitle(name),
            SymbolGeometryProvider = name => prewarm.ResolveSymbol(name)?.Geometry,
            CatalogueSymbols = new CatalogueSymbolSet(_catalogue),
            AreaFillProvider = name => prewarm.ResolveAreaFill(name),
            LineStyleProvider = name => prewarm.ResolveLineStyle(name),
            FallbackGeographicExtent = ComputeGeographicExtent(),
        };
    }

    /// <inheritdoc/>
    public FeatureInfo? GetFeatureInfo(string featureRef)
    {
        // Feature refs are GML gml:id strings (translated from Lua numeric IDs
        // in HostPortrayalEmit).
        var feature = _dataset.Features.FirstOrDefault(f =>
            string.Equals(f.Id, featureRef, StringComparison.OrdinalIgnoreCase));
        if (feature is null)
            return null;

        EnsureDecoder();
        return BuildFeatureInfo(feature);
    }

    /// <inheritdoc/>
    public FeatureInfo? GetFeatureInfoAt(int ordinal)
    {
        if (ordinal < 0 || ordinal >= _dataset.Features.Count)
            return null;

        EnsureDecoder();
        return BuildFeatureInfo(_dataset.Features[ordinal]);
    }

    /// <inheritdoc/>
    public IEnumerable<FeatureSummary> EnumerateFeatures()
    {
        EnsureDecoder();
        for (int i = 0; i < _dataset.Features.Count; i++)
        {
            var f = _dataset.Features[i];
            yield return new FeatureSummary
            {
                FeatureRef = f.Id,
                Ordinal = i,
                FeatureType = f.FeatureType,
                FeatureTypeName = _decoder?.ResolveFeatureTypeName(f.FeatureType),
            };
        }
    }

    /// <inheritdoc/>
    public ValidationReport? Validate()
    {
        if (!_validationCached)
        {
            _validationReport = ValidationRunner.Run(
                _dataset,
                static raw => S131HarbourInfrastructureDataset.From(raw, out _),
                S131HarbourInfrastructureRules.Default);
            _validationReport = AxisOrderFindings.Append(_validationReport, AxisOrder, "S-131");
            _validationCached = true;
        }
        return _validationReport;
    }

    private void EnsureDecoder()
    {
        if (!_decoderLoaded)
        {
            _decoder = _featureCatalogueManager.GetDecoder(_featureCatalogueRef);
            _decoderLoaded = true;
        }
    }

    private FeatureInfo BuildFeatureInfo(S131Feature feature)
    {
        var attributes = FeatureInfoBuilder.BuildFlat(
            feature.Attributes.Select(kv =>
                new KeyValuePair<string, string?>(kv.Key, kv.Value)),
            _decoder);

        return new FeatureInfo
        {
            FeatureRef = feature.Id,
            FeatureType = feature.FeatureType,
            FeatureTypeName = _decoder?.ResolveFeatureTypeName(feature.FeatureType),
            Attributes = attributes,
        };
    }

    private GeographicBounds ComputeGeographicExtent()
    {
        double minLat = double.MaxValue, maxLat = double.MinValue;
        double minLon = double.MaxValue, maxLon = double.MinValue;
        bool hasCoords = false;

        foreach (var f in _dataset.Features)
        {
            foreach (var (lat, lon) in f.Points)
            {
                UpdateBounds(lat, lon, ref minLat, ref maxLat, ref minLon, ref maxLon);
                hasCoords = true;
            }
            foreach (var curve in f.Curves)
                foreach (var (lat, lon) in curve)
                {
                    UpdateBounds(lat, lon, ref minLat, ref maxLat, ref minLon, ref maxLon);
                    hasCoords = true;
                }
            foreach (var (lat, lon) in f.ExteriorRing)
            {
                UpdateBounds(lat, lon, ref minLat, ref maxLat, ref minLon, ref maxLon);
                hasCoords = true;
            }
        }

        if (!hasCoords)
            return new GeographicBounds(0, 0, 0, 0);

        const double pad = 0.01;
        return new GeographicBounds(minLon - pad, minLat - pad, maxLon + pad, maxLat + pad);
    }

    private static void UpdateBounds(double lat, double lon,
        ref double minLat, ref double maxLat, ref double minLon, ref double maxLon)
    {
        if (lat < minLat) minLat = lat;
        if (lat > maxLat) maxLat = lat;
        if (lon < minLon) minLon = lon;
        if (lon > maxLon) maxLon = lon;
    }
}
