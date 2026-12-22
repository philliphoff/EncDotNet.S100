namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// Finds the Feature Catalogue association that a role names, for encodings
/// that record only the role (S-100 Part 10b §10b-11.4.1, where an
/// association is a role-named property element).
/// </summary>
/// <remarks>
/// The feature catalogue (S-100 Part 5) is the source of the answer:
/// <c>EncDotNet.S100.Features.FeatureCatalogue</c> implements this interface
/// from its feature and information bindings and its association
/// definitions.
/// </remarks>
public interface IAssociationBindingResolver
{
    /// <summary>
    /// Resolves the association code for a role used on an instance of
    /// <paramref name="ownerTypeCode"/> that points at an instance of
    /// <paramref name="targetTypeCode"/>.
    /// </summary>
    /// <param name="ownerTypeCode">
    /// The feature or information type code of the instance that carries the
    /// role, or <c>null</c> for a role on a spatial object.
    /// </param>
    /// <param name="roleCode">The role code.</param>
    /// <param name="targetTypeCode">
    /// The feature or information type code of the target, or <c>null</c>
    /// when unknown.
    /// </param>
    /// <returns>The association code, or <c>null</c> when the catalogue doesn't bind the role.</returns>
    string? ResolveAssociationCode(string? ownerTypeCode, string roleCode, string? targetTypeCode);

    /// <summary>
    /// Whether the catalogue binds an association with a role to a feature or
    /// information type, or to one of its supertypes (S-100 Part 5
    /// <c>featureBinding</c> and <c>informationBinding</c>).
    /// </summary>
    /// <param name="ownerTypeCode">The type code of the instance that carries the role.</param>
    /// <param name="roleCode">The role code.</param>
    /// <param name="associationCode">The association code.</param>
    /// <param name="targetTypeCode">
    /// The type code of the target, or <c>null</c> when unknown. A binding to
    /// a supertype of the target counts.
    /// </param>
    /// <returns>The answer, or <c>null</c> when the catalogue doesn't define <paramref name="ownerTypeCode"/>.</returns>
    bool? IsAssociationBound(string ownerTypeCode, string roleCode, string associationCode, string? targetTypeCode);
}
