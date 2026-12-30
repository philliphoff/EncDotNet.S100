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

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// Builds a fully-wired <see cref="DatasetPipelineFactory"/> seeded with the
/// portrayal and feature catalogues bundled in
/// <c>EncDotNet.S100.Specifications</c>. Mirrors the bootstrap used by the
/// visual-regression <c>RenderHarness</c> and the Avalonia viewer so the CLI
/// drives exactly the same pipelines.
/// </summary>
internal static class ProcessorFactoryBuilder
{
    /// <summary>
    /// Creates a <see cref="DatasetPipelineFactory"/> and the
    /// <see cref="PortrayalCatalogueManager"/> it owns. The caller is
    /// responsible for disposing the returned manager.
    /// </summary>
    /// <param name="luaEngine">The Lua engine that runs the portrayal rules.</param>
    /// <param name="catalogueEdition">
    /// Which bundled catalogue edition draws charts of every product that bundles
    /// several (<c>--catalogue-version</c>).
    /// </param>
    /// <param name="chartTheme">
    /// Visual portrayal theme for S-101 / S-57 charts (<c>--chart-theme</c>).
    /// </param>
    public static (DatasetPipelineFactory Factory, PortrayalCatalogueManager CatalogueManager) Build(
        LuaEngineKind luaEngine = LuaEngineKinds.Default,
        CatalogueEditionPolicy catalogueEdition = default,
        ChartTheme chartTheme = ChartTheme.Ecdis)
    {
        var catalogueManager = new PortrayalCatalogueManager();
        foreach (var spec in Specification.AvailableSpecs)
        {
            if (Specification.HasPortrayalCatalogue(spec))
            {
                var source = Specification.CreatePortrayalCatalogueSource(spec);
                if (ChartThemeOverlay.SupportsTheme(spec))
                    source = ChartThemeOverlay.Apply(source, chartTheme);
                catalogueManager.SetSource(spec, source);
            }
        }

        var featureCatalogueManager =
            new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);

        var editions = new CatalogueEditions(
            featureCatalogueManager,
            catalogueManager,
            CatalogueEditionBundle.ForTheme(chartTheme));
        editions.SetPolicy(catalogueEdition);

        var factory = new DatasetPipelineFactory(
            catalogueManager,
            LuaEngineFactory.Create(luaEngine),
            new ProjNetCrsTransformFactory(),
            featureCatalogueManager,
            new DisplayPlaneAuthorityProvider(),
            catalogueEditions: editions);

        return (factory, catalogueManager);
    }
}
