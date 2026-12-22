using System.Xml.Linq;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using S100Diag = EncDotNet.S100.Datasets.S412.Diagnostics;

namespace EncDotNet.S100.Datasets.S412;

/// <summary>
/// Reads an S-412 GML encoded dataset (S-100 Part 10b) into an <see cref="S412Dataset"/>.
/// </summary>
internal static class S412DatasetReader
{
    // The upstream S-412 sample and schema use the S-100 5.0 GML namespace;
    // the 1.0 profile namespace is accepted too, as for the other GML products.
    private static readonly XNamespace[] CandidateS100Namespaces =
    [
        "http://www.iho.int/s100gml/5.0",
        "http://www.iho.int/s100gml/1.0",
        "http://www.iho.int/S100/profile/s100gml/1.0",
    ];

    private static readonly XNamespace XLinkNs = "http://www.w3.org/1999/xlink";

    // S-412 feature type codes (FC 1.1.0 draft v009). WeatherWarning is
    // abstract and never encoded.
    private static readonly HashSet<string> FeatureTypeCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "IceAccretionWarning",
        "RestrictedVisibilityWarning",
        "SignificantWaveHeightWarning",
        "ThunderstormWarning",
        "WindWarning",
    };

    // S-412 information type codes (FC 1.1.0 draft v009).
    private static readonly HashSet<string> InformationTypeCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "DataProvider",
    };

    public static S412Dataset Read(Stream stream)
    {
        using var activity = S100Diag.Telemetry.ActivitySource.StartActivity("s100.dataset.open");
        activity?.SetTag("s100.product", "S-412");
        var doc = XDocument.Load(stream);
        var root = doc.Root
            ?? throw new InvalidOperationException("S-412 GML document has no root element.");


        // Decide the axis order once for the whole dataset (issue #650).
        var (axisOrder, axisAssessment) = GmlCoordinateParser.AssessAxisOrder(root);

        // Note how the dataset is encoded, then resolve geometry given by
        // reference before parsing it (S-100 Part 10b §10b-10.1.4), which
        // copies geometry within the document.
        var encoding = GmlEncodingInspection.Inspect(root, axisOrder);
        var unresolvedGeometryReferences = GmlGeometryStore.ResolveGeometryReferences(root);

        var datasetNs = root.Name.Namespace;
        var s100Ns = DetectS100Namespace(root);

        var productId = root.Element(s100Ns + "DatasetIdentificationInformation")
            ?.Element(s100Ns + "productIdentifier")?.Value;

        // Members may be wrapped one per <member>/<imember> or all in one
        // <members>/<imembers> container (as in the upstream sample), so walk
        // the descendants for known type names.
        var features = new List<S412Feature>();
        var informationTypes = new List<S412InformationType>();

        foreach (var element in root.Descendants())
        {
            if (!IsDatasetName(element.Name, datasetNs))
                continue;

            if (FeatureTypeCodes.Contains(element.Name.LocalName))
                features.Add(ParseFeature(element, s100Ns, axisOrder));
            else if (InformationTypeCodes.Contains(element.Name.LocalName))
                informationTypes.Add(ParseInformationType(element));
        }

        return new S412Dataset
        {
            ProductIdentifier = productId ?? "S-412",
            DeclaredEdition = GmlDatasetIdentification.ReadDeclaredEdition(root),
            DatasetIdentifier = root.Attribute(GmlNamespaces.Gml + "id")?.Value,
            Features = features,
            InformationTypes = informationTypes,
            AxisOrder = axisAssessment,
            UnresolvedGeometryReferences = unresolvedGeometryReferences,
            Encoding = encoding,
        };
    }

    private static XNamespace DetectS100Namespace(XElement root)
    {
        foreach (var attr in root.Attributes())
        {
            if (!attr.IsNamespaceDeclaration) continue;
            foreach (var candidate in CandidateS100Namespaces)
            {
                if (string.Equals(attr.Value, candidate.NamespaceName, StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }
            if (attr.Value.Contains("s100gml", StringComparison.OrdinalIgnoreCase))
                return attr.Value;
        }

        foreach (var candidate in CandidateS100Namespaces)
        {
            if (root.Descendants(candidate + "DatasetIdentificationInformation").Any())
                return candidate;
        }

        return CandidateS100Namespaces[0];
    }

    private static S412Feature ParseFeature(XElement element, XNamespace s100Ns, GmlAxisOrder axisOrder)
    {
        var (geometryType, points, curves, exteriorRing, interiorRings) = ParseGeometry(element, s100Ns, axisOrder);
        var gml = GmlObjectReader.Read(element);

        return new S412Feature
        {
            Id = element.Attribute(GmlNamespaces.Gml + "id")?.Value ?? "",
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

    private static S412InformationType ParseInformationType(XElement element)
    {
        var gml = GmlObjectReader.Read(element);

        return new S412InformationType
        {
            Id = element.Attribute(GmlNamespaces.Gml + "id")?.Value ?? "",
            TypeCode = element.Name.LocalName,
            Attributes = gml.Attributes,
            References = gml.References,
        };
    }

    private static (S100GeometryType, IReadOnlyList<GeoPosition>, IReadOnlyList<IReadOnlyList<GeoPosition>>, IReadOnlyList<GeoPosition>, IReadOnlyList<IReadOnlyList<GeoPosition>>) ParseGeometry(
        XElement featureElement, XNamespace s100Ns, GmlAxisOrder axisOrder)
    {
        IReadOnlyList<GeoPosition> points = [];
        IReadOnlyList<IReadOnlyList<GeoPosition>> curves = [];
        IReadOnlyList<GeoPosition> exteriorRing = [];
        IReadOnlyList<IReadOnlyList<GeoPosition>> interiorRings = [];
        var geometryType = S100GeometryType.None;

        var geometryContainer = featureElement.Element(featureElement.Name.Namespace + "geometry");
        if (geometryContainer is null)
            return (geometryType, points, curves, exteriorRing, interiorRings);

        var pointProp = geometryContainer.Element(s100Ns + "pointProperty");
        if (pointProp is not null
            && GmlCoordinateParser.ParsePointElement(pointProp, s100Ns, axisOrder) is { } point)
        {
            geometryType = S100GeometryType.Point;
            points = [point];
        }

        var curveProp = geometryContainer.Element(s100Ns + "curveProperty");
        if (curveProp is not null)
        {
            geometryType = S100GeometryType.Curve;
            var coords = GmlCoordinateParser.ParseCurveCoordinates(curveProp, axisOrder);
            curves = coords.Count > 0 ? [coords] : [];
        }

        var surfaceProp = geometryContainer.Element(s100Ns + "surfaceProperty");
        if (surfaceProp is not null)
        {
            geometryType = S100GeometryType.Surface;
            (exteriorRing, interiorRings) = GmlCoordinateParser.ParseSurfaceCoordinates(surfaceProp, axisOrder);
        }

        return (geometryType, points, curves, exteriorRing, interiorRings);
    }

    private static bool IsDatasetName(XName name, XNamespace datasetNs) =>
        name.Namespace == datasetNs || name.Namespace == XNamespace.None;
}
