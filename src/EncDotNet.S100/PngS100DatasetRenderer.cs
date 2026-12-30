using EncDotNet.S100.Core;
using EncDotNet.S100.Core.Scheduling;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Rendering.Engine;
using EncDotNet.S100.Rendering.Scene;
using EncDotNet.S100.Scripting;
using SkiaSharp;

namespace EncDotNet.S100;

/// <summary>
/// Renders an S-100 layer to PNG image bytes. This is the batteries-included
/// renderer: with the bundled catalogues the simple path is a single call —
/// <c>await new PngS100DatasetRenderer().RenderAsync(dataset)</c>.
/// </summary>
/// <remarks>
/// A single instance may be reused to render many datasets and layers; it caches
/// the bundled pipeline host so repeated renders reuse warmed catalogue parse
/// caches. The renderer is thread-safe for sequential reuse; concurrent calls on
/// one instance are not supported. Dispose to release the cached host.
/// </remarks>
public sealed class PngS100DatasetRenderer : IS100DatasetRenderer<byte[]>, IS100CompositeRenderer<byte[]>, IDisposable
{
    private readonly LuaEngineKind _luaEngine;
    private readonly CatalogueEditionPolicy _catalogueEdition;
    private readonly Dictionary<ChartTheme, S100PipelineHost> _bundledHosts = [];
    private bool _disposed;

    /// <summary>Creates a renderer that runs Lua portrayal on the default engine.</summary>
    public PngS100DatasetRenderer()
        : this(LuaEngineKinds.Default)
    {
    }

    /// <summary>Creates a renderer that runs Lua portrayal on the given engine.</summary>
    /// <param name="luaEngine">The Lua engine that runs the portrayal rules.</param>
    public PngS100DatasetRenderer(LuaEngineKind luaEngine)
        : this(luaEngine, CatalogueEditionPolicy.Latest)
    {
    }

    /// <summary>
    /// Creates a renderer that runs Lua portrayal on the given engine and draws
    /// charts with the bundled catalogue edition <paramref name="catalogueEdition"/>
    /// chooses, for every product that bundles several.
    /// </summary>
    /// <param name="luaEngine">The Lua engine that runs the portrayal rules.</param>
    /// <param name="catalogueEdition">Which bundled catalogue edition draws each chart.</param>
    public PngS100DatasetRenderer(LuaEngineKind luaEngine, CatalogueEditionPolicy catalogueEdition)
    {
        _luaEngine = luaEngine;
        _catalogueEdition = catalogueEdition;
    }

    /// <inheritdoc />
    public Task<byte[]> RenderAsync(
        S100Layer layer,
        S100RendererOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(layer.Dataset);

        options ??= new S100RendererOptions();
        return RenderCoreAsync(layer, options, cancellationToken);
    }

    private async Task<byte[]> RenderCoreAsync(
        S100Layer layer,
        S100RendererOptions options,
        CancellationToken cancellationToken)
    {
        var dataset = layer.Dataset;

        // Only a caller-supplied (non-bundled) catalogue is an override. An
        // explicit Bundled(...) catalogue is equivalent to leaving it null, so it
        // still reuses the cached bundled host and its warmed parse caches.
        bool usesOverrides =
            layer.FeatureCatalogue is { IsBundled: false }
            || layer.PortrayalCatalogue is { CustomSource: not null };
        S100PipelineHost host;
        bool disposeHost;
        if (usesOverrides)
        {
            host = S100PipelineHost.Create(
                dataset.SpecName,
                featureOverride: layer.FeatureCatalogue is { IsBundled: false } fc ? fc : null,
                portrayalOverride: layer.PortrayalCatalogue is { CustomSource: not null } pc ? pc : null,
                luaEngine: _luaEngine,
                catalogueEdition: _catalogueEdition,
                chartTheme: options.ChartTheme);
            disposeHost = true;
        }
        else
        {
            host = GetOrCreateBundledHost(options.ChartTheme);
            disposeHost = false;
        }

        IDatasetProcessor? processor = null;
        try
        {
            processor = dataset.CreateProcessor(host);

            if (processor is not IHeadlessImageRenderer headless)
            {
                throw new NotSupportedException(
                    $"Headless image rendering is not supported for {processor.Spec.Name}.");
            }

            var context = FacadeRenderContextBuilder.Build(processor, options);

            using var bitmap = await headless
                .RenderHeadlessAsync(options.Width, options.Height, context, options.Background, cancellationToken)
                .ConfigureAwait(false);

            return EncodePng(bitmap);
        }
        finally
        {
            (processor as IDisposable)?.Dispose();
            if (disposeHost)
                host.Dispose();
        }
    }

    /// <inheritdoc />
    public Task<byte[]> RenderAsync(
        IReadOnlyList<S100Layer> layers,
        S100CompositeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(layers);
        if (layers.Count == 0)
            throw new ArgumentException("At least one layer is required to composite.", nameof(layers));
        foreach (var layer in layers)
        {
            ArgumentNullException.ThrowIfNull(layer);
            ArgumentNullException.ThrowIfNull(layer.Dataset);
        }

        options ??= new S100CompositeOptions();
        return RenderCompositeCoreAsync(layers, [], options, cancellationToken);
    }

    /// <summary>
    /// Composites a stack of datasets with already-built processors painted
    /// above them, such as live data sources (data source design note D9): the
    /// layers are parsed as by the <see cref="S100Layer"/> overload, and the
    /// overlays are the caller's, used as they are and not disposed.
    /// </summary>
    /// <param name="layers">The datasets, painted bottom-first; may be empty when there are overlays.</param>
    /// <param name="overlays">Processors painted above the layers, bottom-first.</param>
    /// <param name="options">Composite render options; defaults when null.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The PNG.</returns>
    public Task<byte[]> RenderAsync(
        IReadOnlyList<S100Layer> layers,
        IReadOnlyList<IDatasetProcessor> overlays,
        S100CompositeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(overlays);
        if (layers.Count + overlays.Count == 0)
            throw new ArgumentException("At least one layer or overlay is required to composite.", nameof(layers));
        foreach (var layer in layers)
        {
            ArgumentNullException.ThrowIfNull(layer);
            ArgumentNullException.ThrowIfNull(layer.Dataset);
        }
        foreach (var overlay in overlays)
            ArgumentNullException.ThrowIfNull(overlay);

        options ??= new S100CompositeOptions();
        return RenderCompositeCoreAsync(layers, overlays, options, cancellationToken);
    }

    /// <summary>
    /// Composites a stack of <em>already-built</em> dataset processors into a
    /// single PNG. Unlike the <see cref="S100Layer"/> overload, this parses
    /// nothing: the caller owns the processors and their lifetime, so a host that
    /// keeps resident processors (e.g. a mutable MCP session) can render the same
    /// datasets repeatedly without re-reading their bytes on every call (issue
    /// #566). Per-layer catalogue overrides are not applicable here — a processor
    /// already baked its catalogues at construction.
    /// </summary>
    /// <param name="processors">
    /// The datasets' processors, painted bottom-first (index 0 is the base
    /// layer). Each must implement <c>IVectorPortrayalSource</c> or
    /// <c>ICoveragePortrayalSource</c>. Not disposed by this method.
    /// </param>
    /// <param name="options">Composite render options; defaults when null.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<byte[]> RenderAsync(
        IReadOnlyList<IDatasetProcessor> processors,
        S100CompositeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(processors);
        if (processors.Count == 0)
            throw new ArgumentException("At least one processor is required to composite.", nameof(processors));
        foreach (var processor in processors)
            ArgumentNullException.ThrowIfNull(processor);

        options ??= new S100CompositeOptions();
        return CompositeAsync(processors, options, cancellationToken);
    }

    private async Task<byte[]> RenderCompositeCoreAsync(
        IReadOnlyList<S100Layer> layers,
        IReadOnlyList<IDatasetProcessor> overlays,
        S100CompositeOptions options,
        CancellationToken cancellationToken)
    {
        // Build each layer's processor (and any per-layer override host) from its
        // path, then hand the processors to the shared compositing core. The
        // processors and override hosts are disposed once compositing completes;
        // the portrayal results the core captures are immutable snapshots.
        var hosts = new S100PipelineHost[layers.Count];
        var toDispose = new List<IDisposable>(layers.Count);
        var parses = new Task<IDatasetProcessor>[layers.Count];
        try
        {
            // Hosts resolve in order (the bundled host is created once); the
            // cells then parse in parallel, each a Visible job on the scheduler.
            for (int i = 0; i < layers.Count; i++)
            {
                hosts[i] = ResolveHost(layers[i], options.ChartTheme, out bool disposeHost);
                if (disposeHost)
                    toDispose.Add(hosts[i]);
            }

            for (int i = 0; i < layers.Count; i++)
            {
                var (dataset, host) = (layers[i].Dataset, hosts[i]);
                parses[i] = WorkScheduler.Shared.RunAsync(
                    WorkStage.Parse,
                    _ => dataset.CreateProcessor(host),
                    cancellationToken,
                    WorkPriority.Visible(i));
            }

            var processors = await Task.WhenAll(parses).ConfigureAwait(false);
            return await CompositeAsync([.. processors, .. overlays], options, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Every parse has finished, failed or been cancelled before this
            // runs, unless an earlier step threw; dispose the processors made.
            foreach (var parse in parses)
            {
                if (parse is { IsCompletedSuccessfully: true, Result: IDisposable processor })
                    processor.Dispose();
            }

            for (int i = toDispose.Count - 1; i >= 0; i--)
                toDispose[i].Dispose();
        }
    }

    /// <summary>
    /// Shared compositing core: builds each processor's Mapsui-free portrayal
    /// result and composites them. Does not construct or dispose the processors —
    /// both the path-based and resident-processor overloads funnel through here.
    /// </summary>
    private async Task<byte[]> CompositeAsync(
        IReadOnlyList<IDatasetProcessor> processors,
        S100CompositeOptions options,
        CancellationToken cancellationToken)
    {
        if (!double.IsFinite(options.PixelDensity) || options.PixelDensity <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), options.PixelDensity, "The pixel density must be positive and finite.");
        }

        var mariner = options.Mariner ?? MarinerSettings.Default;

        // Each dataset portrays as its own job on the chart engine's scheduler,
        // so several cells portray in parallel.
        var requests = new List<ChartPortrayalRequest>(processors.Count);
        foreach (var processor in processors)
            requests.Add(new ChartPortrayalRequest(processor, BuildCompositeContext(processor, options, mariner)));

        var compositeOptions = new ChartCompositeOptions
        {
            Width = options.Width,
            Height = options.Height,
            DeviceScale = (float)options.PixelDensity,
            Background = options.Background ?? new RgbaColor(255, 255, 255, 255),
            Viewport = options.Viewport,
            Mariner = mariner,
            HiddenCategories = options.HiddenCategories,
            Basemap = options.Basemap,
        };

        using var bitmap = await ChartRenderer
            .RenderAsync(requests, CreateCompositor(), compositeOptions, scheduler: null, cancellationToken)
            .ConfigureAwait(false);
        return EncodePng(bitmap);
    }

    /// <summary>
    /// A chart compositor over ProjNet reprojection and the S-98 authority of
    /// the bundled product registry.
    /// </summary>
    internal static ChartCompositor CreateCompositor() =>
        new(new ProjNetCrsTransformFactory(), new InteroperabilityAuthority(ProductRegistry.Default.DisplayPlanes));

    /// <summary>
    /// Resolves the pipeline host for a layer: a per-layer override host when the
    /// layer supplies a non-bundled feature or custom portrayal catalogue,
    /// otherwise the shared cached bundled host (reusing warmed parse caches).
    /// </summary>
    private S100PipelineHost ResolveHost(S100Layer layer, ChartTheme chartTheme, out bool disposeHost)
    {
        bool usesOverrides =
            layer.FeatureCatalogue is { IsBundled: false }
            || layer.PortrayalCatalogue is { CustomSource: not null };
        if (usesOverrides)
        {
            disposeHost = true;
            return S100PipelineHost.Create(
                layer.Dataset.SpecName,
                featureOverride: layer.FeatureCatalogue is { IsBundled: false } fc ? fc : null,
                portrayalOverride: layer.PortrayalCatalogue is { CustomSource: not null } pc ? pc : null,
                luaEngine: _luaEngine,
                catalogueEdition: _catalogueEdition,
                chartTheme: chartTheme);
        }

        disposeHost = false;
        return GetOrCreateBundledHost(chartTheme);
    }

    private S100PipelineHost GetOrCreateBundledHost(ChartTheme chartTheme)
    {
        if (!_bundledHosts.TryGetValue(chartTheme, out var host))
        {
            host = S100PipelineHost.Create(
                luaEngine: _luaEngine,
                catalogueEdition: _catalogueEdition,
                chartTheme: chartTheme);
            _bundledHosts[chartTheme] = host;
        }

        return host;
    }

    internal static RenderContext BuildCompositeContext(
        IDatasetProcessor processor,
        S100CompositeOptions options,
        MarinerSettings mariner)
    {
        var rendererOptions = new S100RendererOptions
        {
            Width = options.Width,
            Height = options.Height,
            Palette = options.Palette,
            SymbolScale = options.SymbolScale,
            TextScale = options.TextScale,
            TimeStep = options.TimeStep,
            Background = options.Background,
            HiddenCategories = options.HiddenCategories,
            DisplayModeId = options.DisplayModeId,
            EcdisDisplay = options.EcdisDisplay,
        };
        return FacadeRenderContextBuilder.Build(processor, rendererOptions) with
        {
            Mariner = mariner,
            // A rotated render shows more than its unrotated frame (its corners
            // swing out), so portrayal culls to the north-up cover of it.
            Viewport = options.Viewport is { } viewport ? RotatedViewport.NorthUpCover(viewport) : null,
        };
    }

    private static byte[] EncodePng(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>Releases the cached bundled pipeline host.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        foreach (var host in _bundledHosts.Values)
            host.Dispose();
        _bundledHosts.Clear();
    }
}
