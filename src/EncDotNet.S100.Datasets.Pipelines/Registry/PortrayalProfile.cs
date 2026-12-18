using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Portrayals;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// How a vector product's portrayal catalogue is opened and run, whichever
/// rule language (XSLT, S-100 Part 9; Lua, Part 9a) the catalogue uses: the
/// product's default entry rule, the context-parameter bindings the Lua engine
/// applies, and the workarounds for defects in the upstream catalogue.
/// </summary>
/// <remarks>
/// <para>
/// The engine itself is not part of the profile: <see cref="PortrayalEngineSelector"/>
/// reads it from the catalogue's rule files, so a product's bundled XSLT
/// catalogue and a custom Lua catalogue for the same product both draw through
/// one processor (<see cref="VectorDatasetProcessor{TFeature}"/>).
/// </para>
/// <para>
/// Product adaptations are named workarounds (<see cref="Workarounds"/>,
/// encoding-independent portrayal design note §6): S-411 substitutes its
/// <c>Adapter/main.xsl</c> for <c>mainRule</c>, S-128 wraps <c>main</c> in
/// <c>Adapter/outlineOnly.xsl</c>, S-412 serves a corrected wave-height rule,
/// S-201 presents listed-value labels as codes. Each applies only while its
/// defect is present in the catalogue the dataset draws with, and only to the
/// engine its hook serves.
/// </para>
/// </remarks>
public sealed class PortrayalProfile
{
    /// <summary>
    /// The profile of a product with no adaptations: the conventional entry
    /// rule, the shared bindings and no workarounds.
    /// </summary>
    public static PortrayalProfile Default { get; } = new();

    /// <summary>
    /// The product's default entry rule (a rule file id or file name), tried
    /// before the conventional ids <c>main</c> and <c>mainRule</c>; e.g.
    /// S-201's <c>main_PaperChart</c>. Part 9 §9-13.3.29 lets a catalogue carry
    /// several top-level rules for an application to choose between.
    /// <see langword="null"/> (the default) uses the conventional order of
    /// <see cref="PortrayalEngineSelector.Select"/>.
    /// </summary>
    public string? EntryRule { get; init; }

    /// <summary>
    /// The bindings from <see cref="EncDotNet.S100.Pipelines.MarinerSettings"/> to the catalogue's
    /// declared context parameters (Part 9 §9-13.3.22), applied by the Lua
    /// engine. Defaults to the shared <see cref="LuaContextParameterBindings.All"/>
    /// table, which binds a parameter only when the catalogue declares it.
    /// A matched context-parameter workaround (hook H4) replaces a binding.
    /// </summary>
    public IReadOnlyList<LuaContextParameterBinding> ContextParameterBindings { get; init; } =
        LuaContextParameterBindings.All;

    /// <summary>
    /// The product's portrayal workarounds (encoding-independent portrayal
    /// design note §6): the named adaptations of upstream catalogue defects,
    /// each through one hook (H0–H5). Matched once per catalogue load by
    /// <see cref="MatchWorkaroundsAsync"/>; empty by default.
    /// </summary>
    public IReadOnlyList<PortrayalWorkaround> Workarounds { get; init; } = [];

    /// <summary>
    /// Opens the catalogue served by <paramref name="provider"/> for
    /// <paramref name="product"/>. The catalogue is the upstream one; product
    /// adaptations come from <see cref="Workarounds"/>.
    /// </summary>
    /// <param name="provider">Supplies the catalogue's rule files and assets.</param>
    /// <param name="product">The product specification, e.g. <c>"S-122"</c>.</param>
    /// <returns>The catalogue.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="provider"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="product"/> is empty.</exception>
    public VectorPortrayalCatalogue OpenCatalogue(PortrayalCatalogueProvider provider, string product)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(product);
        return new VectorPortrayalCatalogue(provider, product);
    }

    /// <summary>
    /// Matches <see cref="Workarounds"/> against <paramref name="catalogue"/>
    /// (its product, the engine its entry rule selects, and each workaround's
    /// defect check) and applies the matched set's overlay (hook H1) to the
    /// catalogue. Call once per catalogue load.
    /// </summary>
    /// <param name="catalogue">The catalogue just opened.</param>
    /// <param name="featureCatalogue">The dataset's feature catalogue, when known.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched set: what applies, and why the rest don't.</returns>
    /// <exception cref="PortrayalCatalogueLoadException">The catalogue has no single entry rule.</exception>
    public async ValueTask<PortrayalWorkaroundSet> MatchWorkaroundsAsync(
        VectorPortrayalCatalogue catalogue,
        ITypeInformationResolver? featureCatalogue,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        if (Workarounds.Count == 0)
            return PortrayalWorkaroundSet.Empty;

        var context = PortrayalWorkaroundContext.For(catalogue, featureCatalogue, EntryRule);
        var set = await PortrayalWorkaroundSet.MatchAsync(Workarounds, context, cancellationToken).ConfigureAwait(false);
        catalogue.ApplyOverlay(set.Overlay);
        return set;
    }

    /// <summary>
    /// Builds the effective catalogue of <paramref name="provider"/>'s
    /// catalogue: opens it for <paramref name="product"/>
    /// (<see cref="OpenCatalogue"/>), matches <see cref="Workarounds"/>
    /// (<see cref="MatchWorkaroundsAsync"/>) and takes the overlaid
    /// <see cref="VectorPortrayalCatalogue.Document"/>, as a dataset processor
    /// does at catalogue load. No feature catalogue is given to the defect
    /// checks.
    /// </summary>
    /// <param name="provider">The upstream catalogue.</param>
    /// <param name="product">The product specification, e.g. <c>"S-123"</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The effective catalogue; the upstream one, with no workarounds, when the
    /// profile has none or the catalogue has no single entry rule (it then
    /// doesn't draw as a vector catalogue).
    /// </returns>
    public async Task<EffectivePortrayalCatalogue> ResolveEffectiveCatalogueAsync(
        PortrayalCatalogueProvider provider,
        string product,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(product);
        if (Workarounds.Count == 0)
            return EffectivePortrayalCatalogue.FromUpstream(provider.Catalogue);

        var catalogue = OpenCatalogue(provider, product);
        try
        {
            var set = await MatchWorkaroundsAsync(catalogue, null, cancellationToken).ConfigureAwait(false);
            return new EffectivePortrayalCatalogue(provider.Catalogue, catalogue.Document, set);
        }
        catch (PortrayalCatalogueLoadException)
        {
            return EffectivePortrayalCatalogue.FromUpstream(provider.Catalogue);
        }
    }

    /// <summary>
    /// Chooses the engine and entry rule for <paramref name="catalogue"/>,
    /// trying <see cref="EntryRule"/> first.
    /// </summary>
    /// <param name="catalogue">The catalogue.</param>
    /// <returns>The engine and entry rule.</returns>
    /// <exception cref="PortrayalCatalogueLoadException">
    /// The catalogue mixes rule languages or has no single entry rule.
    /// </exception>
    public PortrayalEngineSelection SelectEngine(VectorPortrayalCatalogue catalogue)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        return catalogue.SelectEngine(EntryRule);
    }
}
