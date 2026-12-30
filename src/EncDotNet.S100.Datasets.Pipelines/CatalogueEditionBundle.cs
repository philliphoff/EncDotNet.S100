using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Portrayals.Themes;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// One edition of a product's feature and portrayal catalogues that a
/// <see cref="CatalogueEditions"/> can choose to draw a dataset with.
/// </summary>
/// <param name="Product">The product, e.g. <c>"S-122"</c>.</param>
/// <param name="Version">
/// The edition: the feature catalogue's <c>versionNumber</c> (S-100 Part 5),
/// which names the product specification edition the catalogues were published
/// for. A dataset declaring the same major.minor is drawn with it under
/// <see cref="CatalogueEditionPolicy.MatchChart"/>.
/// </param>
/// <param name="FeatureCatalogue">
/// Opens the folder holding <c>FeatureCatalogue.xml</c>, or
/// <see langword="null"/> when the edition has no feature catalogue.
/// </param>
/// <param name="PortrayalCatalogue">
/// Opens the folder holding <c>portrayal_catalogue.xml</c>, or
/// <see langword="null"/> when the edition has no portrayal catalogue (S-104).
/// </param>
public sealed record CatalogueEditionBundle(
    string Product,
    SpecVersion Version,
    Func<IAssetSource>? FeatureCatalogue,
    Func<IAssetSource>? PortrayalCatalogue)
{
    /// <summary>
    /// Every catalogue edition bundled in <c>EncDotNet.S100.Specifications</c>
    /// (<c>content/&lt;SXXX&gt;/&lt;edition&gt;/{fc,pc}</c>), by product, oldest
    /// first.
    /// </summary>
    public static IReadOnlyList<CatalogueEditionBundle> Bundled { get; } =
        [.. Specification.AvailableSpecs.SelectMany(product => Specification.GetCatalogueVersions(product).Select(version =>
            new CatalogueEditionBundle(
                SpecName.Normalize(product),
                version,
                Specification.HasFeatureCatalogue(product, version) ? () => Specification.CreateFeatureCatalogueSource(product, version) : null,
                Specification.HasPortrayalCatalogue(product, version) ? () => Specification.CreatePortrayalCatalogueSource(product, version) : null)))];

    /// <summary>
    /// Returns <see cref="Bundled"/> with <paramref name="theme"/> applied to
    /// every product whose portrayal catalogue supports chart themes (currently
    /// S-101, across every bundled edition).
    /// </summary>
    /// <param name="theme">The chart theme to apply.</param>
    public static IReadOnlyList<CatalogueEditionBundle> ForTheme(ChartTheme theme) =>
        theme == ChartTheme.Ecdis
            ? Bundled
            : [.. Bundled.Select(bundle => bundle.PortrayalCatalogue is { } pc && ChartThemeOverlay.SupportsTheme(bundle.Product)
                ? bundle with { PortrayalCatalogue = () => ChartThemeOverlay.Apply(pc(), theme) }
                : bundle)];
}
