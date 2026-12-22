using EncDotNet.S100.Core;

namespace EncDotNet.S100.Portrayals;

/// <summary>
/// Builds the <see cref="EffectivePortrayalCatalogue"/> of the catalogue
/// <paramref name="provider"/> serves for <paramref name="spec"/>: matches the
/// product's portrayal workarounds against it and applies their catalogue
/// overlay (hook H1), as a dataset processor does at catalogue load.
/// </summary>
/// <param name="spec">The portrayal specification the catalogue is registered under.</param>
/// <param name="provider">The upstream catalogue.</param>
/// <param name="cancellationToken">Cancellation token.</param>
/// <returns>The effective catalogue.</returns>
public delegate Task<EffectivePortrayalCatalogue> EffectivePortrayalCatalogueResolver(
    SpecRef spec,
    PortrayalCatalogueProvider provider,
    CancellationToken cancellationToken);

/// <summary>
/// The portrayal catalogue a product is drawn with: the upstream
/// <c>portrayal_catalogue.xml</c> with the catalogue overlay (hook H1) of the
/// portrayal workarounds that apply to it (encoding-independent portrayal
/// design note §6). Its <see cref="Document"/> is the
/// <see cref="VectorPortrayalCatalogue.Document"/> a dataset processor draws
/// with, so the viewing groups, viewing-group layers and display modes
/// (S-100 Part 9 §9-13.3.12 to §9-13.3.18) a host lists are the ones the
/// renderer resolves.
/// </summary>
/// <remarks>
/// Get one from <see cref="PortrayalCatalogueManager.GetEffectiveCatalogueAsync"/>.
/// Without an applied catalogue-document overlay, <see cref="Document"/> is
/// <see cref="Upstream"/> itself.
/// </remarks>
public sealed class EffectivePortrayalCatalogue
{
    /// <summary>
    /// Creates the effective catalogue from the upstream document, the document
    /// after the overlay, and the matched workarounds.
    /// </summary>
    /// <param name="upstream">The upstream catalogue document.</param>
    /// <param name="document">
    /// The document the product is drawn with, usually
    /// <see cref="VectorPortrayalCatalogue.Document"/> after
    /// <see cref="VectorPortrayalCatalogue.ApplyOverlay"/>.
    /// </param>
    /// <param name="workarounds">The workarounds matched against the catalogue.</param>
    public EffectivePortrayalCatalogue(PortrayalCatalogue upstream, PortrayalCatalogue document, PortrayalWorkaroundSet workarounds)
    {
        ArgumentNullException.ThrowIfNull(upstream);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(workarounds);
        Upstream = upstream;
        Document = document;
        Workarounds = workarounds;
        AddedViewingGroups = FindAddedViewingGroups(upstream, document, workarounds);
    }

    /// <summary>
    /// The effective catalogue of a product with no workarounds:
    /// <see cref="Document"/> is <paramref name="upstream"/>.
    /// </summary>
    /// <param name="upstream">The upstream catalogue document.</param>
    /// <returns>The effective catalogue.</returns>
    public static EffectivePortrayalCatalogue FromUpstream(PortrayalCatalogue upstream) =>
        new(upstream, upstream, PortrayalWorkaroundSet.Empty);

    /// <summary>The upstream catalogue document, as the catalogue's files have it.</summary>
    public PortrayalCatalogue Upstream { get; }

    /// <summary>
    /// The catalogue document the product is drawn with: <see cref="Upstream"/>
    /// with the viewing groups, foundation mode, viewing-group layers and
    /// display modes of an applied catalogue-document overlay
    /// (<see cref="PortrayalCatalogue.WithDisplayGrouping"/>).
    /// </summary>
    public PortrayalCatalogue Document { get; }

    /// <summary>The workarounds matched against the catalogue: which apply, and why the rest don't.</summary>
    public PortrayalWorkaroundSet Workarounds { get; }

    /// <summary>
    /// The viewing groups <see cref="Document"/> declares that
    /// <see cref="Upstream"/> doesn't, by id, each with the ids of the applied
    /// workarounds whose overlay replaces <c>portrayal_catalogue.xml</c>.
    /// Empty when no overlay adds a group.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> AddedViewingGroups { get; }

    private static Dictionary<string, IReadOnlyList<string>> FindAddedViewingGroups(
        PortrayalCatalogue upstream, PortrayalCatalogue document, PortrayalWorkaroundSet workarounds)
    {
        var added = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (ReferenceEquals(upstream, document))
            return added;

        IReadOnlyList<string> overlaying =
        [
            .. workarounds.Applied
                .Where(w => w.Hook is CatalogueOverlayHook hook && hook.Entries.Any(e => e.IsCatalogueDocument))
                .Select(w => w.Id),
        ];
        var declared = upstream.ViewingGroups.Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var group in document.ViewingGroups)
        {
            if (!declared.Contains(group.Id))
                added.TryAdd(group.Id, overlaying);
        }

        return added;
    }
}
