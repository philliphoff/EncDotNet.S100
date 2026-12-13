namespace EncDotNet.S100.Validation;

/// <summary>
/// The collection of IHO S-158:100 Ed 1.0.0 that lists a check: one sheet
/// of the published check list each.
/// </summary>
internal enum S158Part100Collection
{
    /// <summary>
    /// <c>CollectionA</c>: checks on datasets, exchange sets and their
    /// metadata. These are the checks a product's rule pack runs on data.
    /// </summary>
    DataChecks,

    /// <summary>
    /// <c>CollectionB</c>: checks on a product specification and its
    /// catalogues, for example a feature catalogue's types. They don't apply
    /// to data.
    /// </summary>
    ProductSpecificationChecks,
}
