using EncDotNet.S100.Core;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// A dataset processor that chose the catalogue edition drawing its dataset
/// through <see cref="CatalogueEditions.Select(string, SpecVersion?)"/>, from the edition the dataset
/// declares.
/// </summary>
/// <remarks>
/// Hosts read <see cref="CatalogueEdition"/> to say which edition drew a
/// dataset (design note <c>catalogue-versions-ux.md</c> D7–D10) and to count
/// the datasets each edition draws. Every vector and coverage processor whose
/// product has a bundled portrayal or feature catalogue implements it.
/// </remarks>
public interface ICatalogueEditionProcessor
{
    /// <summary>
    /// The bundled catalogue edition chosen to draw the dataset, the edition it
    /// declares, and why. <see cref="CatalogueEditionChoice.Edition"/> is
    /// <see langword="null"/> while the product bundles a single edition
    /// (<see cref="CatalogueEditionReason.NotVersioned"/>).
    /// </summary>
    CatalogueEditionChoice CatalogueEdition { get; }
}
