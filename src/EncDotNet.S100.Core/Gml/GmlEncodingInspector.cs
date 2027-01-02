using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Features;

/// <summary>
/// One pass over a GML dataset's XML that finds the breaches of S-100 Part
/// 10b which the S-158:100 Ed 1.0.0 Part 10b checks ask for. See
/// <see cref="Validation.S158Part100GmlRules"/> for what each check covers and
/// how it treats each <see cref="GmlEncodingForm"/>.
/// </summary>
internal sealed partial class GmlEncodingInspector
{
    private static readonly XName GmlId = GmlNamespaces.Gml + "id";
    private static readonly XName Href = GmlNamespaces.XLink + "href";
    private static readonly XName Role = GmlNamespaces.XLink + "role";
    private static readonly XName ArcRole = GmlNamespaces.XLink + "arcrole";
    private static readonly XName Title = GmlNamespaces.XLink + "title";

    // gml:StandardObjectProperties (ISO 19136 §7.2.2.2), prohibited by §10b-8.1.
    private static readonly FrozenSet<string> StandardObjectProperties = FrozenSet.ToFrozenSet(
        ["metaDataProperty", "description", "descriptionReference", "identifier", "name"], StringComparer.Ordinal);

    // §10b-10.1.2, plus "none" and "loxodromic", which S-100 Part 7
    // §7-4.2.1.1 permits and Part 10b only describes in words.
    private static readonly FrozenSet<string> CurveInterpolations = FrozenSet.ToFrozenSet(
        [
            "none", "linear", "loxodromic", "geodesic", "circularArc3Points", "elliptical", "conic",
            "circularArcCenterPointWithRadius", "polynomialSpline", "bezierSpline", "bSpline", "blendedParabolic",
        ], StringComparer.Ordinal);

    // Surface patches carry an interpolation too ("planar"); only curves are checked.
    private static readonly FrozenSet<string> SurfacePatches = FrozenSet.ToFrozenSet(
        ["PolygonPatch", "Rectangle", "Triangle", "Cone", "Cylinder", "Sphere"], StringComparer.Ordinal);

    // Geographic CRSs with latitude and longitude in degrees: WGS 84 (2D and
    // 3D), ETRS89 and NAD83.
    private static readonly FrozenSet<string> GeographicCrsCodes = FrozenSet.ToFrozenSet(
        ["4326", "4979", "4258", "4269"], StringComparer.Ordinal);

    // MD_TopicCategoryCode (ISO 19115-1), without extraTerrestrial (Table 10b-4).
    private static readonly FrozenSet<string> TopicCategories = FrozenSet.ToFrozenSet(
        [
            "farming", "biota", "boundaries", "climatologyMeteorologyAtmosphere", "economy", "elevation", "environment",
            "geoscientificInformation", "health", "imageryBaseMapsEarthCover", "intelligenceMilitary", "inlandWaters",
            "location", "oceans", "planningCadastre", "society", "structure", "transportation", "utilitiesCommunication",
            "disaster",
        ], StringComparer.Ordinal);

    // The mandatory header fields of S-100 Edition 4.0.0 Table 10b-3; Table
    // 10b-4 of the current edition adds datasetPurpose and updateNumber.
    private static readonly string[] HeaderFields =
    [
        "encodingSpecification", "encodingSpecificationEdition", "productIdentifier", "productEdition", "applicationProfile",
        "datasetFileIdentifier", "datasetTitle", "datasetReferenceDate", "datasetLanguage", "datasetTopicCategory",
    ];

    private readonly XElement _root;
    private readonly GmlAxisOrder _axisOrder;
    private readonly GmlEncodingForm _form;
    private readonly List<GmlEncodingIssue> _issues = [];
    private readonly List<GmlAssociationUse> _associations = [];
    private readonly Dictionary<string, string> _objectTypes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _spatialIds = new(StringComparer.Ordinal);
    private readonly XElement? _envelope;
    private bool _isUpdate;
    private int _geometriesWithoutSrs;
    private Unit _firstWithoutSrs;

    public GmlEncodingInspector(XElement root, GmlAxisOrder axisOrder, bool usesS100Profile)
    {
        _root = root;
        _axisOrder = axisOrder;
        _form = usesS100Profile ? DetectForm(root) : GmlEncodingForm.NonS100;
        _envelope = root.Elements()
            .FirstOrDefault(e => IsGml(e.Name.Namespace) && e.Name.LocalName == "boundedBy")?
            .Elements().FirstOrDefault(e => IsGml(e.Name.Namespace) && e.Name.LocalName == "Envelope");
    }

    // A feature, an information type, or a spatial object shared by features.
    private readonly record struct Unit(XElement Element, string? Id)
    {
        public string Type => Element.Name.LocalName;

        /// <summary>The object, by type and identifier: words of no language.</summary>
        public string Name => Id is null ? Type : $"{Type} '{Id}'";
    }

    public GmlEncodingInspection Run()
    {
        if (_form != GmlEncodingForm.NonS100)
        {
            IndexIds();
            CheckRootAndHeader();
            CheckStandardProperties(new Unit(_root, IdOf(_root)), _root);
            CheckSrsNames();
        }

        foreach (var unit in EnumerateUnits())
            InspectUnit(unit);

        if (_geometriesWithoutSrs > 0)
        {
            Report("100_0180", _firstWithoutSrs, null, _geometriesWithoutSrs == 1
                ? (ValidationMessage)$"{_firstWithoutSrs.Name} has a geometry with no srsName, and the dataset's envelope gives none."
                : $"{_geometriesWithoutSrs} geometries have no srsName, and the dataset's envelope gives none; the first is on {_firstWithoutSrs.Name}.");
        }

        return new GmlEncodingInspection(_form, _isUpdate, _issues, _associations);
    }

    // ── The dataset ─────────────────────────────────────────────────────

    // The older form when every S-100 GML namespace the elements use, or the
    // root declares when they use none, is the first profile's.
    private static GmlEncodingForm DetectForm(XElement root)
    {
        var namespaces = root.DescendantsAndSelf()
            .Select(e => e.Name.Namespace).Where(GmlNamespaces.IsS100Gml).Distinct().ToList();
        if (namespaces.Count == 0)
        {
            namespaces = [.. root.Attributes().Where(a => a.IsNamespaceDeclaration)
                .Select(a => XNamespace.Get(a.Value)).Where(GmlNamespaces.IsS100Gml)];
        }

        return namespaces.Count > 0 && namespaces.All(n => n.NamespaceName.EndsWith("s100gml/1.0", StringComparison.OrdinalIgnoreCase))
            ? GmlEncodingForm.S100Edition4
            : GmlEncodingForm.S100;
    }

    private void IndexIds()
    {
        foreach (var element in _root.Descendants())
        {
            if (IdOf(element) is not { } id)
                continue;
            if (IsInfrastructure(element.Name.Namespace))
                _spatialIds.Add(id);
            else
                _objectTypes.TryAdd(id, element.Name.LocalName);
        }
    }

    private void CheckRootAndHeader()
    {
        // Edition 4.0.0 §10b-9.9 doesn't name the root; data of that age has <DataSet>.
        if (_form == GmlEncodingForm.S100 && _root.Name.LocalName != "Dataset")
            Report("100_0185", $"The root element is '{_root.Name.LocalName}', not 'Dataset'.");

        var header = _root.Elements().FirstOrDefault(e =>
            e.Name.LocalName == "DatasetIdentificationInformation" && GmlNamespaces.IsS100Gml(e.Name.Namespace));
        if (header is null)
        {
            // Edition 4.0.0 doesn't say the header is mandatory, and the IEC's
            // S-421 Edition 1.0.0 samples have none.
            if (_form == GmlEncodingForm.S100)
                Report("100_0179", $"The dataset has no S100:DatasetIdentificationInformation header.");
            return;
        }

        var fields = header.Elements()
            .Where(e => !e.HasElements && !string.IsNullOrWhiteSpace(e.Value))
            .ToLookup(e => e.Name.LocalName, e => e.Value.Trim(), StringComparer.Ordinal);
        string? Field(string name) => fields[name].FirstOrDefault();

        _isUpdate = string.Equals(Field("datasetPurpose"), "update", StringComparison.OrdinalIgnoreCase)
            || Field("applicationProfile") == "2";

        bool current = _form == GmlEncodingForm.S100;
        var problems = new List<ValidationMessage>();
        var missing = (current ? [.. HeaderFields, "datasetPurpose", "updateNumber"] : HeaderFields)
            .Where(f => !fields.Contains(f)).ToList();
        if (missing.Count > 0)
            problems.Add($"no value for {string.Join(", ", missing)}");

        void CheckField(string name, Func<string, bool> isValid, Func<string, ValidationMessage> problem)
        {
            foreach (var value in fields[name].Where(v => !isValid(v)))
                problems.Add(problem(value));
        }

        CheckField("encodingSpecification", v => v == "S-100 Part 10b", v => $"encodingSpecification '{v}' isn't 'S-100 Part 10b'");
        CheckField("applicationProfile", v => v is "1" or "2", v => $"applicationProfile '{v}' isn't 1 (base) or 2 (update)");
        CheckField("datasetReferenceDate", v => DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _), v => $"datasetReferenceDate '{v}' isn't a YYYY-MM-DD date");
        CheckField("datasetLanguage",
            v => v.All(char.IsAsciiLetter) && (v.Length == 3 || (v.Length == 2 && !current)),
            v => current
                ? (ValidationMessage)$"datasetLanguage '{v}' isn't a three-letter language code"
                : $"datasetLanguage '{v}' isn't a language code");
        CheckField("datasetTopicCategory", TopicCategories.Contains, v => $"datasetTopicCategory '{v}' isn't an ISO 19115-1 topic category");
        if (current)
        {
            // Compared ignoring case: Table 10b-4 writes "Base", the IHO test datasets "base".
            CheckField("datasetPurpose", v => v.ToLowerInvariant() is "base" or "update", v => $"datasetPurpose '{v}' isn't base or update");
            CheckField("updateNumber", v => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out _), v => $"updateNumber '{v}' isn't a whole number of 0 or more");
        }

        if (problems.Count > 0)
            Report("100_0179", $"The dataset identification header has {ValidationMessage.Join("; ", problems)}.");
    }

    private void CheckSrsNames()
    {
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var element in _root.DescendantsAndSelf())
        {
            if (SrsName(element) is { } name)
                names[name] = names.GetValueOrDefault(name) + 1;
        }

        // Edition 4.0.0 data writes one CRS in more than one notation (the
        // KRISO S-122 test dataset); only different CRSs are inconsistent there.
        var different = _form == GmlEncodingForm.S100 ? names.Keys.Count : names.Keys.Select(CrsCode).Distinct(StringComparer.Ordinal).Count();
        if (different > 1)
            Report("100_0181", $"The dataset gives srsName {names.Count} different values: {string.Join(", ", names.Select(n => $"'{n.Key}' ({n.Value})"))}.");

        // Data of the Edition 4.0.0 form, the IEC's S-421 samples included,
        // identifies the CRS as "EPSG:4326" or by URN.
        if (_form != GmlEncodingForm.S100)
            return;
        foreach (var (name, count) in names.Where(n => !OgcCrsUri().IsMatch(n.Key)))
            Report("100_0184", $"srsName '{name}' (used {count} time(s)) isn't an OGC CRS URI such as http://www.opengis.net/def/crs/EPSG/0/4326.");
    }

    // ── Features, information types and shared spatial objects ─────────

    private IEnumerable<Unit> EnumerateUnits()
    {
        foreach (var child in _root.Elements())
        {
            if (child.Name.LocalName is "boundedBy" or "DatasetIdentificationInformation" or "DatasetStructureInformation")
                continue;
            if (child.Name.LocalName is not ("member" or "imember" or "members" or "imembers")
                && !child.Name.LocalName.EndsWith("FeatureMember", StringComparison.Ordinal))
            {
                yield return new Unit(child, IdOf(child));
                continue;
            }

            foreach (var item in child.Elements())
                yield return new Unit(item, IdOf(item));
        }
    }

    private void InspectUnit(Unit unit)
    {
        bool profile = _form != GmlEncodingForm.NonS100;
        var pending = new Stack<XElement>();
        pending.Push(unit.Element);
        while (pending.TryPop(out var element))
        {
            if (profile)
            {
                CheckStandardProperties(unit, element);
                CheckProfileElement(unit, element);
                if (element.Parent == unit.Element && IsAssociation(unit, element))
                    CheckAssociation(unit, element, onSpatialObject: false);
            }

            if (GmlGeometryStore.IsGeometryElement(element))
            {
                InspectGeometry(unit, element);
                continue;
            }

            for (var child = element.LastNode; child is not null; child = child.PreviousNode)
            {
                if (child is XElement e)
                    pending.Push(e);
            }
        }
    }

    // An outermost geometry: everything below it belongs to it.
    private void InspectGeometry(Unit unit, XElement geometry)
    {
        CheckCoordinates(unit, geometry);
        if (_form == GmlEncodingForm.NonS100)
            return;

        bool hasSrs = SrsName(geometry) is not null;
        foreach (var element in geometry.Descendants())
        {
            hasSrs |= SrsName(element) is not null;
            CheckStandardProperties(unit, element);
            CheckProfileElement(unit, element);
            if (element.Name.LocalName == "informationAssociation")
                CheckAssociation(unit, element, onSpatialObject: true);
        }

        if (!hasSrs && (_envelope is null || SrsName(_envelope) is null) && geometry.Descendants().Any(IsPosition))
        {
            if (_geometriesWithoutSrs++ == 0)
                _firstWithoutSrs = unit;
        }
    }

    private void CheckStandardProperties(Unit unit, XElement element)
    {
        foreach (var property in element.Elements())
        {
            if (property.Name.Namespace == GmlNamespaces.Gml && StandardObjectProperties.Contains(property.Name.LocalName))
                Report("100_0163", unit, null, $"{Where(unit, element)} has gml:{property.Name.LocalName}, which the S-100 GML profile prohibits.");
        }
    }

    private void CheckProfileElement(Unit unit, XElement element)
    {
        if (!IsInfrastructure(element.Name.Namespace))
            return;

        var name = element.Name.LocalName;
        if (IsGml(element.Name.Namespace)
            && (name is "CircleByCenterPoint" or "ArcByCenterPoint"
                || element.Name.NamespaceName.StartsWith("http://www.opengis.net/gml/3.3/ce", StringComparison.Ordinal)))
        {
            Report("100_0171", unit, null, $"{unit.Name} has geometry encoded as gml:{name}, which the S-100 GML profile doesn't support.");
        }
        else if (element.Attribute("interpolation")?.Value is { } interpolation
            && !SurfacePatches.Contains(name)
            && !CurveInterpolations.Contains(interpolation))
        {
            Report("100_0165", unit, null, $"{unit.Name} has a {name} with interpolation '{interpolation}', which the S-100 GML profile doesn't permit.");
        }

        if (name == "maskReference")
            CheckMask(unit, element);
        else if (GmlGeometryStore.IsGeometryProperty(element)
            && !string.IsNullOrWhiteSpace(element.Attribute(Href)?.Value)
            && element.Elements().Any(e => e.Name.LocalName != "maskReference"))
        {
            Report("100_0166", unit, null, $"{unit.Name} has a {name} with both inline geometry and a reference to '{element.Attribute(Href)?.Value}'; the inline geometry is used.");
        }
    }

    // §10b-10.1.7
    private void CheckMask(Unit unit, XElement mask)
    {
        var href = mask.Attribute(Href)?.Value.Trim();
        if (href is not ['#', _, ..])
            Report("100_0170", unit, null, $"{unit.Name} has a maskReference with xlink:href '{href}'; a reference has the form '#' plus a gml:id.");
        else if (!_isUpdate && !_spatialIds.Contains(href[1..]))
            Report("100_0167", unit, null, $"{unit.Name} has a maskReference to '{href}', which isn't a spatial object in the dataset.");

        var role = mask.Attribute(Role)?.Value;
        if (role is not ("truncated" or "suppressed"))
        {
            Report("100_0168", unit, null, role is null
                ? (ValidationMessage)$"{unit.Name} has a maskReference without an xlink:role; it must be 'truncated' or 'suppressed'."
                : $"{unit.Name} has a maskReference with xlink:role '{role}'; it must be 'truncated' or 'suppressed'.");
        }

        var others = mask.Attributes()
            .Where(a => !a.IsNamespaceDeclaration && a.Name != Href && a.Name != Role)
            .Select(a => a.Name.LocalName).ToList();
        if (others.Count > 0)
            Report("100_0169", unit, null, $"{unit.Name} has a maskReference with {string.Join(", ", others)}; only xlink:href and xlink:role are defined.");
    }

    // ── Associations (§10b-11.4, Table 10b-3) ───────────────────────────

    // A role element of the object, or a generic association tag of S-100
    // Edition 4.0.0 §10b-9.5.1.
    private static bool IsAssociation(Unit unit, XElement element)
    {
        if (IsInfrastructure(unit.Element.Name.Namespace))
            return false;
        if (IsInfrastructure(element.Name.Namespace))
            return element.Name.LocalName.EndsWith("Association", StringComparison.Ordinal) && HrefOf(element) is not null;
        return element.Name.LocalName is not ("geometry" or "boundedBy") && HrefOf(element) is not null;
    }

    private void CheckAssociation(Unit unit, XElement link, bool onSpatialObject)
    {
        var name = link.Name.LocalName;
        ValidationMessage where = onSpatialObject ? (ValidationMessage)$"{unit.Name}: the geometry's {name}" : $"{unit.Name}: association {name}";

        var href = HrefOf(link)?.Trim();
        string? targetType = null;
        if (href is not ['#', _, ..])
            Report("100_0172", unit, null, $"{where} has the reference '{href}'; a reference has the form '#' plus the gml:id of an object in the dataset.");
        else if (!_objectTypes.TryGetValue(href[1..], out targetType) && !_isUpdate)
            Report("100_0178", unit, null, $"{where} refers to '{href}', which isn't a feature or information type in the dataset.");

        var arcRole = link.Attribute(ArcRole)?.Value;
        if (arcRole is not null && !AbsoluteIri().IsMatch(arcRole))
            Report("100_0173", unit, null, $"{where} has xlink:arcrole '{arcRole}', which isn't an absolute IRI.");

        var unused = new[] { "show", "actuate", "type" }.Where(a => link.Attribute(GmlNamespaces.XLink + a) is not null).ToList();
        if (unused.Count > 0)
            Report("100_0174", unit, null, $"{where} has {string.Join(", ", unused.Select(a => $"xlink:{a}"))}, which S-100 associations don't use.");

        // In Edition 4.0.0 the title is optional and each product defines it,
        // and a spatial object's association needs no arcrole.
        if (_form != GmlEncodingForm.S100)
            return;

        var title = link.Attribute(Title)?.Value.Trim();
        if (string.IsNullOrEmpty(title))
            Report("100_0175", unit, null, $"{where} has no xlink:title naming the association.");

        // No type binds a spatial object's roles, so the feature catalogue
        // can't confirm them; only their form is checked.
        if (onSpatialObject)
        {
            if (arcRole is null || !SpatialRole().IsMatch(arcRole))
            {
                Report("100_0177", unit, null, arcRole is null
                    ? (ValidationMessage)$"{where} has no xlink:arcrole; it must name the role as 'data:' plus the role code."
                    : $"{where} has xlink:arcrole '{arcRole}'; it must name the role as 'data:' plus the role code.");
            }
        }
        else if (!string.IsNullOrEmpty(title))
        {
            _associations.Add(new GmlAssociationUse(unit.Id, unit.Type, name, title, targetType));
        }
    }

    // ── Coordinates ─────────────────────────────────────────────────────

    private void CheckCoordinates(Unit unit, XElement geometry)
    {
        ValidationMessage? dimensionProblem = null;
        string? notNumber = null;
        GeoPosition? outside = null;
        int outsideCount = 0;

        foreach (var element in geometry.DescendantsAndSelf())
        {
            dimensionProblem ??= PositionCountProblem(element);
            if (!IsPosition(element))
                continue;

            var srs = Inherited(element, geometry, SrsName);
            var crs = srs is null ? "4326" : CrsCode(srs);
            var declared = Inherited(element, geometry, e => e.Attribute("srsDimension")?.Value);
            int crsDimension = crs == "4979" ? 3 : 2;
            int dimension = int.TryParse(declared, NumberStyles.None, CultureInfo.InvariantCulture, out var d) && d > 0 ? d : crsDimension;
            if (dimension != crsDimension && GeographicCrsCodes.Contains(crs))
                dimensionProblem ??= $"srsDimension {dimension}, but its CRS has {crsDimension} dimensions";

            var text = element.Value.AsSpan();
            double firstOrdinate = 0;
            int count = 0;
            foreach (var range in text.SplitAny(Separators))
            {
                var token = text[range];
                if (token.IsEmpty)
                    continue;
                int axis = count++ % dimension;
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                {
                    notNumber ??= token.ToString();
                    value = 0;
                }

                if (axis == 0)
                    firstOrdinate = value;
                if (axis != 1 || !(GeographicCrsCodes.Contains(crs) || crs == "CRS84"))
                    continue;

                var point = _axisOrder == GmlAxisOrder.LongitudeFirst
                    ? new GeoPosition(value, firstOrdinate)
                    : new GeoPosition(firstOrdinate, value);
                if (point.Latitude is >= -90 and <= 90 && point.Longitude is >= -180 and <= 180)
                    continue;
                outside ??= point;
                outsideCount++;
            }

            if (element.Name.LocalName == "pos" && count != dimension)
                dimensionProblem ??= $"a gml:pos of {count} coordinate(s) in a CRS of {dimension} dimensions";
            else if (count == 0 || count % dimension != 0)
                dimensionProblem ??= $"a gml:posList of {count} coordinates, which isn't a whole number of positions of {dimension} dimensions";
        }

        if (dimensionProblem is not null)
            Report("100_0182", unit, Locate(geometry), $"{unit.Name} has a {geometry.Name.LocalName} with {dimensionProblem}.");
        if (notNumber is not null)
            Report("100_0183", unit, null, $"{unit.Name} has '{notNumber}' as a coordinate, which isn't a number.");
        if (outside is { } first)
        {
            Report("100_0183", unit, first, outsideCount == 1
                ? (ValidationMessage)$"{unit.Name} has a position outside the range of its CRS: latitude {first.Latitude}, longitude {first.Longitude}."
                : $"{unit.Name} has a position outside the range of its CRS: latitude {first.Latitude}, longitude {first.Longitude}, the first of {outsideCount}.");
        }
    }

    // A point has one position, a line string at least two.
    private static ValidationMessage? PositionCountProblem(XElement element)
    {
        if (!IsInfrastructure(element.Name.Namespace))
            return null;
        switch (element.Name.LocalName)
        {
            case "Point":
                // An S100:Point wraps a gml:Point in some data, which is checked itself.
                if (element.Elements().Any(e => e.Name.LocalName == "Point"))
                    return null;
                var positions = element.Elements().Count(IsPosition);
                return positions == 1 ? null : (ValidationMessage)$"{positions} positions; a point has one";
            case "LineString" or "LineStringSegment":
                if (element.Elements().Any(e => e.Name.LocalName is "pointProperty" or "pointRep"))
                    return null;
                int points = element.Elements().Where(IsPosition).Sum(e =>
                    e.Name.LocalName == "pos" ? 1 : e.Value.Split(Separators, StringSplitOptions.RemoveEmptyEntries).Length / 2);
                return points >= 2 ? null : (ValidationMessage)$"{points} position(s) in a {element.Name.LocalName}; a curve has at least two";
            default:
                return null;
        }
    }

    // The value on the nearest element from the position up to its geometry,
    // else on the dataset's envelope (§10b-11.7).
    private string? Inherited(XElement position, XElement geometry, Func<XElement, string?> read)
    {
        for (var element = position; element is not null; element = element.Parent)
        {
            if (read(element) is { } value)
                return value;
            if (element == geometry)
                break;
        }

        return _envelope is null ? null : read(_envelope);
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static readonly char[] Separators = [' ', '\t', '\n', '\r', ','];

    private void Report(string checkId, ValidationMessage message) => _issues.Add(new GmlEncodingIssue(checkId, message));

    private void Report(string checkId, Unit unit, GeoPosition? point, ValidationMessage message)
    {
        bool isObject = unit.Element != _root;
        _issues.Add(new GmlEncodingIssue(
            checkId,
            message,
            isObject ? unit.Id : null,
            isObject ? unit.Type : null,
            point ?? (isObject ? Locate(unit.Element) : null)));
    }

    // The first readable position, to place a finding on the chart.
    private GeoPosition? Locate(XElement element)
    {
        foreach (var candidate in element.Descendants())
        {
            if (!IsPosition(candidate))
                continue;
            var parts = candidate.Value.Split(Separators, 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && GmlCoordinateParser.ParsePos($"{parts[0]} {parts[1]}", _axisOrder) is { } position)
                return position;
        }

        return null;
    }

    private static string Where(Unit unit, XElement element) =>
        element == unit.Element ? unit.Name : $"{unit.Name}: {element.Name.LocalName}";

    private static bool IsPosition(XElement element) =>
        IsGml(element.Name.Namespace) && element.Name.LocalName is "pos" or "posList";

    private static bool IsGml(XNamespace ns) =>
        ns == GmlNamespaces.Gml || ns.NamespaceName.StartsWith("http://www.opengis.net/gml", StringComparison.Ordinal);

    private static bool IsInfrastructure(XNamespace ns) => IsGml(ns) || GmlNamespaces.IsS100Gml(ns);

    // Some S-128 GML 1.0 catalogues write gml:gmlId, and the readers accept a plain id.
    private static string? IdOf(XElement element)
    {
        var id = element.Attribute(GmlId)?.Value
            ?? element.Attribute(GmlNamespaces.Gml + "gmlId")?.Value
            ?? element.Attribute("id")?.Value;
        return string.IsNullOrWhiteSpace(id) ? null : id;
    }

    // GmlObjectReader reads the unqualified forms too.
    private static string? HrefOf(XElement element) =>
        element.Attribute(Href)?.Value ?? element.Attribute("href")?.Value ?? element.Attribute("informationRef")?.Value;

    private static string? SrsName(XElement element)
    {
        var name = element.Attribute("srsName")?.Value.Trim();
        return string.IsNullOrEmpty(name) ? null : name;
    }

    // The CRS a name identifies, whatever its notation: "4326" for
    // "EPSG:4326", "urn:ogc:def:crs:EPSG::4326" and the OGC URI.
    private static string CrsCode(string srsName)
    {
        int separator = srsName.LastIndexOfAny(['/', ':', '#']);
        return separator < 0 ? srsName : srsName[(separator + 1)..];
    }

    // http://www.opengis.net/def/crs/{authority}/{version}/{code}. https is
    // accepted: the same identifier, as the official S-124 data writes it.
    [GeneratedRegex(@"^https?://www\.opengis\.net/def/crs/[^/\s]+/[^/\s]+/[^/\s]+$", RegexOptions.CultureInvariant)]
    private static partial Regex OgcCrsUri();

    [GeneratedRegex(@"^data:\S+$", RegexOptions.CultureInvariant)]
    private static partial Regex SpatialRole();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.\-]*:\S+$", RegexOptions.CultureInvariant)]
    private static partial Regex AbsoluteIri();
}
