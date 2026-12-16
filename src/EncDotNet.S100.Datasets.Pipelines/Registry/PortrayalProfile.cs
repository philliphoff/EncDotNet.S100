using EncDotNet.S100.Datasets.S201;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Portrayals;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// How a vector product's portrayal catalogue is opened and run, whichever
/// rule language (XSLT, S-100 Part 9; Lua, Part 9a) the catalogue uses: the
/// product's default entry rule, the context-parameter bindings the Lua engine
/// applies, and the catalogue wrapper that carries any product adapter.
/// </summary>
/// <remarks>
/// <para>
/// The engine itself is not part of the profile: <see cref="PortrayalEngineSelector"/>
/// reads it from the catalogue's rule files, so a product's bundled XSLT
/// catalogue and a custom Lua catalogue for the same product both draw through
/// one processor (<see cref="VectorDatasetProcessor{TFeature}"/>).
/// </para>
/// <para>
/// Product adaptations stay in the product's catalogue wrapper
/// (<see cref="CreateCatalogue"/>): S-411 substitutes its
/// <c>Adapter/main.xsl</c> for <c>mainRule</c>, S-128 wraps <c>main</c> in
/// <c>Adapter/outlineOnly.xsl</c>, S-129 and S-412 resolve or patch an
/// <c>xsl:include</c>. Each adapter applies only to the rule it names, so a
/// catalogue without that rule draws unadapted.
/// </para>
/// </remarks>
public sealed class PortrayalProfile
{
    /// <summary>
    /// The profile of a product with no adaptations: the conventional entry
    /// rule, the shared bindings and a plain <see cref="VectorPortrayalCatalogue"/>.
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
    /// </summary>
    public IReadOnlyList<LuaContextParameterBinding> ContextParameterBindings { get; init; } =
        LuaContextParameterBindings.All;

    /// <summary>
    /// Wraps the dataset's <see cref="IPortrayalDataView"/> before either
    /// engine reads it (design note hook H3), or <see langword="null"/> (the
    /// default) for none. S-201 presents its listed-value labels as codes
    /// (<see cref="S201ListedValueDataView"/>). The portrayal-workaround
    /// registry (#2087) is to take these over as named workarounds.
    /// </summary>
    public Func<IPortrayalDataView, IPortrayalDataView>? DecorateDataView { get; init; }

    /// <summary>
    /// Applies <see cref="DecorateDataView"/> to <paramref name="view"/>, or
    /// returns it unchanged when the profile has none.
    /// </summary>
    /// <param name="view">The dataset's view.</param>
    /// <returns>The view the engines read.</returns>
    public IPortrayalDataView Decorate(IPortrayalDataView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return DecorateDataView is { } decorate ? decorate(view) : view;
    }

    /// <summary>
    /// Wraps a provider in the product's catalogue class (S-128, S-129, S-411,
    /// S-412 adapters), or <see langword="null"/> (the default) for a plain
    /// <see cref="VectorPortrayalCatalogue"/>.
    /// </summary>
    public Func<PortrayalCatalogueProvider, VectorPortrayalCatalogue>? CreateCatalogue { get; init; }

    /// <summary>
    /// Opens the catalogue served by <paramref name="provider"/> for
    /// <paramref name="product"/>, through <see cref="CreateCatalogue"/> when set.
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
        return CreateCatalogue is { } create ? create(provider) : new VectorPortrayalCatalogue(provider, product);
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
