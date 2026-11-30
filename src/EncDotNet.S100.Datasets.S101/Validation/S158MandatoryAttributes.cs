namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>
/// The kind of type a <c>101_1004</c> linked-table row applies to
/// (S-158:101 Ed 1.1.0, sheet <c>101_1004</c>, <c>Type</c> column).
/// </summary>
internal enum S158TypeCategory
{
    /// <summary><c>GEO</c>: a geographic feature type.</summary>
    Geo,

    /// <summary><c>META</c>: a meta feature type.</summary>
    Meta,

    /// <summary><c>INFO</c>: an information type.</summary>
    Info,

    /// <summary><c>CARTO</c>: a cartographic feature type.</summary>
    Carto,
}

/// <summary>
/// One row of S-158:101 linked table <c>101_1004</c>: attributes that must
/// not be unknown on a feature or information type.
/// </summary>
internal sealed class S158MandatoryAttributes
{
    /// <summary>The feature or information type code in the bundled S-101 Feature Catalogue.</summary>
    public required string TypeCode { get; init; }

    /// <summary>The kind of type.</summary>
    public required S158TypeCategory Category { get; init; }

    /// <summary>
    /// The attributes, as alternatives of which at least one must hold; each
    /// alternative lists attribute paths that must all have a value. A path
    /// such as <c>information.text</c> names a sub-attribute of a complex
    /// attribute. <c>A OR B</c> is <c>[[A], [B]]</c>; <c>A AND B</c> is
    /// <c>[[A, B]]</c>.
    /// </summary>
    public required IReadOnlyList<IReadOnlyList<string>> Alternatives { get; init; }
}
