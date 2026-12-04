using EncDotNet.S100.Core;

namespace EncDotNet.S100.Maps;

/// <summary>
/// The host seam behind <c>set_catalogue_version</c>: reads and sets the
/// per-product catalogue edition policy (design note
/// <c>catalogue-versions-ux.md</c>), redrawing the product's open charts with
/// the edition it now chooses.
/// </summary>
public interface ICatalogueEditionController
{
    /// <summary>
    /// The products whose catalogues are bundled at more than one edition, so a
    /// policy can change which draws, e.g. <c>["S-101"]</c>.
    /// </summary>
    IReadOnlyList<string> VersionedProducts { get; }

    /// <summary>The bundled catalogue versions of <paramref name="product"/>, oldest first; empty when it has none.</summary>
    /// <param name="product">The product, e.g. <c>"S-101"</c>.</param>
    /// <returns>The versions.</returns>
    IReadOnlyList<SpecVersion> GetBundledVersions(string product);

    /// <summary>The policy for <paramref name="product"/>; <see cref="CatalogueEditionPolicy.Latest"/> unless set.</summary>
    /// <param name="product">The product, e.g. <c>"S-101"</c>.</param>
    /// <returns>The policy.</returns>
    CatalogueEditionPolicy GetPolicy(string product);

    /// <summary>
    /// Sets the policy for <paramref name="product"/> and redraws its open
    /// charts with the edition it chooses. Setting the current policy reopens
    /// nothing.
    /// </summary>
    /// <param name="product">The product, e.g. <c>"S-101"</c>.</param>
    /// <param name="policy">The policy.</param>
    /// <param name="cancellationToken">Cancels the redraw.</param>
    /// <returns>The product's open charts and the edition that now draws each.</returns>
    Task<IReadOnlyList<CatalogueEditionInUse>> SetPolicyAsync(
        string product, CatalogueEditionPolicy policy, CancellationToken cancellationToken = default);
}

/// <summary>An open chart and the catalogue edition that draws it.</summary>
/// <param name="DatasetId">The chart's dataset id, as <c>list_datasets</c> gives it.</param>
/// <param name="Choice">The edition that draws it, and why.</param>
/// <param name="ValuesNotInEdition">
/// For a chart converted forward, how many of its values the drawing edition
/// doesn't have, so they are left out (design note
/// <c>catalogue-versions-ux.md</c> D7, D9); otherwise 0.
/// </param>
public sealed record CatalogueEditionInUse(string DatasetId, CatalogueEditionChoice Choice, int ValuesNotInEdition = 0);
