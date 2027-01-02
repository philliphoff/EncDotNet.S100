using System.Diagnostics.CodeAnalysis;
using System.Xml.Linq;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Features;

/// <summary>
/// The geometry instances of one GML dataset, keyed by <c>gml:id</c>, and the
/// pass that resolves geometry properties given by reference against them
/// (S-100 Part 10b §10b-10.1.4, "Inline and by-reference encoding").
/// </summary>
/// <remarks>
/// <para>
/// S-100 lets several features share one geometry instance (Part 3
/// §3-6.5.4.5). In GML a feature then carries a geometry property with only
/// an <c>xlink:href="#id"</c> naming a point, curve or surface defined inline
/// elsewhere in the dataset, for example
/// <c>&lt;S100:surfaceProperty xlink:href="#TESARE.geom.0"/&gt;</c>. A
/// composite curve may reference its member curves the same way
/// (<c>&lt;gml:curveMember xlink:href="#c1"/&gt;</c>).
/// </para>
/// <para>
/// GML readers call <see cref="ResolveReferences(XElement)"/> once, right
/// after loading the document and before they parse geometry: each
/// by-reference property gets a copy of the referenced geometry as its
/// child, so the per-product geometry parsing reads it as if it were inline.
/// A property that has both inline geometry and a reference keeps its inline
/// geometry, which is normative (Part 10b §10b-11.3.1). A reference that
/// cannot be resolved is returned, not thrown, so the reader can report it
/// as a validation finding (<see cref="Validation.GmlGeometryReferenceRules"/>).
/// </para>
/// <para>
/// Only same-document references (<c>#id</c>) are resolved. The store holds
/// the geometry elements of the document as read; it is the seed of a shared,
/// encoding-independent geometry store keyed by geometry instance.
/// </para>
/// </remarks>
public sealed class GmlGeometryStore
{
    /// <summary>
    /// The most geometry copies one resolution pass makes. It bounds the work
    /// for datasets whose references nest deeply or fan out.
    /// </summary>
    public const int MaxResolutions = 100_000;

    // GML 3.2 / S-100 GML geometry types that carry a gml:id and may be
    // referenced (S-100 Part 10b §10b-10.1, S-100 GML profile).
    private static readonly HashSet<string> GeometryElementNames = new(StringComparer.Ordinal)
    {
        "Point", "MultiPoint",
        "Curve", "LineString", "CompositeCurve", "OrientableCurve", "MultiCurve",
        "Surface", "Polygon", "CompositeSurface", "OrientableSurface", "MultiSurface",
        "LinearRing", "Ring",
    };

    private readonly Dictionary<string, XElement> _geometries;

    private GmlGeometryStore(Dictionary<string, XElement> geometries) => _geometries = geometries;

    /// <summary>The number of geometry instances in the store.</summary>
    public int Count => _geometries.Count;

    /// <summary>The <c>gml:id</c>s of the geometry instances in the store.</summary>
    public IReadOnlyCollection<string> Ids => _geometries.Keys;

    /// <summary>
    /// Indexes every GML or S-100 GML geometry element under
    /// <paramref name="root"/> that carries a <c>gml:id</c>. When an id is
    /// used twice, the first element in document order is kept.
    /// </summary>
    /// <param name="root">The dataset root element.</param>
    public static GmlGeometryStore Build(XElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var geometries = new Dictionary<string, XElement>(StringComparer.Ordinal);
        foreach (var element in root.Descendants())
        {
            if (!IsGeometryElement(element))
                continue;
            var id = element.Attribute(GmlNamespaces.Gml + "id")?.Value;
            if (!string.IsNullOrEmpty(id))
                geometries.TryAdd(id, element);
        }

        return new GmlGeometryStore(geometries);
    }

    /// <summary>
    /// Builds the store for <paramref name="root"/> and resolves its geometry
    /// references in place; see <see cref="ResolveReferences(XElement)"/>.
    /// </summary>
    /// <param name="root">The dataset root element.</param>
    /// <returns>The references that could not be resolved.</returns>
    public static IReadOnlyList<GmlUnresolvedGeometryReference> ResolveGeometryReferences(XElement root) =>
        Build(root).ResolveReferences(root);

    /// <summary>
    /// Gets the geometry element with the given <c>gml:id</c>.
    /// </summary>
    /// <param name="id">The <c>gml:id</c>, without a leading <c>#</c>.</param>
    /// <param name="geometry">The geometry element, when found.</param>
    public bool TryGetGeometry(string id, [NotNullWhen(true)] out XElement? geometry)
    {
        ArgumentNullException.ThrowIfNull(id);
        return _geometries.TryGetValue(id, out geometry);
    }

    /// <summary>
    /// Resolves, in place, every geometry property under
    /// <paramref name="root"/> that has an <c>xlink:href</c> and no inline
    /// geometry, by adding a copy of the referenced geometry as its child.
    /// References inside resolved copies are resolved too.
    /// </summary>
    /// <param name="root">The dataset root element the store was built from.</param>
    /// <returns>
    /// The references that could not be resolved: a reference to another
    /// document, to an id that names no geometry, or to a geometry that
    /// contains the reference itself. Empty when every reference resolved.
    /// </returns>
    public IReadOnlyList<GmlUnresolvedGeometryReference> ResolveReferences(XElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var unresolved = new List<GmlUnresolvedGeometryReference>();
        var pending = new Queue<XElement>(root.Descendants().Where(IsByReferenceProperty).ToList());
        int resolutions = 0;

        while (pending.TryDequeue(out var property))
        {
            var href = property.Attribute(GmlNamespaces.XLink + "href")?.Value.Trim() ?? "";
            ValidationMessage? reason = null;
            XElement? target = null;
            var id = href.StartsWith('#') ? href[1..] : null;

            if (id is null)
                reason = $"only same-document references (#id) are resolved";
            else if (!TryGetGeometry(id, out target))
                reason = $"no geometry with gml:id '{id}' in the dataset";
            else if (property.AncestorsAndSelf().Any(a => a.Attribute(GmlNamespaces.Gml + "id")?.Value == id))
                reason = $"geometry '{id}' contains the reference to itself";
            else if (resolutions >= MaxResolutions)
                reason = $"more than {MaxResolutions} geometry references in the dataset";

            if (reason is not null || target is null)
            {
                var feature = OwningFeature(property);
                unresolved.Add(new GmlUnresolvedGeometryReference(
                    href,
                    property.Name.LocalName,
                    feature?.Attribute(GmlNamespaces.Gml + "id")?.Value,
                    feature?.Name.LocalName,
                    reason ?? $"unresolved"));
                continue;
            }

            var copy = new XElement(target);
            property.Add(copy);
            resolutions++;
            foreach (var nested in copy.DescendantsAndSelf().Where(IsByReferenceProperty))
                pending.Enqueue(nested);
        }

        return unresolved;
    }

    private static bool IsGmlOrS100Gml(XNamespace ns) => ns == GmlNamespaces.Gml || GmlNamespaces.IsS100Gml(ns);

    internal static bool IsGeometryElement(XElement element) =>
        IsGmlOrS100Gml(element.Name.Namespace) && GeometryElementNames.Contains(element.Name.LocalName);

    // A geometry property (S100:pointProperty/curveProperty/surfaceProperty,
    // gml:*Member, gml:baseCurve/baseSurface).
    internal static bool IsGeometryProperty(XElement element)
    {
        if (!IsGmlOrS100Gml(element.Name.Namespace))
            return false;
        var name = element.Name.LocalName;
        return name.EndsWith("Property", StringComparison.Ordinal)
            || name.EndsWith("Member", StringComparison.Ordinal)
            || name is "baseCurve" or "baseSurface";
    }

    // A geometry property that carries an xlink:href and no inline geometry.
    // Inline content wins (Part 10b §10b-11.3.1).
    private static bool IsByReferenceProperty(XElement element) =>
        IsGeometryProperty(element)
        && !string.IsNullOrWhiteSpace(element.Attribute(GmlNamespaces.XLink + "href")?.Value)
        && !element.HasElements;

    // The nearest ancestor with a gml:id in an application-schema namespace.
    private static XElement? OwningFeature(XElement property) =>
        property.Ancestors().FirstOrDefault(a =>
            !IsGmlOrS100Gml(a.Name.Namespace) && a.Attribute(GmlNamespaces.Gml + "id") is not null);
}
