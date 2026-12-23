using System.Xml.Linq;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using S100Diag = EncDotNet.S100.Datasets.S127.Diagnostics;

namespace EncDotNet.S100.Datasets.S127;

/// <summary>
/// Reads an S-127 GML encoded dataset (S-100 Part 10b) into an <see cref="S127Dataset"/>.
/// </summary>
/// <remarks>
/// S-127 Edition 2.0.0 declares its application schema in the namespace
/// <c>http://www.iho.int/S127/2.0</c> and uses the S-100 GML 5.0 base
/// (<c>http://www.iho.int/s100gml/5.0</c>). This reader also accepts the
/// older S-100 GML 1.0 namespace (<c>http://www.iho.int/S100/profile/s100gml/1.0</c>)
/// for parity with S-124-style encoders that may be retrofitted to S-127
/// pre-publication. Coordinate ordering is <c>lat lon</c> for EPSG:4326
/// per S-100 Part 10b §6.2.
/// </remarks>
internal static class S127DatasetReader
{

    // S-100 Part 10b GML namespaces — accept both 5.0 (current) and 1.0 (legacy).
    private static readonly XNamespace S100Ns5 = "http://www.iho.int/s100gml/5.0";
    private static readonly XNamespace S100Ns1 = "http://www.iho.int/S100/profile/s100gml/1.0";

    /// <summary>
    /// The information types of the S-127 Edition 2.0.0 Feature Catalogue,
    /// abstract ones included (S-127 Edition 2.0.0 Annex A, FC
    /// <c>S100_FC_InformationType</c> entries). Every other application-schema
    /// object in a dataset is a feature.
    /// </summary>
    internal static readonly IReadOnlySet<string> InformationTypeCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        "InformationType", "AbstractRxN", "Applicability", "Authority", "ContactDetails",
        "NauticalInformation", "NonStandardWorkingDay", "Recommendations", "Regulations",
        "Restrictions", "ServiceHours", "ShipReport", "SpatialQuality",
    };

    public static S127Dataset Read(Stream stream)
    {
        using var __activity = S100Diag.Telemetry.ActivitySource.StartActivity("s100.dataset.open");
        __activity?.SetTag("s100.product", "S-127");
        var doc = XDocument.Load(stream);
        var root = doc.Root
            ?? throw new InvalidOperationException("S-127 GML document has no root element.");


        // Decide the axis order once for the whole dataset (issue #650).
        var (axisOrder, axisAssessment) = GmlCoordinateParser.AssessAxisOrder(root);

        // Note how the dataset is encoded, then resolve geometry given by
        // reference before parsing it (S-100 Part 10b §10b-10.1.4), which
        // copies geometry within the document.
        var encoding = GmlEncodingInspection.Inspect(root, axisOrder);
        var unresolvedGeometryReferences = GmlGeometryStore.ResolveGeometryReferences(root);

        string? datasetId = root.Attribute(GmlNamespaces.Gml + "id")?.Value;
        string? productId = ReadProductIdentifier(root);

        // Features and information types are told apart by type code against
        // the FC's closed information-type set, whichever wrapper carries
        // them: per-item <member> / <imember> or the <members> / <imembers>
        // containers (S-100 Part 10b §10b-9.3).
        var features = new List<S127Feature>();
        var informationTypes = new List<S127InformationType>();
        foreach (var element in EnumerateObjects(root))
        {
            if (InformationTypeCodes.Contains(element.Name.LocalName))
                informationTypes.Add(ParseInformationType(element));
            else
                features.Add(ParseFeature(element, axisOrder));
        }

        return new S127Dataset
        {
            ProductIdentifier = productId ?? "S-127",
            DeclaredEdition = GmlDatasetIdentification.ReadDeclaredEdition(root),
            DatasetIdentifier = datasetId,
            Features = features,
            InformationTypes = informationTypes,
            AxisOrder = axisAssessment,
            UnresolvedGeometryReferences = unresolvedGeometryReferences,
            Encoding = encoding,
        };
    }

    private static string? ReadProductIdentifier(XElement root)
    {
        // Look for <S100:DatasetIdentificationInformation>/<S100:productIdentifier>
        // under either S-100 GML 5.0 or 1.0 namespace.
        foreach (var ns in new[] { S100Ns5, S100Ns1 })
        {
            var dsInfo = root.Element(ns + "DatasetIdentificationInformation");
            var productId = dsInfo?.Element(ns + "productIdentifier")?.Value;
            if (!string.IsNullOrEmpty(productId)) return productId;
        }
        return null;
    }

    private static S127Feature ParseFeature(XElement element, GmlAxisOrder axisOrder)
    {
        var id = element.Attribute(GmlNamespaces.Gml + "id")?.Value ?? "";
        var (geometryType, points, curves, exteriorRing, interiorRings) = ParseGeometry(element, axisOrder);
        var gml = GmlObjectReader.Read(element);

        return new S127Feature
        {
            Id = id,
            FeatureType = element.Name.LocalName,
            GeometryType = geometryType,
            Points = points,
            Curves = curves,
            ExteriorRing = exteriorRing,
            InteriorRings = interiorRings,
            Attributes = gml.Attributes,
            References = gml.References,
            SpatialAttributes = gml.SpatialAttributes,
        };
    }

    private static S127InformationType ParseInformationType(XElement element)
    {
        var id = element.Attribute(GmlNamespaces.Gml + "id")?.Value ?? "";
        var gml = GmlObjectReader.Read(element);

        return new S127InformationType
        {
            Id = id,
            TypeCode = element.Name.LocalName,
            Attributes = gml.Attributes,
            References = gml.References,
        };
    }

    private static (S100GeometryType, IReadOnlyList<GeoPosition>, IReadOnlyList<IReadOnlyList<GeoPosition>>, IReadOnlyList<GeoPosition>, IReadOnlyList<IReadOnlyList<GeoPosition>>) ParseGeometry(XElement featureElement, GmlAxisOrder axisOrder)
    {
        IReadOnlyList<GeoPosition> points = [];
        IReadOnlyList<IReadOnlyList<GeoPosition>> curves = [];
        IReadOnlyList<GeoPosition> exteriorRing = [];
        IReadOnlyList<IReadOnlyList<GeoPosition>> interiorRings = [];
        var geometryType = S100GeometryType.None;

        var geometryContainer = featureElement.Element(featureElement.Name.Namespace + "geometry")
            ?? featureElement.Element("geometry");

        if (geometryContainer is null)
            return (geometryType, points, curves, exteriorRing, interiorRings);

        // pointProperty under either S-100 GML 5.0 or 1.0
        var pointProp = FindS100Element(geometryContainer, "pointProperty");
        if (pointProp is not null)
        {
            var coord = GmlCoordinateParser.ParsePointElement(pointProp, null, axisOrder);
            if (coord is not null)
            {
                geometryType = S100GeometryType.Point;
                points = [coord.Value];
            }
        }

        // curveProperty
        var curveProp = FindS100Element(geometryContainer, "curveProperty");
        if (curveProp is not null)
        {
            geometryType = S100GeometryType.Curve;
            var coords = GmlCoordinateParser.ParseCurveCoordinates(curveProp, axisOrder);
            if (coords.Count > 0)
            {
                curves = [coords];
            }
        }

        // surfaceProperty
        var surfaceProp = FindS100Element(geometryContainer, "surfaceProperty");
        if (surfaceProp is not null)
        {
            geometryType = S100GeometryType.Surface;
            var (ext, intRings) = GmlCoordinateParser.ParseSurfaceCoordinates(surfaceProp, axisOrder);
            exteriorRing = ext;
            interiorRings = intRings;
        }

        return (geometryType, points, curves, exteriorRing, interiorRings);
    }

    private static XElement? FindS100Element(XElement container, string localName)
    {
        // S-100 Part 10b GML uses (5.0) http://www.iho.int/s100gml/5.0 and
        // older datasets use (1.0) either http://www.iho.int/S100/profile/s100gml/1.0
        // or http://www.iho.int/s100gml/1.0. Match on local name and any
        // namespace whose absolute URI ends in "s100gml/<version>" so all three
        // shapes (and any forward-compatible minor versions) are accepted.
        return container.Elements()
            .FirstOrDefault(e =>
                e.Name.LocalName == localName &&
                (e.Name.Namespace == S100Ns5 ||
                 e.Name.Namespace == S100Ns1 ||
                 e.Name.NamespaceName.Contains("s100gml/", StringComparison.OrdinalIgnoreCase)));
    }
    /// <summary>
    /// True when the element name lives in an application schema (i.e. an
    /// S-127 feature or information type wrapper) rather than GML or S-100
    /// base infrastructure.
    /// </summary>
    /// <remarks>
    /// Some upstream samples mix namespaces — for example a dataset whose
    /// root is in <c>http://www.iho.int/S127/gml/1.0</c> but whose feature
    /// children are in <c>http://www.iho.int/S127/gml/cs0/1.0</c> via a
    /// different prefix declaration. The dataset namespace is therefore
    /// treated as informational only; any namespace that is not GML and is
    /// not an S-100 GML base namespace is accepted as application schema.
    /// </remarks>
    private static bool IsApplicationSchema(XName name)
    {
        if (name.Namespace == GmlNamespaces.Gml) return false;
        if (name.Namespace.NamespaceName.Contains("s100gml/", StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    /// <summary>
    /// Yields the application-schema objects of the dataset in encoded order:
    /// the child of each root-level <c>member</c> / <c>imember</c> and every
    /// child of a root-level <c>members</c> / <c>imembers</c> container,
    /// whichever namespace the encoder placed the wrapper in.
    /// </summary>
    private static IEnumerable<XElement> EnumerateObjects(XElement root)
    {
        foreach (var child in root.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "member" or "imember":
                    var item = child.Elements().FirstOrDefault(e => IsApplicationSchema(e.Name));
                    if (item is not null) yield return item;
                    break;
                case "members" or "imembers":
                    foreach (var contained in child.Elements())
                    {
                        if (IsApplicationSchema(contained.Name)) yield return contained;
                    }
                    break;
            }
        }
    }
}
