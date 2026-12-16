using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Scripting;

namespace EncDotNet.S100.Datasets.S131;

/// <summary>
/// Executes the S-131 Lua portrayal stage (S-100 Part 9A) by composing the
/// product-agnostic <see cref="LuaRuleExecutor"/> with the generic Part 13
/// host, <see cref="PortrayalLuaDataProvider"/>, over a
/// <see cref="GmlPortrayalDataView"/> of the dataset, and the S-131 context
/// parameter bindings.
/// </summary>
/// <remarks>
/// <para>
/// This is the GML+Lua bridge: S-131 features are parsed from GML by
/// <see cref="S131DatasetReader"/>, and the view presents them, their
/// associations (resolved through the feature catalogue) and their geometry
/// in the record shape of S-100 Part 13 §13-8.2.1, so the Lua rules read them
/// as they read S-101 ISO 8211 records. Nothing in the host is specific to
/// S-131.
/// </para>
/// <para>
/// Unlike S-101, S-131 applies no anchor provider (it has no augmented line
/// geometry) and no post-parse transform (no SAFCON merger). Its portrayal
/// catalogue declares <c>TwoShades</c> rather than S-101's <c>FourShades</c>,
/// so the context-parameter binding inverts the mariner's four-shades flag.
/// </para>
/// </remarks>
public sealed class S131LuaRuleExecutor : ILuaVectorRuleExecutor
{
    private readonly LuaRuleExecutor _inner;

    /// <summary>Initialises the S-131 Lua rule executor.</summary>
    /// <param name="luaEngine">The sandboxed Lua engine (S-100 Part 9A).</param>
    /// <param name="dataset">The S-131 dataset (GML-encoded) to portray.</param>
    /// <param name="catalogue">The S-131 portrayal catalogue (Lua rule source).</param>
    /// <param name="featureCatalogue">The S-131 feature catalogue (ISO 19110).</param>
    public S131LuaRuleExecutor(
        ILuaEngine luaEngine,
        S131Dataset dataset,
        S131PortrayalCatalogue catalogue,
        FeatureCatalogue featureCatalogue)
    {
        ArgumentNullException.ThrowIfNull(luaEngine);
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(featureCatalogue);

        var view = new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes, featureCatalogue);
        _inner = new LuaRuleExecutor(
            luaEngine,
            catalogue,
            new ProviderFactory(view, featureCatalogue),
            "S-131",
            S131ContextParameterBindings.Build());
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<DrawingInstruction>> ExecuteAsync(
        MarinerSettings mariner, CancellationToken cancellationToken = default)
        => _inner.ExecuteAsync(mariner, cancellationToken);

    /// <inheritdoc/>
    public Task<IReadOnlyList<EmittedInstruction>> ExecuteRawAsync(
        MarinerSettings mariner, CancellationToken cancellationToken = default)
        => _inner.ExecuteRawAsync(mariner, cancellationToken);

    // A render-scoped provider over the view, which is built once per dataset.
    private sealed class ProviderFactory(IPortrayalDataView view, ITypeInformationResolver types) : ILuaDataProviderFactory
    {
        public ILuaDataProvider Create(MarinerSettings mariner) => new PortrayalLuaDataProvider(view, types);
    }
}

/// <summary>
/// Builds the S-131 mapping from <see cref="MarinerSettings"/> to the context
/// parameters declared by the S-131 portrayal catalogue (PC Edition 2.0.0).
/// </summary>
/// <remarks>
/// The S-131 PC declares <c>TwoShades</c> where S-101 declares <c>FourShades</c>;
/// the two are inverses, so the binding maps <c>!FourShades → TwoShades</c>.
/// Bindings are applied by the generic executor only when the catalogue
/// actually declares the corresponding parameter.
/// </remarks>
internal static class S131ContextParameterBindings
{
    public static IReadOnlyList<LuaContextParameterBinding> Build() =>
    [
        new("SafetyContour", m => m.SafetyContour.TotalMetres, LuaValueSerializers.Number),
        new("SafetyDepth", m => m.SafetyDepth.TotalMetres, LuaValueSerializers.Number),
        new("TwoShades", m => !m.FourShades, LuaValueSerializers.Bool),
        // As for S-101: only sent when explicitly chosen, so a blank value
        // leaves the catalogue's declared default (eng) in place. Draft
        // catalogues declare NationalLanguage; the published Edition 2.0.0
        // catalogue renamed it PreferredLanguage, an ordered comma-separated
        // list of ISO 639-2 codes.
        new("NationalLanguage",
            m => m.PreferredLanguages.First,
            LuaValueSerializers.Str),
        new("PreferredLanguage",
            m => m.PreferredLanguages.Count == 0 ? null : m.PreferredLanguages.ToString(),
            LuaValueSerializers.Str),
    ];
}
