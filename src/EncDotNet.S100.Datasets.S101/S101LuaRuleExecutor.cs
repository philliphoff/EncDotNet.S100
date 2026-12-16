using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Scripting;

namespace EncDotNet.S100.Datasets.S101;

/// <summary>
/// Executes the S-101 Lua portrayal stage (S-100 Part 9A) by composing the
/// product-agnostic <see cref="LuaRuleExecutor"/> with the S-101-specific
/// seams: an <see cref="S101LuaDataProvider"/> host bridge, the S-101 context
/// parameter bindings (mapping <see cref="MarinerSettings"/> onto the declared
/// catalogue parameters), a feature-anchor provider for augmented line
/// tessellation, a spatial-reference resolver for edge lines, and the SAFCON
/// contour-label post-parse transform.
/// </summary>
/// <remarks>
/// This is a thin wrapper that preserves the historic S-101 construction
/// signature (<c>luaEngine, dataset, catalogue, featureCatalogue</c>) while
/// delegating the full Lua pass to the shared Core executor. S-57 reuses this
/// executor after translating to an <see cref="S101Dataset"/>.
/// </remarks>
public sealed class S101LuaRuleExecutor : ILuaVectorRuleExecutor
{
    private readonly LuaRuleExecutor _inner;

    /// <summary>Initialises the S-101 Lua rule executor.</summary>
    /// <param name="luaEngine">The sandboxed Lua engine (S-100 Part 9A).</param>
    /// <param name="dataset">The S-101 dataset to portray.</param>
    /// <param name="catalogue">The S-101 portrayal catalogue (Lua rule source).</param>
    /// <param name="featureCatalogue">The S-101 feature catalogue (ISO 19110).</param>
    public S101LuaRuleExecutor(
        ILuaEngine luaEngine,
        S101Dataset dataset,
        S101PortrayalCatalogue catalogue,
        FeatureCatalogue featureCatalogue)
        : this(luaEngine, dataset, catalogue, featureCatalogue, verticalShift: null)
    {
    }

    /// <summary>
    /// Creates an executor whose rules read depths with a water level added
    /// (chart-wide water level adjustment).
    /// </summary>
    /// <param name="luaEngine">The Lua engine.</param>
    /// <param name="dataset">The S-101 dataset.</param>
    /// <param name="catalogue">The S-101 portrayal catalogue.</param>
    /// <param name="featureCatalogue">The S-101 feature catalogue.</param>
    /// <param name="verticalShift">The water level to apply to depths and vertical clearances, or <see langword="null"/> for charted values.</param>
    public S101LuaRuleExecutor(
        ILuaEngine luaEngine,
        S101Dataset dataset,
        S101PortrayalCatalogue catalogue,
        FeatureCatalogue featureCatalogue,
        S101VerticalShift? verticalShift)
    {
        ArgumentNullException.ThrowIfNull(luaEngine);
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(featureCatalogue);

        _inner = new LuaRuleExecutor(
            luaEngine,
            catalogue,
            new S101LuaDataProviderFactory(dataset, featureCatalogue, verticalShift),
            "S-101",
            S101ContextParameterBindings.Build(),
            new S101FeatureAnchorProvider(dataset),
            [new S101SafconTransform()],
            new S101SpatialReferenceResolver(dataset));
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<DrawingInstruction>> ExecuteAsync(
        MarinerSettings mariner, CancellationToken cancellationToken = default)
        => _inner.ExecuteAsync(mariner, cancellationToken);

    /// <summary>
    /// Opens a Lua state ready to portray chosen features
    /// (<see cref="LuaPortrayalSession.Portray"/>), for re-portraying a few
    /// features without running the whole dataset.
    /// </summary>
    /// <param name="mariner">The mariner settings, for the context parameters.</param>
    /// <param name="cancellationToken">Cancels loading the rules.</param>
    /// <returns>The session; the caller disposes it.</returns>
    public Task<LuaPortrayalSession> OpenSessionAsync(
        MarinerSettings mariner, CancellationToken cancellationToken = default)
        => _inner.OpenSessionAsync(mariner, cancellationToken);

    /// <summary>
    /// Opens a session that portrays chosen features on
    /// <paramref name="traceEngine"/> with a line hook, and returns each
    /// feature's drawing instructions and the rule lines that ran. See
    /// <see cref="LuaRuleExecutor.OpenTraceSessionAsync"/>.
    /// </summary>
    /// <param name="traceEngine">An engine with a line hook (LuaCSharp), whichever engine draws the map.</param>
    /// <param name="mariner">The mariner settings, for the context parameters.</param>
    /// <param name="cancellationToken">Cancels loading the rules.</param>
    /// <returns>The session; the caller disposes it.</returns>
    public Task<LuaTraceSession> OpenTraceSessionAsync(
        ILuaEngine traceEngine, MarinerSettings mariner, CancellationToken cancellationToken = default)
        => _inner.OpenTraceSessionAsync(traceEngine, mariner, cancellationToken);

    /// <inheritdoc/>
    public Task<IReadOnlyList<EmittedInstruction>> ExecuteRawAsync(
        MarinerSettings mariner, CancellationToken cancellationToken = default)
        => _inner.ExecuteRawAsync(mariner, cancellationToken);
}

/// <summary>
/// Creates render-scoped <see cref="S101LuaDataProvider"/> instances for the
/// generic <see cref="LuaRuleExecutor"/>, over one
/// <see cref="S101PortrayalDataView"/> shared by every render of the dataset.
/// </summary>
internal sealed class S101LuaDataProviderFactory : ILuaDataProviderFactory
{
    private readonly FeatureCatalogue _featureCatalogue;
    private readonly Lazy<S101PortrayalDataView> _view;

    private readonly S101VerticalShift? _verticalShift;

    public S101LuaDataProviderFactory(S101Dataset dataset, FeatureCatalogue featureCatalogue, S101VerticalShift? verticalShift)
    {
        _featureCatalogue = featureCatalogue;
        _view = new Lazy<S101PortrayalDataView>(() => new S101PortrayalDataView(dataset, featureCatalogue));
        _verticalShift = verticalShift;
    }

    public ILuaDataProvider Create(MarinerSettings mariner)
        => new S101LuaDataProvider(_view.Value, _featureCatalogue, _verticalShift);
}

/// <summary>
/// Supplies the primary point anchor of an S-101 feature for augmented line
/// tessellation during drawing-instruction parsing (sector lights, all-around
/// lights). Wraps a <see cref="FeatureGeometryProvider{TFeature}"/> over the
/// dataset's resolved vector features.
/// </summary>
internal sealed class S101FeatureAnchorProvider : IFeatureAnchorProvider
{
    private readonly IFeatureGeometryProvider _geometryProvider;

    public S101FeatureAnchorProvider(S101Dataset dataset)
    {
        _geometryProvider = new FeatureGeometryProvider<Feature>(new S101VectorSource(dataset).GetFeatures());
    }

    public GeoPosition? GetAnchor(string featureRef)
    {
        var geom = _geometryProvider.GetGeometry(featureRef);
        if (geom is null || geom.Coordinates.Count == 0)
            return null;
        return geom.Coordinates[0];
    }
}

/// <summary>
/// Resolves the curves S-101 portrayal rules name with <c>SpatialReference</c>
/// (spatial ids <c>RCNM:RCID</c>) from the dataset's curve records, so edge
/// lines such as the safety contour follow just those edges. A curve the
/// referencing feature masks is left out (S-100 Part 9a §9a-11.2.1; S-101 PS
/// §4.8.3).
/// </summary>
internal sealed class S101SpatialReferenceResolver(S101Dataset dataset) : ISpatialReferenceResolver
{
    // The masks of each feature that has any, by record id; built on first use.
    // Null when no feature of the cell masks a curve.
    private readonly Lazy<Dictionary<uint, S101CurveMasks>?> _masks = new(
        () => MasksByFeature(dataset.Document),
        LazyThreadSafetyMode.ExecutionAndPublication);

    public IReadOnlyList<IReadOnlyList<GeoPosition>> ResolveCurve(string featureReference, string spatialId)
    {
        if (!S101VectorSource.TryParseCurveId(spatialId, out var rcnm, out var rcid))
            return [];

        if (S101VectorSource.ResolveSpatialCurve(dataset.Document, spatialId) is not { } curve)
            return [];

        if (_masks.Value is { } byFeature
            && TryParseFeatureId(featureReference, out var featureId)
            && byFeature.TryGetValue(featureId, out var masks))
        {
            var runs = new S101StrokeRuns(dataset.Document, masks, curve);
            runs.Add(rcnm, rcid, orientation: 1);
            if (!runs.Invalid)
                return runs.Runs;
        }

        return [curve];
    }

    private static Dictionary<uint, S101CurveMasks>? MasksByFeature(S101Document document)
    {
        Dictionary<uint, S101CurveMasks>? byFeature = null;
        foreach (var feature in document.Features)
        {
            if (feature.Masks.Count == 0)
                continue;
            var masks = S101CurveMasks.For(feature);
            if (!masks.IsEmpty)
                (byFeature ??= [])[feature.RecordId] = masks;
        }
        return byFeature;
    }

    // The Lua host names features by record id, as a number ("12" or "12.0").
    private static bool TryParseFeatureId(string featureReference, out uint featureId)
    {
        if (uint.TryParse(featureReference, NumberStyles.None, CultureInfo.InvariantCulture, out featureId))
            return true;
        if (double.TryParse(featureReference, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            && number >= 0 && number <= uint.MaxValue && number == Math.Floor(number))
        {
            featureId = (uint)number;
            return true;
        }
        return false;
    }
}

/// <summary>
/// Post-parse transform that merges adjacent SAFCON (safety contour) labels
/// per S-101 portrayal conventions. Wraps <see cref="S101SafconLabelMerger"/>.
/// </summary>
internal sealed class S101SafconTransform : IDrawingInstructionTransform
{
    public IReadOnlyList<DrawingInstruction> Transform(IReadOnlyList<DrawingInstruction> instructions)
        => S101SafconLabelMerger.Merge(instructions);
}

/// <summary>
/// Builds the S-101 mapping from <see cref="MarinerSettings"/> to the context
/// parameters declared by the S-101 portrayal catalogue (S-100 Part 9A). Each
/// binding is applied by the generic executor only when the catalogue declares
/// the corresponding parameter.
/// </summary>
internal static class S101ContextParameterBindings
{
    public static IReadOnlyList<LuaContextParameterBinding> Build() =>
    [
        new("SafetyContour", m => m.SafetyContour.TotalMetres, LuaValueSerializers.Number),
        new("SafetyDepth", m => m.SafetyDepth.TotalMetres, LuaValueSerializers.Number),
        new("ShallowContour", m => m.ShallowContour.TotalMetres, LuaValueSerializers.Number),
        new("DeepContour", m => m.DeepContour.TotalMetres, LuaValueSerializers.Number),
        new("FourShades", m => m.FourShades, LuaValueSerializers.Bool),
        new("ShallowWaterDangers", m => m.ShallowWaterDangers, LuaValueSerializers.Bool),
        new("PlainBoundaries", m => m.PlainBoundaries, LuaValueSerializers.Bool),
        new("SimplifiedSymbols", m => m.SimplifiedSymbols, LuaValueSerializers.Bool),
        new("FullLightLines", m => m.FullLightLines, LuaValueSerializers.Bool),
        new("RadarOverlay", m => m.RadarOverlay, LuaValueSerializers.Bool),
        new("IgnoreScaleMinimum", m => m.IgnoreScaleMinimum, LuaValueSerializers.Bool),
        // The language is only sent when explicitly chosen — a blank value
        // leaves the catalogue's declared default (eng) in place. S-101 PC
        // 2.0.0 (and S-401) declare NationalLanguage; PC 2.1.0 renamed it
        // PreferredLanguage, an ordered comma-separated list.
        new("NationalLanguage",
            m => m.PreferredLanguages.First,
            LuaValueSerializers.Str),
        new("PreferredLanguage",
            m => m.PreferredLanguages.Count == 0 ? null : m.PreferredLanguages.ToString(),
            LuaValueSerializers.Str),
        // S-101 PC 2.1.0: the clearance at or below which a bridge span
        // raises NavHazard (SpanFixed / SpanOpening).
        new("SafetyHeight", m => m.SafetyHeight.TotalMetres, LuaValueSerializers.Number),
    ];
}
