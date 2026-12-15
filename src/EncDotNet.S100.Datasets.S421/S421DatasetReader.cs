using System.Xml.Linq;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using S100Diag = EncDotNet.S100.Datasets.S421.Diagnostics;

namespace EncDotNet.S100.Datasets.S421;

/// <summary>
/// Reads an S-421 Route Plan GML encoded dataset (S-100 Part 10b) into an
/// <see cref="S421Dataset"/>. Features are gathered from <c>&lt;member&gt;</c>
/// elements and information types from <c>&lt;imember&gt;</c> elements.
/// </summary>
internal static class S421DatasetReader
{
    private static readonly XNamespace XLinkNs = "http://www.w3.org/1999/xlink";

    // S-421 sample data uses the lowercase 1.0 namespace, but be liberal:
    // any namespace whose URI ends with "/s100gml/<version>" is accepted.
    private static readonly XNamespace S100Ns_1_0_lower = "http://www.iho.int/s100gml/1.0";
    private static readonly XNamespace S100Ns_1_0_profile = "http://www.iho.int/S100/profile/s100gml/1.0";
    private static readonly XNamespace S100Ns_5_0 = "http://www.iho.int/s100gml/5.0";

    public static S421Dataset Read(Stream stream)
    {
        using var __activity = S100Diag.Telemetry.ActivitySource.StartActivity("s100.dataset.open");
        __activity?.SetTag("s100.product", "S-421");
        // Some sample datasets contain leading whitespace before the XML declaration.
        using var reader = new StreamReader(stream);
        var xml = reader.ReadToEnd().TrimStart();
        var doc = XDocument.Parse(xml);
        var root = doc.Root
            ?? throw new InvalidOperationException("S-421 GML document has no root element.");

        // Resolve geometry given by reference before parsing it
        // (S-100 Part 10b §10b-10.1.4).
        var unresolvedGeometryReferences = GmlGeometryStore.ResolveGeometryReferences(root);

        // Decide the axis order once for the whole dataset (issue #650).
        var (axisOrder, axisAssessment) = GmlCoordinateParser.AssessAxisOrder(root);

        var datasetNs = root.Name.Namespace;
        var s100Ns = DetectS100Namespace(root);

        string? datasetId = root.Attribute(GmlNamespaces.Gml + "id")?.Value;
        string? productId = null;

        // Optional S-100 dataset identification block (some samples omit it).
        var dsInfo = root.Element(s100Ns + "DatasetIdentificationInformation");
        if (dsInfo is not null)
        {
            productId = dsInfo.Element(s100Ns + "productIdentifier")?.Value;
        }

        var features = new List<S421Feature>();
        foreach (var member in EnumerateMembers(root, datasetNs, "member"))
        {
            var element = member.Elements().FirstOrDefault();
            if (element is null) continue;
            features.Add(ParseFeature(element, s100Ns, axisOrder));
        }

        var informationTypes = new List<S421InformationType>();
        foreach (var imember in EnumerateMembers(root, datasetNs, "imember"))
        {
            var element = imember.Elements().FirstOrDefault();
            if (element is null) continue;
            informationTypes.Add(ParseInformationType(element, s100Ns));
        }

        return new S421Dataset
        {
            ProductIdentifier = productId ?? "S-421",
            DeclaredEdition = GmlDatasetIdentification.ReadDeclaredEdition(root),
            DatasetIdentifier = datasetId,
            Features = features,
            InformationTypes = informationTypes,
            AxisOrder = axisAssessment,
            UnresolvedGeometryReferences = unresolvedGeometryReferences,
        };
    }

    private static IEnumerable<XElement> EnumerateMembers(XElement root, XNamespace datasetNs, string localName)
    {
        // The GML Dataset envelope may emit member/imember either unqualified
        // or in the dataset namespace; tolerate both.
        foreach (var m in root.Elements(datasetNs + localName))
            yield return m;
        foreach (var m in root.Elements(localName))
            yield return m;
    }

    private static S421Feature ParseFeature(XElement element, XNamespace s100Ns, GmlAxisOrder axisOrder)
    {
        var id = element.Attribute(GmlNamespaces.Gml + "id")?.Value ?? "";
        var (geomType, points, curves, exteriorRing, interiorRings) = ParseGeometry(element, s100Ns, axisOrder);
        var (simple, complex, references) = ParseAttributes(element, s100Ns);

        return new S421Feature
        {
            Id = id,
            FeatureType = element.Name.LocalName,
            GeometryType = geomType,
            Points = points,
            Curves = curves,
            ExteriorRing = exteriorRing,
            InteriorRings = interiorRings,
            Attributes = simple,
            ComplexAttributes = complex,
            References = references,
        };
    }

    private static S421InformationType ParseInformationType(XElement element, XNamespace s100Ns)
    {
        var id = element.Attribute(GmlNamespaces.Gml + "id")?.Value ?? "";
        var (simple, complex, references) = ParseAttributes(element, s100Ns);

        return new S421InformationType
        {
            Id = id,
            TypeCode = element.Name.LocalName,
            Attributes = simple,
            ComplexAttributes = complex,
            References = references,
        };
    }

    private static (S100GeometryType, IReadOnlyList<GeoPosition>, IReadOnlyList<IReadOnlyList<GeoPosition>>, IReadOnlyList<GeoPosition>, IReadOnlyList<IReadOnlyList<GeoPosition>>) ParseGeometry(XElement featureElement, XNamespace s100Ns, GmlAxisOrder axisOrder)
    {
        IReadOnlyList<GeoPosition> points = [];
        IReadOnlyList<IReadOnlyList<GeoPosition>> curves = [];
        IReadOnlyList<GeoPosition> exterior = [];
        IReadOnlyList<IReadOnlyList<GeoPosition>> interiors = [];
        var geomType = S100GeometryType.None;

        var geometry = featureElement.Element(featureElement.Name.Namespace + "geometry")
            ?? featureElement.Element("geometry");
        if (geometry is null)
            return (geomType, points, curves, exterior, interiors);

        var pointProp = geometry.Element(s100Ns + "pointProperty")
            ?? geometry.Element(s100Ns + "Point");
        if (pointProp is not null)
        {
            var coord = GmlCoordinateParser.ParsePointElement(pointProp, s100Ns, axisOrder);
            if (coord is not null)
            {
                geomType = S100GeometryType.Point;
                points = [coord.Value];
            }
        }

        var curveProp = geometry.Element(s100Ns + "curveProperty");
        if (curveProp is not null)
        {
            var coords = GmlCoordinateParser.ParseCurveCoordinates(curveProp, axisOrder);
            if (coords.Count > 0)
            {
                geomType = S100GeometryType.Curve;
                curves = [coords];
            }
        }

        var surfaceProp = geometry.Element(s100Ns + "surfaceProperty");
        if (surfaceProp is not null)
        {
            var (ext, ints) = GmlCoordinateParser.ParseSurfaceCoordinates(surfaceProp, axisOrder);
            if (ext.Count > 0)
            {
                geomType = S100GeometryType.Surface;
                exterior = ext;
                interiors = ints;
            }
        }

        return (geomType, points, curves, exterior, interiors);
    }
    private static (IReadOnlyDictionary<string, string>, IReadOnlyList<S421ComplexAttribute>, IReadOnlyList<GmlReference>) ParseAttributes(XElement element, XNamespace s100Ns)
    {
        var simple = new Dictionary<string, string>();
        var complex = new List<S421ComplexAttribute>();
        var refs = new List<GmlReference>();

        foreach (var child in element.Elements())
        {
            var localName = child.Name.LocalName;

            // Skip geometry and infrastructure elements.
            if (localName is "geometry" or "boundedBy" ||
                child.Name.Namespace == GmlNamespaces.Gml ||
                child.Name.Namespace == s100Ns)
                continue;

            // xlink:href reference (often an empty element with attributes only).
            var href = child.Attribute(XLinkNs + "href")?.Value;
            if (href is not null)
            {
                refs.Add(new GmlReference
                {
                    Role = localName,
                    Href = href,
                    ArcRole = child.Attribute(XLinkNs + "arcrole")?.Value,
                });
                continue;
            }

            if (child.HasElements)
            {
                var sub = new Dictionary<string, string>();
                foreach (var s in child.Elements())
                {
                    if (!s.HasElements && s.Attribute(XLinkNs + "href") is null)
                    {
                        sub[s.Name.LocalName] = s.Value;
                    }
                }
                if (sub.Count > 0)
                {
                    complex.Add(new S421ComplexAttribute
                    {
                        Code = localName,
                        SubAttributes = sub,
                    });
                }
            }
            else if (!string.IsNullOrEmpty(child.Value))
            {
                simple[localName] = child.Value;
            }
        }

        return (simple, complex, refs);
    }

    /// <summary>
    /// Detects which S-100 GML profile namespace is in use by inspecting the
    /// namespace declarations on the root element. Falls back to the lowercase
    /// 1.0 namespace used by the IEC S-421 sample datasets.
    /// </summary>
    private static XNamespace DetectS100Namespace(XElement root)
    {
        foreach (var attr in root.Attributes())
        {
            if (!attr.IsNamespaceDeclaration) continue;
            if (attr.Value == S100Ns_5_0.NamespaceName) return S100Ns_5_0;
            if (attr.Value == S100Ns_1_0_profile.NamespaceName) return S100Ns_1_0_profile;
            if (attr.Value == S100Ns_1_0_lower.NamespaceName) return S100Ns_1_0_lower;
        }
        return S100Ns_1_0_lower;
    }
}
