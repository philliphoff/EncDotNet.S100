using System.Globalization;
using System.Runtime.CompilerServices;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Renderers.Skia.Scene;
using EncDotNet.S100.Rendering.Engine;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Nts;
using Mapsui.Projections;
using Mapsui.Styles;
using NetTopologySuite.Geometries;
using CoreRgbaColor = EncDotNet.S100.Pipelines.RgbaColor;

namespace EncDotNet.S100.Renderers.Mapsui;

/// <summary>
/// Converts a dataset processor's Mapsui-free portrayal output
/// (<see cref="IVectorPortrayalSource"/> / <see cref="ICoveragePortrayalSource"/>)
/// into a Mapsui-typed <see cref="MapsuiDatasetResult"/>. This is the Mapsui-aware
/// half of the portrayal-output seam: the processor (in the headless-facing
/// <c>EncDotNet.S100.Datasets.Pipelines</c> assembly) builds an immutable
/// snapshot of the dataset's portrayal, and this renderer rasterises it into
/// <c>ILayer</c>s, owning every Mapsui type (NTS pattern clipping, feature
/// tagging, out-of-scale-band cap, coverage / arrow / glyph layer build).
/// </summary>
/// <remarks>
/// <para>
/// Issue #189 keystone: relocating the <c>processor → ILayer</c> conversion
/// here lets the Pipelines assembly (and the headless facade / CLI that
/// reference it) drop Mapsui as a dependency.
/// </para>
/// <para>
/// This is a PLAIN renderer (consumes <see cref="IDatasetProcessor"/> +
/// <see cref="RenderContext"/>). Issue #213 will later unify it under
/// <c>IS100DatasetRenderer&lt;IReadOnlyList&lt;ILayer&gt;&gt;</c>; the present
/// shape is structured so that adoption is purely additive.
/// </para>
/// </remarks>
public sealed class MapsuiDatasetRenderer
{
    private readonly ICrsTransformFactory _crsTransformFactory;
    private readonly S100MapsuiOptions? _options;
    private readonly IPatternClipCache _patternClipCache;
    private readonly SharedSceneCache _sharedScenes = new();
    private readonly SharedPortrayalCache _sharedPortrayals = new();

    // The processor's portrayal build holds the processor's own render gate,
    // but the Mapsui conversion below uses a per-processor, non-thread-safe
    // render-asset cache, so the whole render is serialized per processor here.
    private static readonly ConditionalWeakTable<IDatasetProcessor, SemaphoreSlim> RenderGates = new();
    private static readonly ConditionalWeakTable<IDatasetProcessor, MapsuiRenderAssetCache> AssetCaches = new();

    // The pattern clips of datasets that must stay in memory (DatasetPersistence).
    private static readonly ConditionalWeakTable<IDatasetProcessor, InMemoryPatternClipCache> MemoryClips = new();

    /// <summary>
    /// Creates a new renderer.
    /// </summary>
    /// <param name="crsTransformFactory">
    /// CRS transform factory used by the coverage / arrow renderers to project
    /// the native grid CRS to EPSG:3857.
    /// </param>
    /// <param name="patternClipCache">
    /// Optional process-wide pattern-fill priority-clip cache (e.g. a
    /// <see cref="DiskPatternClipCache"/>) shared across every S-101 render, so
    /// the cold first open of a previously-seen cell skips the multi-second
    /// NetTopologySuite clip. When <see langword="null"/> an in-memory
    /// single-slot cache is retained for the lifetime of this renderer.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="crsTransformFactory"/> is
    /// <see langword="null"/>.
    /// </exception>
    public MapsuiDatasetRenderer(
        ICrsTransformFactory crsTransformFactory,
        IPatternClipCache? patternClipCache = null)
    {
        ArgumentNullException.ThrowIfNull(crsTransformFactory);
        _crsTransformFactory = crsTransformFactory;
        _patternClipCache = patternClipCache ?? new InMemoryPatternClipCache();
    }

    /// <summary>
    /// Creates a new renderer with captured Mapsui rendering configuration.
    /// </summary>
    /// <param name="crsTransformFactory">
    /// CRS transform factory used by the coverage / arrow renderers to project
    /// the native grid CRS to EPSG:3857.
    /// </param>
    /// <param name="patternClipCache">
    /// Optional process-wide pattern-fill priority-clip cache. When
    /// <see langword="null"/> an in-memory single-slot cache is retained for the
    /// lifetime of this renderer.
    /// </param>
    /// <param name="options">
    /// Captured rendering configuration.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="crsTransformFactory"/> or
    /// <paramref name="options"/> is <see langword="null"/>.
    /// </exception>
    public MapsuiDatasetRenderer(
        ICrsTransformFactory crsTransformFactory,
        IPatternClipCache? patternClipCache,
        S100MapsuiOptions options)
    {
        ArgumentNullException.ThrowIfNull(crsTransformFactory);
        ArgumentNullException.ThrowIfNull(options);
        _crsTransformFactory = crsTransformFactory;
        _patternClipCache = patternClipCache ?? new InMemoryPatternClipCache();
        _options = options;
    }

    internal long PatternClipCacheHits => _patternClipCache.Hits;

    /// <summary>The scenes this renderer's maps share, per processor. For tests.</summary>
    internal SharedSceneCache SharedScenes => _sharedScenes;

    /// <summary>The portrayal results maps rendered through this renderer share.</summary>
    internal SharedPortrayalCache SharedPortrayals => _sharedPortrayals;

    internal long PatternClipCacheMisses => _patternClipCache.Misses;

    /// <summary>
    /// Renders the supplied processor's portrayal into Mapsui layers.
    /// </summary>
    /// <param name="processor">
    /// The dataset processor; must implement <see cref="IVectorPortrayalSource"/>
    /// or <see cref="ICoveragePortrayalSource"/>.
    /// </param>
    /// <param name="context">Optional render context (palette, scales, ECDIS, time step).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The Mapsui-typed render result.</returns>
    /// <exception cref="NotSupportedException">
    /// Thrown when the processor exposes neither portrayal-output capability.
    /// </exception>
    public Task<MapsuiDatasetResult> RenderAsync(
        IDatasetProcessor processor,
        RenderContext? context = null,
        CancellationToken cancellationToken = default) =>
        RenderAsync(processor, context, coverageLayoutCache: null, cancellationToken);

    /// <summary>
    /// Renders the supplied processor's portrayal into Mapsui layers, reusing
    /// <paramref name="coverageLayoutCache"/> for gridded coverage layers so a
    /// re-render of the same grid skips the reprojection pass (issue #855).
    /// </summary>
    /// <param name="processor">The dataset processor.</param>
    /// <param name="context">Optional render context.</param>
    /// <param name="coverageLayoutCache">
    /// The dataset's layout cache, or <see langword="null"/> for a throwaway one.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    internal Task<MapsuiDatasetResult> RenderAsync(
        IDatasetProcessor processor,
        RenderContext? context,
        CoverageLayoutCache? coverageLayoutCache,
        CancellationToken cancellationToken) =>
        RenderAsync(processor, context, coverageLayoutCache, reusableLayers: [], cancellationToken);

    /// <summary>
    /// Renders the processor's portrayal, reusing any of
    /// <paramref name="reusableLayers"/> that <see cref="FromStoredScene"/>
    /// built for a sub-layer whose fresh portrayal keys the same tile disk
    /// namespace: such a layer already holds the scene the portrayal would
    /// build, so it isn't built again and its tiles stay valid.
    /// </summary>
    /// <param name="processor">The dataset processor.</param>
    /// <param name="context">Optional render context.</param>
    /// <param name="coverageLayoutCache">The dataset's layout cache, or null.</param>
    /// <param name="reusableLayers">The dataset's layers on the map now.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    internal async Task<MapsuiDatasetResult> RenderAsync(
        IDatasetProcessor processor,
        RenderContext? context,
        CoverageLayoutCache? coverageLayoutCache,
        IReadOnlyList<ILayer> reusableLayers,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reusableLayers);
        ArgumentNullException.ThrowIfNull(processor);
        cancellationToken.ThrowIfCancellationRequested();

        var gate = RenderGates.GetValue(processor, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (processor is IVectorPortrayalSource vectorSource)
            {
                // Spans split a cell load into portrayal (which includes the
                // portrayal-cache read) and scene build (which includes the
                // pattern clip), for the warm-load breakdown.
                VectorPortrayalResult result;
                using (Rendering.Engine.Diagnostics.Telemetry.ActivitySource.StartActivity("s100.cell.portray"))
                {
                    result = await vectorSource.BuildVectorPortrayalAsync(context, cancellationToken).ConfigureAwait(false);
                }

                using (Rendering.Engine.Diagnostics.Telemetry.ActivitySource.StartActivity("s100.cell.scene_build"))
                {
                    return ConvertVector(processor, result, reusableLayers);
                }
            }

            if (processor is ICoveragePortrayalSource coverageSource)
            {
                var result = await coverageSource.BuildCoveragePortrayalAsync(context, cancellationToken).ConfigureAwait(false);
                return ConvertCoverage(processor, result, coverageLayoutCache);
            }

            throw new NotSupportedException(
                $"Processor '{processor.GetType().Name}' implements neither IVectorPortrayalSource nor "
                + "ICoveragePortrayalSource and cannot be rendered to Mapsui layers.");
        }
        finally
        {
            gate.Release();
        }
    }

    private MapsuiDatasetResult ConvertVector(
        IDatasetProcessor processor,
        VectorPortrayalResult result,
        IReadOnlyList<ILayer> reusableLayers)
    {
        // This render's own pick report, kept even when a shared portrayal
        // with the same instructions replaces the result below.
        var drawnFeatures = result.DrawnFeatures;
        var assetCache = AssetCaches.GetValue(processor, static _ => new MapsuiRenderAssetCache());

        var layers = new List<ILayer>(result.SubLayers.Count);
        var stackEntries = new List<LayerStackEntry>(result.SubLayers.Count);
        List<StoredSceneLayer>? sceneLayers = [];
        var reused = 0;
        MRect? union = null;

        Dictionary<string, (ILayer Layer, StoredSceneLayer Stored)>? storedByKey = null;
        foreach (var candidate in reusableLayers)
        {
            if (StoredLayers.TryGetValue(candidate, out var stored))
            {
                storedByKey ??= new(StringComparer.Ordinal);
                storedByKey[stored.LayerKey] = (candidate, stored);
            }
        }

        // Each sub-layer's tile disk namespace, hashed once: it keys the
        // shared portrayal, the shared scene and the stored-scene match.
        var diskKeys = new (string? ProductLayerSet, string? StyleStateHash)[result.SubLayers.Count];
        for (var i = 0; i < diskKeys.Length; i++)
            diskKeys[i] = CreateRenderer(processor, result, result.SubLayers[i], assetCache).DiskCacheKey(result.SubLayers[i].Instructions);

        // Another map may already show an equal portrayal: keep that one, so
        // the maps share its instruction slices, geometry and feature tags
        // instead of each holding a copy.
        // A memory-only dataset has no content scope to key a shared portrayal by.
        if (!DatasetPersistence.IsMemoryOnly(processor)
            && SharedPortrayalCache.KeyFor(result, Array.ConvertAll(diskKeys, static k => k.StyleStateHash)) is { } portrayalKey)
        {
            if (_sharedPortrayals.TryGet(processor, portrayalKey, result, out var sharedResult))
                result = sharedResult;
            else
                _sharedPortrayals.Put(processor, portrayalKey, result);
        }

        for (var index = 0; index < result.SubLayers.Count; index++)
        {
            var sub = result.SubLayers[index];
            var diskKey = diskKeys[index];
            var renderer = CreateRenderer(processor, result, sub, assetCache);

            ILayer layer;
            if (storedByKey is not null
                && storedByKey.TryGetValue(sub.LayerKey, out var candidate)
                && MatchesStored(renderer, sub, diskKey, candidate.Stored))
            {
                // The stored scene is the one this portrayal builds: keep the
                // layer (and its bound scene and tile keys) as it is.
                layer = candidate.Layer;
                reused++;
                sceneLayers = null;
            }
            else
            {
                // Another map may already show this portrayal: bind its scene
                // rather than build a second copy.
                var sharedKey = SharedSceneCache.KeyFor(renderer, sub.LayerKey, diskKey);
                if (sharedKey is { } key && _sharedScenes.TryGet(processor, key, out var sharedScene))
                {
                    layer = renderer.RenderTiledScene(sharedScene, key.ProductLayerSet, key.StyleStateHash);
                }
                else
                {
                    layer = renderer.Render(sub.Instructions, result.GeometryProvider, diskKey);
                    if (sharedKey is { } fresh && renderer.LastTiledScene is { Scene: { } freshScene })
                        _sharedScenes.Put(processor, fresh, freshScene);
                }

                if (sceneLayers is not null
                    && renderer.LastTiledScene is { ProductLayerSet: { } productLayerSet, StyleStateHash: { } styleStateHash } tiled)
                {
                    sceneLayers.Add(new StoredSceneLayer
                    {
                        LayerKey = sub.LayerKey,
                        LayerName = sub.LayerName,
                        Product = result.Product,
                        Opacity = sub.Opacity,
                        Plane = sub.Plane,
                        WithinPlanePriority = sub.WithinPlanePriority,
                        SourceDatasetId = result.SourceDatasetId,
                        SourceFeatureType = sub.SourceFeatureType,
                        SourceScaleDenominator = CellScaleRanking.Rank(result.CellCompilationScale, result.CellMinimumDisplayScale)?.Scale,
                        ProductLayerSet = productLayerSet,
                        StyleStateHash = styleStateHash,
                        Scene = tiled.Scene,
                    });
                }
                else
                {
                    sceneLayers = null;
                }

                if (sub.Opacity < 1.0)
                    layer.Opacity = Math.Clamp(sub.Opacity, 0.0, 1.0);
            }

            if (sub.ApplyOutOfBandCap
                && result.OutOfBandMinDisplayScale is int denom
                && layer is MemoryLayer memoryLayer
                && memoryLayer.Features.Any())
            {
                // Convert the cell-wide out-of-band denominator at the layer's
                // centre latitude so the cutoff matches the cell's true scale in
                // EPSG:3857 (web-mercator inflates ground distance by 1/cos φ).
                var layerExtent = memoryLayer.Extent;
                var latitudeRadians = layerExtent is null
                    ? 0.0
                    : MapsuiDisplayListRenderer.WebMercatorYToLatitudeRadians((layerExtent.MinY + layerExtent.MaxY) / 2.0);
                var cap = MapsuiDisplayListRenderer.DenominatorToResolution(denom, latitudeRadians);
                ApplyOutOfScaleBandCap(memoryLayer.Features, cap);
            }

            layers.Add(layer);
            stackEntries.Add(new LayerStackEntry(
                layer,
                new SubLayerStackItem(
                    new VectorStackPayload(result, sub),
                    sub.Plane,
                    sub.WithinPlanePriority,
                    result.SourceDatasetId,
                    sub.SourceFeatureType)
                {
                    SourceScaleDenominator = CellScaleRanking.Rank(result.CellCompilationScale, result.CellMinimumDisplayScale)?.Scale,
                }));

            union = Union(union, layer.Extent);
        }

        // GML XSLT products carry an authoritative, padded geographic extent
        // (GeographicExtent) used verbatim. S-131 prefers its rendered layer's
        // own extent but supplies a padded fallback for the layer-less case
        // (FallbackGeographicExtent). S-101 / S-57 set neither and derive the
        // extent purely from the built layers' union.
        var extent =
            ToMercator(result.GeographicExtent)
            ?? union
            ?? ToMercator(result.FallbackGeographicExtent)
            ?? new MRect(0, 0, 0, 0);

        return new MapsuiDatasetResult
        {
            Layers = layers,
            Extent = extent,
            Summary = result.Summary,
            Spec = result.Spec,
            LayerNames = result.LayerNames,
            StackEntries = stackEntries,
            CellMinimumDisplayScale = result.CellMinimumDisplayScale,
            CellCompilationScale = result.CellCompilationScale,
            CellMaximumDisplayScale = result.CellMaximumDisplayScale,
            CoverageGeometry = ToMercatorCoverage(result.CoverageAreas),
            SceneLayers = sceneLayers is { Count: > 0 } && sceneLayers.Count == layers.Count ? sceneLayers : null,
            ReusedStoredLayers = reused,
            DrawnFeatures = drawnFeatures,
        };
    }

    private MapsuiDisplayListRenderer CreateRenderer(
        IDatasetProcessor processor,
        VectorPortrayalResult result,
        VectorSubLayer sub,
        MapsuiRenderAssetCache assetCache)
    {
        var memoryOnly = DatasetPersistence.IsMemoryOnly(processor);
        return new()
        {
            LayerName = sub.LayerName,
            Product = result.Product,
            // Without a scope, neither the scene nor any tile it's drawn into is stored on disk.
            ContentScope = memoryOnly ? null : result.ContentScope,
            Palette = result.Palette,
            AssetCache = assetCache,
            PatternClipCache = sub.PatternClipCacheKey is not null
                ? memoryOnly ? MemoryClips.GetValue(processor, static _ => new InMemoryPatternClipCache()) : _patternClipCache
                : null,
            PatternClipCacheKey = sub.PatternClipCacheKey is not null
                ? QualifyPatternClipKey(sub.PatternClipCacheKey)
                : null,
            SymbolScale = result.SymbolScale,
            TextScale = result.TextScale,
            SymbolProvider = result.SymbolProvider,
            AreaFillProvider = result.AreaFillProvider,
            LineStyleProvider = result.LineStyleProvider,
            Options = _options,
            // The out-of-scale-band cap goes onto the VectorScene IR, so
            // features lacking their own SCAMIN are hidden out of band in
            // both the rendered plane and the session pick. The
            // single-surface arm also picks through its Mapsui features, so
            // ApplyOutOfScaleBandCap below stamps the cap onto those too.
            OutOfBandMinDisplayScale = sub.ApplyOutOfBandCap
                ? result.OutOfBandMinDisplayScale
                : null,
            PreferLiveDrawing = result.PreferLiveDrawing,
        };
    }

    // Layers FromStoredScene built, with what they were built from, so a
    // render after the parse can reuse them.
    private static readonly ConditionalWeakTable<ILayer, StoredSceneLayer> StoredLayers = new();

    /// <summary>
    /// Whether <paramref name="stored"/> is the scene <paramref name="renderer"/>
    /// would build for <paramref name="sub"/>: the same layer, the same tile
    /// disk namespace (which hashes the portrayal, palette and scales), the
    /// same out-of-band cap and drawing hint, and a tiled rendering.
    /// </summary>
    private static bool MatchesStored(
        MapsuiDisplayListRenderer renderer,
        VectorSubLayer sub,
        (string? ProductLayerSet, string? StyleStateHash) diskCacheKey,
        StoredSceneLayer stored)
    {
        if (!string.Equals(sub.LayerName, stored.LayerName, StringComparison.Ordinal)
            || (renderer.Options?.SceneMode ?? ChartEngine.Options.SceneMode) != VectorSceneMode.Tiled
            || stored.Scene.PreferLiveDrawing != renderer.PreferLiveDrawing
            || stored.Scene.ScaleMinimumCap != renderer.OutOfBandMinDisplayScale)
        {
            return false;
        }

        var (productLayerSet, styleStateHash) = diskCacheKey;
        return string.Equals(productLayerSet, stored.ProductLayerSet, StringComparison.Ordinal)
            && string.Equals(styleStateHash, stored.StyleStateHash, StringComparison.Ordinal);
    }

    /// <summary>
    /// Builds a cell's rendering from its stored scene, without its processor:
    /// one tiled layer per stored sub-layer, bound to its scene under the
    /// tile disk namespace it was stored with, and its chart-stack entries
    /// (map rendering slice 11). The stack items carry a
    /// <see cref="SyntheticStackPayload"/>, so S-98 rules leave them alone until
    /// the parsed cell renders.
    /// </summary>
    /// <param name="stored">The stored scene.</param>
    /// <returns>The rendering, for <see cref="MapsuiDatasetLayerSession.PublishStoredAsync"/>.</returns>
    public static MapsuiDatasetResult FromStoredScene(StoredCellScene stored)
    {
        ArgumentNullException.ThrowIfNull(stored);

        var layers = new List<ILayer>(stored.Layers.Count);
        var stackEntries = new List<LayerStackEntry>(stored.Layers.Count);
        foreach (var sub in stored.Layers)
        {
            var layer = new InstrumentedMemoryLayer(sub.Product)
            {
                Name = sub.LayerName,
                Style = null,
                CustomLayerRendererName = S100VectorTileRenderer.RendererName,
                SceneExtent = MapsuiDisplayListRenderer.SceneExtent(sub.Scene),
            };
            S100VectorTileRenderer.BindScene(layer, sub.Scene, sub.ProductLayerSet, sub.StyleStateHash);
            if (sub.Opacity < 1.0)
                layer.Opacity = Math.Clamp(sub.Opacity, 0.0, 1.0);

            StoredLayers.AddOrUpdate(layer, sub);
            layers.Add(layer);
            stackEntries.Add(new LayerStackEntry(
                layer,
                new SubLayerStackItem(
                    new SyntheticStackPayload(sub.LayerKey),
                    sub.Plane,
                    sub.WithinPlanePriority,
                    sub.SourceDatasetId,
                    sub.SourceFeatureType)
                {
                    SourceScaleDenominator = sub.SourceScaleDenominator,
                }));
        }

        return new MapsuiDatasetResult
        {
            Layers = layers,
            Extent = stored.Extent,
            Summary = stored.Summary,
            Spec = stored.Spec,
            LayerNames = stored.LayerNames,
            StackEntries = stackEntries,
            CellMinimumDisplayScale = stored.CellMinimumDisplayScale,
            CellCompilationScale = stored.CellCompilationScale,
            CellMaximumDisplayScale = stored.CellMaximumDisplayScale,
            CoverageGeometry = stored.CoverageGeometry,
        };
    }

    private MapsuiDatasetResult ConvertCoverage(
        IDatasetProcessor processor,
        CoveragePortrayalResult result,
        CoverageLayoutCache? coverageLayoutCache)
    {
        var layers = new List<ILayer>(result.SubLayers.Count);
        var stackEntries = new List<LayerStackEntry>(result.SubLayers.Count);
        var layerNames = new List<string>(result.SubLayers.Count);
        MRect? union = null;
        MRect? fallback = null;

        foreach (var sub in result.SubLayers)
        {
            ILayer? layer = null;

            switch (sub)
            {
                case GridCoverageSubLayer grid:
                    {
                        layer = BuildGridCoverageLayer(grid, coverageLayoutCache);
                        break;
                    }

                case ArrowCoverageSubLayer arrow:
                    {
                        layer = BuildArrowLayer(arrow);
                        fallback = Union(fallback, ToMercator(arrow.FallbackExtent));
                        break;
                    }

                case GlyphCoverageSubLayer glyph:
                    {
                        layer = BuildGlyphLayer(glyph);
                        fallback = Union(fallback, ToMercator(glyph.Extent));
                        break;
                    }

                case IsolineCoverageSubLayer isolines:
                    {
                        layer = BuildIsolineLayer(isolines);
                        fallback = Union(fallback, ToMercator(isolines.Extent));
                        break;
                    }

                case VectorCoverageSubLayer vector:
                    {
                        // Same display-list renderer as a vector product, so the
                        // symbols and labels follow the same rules (scale, SCAMIN,
                        // declutter, rotation, picking).
                        layer = new MapsuiDisplayListRenderer
                        {
                            LayerName = vector.LayerName,
                            Product = vector.Product,
                            ContentScope = DatasetPersistence.IsMemoryOnly(processor) ? null : result.ContentScope,
                            Palette = vector.Palette,
                            AssetCache = AssetCaches.GetValue(processor, static _ => new MapsuiRenderAssetCache()),
                            SymbolScale = vector.SymbolScale,
                            TextScale = vector.TextScale,
                            SymbolProvider = vector.SymbolProvider,
                            Options = _options,
                        }.Render(vector.Instructions, vector.GeometryProvider);
                        fallback = Union(fallback, ToMercator(vector.Extent));
                        break;
                    }
            }

            if (layer is null)
                continue;

            layers.Add(layer);
            layerNames.Add(sub.LayerKey);
            stackEntries.Add(new LayerStackEntry(
                layer,
                new SubLayerStackItem(
                    new CoverageStackPayload(result, sub),
                    sub.Plane,
                    sub.WithinPlanePriority,
                    result.SourceDatasetId,
                    sub.SourceFeatureType)));

            union = Union(union, layer.Extent);
        }

        var extent = union ?? fallback ?? new MRect(0, 0, 0, 0);

        return new MapsuiDatasetResult
        {
            Layers = layers,
            Extent = extent,
            Summary = result.Summary,
            Spec = result.Spec,
            LayerNames = layerNames,
            StackEntries = stackEntries,
            CellMinimumDisplayScale = result.CellMinimumDisplayScale,
        };
    }

    /// <summary>
    /// Builds the Mapsui raster layer for an S-104-style gridded coverage
    /// surface, applying the optional S-98 land-area mask
    /// (<see cref="GridCoverageSubLayer.LandAreaMask"/>) so the surface is
    /// clipped to water (issue #483). Exposed so the S-98 layer-stack projector
    /// can rebuild the raster after an inter-product rule attaches a mask that
    /// was not present when the layer was first rasterised.
    /// </summary>
    /// <param name="grid">The gridded coverage sub-layer to rasterise.</param>
    /// <returns>The rasterised layer, or <see langword="null"/> if none was produced.</returns>
    public ILayer? BuildGridCoverageLayer(GridCoverageSubLayer grid) =>
        BuildGridCoverageLayer(grid, coverageLayoutCache: null);

    /// <summary>
    /// Builds the Mapsui raster layer for a gridded coverage surface, reusing
    /// <paramref name="coverageLayoutCache"/> when it holds this grid's layout.
    /// </summary>
    /// <param name="grid">The gridded coverage sub-layer to rasterise.</param>
    /// <param name="coverageLayoutCache">
    /// The dataset's layout cache, or <see langword="null"/> for a throwaway one.
    /// </param>
    /// <returns>The rasterised layer, or <see langword="null"/> if none was produced.</returns>
    internal ILayer? BuildGridCoverageLayer(
        GridCoverageSubLayer grid,
        CoverageLayoutCache? coverageLayoutCache)
    {
        ArgumentNullException.ThrowIfNull(grid);

        var renderer = new MapsuiCoverageRenderer(_crsTransformFactory)
        {
            LayerName = grid.LayerName,
            LandAreas = grid.LandAreaMask,
            NeighbourDataAreas = grid.NeighbourDataAreas,
            Opacity = grid.Opacity,
            LayoutCache = coverageLayoutCache ?? new CoverageLayoutCache(),
        };
        return renderer.Render(grid.Coverage, grid.Viewport);
    }

    /// <summary>
    /// Builds the Mapsui layer for a coverage sub-layer that an S-98 rule
    /// replaced (for example R-101-104-B attaching a land-area mask to the S-104
    /// surface, or R-111-WX-B blanking model current arrows inside S-111), or
    /// <see langword="null"/> for a sub-layer kind that is not rebuilt.
    /// </summary>
    /// <param name="subLayer">The replaced sub-layer.</param>
    /// <returns>The rebuilt layer, or <see langword="null"/>.</returns>
    public ILayer? BuildCoverageLayer(CoverageSubLayerBase subLayer) =>
        BuildCoverageLayer(subLayer, coverageLayoutCache: null);

    /// <summary>
    /// Builds the Mapsui layer for a replaced coverage sub-layer, reusing
    /// <paramref name="coverageLayoutCache"/> for a gridded surface.
    /// </summary>
    /// <param name="subLayer">The replaced sub-layer.</param>
    /// <param name="coverageLayoutCache">
    /// The source dataset's layout cache, or <see langword="null"/> for a throwaway one.
    /// </param>
    /// <returns>The rebuilt layer, or <see langword="null"/>.</returns>
    internal ILayer? BuildCoverageLayer(
        CoverageSubLayerBase subLayer,
        CoverageLayoutCache? coverageLayoutCache) => subLayer switch
        {
            GridCoverageSubLayer grid => BuildGridCoverageLayer(grid, coverageLayoutCache),
            IsolineCoverageSubLayer isolines => BuildIsolineLayer(isolines),
            ArrowCoverageSubLayer arrows => BuildArrowLayer(arrows),
            _ => null,
        };

    // Oriented symbols over a coverage: S-111 currents, weather barbs and
    // arrows. Also rebuilds the arrows an S-98 rule replaced (R-111-WX-B).
    private ILayer? BuildArrowLayer(ArrowCoverageSubLayer arrow)
    {
        var renderer = new MapsuiCoverageArrowRenderer(_crsTransformFactory)
        {
            LayerName = arrow.LayerName,
            Palette = arrow.Palette,
            BaseSymbolScale = arrow.BaseSymbolScale,
            SymbolProvider = arrow.SymbolProvider,
        };
        return renderer.Render(arrow.Coverage);
    }

    /// <summary>
    /// Builds the layer for labelled isolines (the S-104 surface): one feature
    /// covering the coverage extent, styled with an <see cref="IsolineStyle"/>
    /// that draws the lines in screen space each frame. Returns
    /// <see langword="null"/> when the sub-layer has no extent.
    /// </summary>
    /// <param name="sub">The isoline sub-layer.</param>
    /// <returns>The layer, or <see langword="null"/>.</returns>
    public static ILayer? BuildIsolineLayer(IsolineCoverageSubLayer sub)
    {
        ArgumentNullException.ThrowIfNull(sub);
        if (sub.Extent is not { } extent)
            return null;

        var scene = new IsolineScene(
            sub.Isolines.Select(line => new IsolinePolyline(line.Label, line.MercatorCoordinates)).ToArray(),
            new IsolineAppearance
            {
                Ink = sub.Ink.ToSkia(),
                LabelHalo = sub.LabelHalo.ToSkia(),
                LineWidth = (float)sub.LineWidth,
                DashPattern = sub.DashPattern.Select(d => (float)d).ToArray(),
                LabelFontSize = (float)sub.LabelFontSize,
                LabelHaloWidth = (float)sub.LabelHaloWidth,
                LabelSpacing = (float)sub.LabelSpacing,
            },
            sub.LandAreaMask);

        var feature = new GeometryFeature
        {
            Geometry = new GeometryFactory().ToGeometry(
                new Envelope(extent.MinX, extent.MaxX, extent.MinY, extent.MaxY)),
        };
        feature.Styles.Add(new IsolineStyle { Scene = scene });

        return new MemoryLayer
        {
            Name = sub.LayerName,
            Features = [feature],
            Style = null,
        };
    }

    private static ILayer BuildGlyphLayer(GlyphCoverageSubLayer sub)
    {
        if (sub.Thinning is { } thinning)
        {
            // Zoom-dependent thinning (S-111 §9.3.2 point-by-point method): the
            // layer keeps every glyph and draws the ones SymbolThinning keeps
            // for the resolution of each frame.
            int count = sub.Glyphs.Count;
            var x = new double[count];
            var y = new double[count];
            var scale = new float[count];
            var priority = new float[count];
            for (int i = 0; i < count; i++)
            {
                var glyph = sub.Glyphs[i];
                x[i] = glyph.MercatorX;
                y[i] = glyph.MercatorY;
                scale[i] = (float)glyph.SymbolScale;
                priority[i] = (float)glyph.ThinningPriority;
            }

            return new ThinnedSymbolLayer(
                rows: 0,
                cols: 0,
                x,
                y,
                scale,
                priority,
                thinning.SymbolLengthPixelsPerScale,
                thinning.MaxSymbolToSpacingRatio,
                i => BuildGlyphFeature(sub.Glyphs[i]))
            {
                Name = sub.LayerName,
                Style = null,
            };
        }

        var features = new List<IFeature>(sub.Glyphs.Count);
        foreach (var glyph in sub.Glyphs)
            features.Add(BuildGlyphFeature(glyph));

        return new MemoryLayer
        {
            Name = sub.LayerName,
            Features = features,
            Style = null,
        };
    }

    private static GeometryFeature BuildGlyphFeature(PointGlyph glyph)
    {
        var feature = new GeometryFeature
        {
            Geometry = new Point(glyph.MercatorX, glyph.MercatorY),
        };
        feature[MapsuiDisplayListRenderer.FeatureRefKey] = glyph.FeatureRefTag;
        foreach (var (key, value) in glyph.Attributes)
            feature[key] = value;

        // PointGlyph.Rotation is clockwise on screen, Mapsui's SymbolRotation
        // convention, so it is passed through unchanged.
        switch (glyph.Symbol)
        {
            case PointGlyphSymbol.Svg when glyph.SvgSource is not null:
                feature.Styles.Add(new ImageStyle
                {
                    Image = new Image { Source = glyph.SvgSource, RasterizeSvg = true },
                    SymbolScale = glyph.SymbolScale,
                    SymbolRotation = glyph.Rotation,
                    // A direction on the ground: turns with a rotated map.
                    RotateWithMap = true,
                });
                break;

            case PointGlyphSymbol.Triangle:
                feature.Styles.Add(new SymbolStyle
                {
                    SymbolType = SymbolType.Triangle,
                    Fill = new Brush(ToMapsuiColor(glyph.FillColor)),
                    Outline = new Pen(ToMapsuiColor(glyph.OutlineColor), glyph.OutlineWidth),
                    SymbolScale = glyph.SymbolScale,
                    SymbolRotation = glyph.Rotation,
                    // A direction on the ground: turns with a rotated map.
                    RotateWithMap = true,
                });
                break;

            default:
                feature.Styles.Add(new SymbolStyle
                {
                    SymbolType = SymbolType.Ellipse,
                    Fill = new Brush(ToMapsuiColor(glyph.FillColor)),
                    Outline = new Pen(ToMapsuiColor(glyph.OutlineColor), glyph.OutlineWidth),
                    SymbolScale = glyph.SymbolScale,
                    SymbolRotation = glyph.Rotation,
                    // A direction on the ground: turns with a rotated map.
                    RotateWithMap = true,
                });
                break;
        }

        return feature;
    }

    /// <summary>
    /// Appends the Mapsui clip-algorithm parameters and serialization
    /// format-version to the processor's Mapsui-free identity key so the final
    /// pattern-clip cache key self-invalidates when any of those change. Mirrors
    /// the original in-processor key composition (S-101 PR-L2).
    /// </summary>
    private static string QualifyPatternClipKey(string identityKey)
    {
        var c = CultureInfo.InvariantCulture;
        return identityKey
            + "|tol:" + EncDotNet.S100.Rendering.Scene.PatternPriorityClipper.SimplifyToleranceMetres.ToString("R", c)
            + "|gate:" + EncDotNet.S100.Rendering.Scene.PatternPriorityClipper.MinPointsToSimplify.ToString(c)
            + "|fmt:" + DiskPatternClipCache.FormatVersion.ToString(c);
    }

    /// <summary>
    /// Clamps the maximum visible resolution (zoomed-out limit) of every style
    /// on <paramref name="features"/> to <paramref name="maxResolution"/>,
    /// suppressing point/line/text detail past the cell's intended scale band
    /// (S-101 out-of-scale-band declutter, FC §3.1.1). Only ever tightens.
    /// Exposed for diagnostics and tests.
    /// </summary>
    public static void ApplyOutOfScaleBandCap(IEnumerable<IFeature> features, double maxResolution)
    {
        foreach (var feature in features)
        {
            foreach (var style in feature.Styles)
            {
                if (style is null) continue;
                if (style.MaxVisible > 0)
                    style.MaxVisible = Math.Min(style.MaxVisible, maxResolution);
            }
        }
    }

    /// <summary>
    /// Applies the hole-safe per-cell zoom-out visibility window (issue #438
    /// Phase 1) to a cell's built Mapsui layers: each layer stops drawing once
    /// the viewport is zoomed out beyond <paramref name="minimumDisplayScale"/>
    /// (the coarsest denominator in the cell's intended band, S-100 Part 17 /
    /// S-101 FC §3.1.1 <c>DataCoverage.minimumDisplayScale</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The denominator is converted to a Mapsui EPSG:3857 resolution at each
    /// layer's own extent-centre latitude (undoing web-mercator <c>1/cos φ</c>
    /// distortion, matching <see cref="ApplyOutOfScaleBandCap"/>) and clamped
    /// onto the layer's <c>MaxVisible</c>. The clamp only ever tightens, so an
    /// existing (smaller) cap is preserved.
    /// </para>
    /// <para>
    /// This is hole-safe: finer nested cells carry a smaller
    /// <paramref name="minimumDisplayScale"/> and therefore drop out first as
    /// the viewport zooms out, leaving the coarser cell underneath visible.
    /// Only the zoom-out edge is enforced — the zoom-in edge
    /// (<c>maximumDisplayScale</c> → <c>MinVisible</c>) is deliberately not
    /// applied here because a whole-cell zoom-in cutoff would blank areas a
    /// finer cell does not fully cover; that suppression is deferred to the
    /// coverage-clipping work (issue #438 Phase 2).
    /// </para>
    /// </remarks>
    /// <param name="layers">The cell's built layers.</param>
    /// <param name="minimumDisplayScale">
    /// The coarsest display-scale denominator of the cell's band (must be
    /// positive; non-positive values are ignored).
    /// </param>
    public static void ApplyCellScaleWindow(IEnumerable<ILayer> layers, int minimumDisplayScale)
    {
        ArgumentNullException.ThrowIfNull(layers);
        if (minimumDisplayScale <= 0)
            return;

        foreach (var layer in layers)
        {
            if (layer is not BaseLayer baseLayer)
                continue;

            var extent = layer.Extent;
            var latitudeRadians = extent is null
                ? 0.0
                : MapsuiDisplayListRenderer.WebMercatorYToLatitudeRadians((extent.MinY + extent.MaxY) / 2.0);
            var maxResolution = MapsuiDisplayListRenderer.DenominatorToResolution(minimumDisplayScale, latitudeRadians);

            baseLayer.MaxVisible = Math.Min(baseLayer.MaxVisible, maxResolution);
        }
    }

    private static MRect? Union(MRect? acc, MRect? next)
    {
        if (next is null)
            return acc;
        if (acc is null)
            return next;
        return acc.Join(next);
    }

    private static MRect? ToMercator(GeographicBounds? bounds)
    {
        if (bounds is not { } b)
            return null;
        // Clamp to the projection limit: a global grid's ±90° rows would
        // otherwise give an infinite extent.
        var (minX, minY) = SphericalMercator.FromLonLat(b.MinLongitude, Math.Max(b.MinLatitude, -Rendering.Scene.WebMercator.MaxLatitude));
        var (maxX, maxY) = SphericalMercator.FromLonLat(b.MaxLongitude, Math.Min(b.MaxLatitude, Rendering.Scene.WebMercator.MaxLatitude));
        return new MRect(minX, minY, maxX, maxY);
    }

    private static MRect? ToMercator(MercatorBounds? bounds)
    {
        if (bounds is not { } b)
            return null;
        return new MRect(b.MinX, b.MinY, b.MaxX, b.MaxY);
    }

    /// <summary>
    /// Projects a cell's EPSG:4326 <c>DataCoverage</c> polygons (S-101 FC §3.1.1;
    /// S-57 <c>M_COVR</c>) into a single EPSG:3857 (Web Mercator) geometry — the
    /// union of the individual coverage polygons, holes preserved — for
    /// cross-cell overlap suppression (issue #438 Phase 2). Returns
    /// <see langword="null"/> when the cell declares no usable coverage geometry
    /// or the projected rings are degenerate.
    /// </summary>
    private static Geometry? ToMercatorCoverage(IReadOnlyList<CoverageArea> areas)
    {
        if (areas.Count == 0)
            return null;

        var polygons = new List<Polygon>(areas.Count);
        foreach (var area in areas)
        {
            var shell = ToMercatorRing(area.ExteriorRing);
            if (shell is null)
                continue;

            LinearRing[]? holes = null;
            if (area.InteriorRings.Count > 0)
            {
                var holeList = new List<LinearRing>(area.InteriorRings.Count);
                foreach (var interior in area.InteriorRings)
                {
                    var hole = ToMercatorRing(interior);
                    if (hole is not null)
                        holeList.Add(hole);
                }

                if (holeList.Count > 0)
                    holes = holeList.ToArray();
            }

            polygons.Add(new Polygon(shell, holes));
        }

        if (polygons.Count == 0)
            return null;

        Geometry geometry = polygons.Count == 1
            ? polygons[0]
            : new MultiPolygon(polygons.ToArray());

        // Coverage rings can be self-touching or slightly non-simple after
        // projection; a zero-width buffer normalises them and unions the parts
        // into a clean footprint for reliable clip algebra.
        try
        {
            var normalized = geometry.Buffer(0);
            // A degenerate / zero-area coverage normalises to an empty geometry;
            // treat that as "no usable coverage" (return null so suppression is
            // simply disabled for the cell) rather than propagating the raw,
            // possibly non-simple geometry into Intersects / SKPath clipping,
            // where it risks TopologyExceptions or incorrect clipping.
            return normalized.IsEmpty ? null : normalized;
        }
        catch (NetTopologySuite.Geometries.TopologyException)
        {
            // Normalisation failed outright — disable suppression for this cell
            // rather than feed an invalid geometry downstream.
            return null;
        }
    }

    /// <summary>
    /// Projects a single EPSG:4326 coverage ring (lat/lon per S-100 Part 10b
    /// §6.2) to a closed EPSG:3857 <see cref="LinearRing"/>, or
    /// <see langword="null"/> when it has fewer than three distinct positions.
    /// </summary>
    private static LinearRing? ToMercatorRing(IReadOnlyList<GeoPosition> ring)
    {
        if (ring.Count < 3)
            return null;

        var coordinates = new List<Coordinate>(ring.Count + 1);
        foreach (var position in ring)
        {
            var (x, y) = SphericalMercator.FromLonLat(position.Longitude, position.Latitude);
            coordinates.Add(new Coordinate(x, y));
        }

        // Ensure the ring is explicitly closed for NTS.
        if (!coordinates[0].Equals2D(coordinates[^1]))
            coordinates.Add(coordinates[0].Copy());

        if (coordinates.Count < 4)
            return null;

        return new LinearRing(coordinates.ToArray());
    }

    private static Color ToMapsuiColor(CoreRgbaColor c) => new(c.R, c.G, c.B, c.A);
}
