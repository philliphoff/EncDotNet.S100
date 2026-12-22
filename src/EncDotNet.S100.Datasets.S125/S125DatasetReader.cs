using System.Xml.Linq;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using S100Diag = EncDotNet.S100.Datasets.S125.Diagnostics;

namespace EncDotNet.S100.Datasets.S125;

/// <summary>
/// Reads an S-125 Marine Aids to Navigation GML encoded dataset
/// (S-100 Part 10b) into an <see cref="S125Dataset"/>.
/// </summary>
/// <remarks>
/// The S-125 1.0.0 application schema declares its target namespace as
/// <c>http://www.iho.int/S125/1.0</c> and imports geometry from the S-100
/// GML 5.0 profile (<c>http://www.iho.int/s100gml/5.0</c>). This reader is
/// tolerant of the older S-100 GML 1.0 profile namespaces still seen in
/// some sample datasets and of <c>S100:</c>-prefixed bare-Dataset roots
/// that carry the spec only via the <c>productIdentifier</c> element.
/// </remarks>
internal static class S125DatasetReader
{

    private static readonly XNamespace S100Ns_5_0 = "http://www.iho.int/s100gml/5.0";
    private static readonly XNamespace S100Ns_1_0_lower = "http://www.iho.int/s100gml/1.0";
    private static readonly XNamespace S100Ns_1_0_profile = "http://www.iho.int/S100/profile/s100gml/1.0";

    private static readonly XNamespace[] CandidateS100Namespaces =
        [S100Ns_5_0, S100Ns_1_0_profile, S100Ns_1_0_lower];

    // S-125 Edition 1.0.0 Feature Catalogue — concrete feature type codes (PascalCase form).
    private static readonly HashSet<string> FeatureTypeCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "AtonAggregation", "AtonAssociation", "AtonStatusIndication",
        "CardinalBeacon", "CardinalBuoy",
        "DangerousFeature", "DataCoverage", "Daymark",
        "EmergencyWreckMarkingBuoy",
        "FogSignal",
        "InstallationBuoy", "IsolatedDangerBeacon", "IsolatedDangerBuoy",
        "Landmark", "LateralBeacon", "LateralBuoy",
        "LightAirObstruction", "LightAllAround", "LightFloat", "LightFogDetector",
        "LightSectored", "LightVessel", "LocalDirectionOfBuoyage",
        "MooringBuoy",
        "NavigationLine", "NavigationalSystemOfMarks",
        "OffshorePlatform",
        "PhysicalAISAidToNavigation", "Pile",
        "QualityOfBathymetricData",
        "RadarReflector", "RadarTransponderBeacon", "RadioStation",
        "RecommendedTrack", "Retroreflector",
        "SafeWaterBeacon", "SafeWaterBuoy", "SiloTank",
        "SoundingDatum", "SpecialPurposeGeneralBeacon", "SpecialPurposeGeneralBuoy",
        "SyntheticAISAidToNavigation",
        "Topmark",
        "VerticalDatumOfData", "VirtualAISAidToNavigation",
        "WindTurbine",
    };

    // S-125 Edition 1.0.0 Feature Catalogue — concrete information type codes.
    private static readonly HashSet<string> InformationTypeCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "AtonStatusInformation", "SpatialQuality",
    };

    public static S125Dataset Read(Stream stream)
    {
        using var __activity = S100Diag.Telemetry.ActivitySource.StartActivity("s100.dataset.open");
        __activity?.SetTag("s100.product", "S-125");
        // Tolerate leading whitespace/BOM before the XML declaration.
        using var reader = new StreamReader(stream);
        var xml = reader.ReadToEnd().TrimStart();
        var doc = XDocument.Parse(xml);
        var root = doc.Root
            ?? throw new InvalidOperationException("S-125 GML document has no root element.");


        // Decide the axis order once for the whole dataset (issue #650).
        var (axisOrder, axisAssessment) = GmlCoordinateParser.AssessAxisOrder(root);

        // Note how the dataset is encoded, then resolve geometry given by
        // reference before parsing it (S-100 Part 10b §10b-10.1.4), which
        // copies geometry within the document.
        var encoding = GmlEncodingInspection.Inspect(root, axisOrder);
        var unresolvedGeometryReferences = GmlGeometryStore.ResolveGeometryReferences(root);

        var datasetNs = root.Name.Namespace;
        var s100Ns = DetectS100Namespace(root);

        string? datasetId = root.Attribute(GmlNamespaces.Gml + "id")?.Value;
        string? productId = null;

        var dsInfo = root.Element(s100Ns + "DatasetIdentificationInformation");
        if (dsInfo is not null)
        {
            productId = dsInfo.Element(s100Ns + "productIdentifier")?.Value;
        }

        // Two-pass parse: index information-type ids first so xlink-href
        // children on features can be classified as information references
        // (target is an imember) vs. feature references (target is a member).
        var informationTypeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var informationTypes = new List<S125InformationType>();
        foreach (var imember in EnumerateChildren(root, datasetNs, "imember"))
        {
            foreach (var element in imember.Elements())
            {
                if (!IsInformationType(element.Name, datasetNs)) continue;
                var info = ParseInformationType(element, s100Ns);
                informationTypes.Add(info);
                if (!string.IsNullOrEmpty(info.Id))
                    informationTypeIds.Add(info.Id);
            }
        }

        var features = new List<S125Feature>();
        foreach (var member in EnumerateChildren(root, datasetNs, "member"))
        {
            foreach (var element in member.Elements())
            {
                if (!IsFeatureType(element.Name, datasetNs)) continue;
                features.Add(ParseFeature(element, s100Ns, informationTypeIds, axisOrder));
            }
        }

        return new S125Dataset
        {
            ProductIdentifier = productId ?? "S-125",
            DeclaredEdition = GmlDatasetIdentification.ReadDeclaredEdition(root),
            DatasetIdentifier = datasetId,
            Features = features,
            InformationTypes = informationTypes,
            AxisOrder = axisAssessment,
            UnresolvedGeometryReferences = unresolvedGeometryReferences,
            Encoding = encoding,
        };
    }

    private static IEnumerable<XElement> EnumerateChildren(XElement root, XNamespace datasetNs, string localName)
    {
        // Try dataset-namespaced first, then unnamespaced.
        foreach (var el in root.Elements(datasetNs + localName))
            yield return el;
        if (datasetNs != XNamespace.None)
        {
            foreach (var el in root.Elements((XName)localName))
                yield return el;
        }
    }

    private static XNamespace DetectS100Namespace(XElement root)
    {
        foreach (var element in root.DescendantsAndSelf())
        {
            foreach (var attr in element.Attributes())
            {
                if (!attr.IsNamespaceDeclaration) continue;
                foreach (var candidate in CandidateS100Namespaces)
                {
                    if (attr.Value == candidate.NamespaceName)
                        return candidate;
                }
            }
        }
        return S100Ns_5_0;
    }

    private static S125Feature ParseFeature(XElement element, XNamespace s100Ns, HashSet<string> informationTypeIds, GmlAxisOrder axisOrder)
    {
        var id = element.Attribute(GmlNamespaces.Gml + "id")?.Value
            ?? element.Attribute("id")?.Value
            ?? "";
        var featureType = element.Name.LocalName;

        var (geometryType, points, curves, exteriorRing, interiorRings) = ParseGeometry(element, s100Ns, axisOrder);
        var gml = GmlObjectReader.Read(element);

        // Classify each association by its target: an information type in
        // this dataset, or otherwise a feature.
        var infoRefs = new List<GmlReference>();
        var featureRefs = new List<GmlReference>();
        foreach (var reference in gml.References)
            (informationTypeIds.Contains(reference.TargetId) ? infoRefs : featureRefs).Add(reference);

        return new S125Feature
        {
            Id = id,
            FeatureType = featureType,
            GeometryType = geometryType,
            Points = points,
            Curves = curves,
            ExteriorRing = exteriorRing,
            InteriorRings = interiorRings,
            Attributes = gml.Attributes,
            References = gml.References,
            SpatialAttributes = gml.SpatialAttributes,
            InformationReferences = infoRefs,
            FeatureReferences = featureRefs,
        };
    }

    private static S125InformationType ParseInformationType(XElement element, XNamespace s100Ns)
    {
        var id = element.Attribute(GmlNamespaces.Gml + "id")?.Value
            ?? element.Attribute("id")?.Value
            ?? "";
        var typeCode = element.Name.LocalName;

        var gml = GmlObjectReader.Read(element);

        return new S125InformationType
        {
            Id = id,
            TypeCode = typeCode,
            Attributes = gml.Attributes,
            References = gml.References,
        };
    }

    // ── Geometry ───────────────────────────────────────────────────────

    private static (S100GeometryType, IReadOnlyList<GeoPosition>, IReadOnlyList<IReadOnlyList<GeoPosition>>, IReadOnlyList<GeoPosition>, IReadOnlyList<IReadOnlyList<GeoPosition>>) ParseGeometry(XElement featureElement, XNamespace s100Ns, GmlAxisOrder axisOrder)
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

        var pointProp = geometryContainer.Element(s100Ns + "pointProperty")
            ?? geometryContainer.Element(s100Ns + "Point");
        if (pointProp is not null)
        {
            var coord = GmlCoordinateParser.ParsePointElement(pointProp, null, axisOrder);
            if (coord is not null)
            {
                geometryType = S100GeometryType.Point;
                points = [coord.Value];
            }
        }

        var curveProp = geometryContainer.Element(s100Ns + "curveProperty");
        if (curveProp is not null)
        {
            geometryType = S100GeometryType.Curve;
            var coords = GmlCoordinateParser.ParseCurveCoordinates(curveProp, axisOrder);
            curves = coords.Count > 0
                ? [coords]
                : [];
        }

        var surfaceProp = geometryContainer.Element(s100Ns + "surfaceProperty");
        if (surfaceProp is not null)
        {
            geometryType = S100GeometryType.Surface;
            var (ext, intRings) = GmlCoordinateParser.ParseSurfaceCoordinates(surfaceProp, axisOrder);
            exteriorRing = ext;
            interiorRings = intRings;
        }

        return (geometryType, points, curves, exteriorRing, interiorRings);
    }

    private static bool IsFeatureType(XName name, XNamespace datasetNs)
    {
        return (name.Namespace == datasetNs || name.Namespace == XNamespace.None) &&
               FeatureTypeCodes.Contains(name.LocalName);
    }

    private static bool IsInformationType(XName name, XNamespace datasetNs)
    {
        return (name.Namespace == datasetNs || name.Namespace == XNamespace.None) &&
               InformationTypeCodes.Contains(name.LocalName);
    }
}
