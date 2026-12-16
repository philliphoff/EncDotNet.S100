using System.Globalization;
using System.Xml.Linq;

namespace EncDotNet.S100.Features;

/// <summary>
/// The encoding-level content of one GML feature or information type
/// element, as read by <see cref="GmlObjectReader"/>: every attribute, every
/// association and every spatial attribute, whether or not a product's typed
/// model uses it.
/// </summary>
public sealed class GmlObject
{
    /// <summary>The <c>gml:id</c> of the element, or an empty string when it has none.</summary>
    public required string Id { get; init; }

    /// <summary>The type code: the element's local name (S-100 Part 10b §10b-11.2).</summary>
    public required string Code { get; init; }

    /// <summary>The thematic attributes, in encoded order.</summary>
    public required S100AttributeSet Attributes { get; init; }

    /// <summary>
    /// The feature and information associations, one per role-named property
    /// element, in encoded order (S-100 Part 10b §10b-11.4.1).
    /// </summary>
    public required IReadOnlyList<GmlReference> References { get; init; }

    /// <summary>
    /// The geometry properties of a feature, in encoded order; empty for an
    /// information type or a feature without geometry.
    /// </summary>
    public required IReadOnlyList<GmlSpatialAttribute> SpatialAttributes { get; init; }
}

/// <summary>
/// The one GML parsing routine every GML product reader uses for the
/// thematic content of its features and information types (S-100 Part 10b
/// §10b-11.2 and §10b-11.4).
/// </summary>
/// <remarks>
/// <para>
/// Each child element of a feature or information type is classified once:
/// </para>
/// <list type="bullet">
/// <item><description>GML and S-100 GML infrastructure (<c>gml:*</c>,
/// <c>S100:*</c>, <c>boundedBy</c>) is skipped. The <c>geometry</c> container
/// is read as <see cref="GmlObject.SpatialAttributes"/>; the coordinates are
/// left to the product's geometry parsing.</description></item>
/// <item><description>An element with an <c>xlink:href</c> is an association
/// (<see cref="GmlReference"/>, §10b-11.4.1), keyed by its role name. The
/// non-namespaced <c>href</c> and <c>informationRef</c> attributes some
/// samples use instead are read too. When the role element also has content
/// (the inline intermediate type of an association class, §10b-8.4.1, such as
/// S-128's <c>theReference/ProductMapping</c>), that content is also read as a
/// complex attribute named after the role.</description></item>
/// <item><description>Any other element is an attribute: a simple attribute
/// when it has no child elements, otherwise a complex attribute read
/// recursively. A wrapper holding exactly one S-100 GML leaf element (an
/// <c>S100_TruncatedDate</c> such as <c>dateStart/S100:date</c>) is a simple
/// attribute with that leaf's text.</description></item>
/// </list>
/// <para>
/// Nothing is dropped for being repeated, nested or unknown to a typed model.
/// A complex attribute with no content is dropped, and so is an empty
/// association href.
/// </para>
/// </remarks>
public static class GmlObjectReader
{
    private static readonly XName GmlId = GmlNamespaces.Gml + "id";
    private static readonly XName XLinkHref = GmlNamespaces.XLink + "href";
    private static readonly XName XLinkArcRole = GmlNamespaces.XLink + "arcrole";
    private static readonly XName XLinkTitle = GmlNamespaces.XLink + "title";
    private static readonly XName XLinkRole = GmlNamespaces.XLink + "role";

    /// <summary>
    /// Reads the identifier, attributes, associations and spatial attributes
    /// of a GML feature or information type element.
    /// </summary>
    /// <param name="element">The feature or information type element.</param>
    public static GmlObject Read(XElement element)
    {
        ArgumentNullException.ThrowIfNull(element);

        List<S100Attribute>? attributes = null;
        List<GmlReference>? references = null;
        List<GmlSpatialAttribute>? spatial = null;

        foreach (var child in element.Elements())
        {
            var name = child.Name;
            if (name.LocalName == "geometry")
            {
                ReadSpatialAttributes(child, ref spatial);
                continue;
            }

            if (name.LocalName == "boundedBy" || IsInfrastructure(name.Namespace))
                continue;

            if (ReadReference(child) is { } reference)
                (references ??= []).Add(reference);

            if (IsReferenceElement(child))
                continue;

            if (ReadAttribute(child) is { } attribute)
                (attributes ??= []).Add(attribute);
        }

        return new GmlObject
        {
            Id = element.Attribute(GmlId)?.Value ?? element.Attribute("id")?.Value ?? "",
            Code = element.Name.LocalName,
            Attributes = attributes is null ? S100AttributeSet.Empty : new S100AttributeSet(attributes),
            References = (IReadOnlyList<GmlReference>?)references ?? [],
            SpatialAttributes = (IReadOnlyList<GmlSpatialAttribute>?)spatial ?? [],
        };
    }

    /// <summary>
    /// Reads one attribute element: simple when it has no child elements,
    /// complex otherwise. Returns <c>null</c> for a complex attribute with no
    /// content.
    /// </summary>
    /// <param name="element">The attribute element.</param>
    public static S100Attribute? ReadAttribute(XElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        var code = element.Name.LocalName;

        if (!element.HasElements)
        {
            // An enumeration encoded with code and label (Part 10b §10b-8.2.4):
            // the code is the value, the text its label.
            var listedValueCode = element.Attribute("code")?.Value;
            return string.IsNullOrEmpty(listedValueCode)
                ? S100Attribute.CreateSimple(code, element.Value)
                : S100Attribute.CreateSimple(code, listedValueCode, element.Value);
        }

        if (WrappedLeafValue(element) is { } wrapped)
            return S100Attribute.CreateSimple(code, wrapped);

        List<S100Attribute>? subAttributes = null;
        foreach (var sub in element.Elements())
        {
            if (IsInfrastructure(sub.Name.Namespace) || IsReferenceElement(sub))
                continue;
            if (ReadAttribute(sub) is { } attribute)
                (subAttributes ??= []).Add(attribute);
        }

        return subAttributes is null
            ? null
            : S100Attribute.CreateComplex(code, new S100AttributeSet(subAttributes));
    }

    private static bool IsInfrastructure(XNamespace ns) =>
        ns == GmlNamespaces.Gml || GmlNamespaces.IsS100Gml(ns);

    private static string? Href(XElement element) =>
        element.Attribute(XLinkHref)?.Value
        ?? element.Attribute("href")?.Value
        ?? element.Attribute("informationRef")?.Value;

    // An element that only points somewhere: an href and no child elements.
    private static bool IsReferenceElement(XElement element) =>
        !element.HasElements && Href(element) is not null;

    private static GmlReference? ReadReference(XElement element)
    {
        if (Href(element) is not { Length: > 0 } href)
            return null;

        return new GmlReference
        {
            Role = element.Name.LocalName,
            Href = href,
            ArcRole = element.Attribute(XLinkArcRole)?.Value ?? element.Attribute("arcrole")?.Value,
            Title = element.Attribute(XLinkTitle)?.Value,
        };
    }

    // An S100_TruncatedDate (and similar) wrapper: exactly one child element,
    // in an S-100 GML namespace, with no element content of its own.
    private static string? WrappedLeafValue(XElement element)
    {
        using var children = element.Elements().GetEnumerator();
        if (!children.MoveNext())
            return null;
        var only = children.Current;
        return !children.MoveNext() && GmlNamespaces.IsS100Gml(only.Name.Namespace) && !only.HasElements
            ? only.Value.Trim()
            : null;
    }

    private static void ReadSpatialAttributes(XElement container, ref List<GmlSpatialAttribute>? spatial)
    {
        foreach (var property in container.Elements())
        {
            if (!IsInfrastructure(property.Name.Namespace))
                continue;

            // A property wraps its spatial object; a few samples put the
            // spatial object (S100:Point) straight into the container.
            var geometry = property.Name.LocalName.EndsWith("Property", StringComparison.Ordinal)
                ? property.Elements().FirstOrDefault(e => e.Name.LocalName != "maskReference")
                : property;
            List<GmlMaskReference>? masks = null;
            foreach (var mask in property.Elements())
            {
                if (mask.Name.LocalName == "maskReference" && mask.Attribute(XLinkHref)?.Value is { Length: > 0 } maskHref)
                    (masks ??= []).Add(new GmlMaskReference(maskHref, mask.Attribute(XLinkRole)?.Value));
            }

            List<GmlReference>? associations = null;
            if (geometry is not null)
            {
                foreach (var association in geometry.Descendants())
                {
                    if (association.Name.LocalName != "informationAssociation"
                        || association.Attribute(XLinkHref)?.Value is not { Length: > 0 } href)
                    {
                        continue;
                    }

                    var arcRole = association.Attribute(XLinkArcRole)?.Value;
                    (associations ??= []).Add(new GmlReference
                    {
                        Role = RoleFromArcRole(arcRole) ?? association.Name.LocalName,
                        Href = href,
                        ArcRole = arcRole,
                        Title = association.Attribute(XLinkTitle)?.Value,
                    });
                }
            }

            (spatial ??= []).Add(new GmlSpatialAttribute
            {
                PropertyName = property.Name.LocalName,
                GeometryType = geometry?.Name.LocalName,
                GeometryId = geometry?.Attribute(GmlId)?.Value,
                Href = property.Attribute(XLinkHref)?.Value,
                ScaleMinimum = ParseInt(property.Attribute("scaleMinimum")?.Value),
                ScaleMaximum = ParseInt(property.Attribute("scaleMaximum")?.Value),
                Masks = (IReadOnlyList<GmlMaskReference>?)masks ?? [],
                InformationAssociations = (IReadOnlyList<GmlReference>?)associations ?? [],
            });
        }
    }

    // "data:theQualityInformation" → "theQualityInformation" (Part 10b Table 10b-3).
    private static string? RoleFromArcRole(string? arcRole)
    {
        if (string.IsNullOrEmpty(arcRole))
            return null;
        var colon = arcRole.LastIndexOf(':');
        var role = colon >= 0 ? arcRole[(colon + 1)..] : arcRole;
        return role.Length > 0 && !role.Contains('/') ? role : null;
    }

    private static int? ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : null;
}
