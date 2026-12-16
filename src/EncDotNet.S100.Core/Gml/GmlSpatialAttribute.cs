namespace EncDotNet.S100.Features;

/// <summary>
/// One geometry property of a GML feature (<c>S100:pointProperty</c>,
/// <c>curveProperty</c>, <c>surfaceProperty</c>, …): the spatial attribute of
/// S-100 Part 3 §3-5.3.5, with the spatial object it points at, its scale range
/// and masks, and the information associations of that spatial object.
/// </summary>
/// <remarks>
/// S-100 Part 10b §10b-10.1.7 encodes the spatial attribute as
/// <c>S100_SpatialAttributeType</c>: <c>scaleMinimum</c> and
/// <c>scaleMaximum</c> integer attributes and <c>maskReference</c> children.
/// The spatial object itself (§10b-11.3) may carry
/// <c>informationAssociation</c> elements. The geometry may be inline or given
/// by reference (§10b-11.3.1); <see cref="GmlGeometryStore"/> resolves a
/// reference before this is read, and <see cref="Href"/> keeps it.
/// </remarks>
public sealed class GmlSpatialAttribute
{
    /// <summary>
    /// The local name of the geometry property element, such as
    /// <c>pointProperty</c> or <c>surfaceProperty</c>.
    /// </summary>
    public required string PropertyName { get; init; }

    /// <summary>
    /// The local name of the spatial object element, such as <c>Point</c>,
    /// <c>Curve</c>, <c>CompositeCurve</c> or <c>Surface</c>; <c>null</c> when
    /// the property has no geometry (an unresolved reference).
    /// </summary>
    public string? GeometryType { get; init; }

    /// <summary>
    /// The <c>gml:id</c> of the spatial object, or <c>null</c> when it has
    /// none. Features that share one geometry instance by reference
    /// (S-100 Part 10b §10b-10.1.4) report the same id.
    /// </summary>
    public string? GeometryId { get; init; }

    /// <summary>
    /// The property's <c>xlink:href</c> when the geometry is given by
    /// reference, otherwise <c>null</c>.
    /// </summary>
    public string? Href { get; init; }

    /// <summary>
    /// The <c>scaleMinimum</c> of the spatial attribute (S-100 Part 10b
    /// §10b-10.1.7), or <c>null</c> when it has none.
    /// </summary>
    public int? ScaleMinimum { get; init; }

    /// <summary>
    /// The <c>scaleMaximum</c> of the spatial attribute (S-100 Part 10b
    /// §10b-10.1.7), or <c>null</c> when it has none.
    /// </summary>
    public int? ScaleMaximum { get; init; }

    /// <summary>
    /// The masked or truncated spatial objects of this spatial attribute
    /// (<c>maskReference</c>, S-100 Part 10b §10b-10.1.7), in encoded order.
    /// </summary>
    public IReadOnlyList<GmlMaskReference> Masks { get; init; } = [];

    /// <summary>
    /// The information associations of the spatial object
    /// (<c>informationAssociation</c>, S-100 Part 10b §10b-11.3), in encoded
    /// order, for example to a <c>SpatialQuality</c> information type. The
    /// <see cref="GmlReference.Role"/> is the role code from
    /// <c>xlink:arcrole</c> (<c>"data:aRole"</c>, Table 10b-3) when given,
    /// otherwise the element's local name.
    /// </summary>
    public IReadOnlyList<GmlReference> InformationAssociations { get; init; } = [];
}

/// <summary>
/// A <c>maskReference</c> of a GML spatial attribute: the spatial object that
/// is masked, and how (S-100 Part 10b §10b-10.1.7).
/// </summary>
/// <param name="Href">The <c>xlink:href</c> naming the masked spatial object.</param>
/// <param name="MaskType">
/// The <c>xlink:role</c>: <c>"truncated"</c> or <c>"suppressed"</c> in
/// conforming data, or <c>null</c> when absent.
/// </param>
public sealed record GmlMaskReference(string Href, string? MaskType)
{
    /// <summary>
    /// The <c>gml:id</c> of the masked spatial object when <see cref="Href"/>
    /// is a same-document fragment (<c>#id</c>), otherwise <see cref="Href"/>.
    /// </summary>
    public string TargetId => Href.StartsWith('#') ? Href[1..] : Href;
}
