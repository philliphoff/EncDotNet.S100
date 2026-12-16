namespace EncDotNet.S100.Features;

/// <summary>
/// An xlink-style cross-reference from one GML-encoded S-100 object to
/// another, as parsed from <c>xlink:href</c> / <c>xlink:arcrole</c> attributes
/// on association elements. Shared across all GML-encoded product datasets.
/// </summary>
/// <remarks>
/// The host element's local name is preserved as <see cref="Role"/> — this
/// is the GML association role name (e.g. <c>routeInfo</c>, <c>theWarningPart</c>).
/// Feature and information associations are encoded as role-named property
/// elements carrying XLink attributes (S-100 Part 10b §10b-11.4, §10b-11.4.1,
/// Table 10b-3). The role is what keeps two references to the same target
/// apart. <see cref="GmlObjectReader"/> fills these for every GML product.
/// </remarks>
public sealed class GmlReference
{
    /// <summary>
    /// The local name of the containing element — the association role
    /// (e.g. <c>"routeInfo"</c>, <c>"routeWaypoint"</c>, <c>"theWarningPart"</c>).
    /// </summary>
    public required string Role { get; init; }

    /// <summary>
    /// The raw <c>xlink:href</c> value (typically a fragment identifier of the
    /// form <c>"#some-gml-id"</c>, but may be any URI).
    /// </summary>
    public required string Href { get; init; }

    /// <summary>The <c>xlink:arcrole</c> value when present, otherwise <c>null</c>.</summary>
    public string? ArcRole { get; init; }

    /// <summary>
    /// The <c>xlink:title</c> value when present, otherwise <c>null</c>: the
    /// Feature Catalogue code of the association (S-100 Part 10b Table 10b-3).
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// The <c>gml:id</c> the reference names when <see cref="Href"/> is a
    /// same-document fragment (<c>#id</c>) or a bare id, otherwise the
    /// <see cref="Href"/> unchanged.
    /// </summary>
    public string TargetId => Href.StartsWith('#') ? Href[1..] : Href;
}
