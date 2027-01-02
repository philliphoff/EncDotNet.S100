using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Features;

/// <summary>
/// A geometry property given by reference (S-100 Part 10b §10b-10.1.4) whose
/// <c>xlink:href</c> names no geometry instance in the dataset, so the
/// property has no geometry.
/// </summary>
/// <param name="Href">The <c>xlink:href</c> value as written, e.g. <c>"#s.12"</c>.</param>
/// <param name="PropertyName">
/// The local name of the referencing property element, e.g.
/// <c>"surfaceProperty"</c> or <c>"curveMember"</c>.
/// </param>
/// <param name="FeatureId">
/// The <c>gml:id</c> of the feature the property belongs to, or <c>null</c>
/// when it has none.
/// </param>
/// <param name="FeatureType">
/// The feature type code (element local name) of that feature, or
/// <c>null</c> when the property is not inside a feature.
/// </param>
/// <param name="Reason">Why the reference could not be resolved, as a clause a message can end with.</param>
public sealed record GmlUnresolvedGeometryReference(
    string Href,
    string PropertyName,
    string? FeatureId,
    string? FeatureType,
    ValidationMessage Reason);
