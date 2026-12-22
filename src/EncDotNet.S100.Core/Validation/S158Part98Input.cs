namespace EncDotNet.S100.Validation;

/// <summary>
/// What an S-158:98 Ed 1.0.0 check reads, from the check list's
/// <c>Inputs</c> column.
/// </summary>
internal enum S158Part98Input
{
    /// <summary>
    /// <c>Dataset</c>. Most of these read one dataset, but <c>98_1001</c> and
    /// <c>98_7007</c> have this input and still compare datasets.
    /// </summary>
    Dataset,

    /// <summary>More than one dataset of the same product.</summary>
    DatasetsOfOneProduct,

    /// <summary><c>Dataset vs Dataset</c>: datasets of different products.</summary>
    DatasetsOfDifferentProducts,

    /// <summary>
    /// The coverages that <c>CATALOG.XML</c> or an S-128 catalogue of nautical
    /// products gives for the datasets of one product.
    /// </summary>
    DiscoveryMetadata,

    /// <summary><c>Exchange Set</c>: the catalogue and the files it lists.</summary>
    ExchangeSet,

    /// <summary><c>Exchange Catalogue</c>: <c>CATALOG.XML</c>, including its certificates.</summary>
    ExchangeCatalogue,
}
