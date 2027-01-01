using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Portrayals.Themes;
using EncDotNet.S100.Scripting;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100;

/// <summary>
/// Internal bootstrap that wires a <see cref="DatasetPipelineFactory"/> seeded
/// with the feature and portrayal catalogues this on-ramp should use. Mirrors the
/// bootstrap the in-repo viewer and <c>s100</c> CLI perform, so the facade drives
/// exactly the same pipelines.
/// </summary>
/// <remarks>
/// A host owns long-lived <see cref="PortrayalCatalogueManager"/> /
/// <see cref="FeatureCatalogueManager"/> instances whose parse caches survive for
/// the host's lifetime. The data and renderer facades keep a host alive and reuse
/// it across calls so repeated work runs against warm catalogue caches; the
/// per-dataset processors built from the host are transient and disposed after
/// use.
/// </remarks>
internal sealed class S100PipelineHost : IDisposable
{
    private readonly PortrayalCatalogueManager _portrayalManager;
    private readonly FeatureCatalogueManager _featureManager;
    private readonly DatasetPipelineFactory _factory;
    private readonly CatalogueEditions _catalogueEditions;
    private readonly bool _hasPortrayalOverride;
    private ChartTheme _chartTheme;
    private bool _disposed;

    private S100PipelineHost(
        PortrayalCatalogueManager portrayalManager,
        FeatureCatalogueManager featureManager,
        LuaEngineKind luaEngine,
        CatalogueEditions catalogueEditions,
        ChartTheme chartTheme,
        bool hasPortrayalOverride)
    {
        _portrayalManager = portrayalManager;
        _featureManager = featureManager;
        _catalogueEditions = catalogueEditions;
        _chartTheme = chartTheme;
        _hasPortrayalOverride = hasPortrayalOverride;
        _factory = new DatasetPipelineFactory(
            portrayalManager,
            LuaEngineFactory.Create(luaEngine),
            new ProjNetCrsTransformFactory(),
            featureManager,
            new DisplayPlaneAuthorityProvider(),
            catalogueEditions: catalogueEditions);
    }

    /// <summary>
    /// Creates a host whose catalogues are the official ones bundled in
    /// <c>EncDotNet.S100.Specifications</c>, optionally overriding the feature
    /// and/or portrayal catalogue for a single product specification.
    /// </summary>
    /// <param name="overrideSpec">
    /// The product specification whose catalogues the overrides apply to (e.g.
    /// <c>"S-101"</c>), or <c>null</c> when no overrides are supplied.
    /// </param>
    /// <param name="featureOverride">
    /// A caller-supplied feature catalogue for <paramref name="overrideSpec"/>, or
    /// <c>null</c> to use the bundled one.
    /// </param>
    /// <param name="portrayalOverride">
    /// A caller-supplied portrayal catalogue for <paramref name="overrideSpec"/>,
    /// or <c>null</c> to use the bundled one.
    /// </param>
    /// <param name="luaEngine">The Lua engine that runs the portrayal rules.</param>
    /// <param name="catalogueEdition">
    /// Which bundled catalogue edition draws charts of every product that bundles
    /// several (<see cref="CatalogueEditions.VersionedProducts"/>). An override
    /// catalogue still draws for its kind.
    /// </param>
    /// <param name="chartTheme">
    /// Visual portrayal theme applied to bundled S-101 portrayal catalogues
    /// (<see cref="ChartTheme.Ecdis"/> or <see cref="ChartTheme.PaperChart"/>).
    /// </param>
    public static S100PipelineHost Create(
        string? overrideSpec = null,
        S100FeatureCatalogue? featureOverride = null,
        S100PortrayalCatalogue? portrayalOverride = null,
        LuaEngineKind luaEngine = LuaEngineKinds.Default,
        CatalogueEditionPolicy catalogueEdition = default,
        ChartTheme chartTheme = ChartTheme.Ecdis)
    {
        var portrayalManager = new PortrayalCatalogueManager();
        foreach (var spec in Specification.AvailableSpecs)
        {
            if (Specification.HasPortrayalCatalogue(spec))
            {
                var source = Specification.CreatePortrayalCatalogueSource(spec);
                if (ChartThemeOverlay.SupportsTheme(spec))
                    source = ChartThemeOverlay.Apply(source, chartTheme);
                portrayalManager.SetSource(spec, source);
            }
        }

        if (overrideSpec is not null && portrayalOverride?.CustomSource is { } pcSource)
            portrayalManager.SetSource(overrideSpec, new NonDisposingAssetSource(pcSource));

        var featureManager = new FeatureCatalogueManager(spec =>
        {
            if (overrideSpec is not null
                && featureOverride is not null
                && string.Equals(spec, overrideSpec, StringComparison.OrdinalIgnoreCase)
                && featureOverride.OpenStream() is { } overrideStream)
            {
                return overrideStream;
            }

            return Specification.TryOpenFeatureCatalogue(spec);
        });

        var editions = new CatalogueEditions(featureManager, portrayalManager, CatalogueEditionBundle.ForTheme(chartTheme));
        editions.SetPolicy(catalogueEdition);
        if (overrideSpec is not null)
        {
            editions.SetOverride(
                overrideSpec,
                featureCatalogue: featureOverride is not null,
                portrayalCatalogue: portrayalOverride?.CustomSource is not null);
        }

        return new S100PipelineHost(
            portrayalManager,
            featureManager,
            luaEngine,
            editions,
            chartTheme,
            hasPortrayalOverride: overrideSpec is not null && portrayalOverride?.CustomSource is not null);
    }

    /// <summary>Creates the dataset processor for the file at <paramref name="path"/>.</summary>
    public IDatasetProcessor CreateProcessor(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _factory.CreateProcessor(path);
    }

    /// <summary>
    /// Creates the dataset processor for <paramref name="relativePath"/> inside
    /// <paramref name="source"/>, honouring a caller-declared product
    /// specification (e.g. an exchange-set catalogue spec or a <c>--spec</c> hint)
    /// instead of re-detecting it from the file content.
    /// </summary>
    /// <param name="source">The asset source (folder or ZIP) hosting the dataset.</param>
    /// <param name="relativePath">Path to the dataset, relative to <paramref name="source"/>.</param>
    /// <param name="declaredProductSpec">
    /// The caller-declared product specification (e.g. <c>"S-101"</c>), or
    /// <c>null</c>/blank to detect the product from the file instead.
    /// </param>
    /// <returns>The dataset processor for the dataset.</returns>
    public IDatasetProcessor CreateProcessor(
        Core.IAssetSource source, string relativePath, string? declaredProductSpec)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _factory.CreateProcessor(source, relativePath, declaredProductSpec);
    }

    /// <summary>
    /// The bundled processor factory this host wraps, for in-assembly
    /// conveniences (e.g. <see cref="BundledDatasetProcessorFactory"/>) to expose
    /// publicly. Its lifetime is bound to this host: the catalogue managers it
    /// closes over are released by <see cref="Dispose"/>, so it must not be used
    /// after the host is disposed.
    /// </summary>
    internal IDatasetProcessorFactory Factory
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _factory;
        }
    }

    /// <summary>
    /// Which bundled catalogue edition draws each product's charts. Changing a
    /// policy affects processors created afterwards.
    /// </summary>
    internal CatalogueEditions CatalogueEditions
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _catalogueEditions;
        }
    }

    /// <summary>The chart theme applied to bundled S-101 portrayal catalogues.</summary>
    internal ChartTheme ChartTheme
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _chartTheme;
        }
    }

    /// <summary>
    /// Switches the chart theme on the bundled S-101 portrayal catalogues
    /// (latest and older bundled editions). Datasets created afterwards use
    /// the new theme.
    /// </summary>
    /// <returns><see langword="true"/> when the theme changed.</returns>
    internal bool SetChartTheme(ChartTheme theme)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_chartTheme == theme)
            return false;

        _chartTheme = theme;
        if (!_hasPortrayalOverride)
        {
            foreach (var spec in Specification.AvailableSpecs)
            {
                if (Specification.HasPortrayalCatalogue(spec) && ChartThemeOverlay.SupportsTheme(spec))
                {
                    var source = ChartThemeOverlay.Apply(Specification.CreatePortrayalCatalogueSource(spec), theme);
                    _portrayalManager.SetSource(spec, source);
                }
            }
        }

        _catalogueEditions.SetTheme(theme);
        return true;
    }

    /// <summary>
    /// The concrete pipeline factory this host wraps, for facade types that need
    /// its source- and update-aware construction paths (exchange-set datasets).
    /// Bound to this host's lifetime, like <see cref="Factory"/>.
    /// </summary>
    internal DatasetPipelineFactory PipelineFactory
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _factory;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        // Both catalogue managers own asset sources and parse caches that live
        // for the host's lifetime (DatasetPipelineFactory itself is not
        // IDisposable), so release both here.
        _portrayalManager.Dispose();
        _featureManager.Dispose();
    }
}
