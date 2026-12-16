using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Datasets.S124;
using EncDotNet.S100.Datasets.S124.DataModel;
using EncDotNet.S100.Datasets.S124.Validation;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Scripting;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// <see cref="IDatasetProcessor"/> for IHO S-124 Navigational Warnings GML
/// datasets. Drives the S-100 vector portrayal pipeline (Part 9 XSLT or Part 9a Lua, whichever the catalogue uses)
/// inherited from <see cref="VectorDatasetProcessor{TFeature}"/>.
/// </summary>
/// <remarks>
/// Normally created through the <see cref="S100Products.S124"/> registration
/// (used by <see cref="DatasetPipelineFactory"/>) rather than constructed
/// directly.
/// </remarks>
public sealed class S124DatasetProcessor : VectorDatasetProcessor<S124Feature>
{
    private readonly S124Dataset _dataset;
    private ValidationReport? _validationReport;
    private bool _validationCached;
    /// <inheritdoc />
    protected override string ProductDescription => "Navigational Warnings";
    /// <inheritdoc />
    protected override IReadOnlyList<S124Feature> Features => _dataset.Features;

    /// <inheritdoc />
    protected override IReadOnlyList<IS100InformationType> InformationTypes => _dataset.InformationTypes;

    /// <inheritdoc />
    public override LoadedDatasetData CreateLoadedData() => new S124DatasetData(_dataset);

    /// <summary>
    /// Initializes a new <see cref="S124DatasetProcessor"/> by reading and parsing the
    /// dataset file at <paramref name="path"/>. The file is read in full and
    /// closed before the constructor returns.
    /// </summary>
    /// <param name="path">Path to the S-124 GML dataset file.</param>
    /// <param name="catalogueManager">Supplies the S-124 portrayal catalogue.</param>
    /// <param name="authorityProvider">Resolves the default S-98 display plane for the dataset's content.</param>
    /// <param name="featureCatalogueManager">
    /// Optional source of the S-124 feature catalogue, used to decode attribute
    /// values in feature info; <see langword="null"/> leaves them undecoded.
    /// </param>
    /// <param name="catalogueEditions">
    /// Chooses the bundled catalogue edition that draws the dataset, from the
    /// edition it declares; see <see cref="VectorDatasetProcessor{TFeature}.CatalogueEdition"/>.
    /// <see langword="null"/> draws with the latest bundled edition.
    /// </param>
    /// <param name="luaEngine">
    /// Runs a Lua portrayal catalogue (S-100 Part 9a) when one is registered for
    /// the product; <see langword="null"/> draws only XSLT catalogues.
    /// </param>
    public S124DatasetProcessor(
        string path,
        PortrayalCatalogueManager catalogueManager,
        IDisplayPlaneAuthorityProvider authorityProvider,
        FeatureCatalogueManager? featureCatalogueManager = null,
        CatalogueEditions? catalogueEditions = null,
        ILuaEngine? luaEngine = null)
        : this(File.OpenRead(path), Path.GetFileName(path), catalogueManager, authorityProvider, featureCatalogueManager, catalogueEditions, luaEngine)
    {
    }

    /// <summary>
    /// Initializes a new <see cref="S124DatasetProcessor"/> by reading the
    /// dataset file <paramref name="relativePath"/> from
    /// <paramref name="source"/>. Used by exchange-set bulk loading.
    /// </summary>
    public S124DatasetProcessor(
        IAssetSource source,
        string relativePath,
        PortrayalCatalogueManager catalogueManager,
        IDisplayPlaneAuthorityProvider authorityProvider,
        FeatureCatalogueManager? featureCatalogueManager = null,
        CatalogueEditions? catalogueEditions = null,
        ILuaEngine? luaEngine = null)
        : this(
            AssetSourceHelpers.OpenSeekable(source, relativePath),
            AssetSourceHelpers.GetFileName(relativePath),
            catalogueManager,
            authorityProvider,
            featureCatalogueManager,
            catalogueEditions,
            luaEngine)
    {
    }

    private S124DatasetProcessor(
        Stream datasetStream,
        string fileName,
        PortrayalCatalogueManager catalogueManager,
        IDisplayPlaneAuthorityProvider authorityProvider,
        FeatureCatalogueManager? featureCatalogueManager,
        CatalogueEditions? catalogueEditions,
        ILuaEngine? luaEngine)
        : base(
            PortrayalProfile.Default,
            catalogueManager,
            featureCatalogueManager,
            catalogueEditions,
            fileName,
            authorityProvider,
            "S-124",
            luaEngine)
    {
        SetContentHash(DatasetContentHash.HashAndRewind(ref datasetStream));
        using (datasetStream)
        {
            _dataset = S124Dataset.Open(datasetStream);
        }

        SetDeclaredEdition(_dataset.DeclaredEdition);

        SetAxisOrder(_dataset.AxisOrder);
    }

    /// <inheritdoc />
    protected override IFeatureXmlSource CreateFeatureXmlSource() =>
        new GmlFeatureXmlSource<S124Feature>(_dataset.Features);

    /// <summary>
    /// Leaves out the parts in <see cref="RenderContext.HiddenFeatures"/>,
    /// with the <c>NavwarnAreaAffected</c> and <c>TextPlacement</c> features
    /// that only hidden parts reference (S-98 Edition 2.0.0 §12.12). Areas
    /// and texts no part references, and those a drawn part also references,
    /// stay. Filtering the input rather than the drawing instructions keeps
    /// the rules that look across parts right, such as the count label the
    /// point rule puts on parts that share a point.
    /// </summary>
    /// <param name="context">The render context, if any.</param>
    protected override IFeatureXmlSource CreateFeatureXmlSource(RenderContext? context)
    {
        var undrawn = UndrawnFeatures(context?.HiddenFeatures);
        return undrawn.Count == 0
            ? CreateFeatureXmlSource()
            : new GmlFeatureXmlSource<S124Feature>([.. _dataset.Features.Where(f => !undrawn.Contains(f.Id))]);
    }

    /// <summary>
    /// Hides the whole warning when every part is in
    /// <see cref="RenderContext.HiddenFeatures"/>, so its unattached areas
    /// and texts aren't drawn alone.
    /// </summary>
    /// <param name="context">The render context, if any.</param>
    /// <returns>The status line, or <c>null</c> to render.</returns>
    protected override string? GetSuppressionInfo(RenderContext? context)
    {
        if (context?.HiddenFeatures is not { Count: > 0 } hidden)
            return null;

        if (!HidesEveryPart(_dataset, hidden))
            return null;

        return $"S-124 Navigational Warnings — {FileName}\nHidden (no warning drawn)";
    }

    /// <summary>The S-124 catalogue's point symbol for a warning position.</summary>
    public const string WarningSymbol = "NavigationalWarningFeaturePart";

    /// <summary>The S-124 catalogue's symbol marking a warning area.</summary>
    public const string WarningAreaSymbol = "NavigationalWarningFeaturePartPoint";

    /// <summary>The S-124 catalogue's symbol for an approximate position.</summary>
    public const string ApproximatePositionSymbol = "ApproximatePosition";

    /// <summary>The S-124 feature type whose parts the catalogue draws: the warning area row names it.</summary>
    public const string WarningFeatureType = "NavwarnPart";

    /// <summary>The S-124 catalogue's line style for a warning line or restricted area.</summary>
    public const string WarningLineStyle = "NavigationalWarningFeaturePartLine";

    /// <summary>
    /// The S-124 key: one row for each kind of mark the catalogue drew for
    /// this dataset, in the catalogue's own symbols, line style and colours:
    /// the warning area outline (drawn inline by <c>NavwarnPart.xsl</c>), the
    /// warning line, and the position, area and approximate-position symbols.
    /// </summary>
    /// <param name="instructions">The drawing instructions just emitted.</param>
    /// <param name="legend">The legend builder over the catalogue's assets.</param>
    protected override IReadOnlyList<LegendEntry>? BuildLegend(
        IReadOnlyList<DrawingInstruction> instructions, CatalogueLegendBuilder legend) =>
        BuildWarningLegend(instructions, legend);

    /// <summary>
    /// Builds the S-124 key for <paramref name="instructions"/> (see
    /// <see cref="BuildLegend"/>): area, line, position, area mark and
    /// approximate position, in that order, each only when drawn.
    /// </summary>
    /// <param name="instructions">The drawing instructions.</param>
    /// <param name="legend">The legend builder over the S-124 catalogue's assets.</param>
    internal static IReadOnlyList<LegendEntry> BuildWarningLegend(
        IReadOnlyList<DrawingInstruction> instructions, CatalogueLegendBuilder legend)
    {
        var symbols = instructions.OfType<PointInstruction>()
            .Select(p => p.SymbolReference)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var lines = instructions.OfType<LineInstruction>().ToList();

        var rows = new List<LegendEntry>();
        if (lines.FirstOrDefault(l =>
                l.LineColor is not null && l.LineStyleReference is null or LineInstruction.SimpleLineStyleReference) is { } outline)
            rows.Add(CatalogueLegendBuilder.Area("Warning area", legend.Sample(outline)) with { FeatureType = WarningFeatureType });
        if (lines.Any(l => l.LineStyleReference == WarningLineStyle))
            TryAdd(() => legend.Line(WarningLineStyle, "Warning line or restricted area"));
        if (symbols.Contains(WarningSymbol))
            TryAdd(() => legend.Symbol(WarningSymbol, "Warning position"));
        if (symbols.Contains(WarningAreaSymbol))
            TryAdd(() => legend.Symbol(WarningAreaSymbol, "Warning area mark"));
        if (symbols.Contains(ApproximatePositionSymbol))
            TryAdd(() => legend.Symbol(ApproximatePositionSymbol, "Approximate position"));
        return rows;

        // A missing catalogue asset drops its row rather than the portrayal.
        void TryAdd(Func<LegendEntry> row)
        {
            try
            {
                rows.Add(row());
            }
            catch (KeyNotFoundException)
            {
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>The parts in <see cref="RenderContext.HiddenFeatures"/> and what only they reference.</remarks>
    protected override IReadOnlySet<string> GetUndrawnFeatures(RenderContext? context) =>
        UndrawnFeaturesOf(_dataset, context?.HiddenFeatures);

    /// <summary>
    /// The features a render with <paramref name="hidden"/> leaves out: the
    /// hidden parts and what only they reference.
    /// </summary>
    internal IReadOnlySet<string> UndrawnFeatures(IReadOnlySet<string>? hidden) =>
        UndrawnFeatures(_dataset, hidden);

    /// <summary>
    /// The features of <paramref name="dataset"/> a render with
    /// <paramref name="hidden"/> neither draws nor picks: every feature when
    /// every part is hidden, else the hidden parts and what only they
    /// reference. For the catalog's identify and pick.
    /// </summary>
    /// <param name="dataset">The dataset.</param>
    /// <param name="hidden">The hidden part ids, or null for none.</param>
    internal static IReadOnlySet<string> UndrawnFeaturesOf(S124Dataset dataset, IReadOnlySet<string>? hidden)
    {
        if (hidden is not { Count: > 0 })
            return Empty;
        return HidesEveryPart(dataset, hidden)
            ? dataset.Features.Select(f => f.Id).ToHashSet(StringComparer.Ordinal)
            : UndrawnFeatures(dataset, hidden);
    }

    private static bool HidesEveryPart(S124Dataset dataset, IReadOnlySet<string> hidden)
    {
        var parts = dataset.Features.Where(IsPart).ToList();
        return parts.Count > 0 && parts.All(p => hidden.Contains(p.Id));
    }

    private static IReadOnlySet<string> UndrawnFeatures(S124Dataset dataset, IReadOnlySet<string>? hidden)
    {
        if (hidden is not { Count: > 0 })
            return Empty;

        var undrawn = new HashSet<string>(StringComparer.Ordinal);
        // Areas and texts referenced by at least one drawn part.
        var kept = new HashSet<string>(StringComparer.Ordinal);
        var referencedByHidden = new HashSet<string>(StringComparer.Ordinal);
        foreach (var feature in dataset.Features)
        {
            if (!IsPart(feature))
                continue;
            var isHidden = hidden.Contains(feature.Id);
            if (isHidden)
                undrawn.Add(feature.Id);
            foreach (var reference in feature.References)
            {
                var target = reference.Href.TrimStart('#');
                (isHidden ? referencedByHidden : kept).Add(target);
            }
        }

        foreach (var feature in dataset.Features)
        {
            if (feature.FeatureType is "NavwarnAreaAffected" or "TextPlacement"
                && referencedByHidden.Contains(feature.Id)
                && !kept.Contains(feature.Id))
            {
                undrawn.Add(feature.Id);
            }
        }

        return undrawn;
    }

    private static bool IsPart(S124Feature feature) =>
        string.Equals(feature.FeatureType, "NavwarnPart", StringComparison.Ordinal);

    private static readonly IReadOnlySet<string> Empty = new HashSet<string>();

    /// <inheritdoc />
    protected override NavigationalWarningInfo? BuildNavigationalWarning(S124Feature feature)
    {
        if (!string.Equals(feature.FeatureType, "NavwarnPart", StringComparison.Ordinal))
            return null;
        var warning = TypedWarning;
        var part = warning?.Parts.FirstOrDefault(p => string.Equals(p.Id, feature.Id, StringComparison.Ordinal));
        return part is null ? null : S124WarningInfo.From(warning!, part);
    }

    /// <inheritdoc />
    public override NavigationalWarningInfo? GetNavigationalWarningMessage() =>
        TypedWarning is { Preamble: not null } warning ? S124WarningInfo.Message(warning) : null;

    /// <summary>
    /// The typed warning, projected once; <c>null</c> when the dataset is
    /// empty and cannot be projected.
    /// </summary>
    private S124NavigationalWarning? TypedWarning
    {
        get
        {
            if (!_typedWarningProjected)
            {
                try
                {
                    _typedWarning = S124NavigationalWarning.From(_dataset, out _);
                }
                catch (InvalidOperationException)
                {
                    _typedWarning = null;
                }
                _typedWarningProjected = true;
            }
            return _typedWarning;
        }
    }

    private S124NavigationalWarning? _typedWarning;
    private bool _typedWarningProjected;

    /// <inheritdoc />
    protected override ValidationReport? ValidateDataset()
    {
        if (!_validationCached)
        {
            _validationReport = ValidationRunner.Run(
                _dataset,
                static raw => S124NavigationalWarning.From(raw, out _),
                S124NavigationalWarningRules.Default);
            _validationCached = true;
        }
        return _validationReport;
    }
}
