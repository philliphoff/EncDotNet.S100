using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.S123;
using EncDotNet.S100.Datasets.S123.DataModel;
using EncDotNet.S100.Datasets.S123.Validation;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Scripting;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// <see cref="IDatasetProcessor"/> for IHO S-123 Marine Radio Services GML
/// datasets (Edition 2.0.0). Draws through the shared vector pipeline of
/// <see cref="VectorDatasetProcessor{TFeature}"/>: the bundled S-123 Portrayal
/// Catalogue 2.0.0 is Lua (S-100 Part 9a), run over the GML features by the
/// generic Part 13 host, with no S-123 portrayal code.
/// </summary>
/// <remarks>
/// <para>
/// A picked feature carries its radio information as a
/// <see cref="RadioServiceSection"/>: the frequencies, schedules and contacts
/// of the information types it references (<see cref="S123RadioInformation"/>).
/// </para>
/// <para>
/// Normally created through the <see cref="S100Products.S123"/> registration
/// rather than constructed directly.
/// </para>
/// </remarks>
public sealed class S123DatasetProcessor : VectorDatasetProcessor<S123Feature>
{
    private readonly S123Dataset _dataset;
    private readonly Lazy<S123RadioServicesDataset?> _typed;
    private ValidationReport? _validationReport;
    private bool _validationCached;

    /// <inheritdoc />
    protected override string ProductDescription => "Marine Radio Services";

    /// <inheritdoc />
    protected override IReadOnlyList<S123Feature> Features => _dataset.Features;

    /// <inheritdoc />
    protected override IReadOnlyList<IS100InformationType> InformationTypes => _dataset.InformationTypes;

    /// <inheritdoc />
    public override LoadedDatasetData CreateLoadedData() => new S123DatasetData(_dataset);

    /// <summary>
    /// Initializes a new <see cref="S123DatasetProcessor"/> by reading the
    /// dataset file at <paramref name="path"/>.
    /// </summary>
    /// <param name="path">Path to the S-123 GML dataset file.</param>
    /// <param name="catalogueManager">Supplies the S-123 portrayal catalogues.</param>
    /// <param name="authorityProvider">Resolves the default S-98 display plane for the dataset's content.</param>
    /// <param name="featureCatalogueManager">
    /// Supplies the S-123 feature catalogues: decodes attribute values in
    /// feature info and serves the Lua rules' type queries. Without it a Lua
    /// catalogue can't draw.
    /// </param>
    /// <param name="catalogueEditions">
    /// Chooses the bundled catalogue edition that draws the dataset;
    /// <see langword="null"/> draws with the latest bundled edition.
    /// </param>
    /// <param name="luaEngine">Runs the Lua portrayal catalogue (S-100 Part 9a); <see langword="null"/> draws only an XSLT catalogue.</param>
    public S123DatasetProcessor(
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
    /// Initializes a new <see cref="S123DatasetProcessor"/> by reading the
    /// dataset file <paramref name="relativePath"/> from
    /// <paramref name="source"/>. Used by exchange-set loading.
    /// </summary>
    /// <param name="source">Asset source holding the dataset.</param>
    /// <param name="relativePath">Path of the dataset within <paramref name="source"/>.</param>
    /// <param name="catalogueManager">Supplies the S-123 portrayal catalogues.</param>
    /// <param name="authorityProvider">Resolves the default S-98 display plane for the dataset's content.</param>
    /// <param name="featureCatalogueManager">Supplies the S-123 feature catalogues.</param>
    /// <param name="catalogueEditions">Chooses the bundled catalogue edition that draws the dataset.</param>
    /// <param name="luaEngine">Runs the Lua portrayal catalogue (S-100 Part 9a).</param>
    public S123DatasetProcessor(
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

    private S123DatasetProcessor(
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
            "S-123",
            luaEngine)
    {
        SetContentHash(DatasetContentHash.HashAndRewind(ref datasetStream));
        using (datasetStream)
        {
            _dataset = S123Dataset.Open(datasetStream);
        }

        _typed = new Lazy<S123RadioServicesDataset?>(Project, LazyThreadSafetyMode.ExecutionAndPublication);
        SetDeclaredEdition(_dataset.DeclaredEdition);
        SetAxisOrder(_dataset.AxisOrder);
    }

    /// <inheritdoc />
    protected override IFeatureXmlSource CreateFeatureXmlSource() =>
        new GmlFeatureXmlSource<S123Feature>(_dataset.Features);

    /// <inheritdoc />
    protected override string BuildInfoSuffix() =>
        $"Information types: {_dataset.InformationTypes.Count}";

    /// <inheritdoc />
    protected override IReadOnlyList<PickSection> BuildPickSections(S123Feature feature)
    {
        if (Typed?.RadioInformationFor(feature.Id) is not { } information)
            return [];
        var service = S123RadioServiceInfo.From(information);
        return service.IsEmpty ? [] : [new RadioServiceSection(service)];
    }

    /// <inheritdoc />
    protected override ValidationReport? ValidateDataset()
    {
        if (!_validationCached)
        {
            _validationReport = ValidationRunner.Run(
                _dataset,
                static raw => S123RadioServicesDataset.From(raw, out _),
                S123RadioServicesRules.Default);
            _validationCached = true;
        }

        return _validationReport;
    }

    // The typed model, projected once; null when the dataset is empty.
    private S123RadioServicesDataset? Typed => _typed.Value;

    private S123RadioServicesDataset? Project()
    {
        try
        {
            return S123RadioServicesDataset.From(_dataset, out _);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
