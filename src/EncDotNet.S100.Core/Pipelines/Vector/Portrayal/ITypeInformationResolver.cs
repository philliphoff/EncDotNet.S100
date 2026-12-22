namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// Answers the Part 13 type information functions from a Feature Catalogue
/// (S-100 Part 13 §13-8.2.2; Part 5): the codes of each kind of item, and the
/// definition of a feature type, information type, simple attribute or
/// complex attribute.
/// </summary>
/// <remarks>
/// <para>
/// <c>EncDotNet.S100.Features.FeatureCatalogue</c> implements this interface,
/// so a portrayal host in Core can read the catalogue without referencing the
/// Features project.
/// </para>
/// <para>
/// Codes compare case-insensitively, as the Lua host functions match them.
/// Implementations are safe for concurrent callers.
/// </para>
/// </remarks>
public interface ITypeInformationResolver
{
    /// <summary>The codes of every item of <paramref name="kind"/>, in catalogue order.</summary>
    /// <param name="kind">The kind of item.</param>
    IReadOnlyList<string> GetCodes(CatalogueItemKind kind);

    /// <summary>The feature type <paramref name="code"/>, or <c>null</c> when the catalogue doesn't define it.</summary>
    /// <param name="code">The feature type code.</param>
    ObjectTypeInformation? GetFeatureType(string code);

    /// <summary>The information type <paramref name="code"/>, or <c>null</c> when the catalogue doesn't define it.</summary>
    /// <param name="code">The information type code.</param>
    ObjectTypeInformation? GetInformationType(string code);

    /// <summary>The simple attribute <paramref name="code"/>, or <c>null</c> when the catalogue doesn't define it.</summary>
    /// <param name="code">The attribute code.</param>
    SimpleAttributeInformation? GetSimpleAttribute(string code);

    /// <summary>The complex attribute <paramref name="code"/>, or <c>null</c> when the catalogue doesn't define it.</summary>
    /// <param name="code">The attribute code.</param>
    ComplexAttributeInformation? GetComplexAttribute(string code);
}
