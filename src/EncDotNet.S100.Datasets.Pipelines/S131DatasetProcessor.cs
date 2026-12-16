using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.S131;
using EncDotNet.S100.Datasets.S131.DataModel;
using EncDotNet.S100.Datasets.S131.Validation;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Scripting;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// <see cref="IDatasetProcessor"/> for IHO S-131 Marine Harbour
/// Infrastructure GML datasets. Drives the S-100 vector portrayal pipeline
/// inherited from <see cref="VectorDatasetProcessor{TFeature}"/>; the bundled
/// S-131 Edition 2.0.0 portrayal catalogue is a Lua catalogue (S-100 Part 9a),
/// run over the GML features through the Part 9a host API.
/// </summary>
/// <remarks>
/// <para>
/// S-131 Edition 2.0.0 (feature and portrayal catalogues). Application
/// namespace <c>http://www.iho.int/S131/2.0</c> (<c>http://www.iho.int/S131/1.0</c>
/// in Edition 1.0.0) over the S-100 GML 5.0 profile.
/// </para>
/// <para>
/// The catalogue's context parameters are bound from the shared
/// <see cref="EncDotNet.S100.Pipelines.Vector.Lua.LuaContextParameterBindings"/>
/// table, which binds S-131's <c>TwoShades</c> as the inverse of
/// <see cref="EncDotNet.S100.Pipelines.MarinerSettings.FourShades"/>.
/// </para>
/// <para>
/// Normally created through the <see cref="S100Products.S131"/> registration
/// (used by <see cref="DatasetPipelineFactory"/>) rather than constructed
/// directly.
/// </para>
/// </remarks>
public sealed class S131DatasetProcessor : VectorDatasetProcessor<S131Feature>
{
    private readonly S131Dataset _dataset;
    private ValidationReport? _validationReport;
    private bool _validationCached;

    /// <inheritdoc />
    protected override string ProductDescription => "Marine Harbour Infrastructure";

    /// <inheritdoc />
    protected override IReadOnlyList<S131Feature> Features => _dataset.Features;

    /// <inheritdoc />
    protected override IReadOnlyList<IS100InformationType> InformationTypes => _dataset.InformationTypes;

    /// <inheritdoc />
    /// <remarks>
    /// <c>s131.main</c>, the key the S-131 sub-layer has always had, so
    /// persisted per-layer settings keep applying.
    /// </remarks>
    protected override string LayerKey => "s131.main";

    /// <inheritdoc />
    /// <remarks>
    /// S-131 has always been framed by its drawn layer, so its views and
    /// goldens keep their framing.
    /// </remarks>
    protected override bool FrameByDrawnExtent => true;

    /// <inheritdoc />
    public override LoadedDatasetData CreateLoadedData() => new S131DatasetData(_dataset);

    /// <summary>
    /// Initializes a new <see cref="S131DatasetProcessor"/> by reading and
    /// parsing the dataset file at <paramref name="path"/>.
    /// </summary>
    /// <param name="path">Path to the S-131 GML dataset file.</param>
    /// <param name="catalogueManager">Supplies the S-131 portrayal catalogues.</param>
    /// <param name="authorityProvider">Resolves the default S-98 display plane for the dataset's content.</param>
    /// <param name="featureCatalogueManager">
    /// Supplies the S-131 feature catalogues: decodes attribute values in
    /// feature info and serves the Lua rules' type queries. Without it a Lua
    /// catalogue can't draw.
    /// </param>
    /// <param name="catalogueEditions">
    /// Chooses the bundled catalogue edition that draws the dataset, from the
    /// edition it declares; see <see cref="VectorDatasetProcessor{TFeature}.CatalogueEdition"/>.
    /// <see langword="null"/> draws with the latest bundled edition.
    /// </param>
    /// <param name="luaEngine">
    /// Runs the Lua portrayal catalogue (S-100 Part 9a); <see langword="null"/>
    /// draws only an XSLT catalogue.
    /// </param>
    public S131DatasetProcessor(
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
    /// Initializes a new <see cref="S131DatasetProcessor"/> by reading the
    /// dataset file <paramref name="relativePath"/> from
    /// <paramref name="source"/>. Used by exchange-set bulk loading.
    /// </summary>
    /// <param name="source">Asset source holding the dataset.</param>
    /// <param name="relativePath">Path of the dataset within <paramref name="source"/>.</param>
    /// <param name="catalogueManager">Supplies the S-131 portrayal catalogues.</param>
    /// <param name="authorityProvider">Resolves the default S-98 display plane for the dataset's content.</param>
    /// <param name="featureCatalogueManager">Supplies the S-131 feature catalogues.</param>
    /// <param name="catalogueEditions">Chooses the bundled catalogue edition that draws the dataset.</param>
    /// <param name="luaEngine">Runs the Lua portrayal catalogue (S-100 Part 9a).</param>
    public S131DatasetProcessor(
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

    private S131DatasetProcessor(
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
            "S-131",
            luaEngine)
    {
        SetContentHash(DatasetContentHash.HashAndRewind(ref datasetStream));
        using (datasetStream)
        {
            _dataset = S131Dataset.Open(datasetStream);
        }

        // S-131 declares its edition in the GML DatasetIdentificationInformation
        // (productEdition).
        SetDeclaredEdition(_dataset.DeclaredEdition);

        SetAxisOrder(_dataset.AxisOrder);
    }

    /// <inheritdoc />
    protected override IFeatureXmlSource CreateFeatureXmlSource() =>
        new GmlFeatureXmlSource<S131Feature>(_dataset.Features);

    /// <inheritdoc />
    protected override string BuildInfoSuffix() =>
        $"Information types: {_dataset.InformationTypes.Count}";

    /// <inheritdoc />
    protected override ValidationReport? ValidateDataset()
    {
        if (!_validationCached)
        {
            _validationReport = ValidationRunner.Run(
                _dataset,
                static raw => S131HarbourInfrastructureDataset.From(raw, out _),
                S131HarbourInfrastructureRules.Default);
            _validationCached = true;
        }

        return _validationReport;
    }
}
