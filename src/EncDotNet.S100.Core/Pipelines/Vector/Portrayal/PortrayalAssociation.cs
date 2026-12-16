namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// One association from a feature, information type or spatial object to a
/// feature or information type in the same dataset, as the Part 13 host
/// functions <c>HostFeatureGetAssociatedFeatureIDs</c> and
/// <c>HostFeatureGetAssociatedInformationIDs</c> select them
/// (S-100 Part 13 §13-8.2.1; Part 3 §3-5.4).
/// </summary>
/// <param name="Kind">Whether <paramref name="Target"/> is a feature or an information type.</param>
/// <param name="AssociationCode">
/// The Feature Catalogue code of the association (S-100 Part 5), or
/// <c>null</c> when it can't be determined. ISO 8211 encodes it; GML encodes
/// only the role, so a GML view resolves it from the catalogue's bindings.
/// </param>
/// <param name="RoleCode">
/// The Feature Catalogue code of the role the target plays, or <c>null</c>
/// when it can't be determined.
/// </param>
/// <param name="Target">The handle of the associated feature or information type.</param>
public readonly record struct PortrayalAssociation(
    PortrayalAssociationKind Kind,
    string? AssociationCode,
    string? RoleCode,
    int Target);
