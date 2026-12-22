using System.Xml.Linq;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using S100Diag = EncDotNet.S100.Datasets.S123.Diagnostics;

namespace EncDotNet.S100.Datasets.S123;

/// <summary>
/// Reads an S-123 Marine Radio Services GML dataset (S-100 Part 10b) into an
/// <see cref="S123Dataset"/>.
/// </summary>
/// <remarks>
/// <para>
/// Recognition is namespace-driven: any element in an application-schema
/// namespace (not GML, not an S-100 GML profile) inside a member container is
/// an object, and the closed set of S-123 information type codes
/// (<see cref="S123InformationTypes.IsInformationType"/>) tells information
/// types from features. The reader doesn't check the application namespace
/// itself, so it reads <c>http://www.iho.int/S123/2.0</c> and any other
/// edition's namespace alike.
/// </para>
/// <para>
/// S-123 Edition 2.0.0 encodes every feature and information type in one
/// <c>&lt;S123:members&gt;</c> container. The per-object <c>&lt;member&gt;</c>
/// / <c>&lt;imember&gt;</c> wrappers and an <c>&lt;imembers&gt;</c> container
/// (S-100 Part 10b) are read too.
/// </para>
/// <para>
/// Positions are <c>lat lon</c> for EPSG:4326 (S-100 Part 10b §6.2; S-123
/// Edition 2.0.0 §4.6.3). The order is decided once per dataset.
/// </para>
/// </remarks>
internal static class S123DatasetReader
{
    public static S123Dataset Read(Stream stream)
    {
        using var activity = S100Diag.Telemetry.ActivitySource.StartActivity("s100.dataset.open");
        activity?.SetTag("s100.product", "S-123");

        var doc = XDocument.Load(stream);
        var root = doc.Root
            ?? throw new InvalidOperationException("S-123 GML document has no root element.");


        // Decide the axis order once for the whole dataset.
        var (axisOrder, axisAssessment) = GmlCoordinateParser.AssessAxisOrder(root);

        // Note how the dataset is encoded, then resolve geometry given by
        // reference before parsing it (S-100 Part 10b §10b-10.1.4), which
        // copies geometry within the document.
        var encoding = GmlEncodingInspection.Inspect(root, axisOrder);
        var unresolvedGeometryReferences = GmlGeometryStore.ResolveGeometryReferences(root);

        var features = new List<S123Feature>();
        var informationTypes = new List<S123InformationType>();

        foreach (var element in EnumerateObjects(root))
        {
            if (S123InformationTypes.IsInformationType(element.Name.LocalName))
                informationTypes.Add(ParseInformationType(element));
            else
                features.Add(ParseFeature(element, axisOrder));
        }

        var identification = FindIdentification(root);
        return new S123Dataset
        {
            ProductIdentifier = Text(identification, "productIdentifier") ?? "S-123",
            DeclaredEdition = GmlDatasetIdentification.ReadDeclaredEdition(root),
            DatasetTitle = Text(identification, "datasetTitle"),
            DatasetIdentifier = root.Attribute(GmlNamespaces.Gml + "id")?.Value,
            Features = features,
            InformationTypes = informationTypes,
            AxisOrder = axisAssessment,
            UnresolvedGeometryReferences = unresolvedGeometryReferences,
            Encoding = encoding,
        };
    }

    // The objects of the dataset: the application-schema children of every
    // member container (members, imembers, member, imember) under the root.
    private static IEnumerable<XElement> EnumerateObjects(XElement root)
    {
        foreach (var child in root.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "members":
                case "imembers":
                case "member":
                case "imember":
                    foreach (var element in child.Elements())
                    {
                        if (IsApplicationSchema(element.Name))
                            yield return element;
                    }

                    break;
            }
        }
    }

    private static XElement? FindIdentification(XElement root) =>
        root.Elements().FirstOrDefault(e =>
            e.Name.LocalName == "DatasetIdentificationInformation" && GmlNamespaces.IsS100Gml(e.Name.Namespace));

    private static string? Text(XElement? parent, string localName)
    {
        var value = parent?.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Value;
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static S123Feature ParseFeature(XElement element, GmlAxisOrder axisOrder)
    {
        var (geometryType, points, curves, exteriorRing, interiorRings) = ParseGeometry(element, axisOrder);
        var gml = GmlObjectReader.Read(element);

        return new S123Feature
        {
            Id = IdOf(element),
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

    private static S123InformationType ParseInformationType(XElement element)
    {
        var gml = GmlObjectReader.Read(element);
        return new S123InformationType
        {
            Id = IdOf(element),
            TypeCode = element.Name.LocalName,
            Attributes = gml.Attributes,
            References = gml.References,
        };
    }

    private static string IdOf(XElement element) =>
        element.Attribute(GmlNamespaces.Gml + "id")?.Value
        ?? element.Attribute("id")?.Value
        ?? string.Empty;

    // ── Geometry ───────────────────────────────────────────────────────

    private static (S100GeometryType, IReadOnlyList<GeoPosition>, IReadOnlyList<IReadOnlyList<GeoPosition>>, IReadOnlyList<GeoPosition>, IReadOnlyList<IReadOnlyList<GeoPosition>>) ParseGeometry(XElement featureElement, GmlAxisOrder axisOrder)
    {
        IReadOnlyList<GeoPosition> points = [];
        IReadOnlyList<IReadOnlyList<GeoPosition>> curves = [];
        IReadOnlyList<GeoPosition> exteriorRing = [];
        IReadOnlyList<IReadOnlyList<GeoPosition>> interiorRings = [];
        var geometryType = S100GeometryType.None;

        var geometry = featureElement.Elements().FirstOrDefault(e => e.Name.LocalName == "geometry");
        if (geometry is null)
            return (geometryType, points, curves, exteriorRing, interiorRings);

        if (FindS100Element(geometry, "pointProperty") is { } pointProperty
            && GmlCoordinateParser.ParsePointElement(pointProperty, null, axisOrder) is { } point)
        {
            geometryType = S100GeometryType.Point;
            points = [point];
        }

        if (FindS100Element(geometry, "curveProperty") is { } curveProperty)
        {
            geometryType = S100GeometryType.Curve;
            var coordinates = GmlCoordinateParser.ParseCurveCoordinates(curveProperty, axisOrder);
            if (coordinates.Count > 0)
                curves = [coordinates];
        }

        if (FindS100Element(geometry, "surfaceProperty") is { } surfaceProperty)
        {
            geometryType = S100GeometryType.Surface;
            (exteriorRing, interiorRings) = GmlCoordinateParser.ParseSurfaceCoordinates(surfaceProperty, axisOrder);
        }

        return (geometryType, points, curves, exteriorRing, interiorRings);
    }

    private static XElement? FindS100Element(XElement container, string localName) =>
        container.Elements().FirstOrDefault(e =>
            e.Name.LocalName == localName && GmlNamespaces.IsS100Gml(e.Name.Namespace));

    // True when the element lives in an application-schema namespace rather
    // than GML or the S-100 GML profile.
    private static bool IsApplicationSchema(XName name) =>
        name.Namespace != GmlNamespaces.Gml && !GmlNamespaces.IsS100Gml(name.Namespace);
}
