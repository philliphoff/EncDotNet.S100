using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Features;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// Builds small synthetic S-101 cells for the S-158:101 check tests. The cell
/// is written with <see cref="S101DocumentWriter"/> and read back, so a check
/// sees what the reader makes of the encoding. Coordinates are degrees; the
/// coordinate multiplication factors are 10<sup>7</sup>.
/// </summary>
/// <remarks>
/// <see cref="Clean"/> starts from a conformant cell: one square surface
/// (0°–1° N, 0°–1° E) bounded by one curve, used by a DataCoverage, a
/// NavigationalSystemOfMarks and a DepthArea of 0–10 m.
/// </remarks>
internal sealed class S101Fixture
{
    public const double Cmf = 10_000_000;

    /// <summary>The Z coordinate multiplication factor (DSSI <c>CMFZ</c>).</summary>
    public const double CmfZ = 100;

    private readonly Dictionary<string, ushort> _featureCodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ushort> _attributeCodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ushort> _associationCodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ushort> _roleCodes = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, S101PointRecord> _points = new();
    private readonly Dictionary<uint, S101MultiPointRecord> _multiPoints = new();
    private readonly Dictionary<uint, S101CurveSegmentRecord> _curves = new();
    private readonly Dictionary<uint, S101CompositeCurveRecord> _composites = new();
    private readonly List<(uint Curve, string Association, uint Information, string Role)> _curveInformation = [];
    private readonly Dictionary<uint, S101SurfaceRecord> _surfaces = new();
    private readonly List<Draft> _features = [];
    private readonly Dictionary<string, ushort> _informationCodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ushort> _informationAssociationCodes = new(StringComparer.Ordinal);
    private readonly List<(uint Id, string Type, Attr[] Attributes)> _information = [];
    private readonly List<(string Field, ushort Code, string Name)> _extra = [];
    private uint _nextId = 1;

    /// <summary>DSID application profile: <c>1</c> base, <c>2</c> update.</summary>
    public string ApplicationProfile { get; set; } = "1";

    /// <summary>DSID dataset edition.</summary>
    public string Edition { get; set; } = "1";

    /// <summary>The CSID coordinate reference systems; none by default.</summary>
    public List<S101CoordinateReferenceSystem> CoordinateReferenceSystems { get; } = [];

    /// <summary>The surface of the clean cell's coverage, NSoM and DepthArea.</summary>
    public uint CoverageSurface { get; private set; }

    /// <summary>The curve bounding <see cref="CoverageSurface"/>.</summary>
    public uint CoverageCurve { get; private set; }

    /// <summary>The clean cell's DepthArea.</summary>
    public Draft DepthArea { get; private set; } = null!;

    /// <summary>
    /// A conformant cell to add faults to: one coverage curve bounds the
    /// DataCoverage, NavigationalSystemOfMarks, DepthArea and
    /// QualityOfBathymetricData surfaces, which mask it as the data limit.
    /// <paramref name="coverage"/>
    /// replaces the DataCoverage's display scale attributes.
    /// </summary>
    public static S101Fixture Clean(params (string Code, string Value)[] coverage)
    {
        var fixture = new S101Fixture();
        fixture.CoverageCurve = fixture.Curve((0, 0), (1, 0), (1, 1), (0, 1), (0, 0));
        fixture.CoverageSurface = fixture.Surface(fixture.CoverageCurve);
        fixture.Add("DataCoverage", Surf(fixture.CoverageSurface), coverage.Length > 0
            ? coverage
            : [("maximumDisplayScale", "8000"), ("minimumDisplayScale", "45000"), ("optimumDisplayScale", "12000"), ("drawingIndex", "1")]);
        fixture.Add("NavigationalSystemOfMarks", Surf(fixture.CoverageSurface), ("marksNavigationalSystemOf", "1"));
        fixture.DepthArea = fixture.Add("DepthArea", Surf(fixture.CoverageSurface),
            ("depthRangeMinimumValue", "0"), ("depthRangeMaximumValue", "10"));
        fixture.Add("QualityOfBathymetricData", [Surf(fixture.CoverageSurface)], QualityOfBathymetry);

        // Surfaces other than DataCoverage mask their curves on the data limit
        // as truncated by it (S-101 PS §4.8.3, 101_0017).
        foreach (var draft in fixture._features.Skip(1))
        {
            draft.Masks.Add(new S101MaskedSpatialType(120, fixture.CoverageCurve, S101MaskIndicator.TruncatedByDatasetLimit, S101UpdateInstruction.Insert));
        }
        return fixture;
    }

    /// <summary>
    /// The attributes of the clean cell's QualityOfBathymetricData: an
    /// assessed zone of confidence A2 with its uncertainties (S-101 DCEG §3.8).
    /// </summary>
    public static Attr[] QualityOfBathymetry { get; } =
    [
        Attr.Simple("dataAssessment", "1"),
        Attr.Complex("zoneOfConfidence",
            Attr.Simple("categoryOfZoneOfConfidenceInData", "2"),
            Attr.Complex("horizontalPositionUncertainty", ("uncertaintyFixed", "5")),
            Attr.Complex("verticalUncertainty", ("uncertaintyFixed", "0.5"))),
    ];

    /// <summary>A point record; returns its RCID.</summary>
    public uint Point(double lat, double lon, double? depth = null)
    {
        var id = _nextId++;
        _points[id] = new S101PointRecord
        {
            RecordId = id,
            Y = (int)Math.Round(lat * Cmf),
            X = (int)Math.Round(lon * Cmf),
            Z = depth is { } z ? (int)Math.Round(z * CmfZ) : null,
            RecordVersion = 1,
            UpdateInstruction = S101UpdateInstruction.Insert,
        };
        return id;
    }

    /// <summary>A multi-point record of 3-D soundings; returns its RCID.</summary>
    public uint MultiPoint(params (double Lat, double Lon, double Depth)[] soundings)
    {
        var id = _nextId++;
        _multiPoints[id] = new S101MultiPointRecord
        {
            RecordId = id,
            Points = [.. soundings.Select(s => ((int)Math.Round(s.Lat * Cmf), (int)Math.Round(s.Lon * Cmf), (int)Math.Round(s.Depth * CmfZ)))],
            RecordVersion = 1,
            UpdateInstruction = S101UpdateInstruction.Insert,
        };
        return id;
    }

    /// <summary>
    /// A curve segment through <paramref name="vertices"/> (lat, lon), with
    /// begin and end point records; returns its RCID.
    /// </summary>
    public uint Curve(params (double Lat, double Lon)[] vertices) => CurveWith(S101CurveSegmentRecord.LoxodromicInterpolation, vertices);

    /// <summary>A curve segment with the given interpolation (SEGH INTP).</summary>
    public uint CurveWith(byte interpolation, params (double Lat, double Lon)[] vertices)
    {
        var begin = Point(vertices[0].Lat, vertices[0].Lon);
        var end = vertices[0] == vertices[^1] ? begin : Point(vertices[^1].Lat, vertices[^1].Lon);
        var id = _nextId++;
        _curves[id] = new S101CurveSegmentRecord
        {
            RecordId = id,
            PointAssociations = [new(110, begin, 1), new(110, end, 2)],
            IntermediateCoordinates = [.. vertices[1..^1].Select(v => ((int)Math.Round(v.Lat * Cmf), (int)Math.Round(v.Lon * Cmf)))],
            Interpolation = interpolation,
            RecordVersion = 1,
            UpdateInstruction = S101UpdateInstruction.Insert,
        };
        return id;
    }

    /// <summary>
    /// A surface whose exterior ring is <paramref name="curves"/> (curve
    /// RCIDs, negative for reverse); returns its RCID.
    /// </summary>
    public uint Surface(params long[] curves) => Surface(curves, []);

    /// <summary>A surface with an exterior ring and interior rings.</summary>
    public uint Surface(long[] exterior, long[][] interiors)
    {
        var rings = new List<S101RingAssociation>();
        foreach (var c in exterior) rings.Add(new S101RingAssociation(120, (uint)Math.Abs(c), (byte)(c < 0 ? 2 : 1), 1));
        foreach (var interior in interiors)
        {
            foreach (var c in interior) rings.Add(new S101RingAssociation(120, (uint)Math.Abs(c), (byte)(c < 0 ? 2 : 1), 2));
        }
        var id = _nextId++;
        _surfaces[id] = new S101SurfaceRecord { RecordId = id, RingAssociations = rings, RecordVersion = 1, UpdateInstruction = S101UpdateInstruction.Insert };
        return id;
    }

    /// <summary>A square surface with its own boundary curve.</summary>
    public uint Square(double south, double west, double north, double east, bool clockwise = false)
    {
        (double, double)[] ring = clockwise
            ? [(south, west), (north, west), (north, east), (south, east), (south, west)]
            : [(south, west), (south, east), (north, east), (north, west), (south, west)];
        return Surface(Curve(ring));
    }

    /// <summary>A composite curve of curve segments, each forward; returns its RCID.</summary>
    public uint Composite(params uint[] curves)
    {
        var id = _nextId++;
        _composites[id] = new S101CompositeCurveRecord
        {
            RecordId = id,
            CurveComponents = [.. curves.Select(c => new S101CurveUsage(120, c, 1))],
            RecordVersion = 1,
            UpdateInstruction = S101UpdateInstruction.Insert,
        };
        return id;
    }

    /// <summary>The features added so far.</summary>
    public IReadOnlyList<Draft> Features => _features;

    /// <summary>A spatial association to a point.</summary>
    public static S101SpatialAssociation Pt(uint id) => new(110, id, 1);

    /// <summary>A spatial association to a multi-point.</summary>
    public static S101SpatialAssociation Multi(uint id) => new(115, id, 1);

    /// <summary>A spatial association to a curve.</summary>
    public static S101SpatialAssociation Crv(uint id, bool reverse = false) => new(120, id, (byte)(reverse ? 2 : 1));

    /// <summary>A spatial association to a surface.</summary>
    public static S101SpatialAssociation Surf(uint id) => new(130, id, 1);

    /// <summary>Adds a feature with simple attributes.</summary>
    public Draft Add(string type, S101SpatialAssociation spatial, params (string Code, string Value)[] attributes)
        => Add(type, [spatial], attributes.Select(a => Attr.Simple(a.Code, a.Value)).ToArray());

    /// <summary>Adds a feature with any attributes, simple or complex.</summary>
    public Draft Add(string type, S101SpatialAssociation[] spatial, params Attr[] attributes)
    {
        var draft = new Draft(_nextId++, type, spatial, attributes);
        _features.Add(draft);
        return draft;
    }

    /// <summary>Links two features with a feature association; <paramref name="targetRole"/> is the role of <paramref name="target"/>.</summary>
    public void Associate(Draft source, Draft target, string association, string targetRole)
        => source.Associations.Add((association, target.RecordId, targetRole));

    /// <summary>Adds an information record with attributes; returns its RCID.</summary>
    public uint Information(string type, params Attr[] attributes)
    {
        var id = _nextId++;
        _information.Add((id, type, attributes));
        return id;
    }

    /// <summary>Links a feature to an information record.</summary>
    public void AssociateInformation(Draft source, uint information, string association, string role)
        => source.InformationAssociations.Add((association, information, role));

    /// <summary>Adds a curve record as given, with no checks; returns its RCID.</summary>
    public uint RawCurve(S101PointAssociation[] points, params (double Lat, double Lon)[] coordinates)
    {
        var id = _nextId++;
        _curves[id] = new S101CurveSegmentRecord
        {
            RecordId = id,
            PointAssociations = points,
            IntermediateCoordinates = [.. coordinates.Select(v => ((int)Math.Round(v.Lat * Cmf), (int)Math.Round(v.Lon * Cmf)))],
            RecordVersion = 1,
            UpdateInstruction = S101UpdateInstruction.Insert,
        };
        return id;
    }

    /// <summary>Links a curve segment record to an information record (INAS on the spatial record).</summary>
    public void AssociateCurveInformation(uint curve, uint information, string association, string role)
        => _curveInformation.Add((curve, association, information, role));

    /// <summary>Adds an extra catalogue entry: <paramref name="field"/> is FTCS, ATCS, ITCS, IACS, FACS or ARCS.</summary>
    public void CatalogueEntry(string field, ushort code, string name) => _extra.Add((field, code, name));

    /// <summary>Writes the cell with <see cref="S101DocumentWriter"/> and reads it back.</summary>
    public S101Document Build()
    {
        foreach (var f in _features)
        {
            Code(_featureCodes, f.Type);
            foreach (var a in f.Attributes) a.Register(name => Code(_attributeCodes, name));
            foreach (var (association, _, role) in f.Associations)
            {
                Code(_associationCodes, association);
                Code(_roleCodes, role);
            }
            foreach (var (association, _, role) in f.InformationAssociations)
            {
                Code(_informationAssociationCodes, association);
                Code(_roleCodes, role);
            }
        }
        foreach (var (_, type, attributes) in _information)
        {
            Code(_informationCodes, type);
            foreach (var a in attributes) a.Register(name => Code(_attributeCodes, name));
        }
        foreach (var group in _curveInformation.GroupBy(c => c.Curve))
        {
            var c = _curves[group.Key];
            _curves[group.Key] = new S101CurveSegmentRecord
            {
                RecordId = c.RecordId,
                PointAssociations = c.PointAssociations,
                IntermediateCoordinates = c.IntermediateCoordinates,
                Interpolation = c.Interpolation,
                RecordVersion = c.RecordVersion,
                UpdateInstruction = c.UpdateInstruction,
                InformationAssociations = [.. group.Select(i => new S101InformationAssociation(
                    Code(_informationAssociationCodes, i.Association), i.Information, Code(_roleCodes, i.Role), S101UpdateInstruction.Insert))],
            };
        }

        var catalogues = new Dictionary<string, Dictionary<ushort, string>>
        {
            ["FTCS"] = Invert(_featureCodes),
            ["ATCS"] = Invert(_attributeCodes),
            ["ITCS"] = Invert(_informationCodes),
            ["IACS"] = Invert(_informationAssociationCodes),
            ["FACS"] = Invert(_associationCodes),
            ["ARCS"] = Invert(_roleCodes),
        };
        foreach (var (field, code, name) in _extra) catalogues[field][code] = name;

        var document = new S101Document
        {
            Identification = new S101DatasetIdentification
            {
                RecordName = 10,
                RecordId = 1,
                EncodingSpecification = "S-100 Part 10a",
                EncodingSpecificationEdition = "1.1",
                ProductSpecification = "INT.IHO.S-101.2.0",
                ProductSpecificationEdition = "2.0.0",
                ApplicationProfile = ApplicationProfile,
                DatasetName = "101AA00TEST.000",
                DatasetTitle = "Test",
                DatasetReferenceDate = "20261201",
                DatasetLanguage = "EN",
                DatasetEdition = Edition,
            },
            StructureInfo = new S101DatasetStructureInfo
            {
                CoordinateMultiplicationFactorX = (uint)Cmf,
                CoordinateMultiplicationFactorY = (uint)Cmf,
                CoordinateMultiplicationFactorZ = (uint)CmfZ,
            },
            CoordinateReferenceSystems = CoordinateReferenceSystems,
            FeatureTypeCatalogue = catalogues["FTCS"],
            AttributeTypeCatalogue = catalogues["ATCS"],
            InformationTypeCatalogue = catalogues["ITCS"],
            InformationAssociationCatalogue = catalogues["IACS"],
            FeatureAssociationCatalogue = catalogues["FACS"],
            RoleCatalogue = catalogues["ARCS"],
            Points = _points,
            MultiPoints = _multiPoints,
            CurveSegments = _curves,
            CompositeCurves = _composites,
            Surfaces = _surfaces,
            InformationTypes = _information.ToDictionary(i => i.Id, i => new S101InformationRecord
            {
                RecordId = i.Id,
                InformationTypeCode = _informationCodes[i.Type],
                Attributes = Attr.Rows(i.Attributes, _attributeCodes),
                RecordVersion = 1,
                UpdateInstruction = S101UpdateInstruction.Insert,
            }),
            Features = [.. _features.Select(f => f.ToRecord(_featureCodes, _attributeCodes, _associationCodes, _informationAssociationCodes, _roleCodes))],
        };

        using var stream = new MemoryStream(S101DocumentWriter.Write(document));
        return S101DocumentReader.ReadFromStream(stream);
    }

    /// <summary>Builds the cell and runs one rule on it, with the bundled S-101 Feature Catalogue when <paramref name="withCatalogue"/> is set.</summary>
    public List<ValidationFinding> Run(IValidationRule<S101DatasetView> rule, bool withCatalogue = false)
        => [.. rule.Evaluate(S101DatasetView.From(Build(), withCatalogue ? Decoder.Value : null), new ValidationContext())];

    private static readonly Lazy<FeatureCatalogueDecoder> Decoder = new(() =>
    {
        using var stream = Specification.TryOpenFeatureCatalogue("S-101")
            ?? throw new InvalidOperationException("Bundled S-101 Feature Catalogue not found.");
        return new FeatureCatalogueDecoder(FeatureCatalogueReader.Read(stream));
    });

    private static ushort Code(Dictionary<string, ushort> codes, string name)
    {
        if (!codes.TryGetValue(name, out var code)) codes[name] = code = (ushort)(codes.Count + 1);
        return code;
    }

    private static Dictionary<ushort, string> Invert(Dictionary<string, ushort> codes) => codes.ToDictionary(c => c.Value, c => c.Key);

    /// <summary>A feature being built.</summary>
    internal sealed class Draft(uint recordId, string type, S101SpatialAssociation[] spatial, Attr[] attributes)
    {
        private static uint _lastFidn = 1000;

        public uint RecordId { get; set; } = recordId;

        public string Type { get; } = type;

        public S101SpatialAssociation[] Spatial { get; } = spatial;

        public Attr[] Attributes { get; } = attributes;

        /// <summary>FOID FIDN; unique unless a test sets it.</summary>
        public uint Fidn { get; set; } = Interlocked.Increment(ref _lastFidn);

        /// <summary>FRID RUIN.</summary>
        public S101UpdateInstruction Instruction { get; set; } = S101UpdateInstruction.Insert;

        /// <summary>FRID RVER.</summary>
        public int Version { get; set; } = 1;

        /// <summary>Attribute rows to write instead of <see cref="Attributes"/>, with numeric codes as given.</summary>
        public S101Attribute[]? RawAttributes { get; set; }

        /// <summary>The update instruction written on the feature's associations.</summary>
        public S101UpdateInstruction AssociationInstruction { get; set; } = S101UpdateInstruction.Insert;

        public List<(string Association, uint Target, string Role)> Associations { get; } = [];

        public List<(string Association, uint Target, string Role)> InformationAssociations { get; } = [];

        /// <summary>Feature associations to write with numeric codes as given.</summary>
        public List<S101FeatureAssociation> RawAssociations { get; } = [];

        /// <summary>Information associations to write with numeric codes as given.</summary>
        public List<S101InformationAssociation> RawInformationAssociations { get; } = [];

        /// <summary>The feature's masked curves (MASK).</summary>
        public List<S101MaskedSpatialType> Masks { get; } = [];

        /// <summary>The FOID key the view gives the feature.</summary>
        public string FoidKey => $"1:{Fidn}.1";

        public S101FeatureRecord ToRecord(
            Dictionary<string, ushort> features, Dictionary<string, ushort> attributes,
            Dictionary<string, ushort> associations, Dictionary<string, ushort> informationAssociations, Dictionary<string, ushort> roles)
            => new()
            {
                RecordId = RecordId,
                FeatureTypeCode = features[Type],
                ProducingAgency = 1,
                FeatureIdentificationNumber = Fidn,
                FeatureIdentificationSubdivision = 1,
                Attributes = RawAttributes ?? (IReadOnlyList<S101Attribute>)Attr.Rows(Attributes, attributes),
                SpatialAssociations = Spatial,
                FeatureAssociations = [.. Associations.Select(a => new S101FeatureAssociation(associations[a.Association], a.Target, roles[a.Role], AssociationInstruction)), .. RawAssociations],
                InformationAssociations = [.. InformationAssociations.Select(a => new S101InformationAssociation(informationAssociations[a.Association], a.Target, roles[a.Role], AssociationInstruction)), .. RawInformationAssociations],
                Masks = [.. Masks],
                RecordVersion = Version,
                UpdateInstruction = Instruction,
            };
    }

    /// <summary>An attribute: simple, or complex with sub-attributes.</summary>
    internal sealed class Attr
    {
        private Attr(string code, string? value, Attr[] subs)
        {
            Code = code;
            Value = value;
            Subs = subs;
        }

        public string Code { get; }

        public string? Value { get; }

        public Attr[] Subs { get; }

        /// <summary>A simple attribute; an empty value is unknown.</summary>
        public static Attr Simple(string code, string value) => new(code, value, []);

        /// <summary>A complex attribute.</summary>
        public static Attr Complex(string code, params Attr[] subs) => new(code, null, subs);

        /// <summary>A complex attribute of simple sub-attributes.</summary>
        public static Attr Complex(string code, params (string Code, string Value)[] subs)
            => new(code, null, [.. subs.Select(s => Simple(s.Code, s.Value))]);

        public void Register(Func<string, ushort> code)
        {
            code(Code);
            foreach (var s in Subs) s.Register(code);
        }

        /// <summary>The ATTR rows of <paramref name="attributes"/>, with ATIX numbered per code and parent.</summary>
        public static List<S101Attribute> Rows(IEnumerable<Attr> attributes, Dictionary<string, ushort> codes)
        {
            var rows = new List<S101Attribute>();
            foreach (var a in attributes) a.Append(rows, codes, 0);
            return rows;
        }

        private void Append(List<S101Attribute> rows, Dictionary<string, ushort> codes, ushort parent)
        {
            var code = codes[Code];
            var index = (ushort)(rows.Count(r => r.NumericCode == code && r.ParentIndex == parent) + 1);
            rows.Add(new S101Attribute(code, index, Value ?? string.Empty, parent, S101UpdateInstruction.Insert));
            var position = (ushort)rows.Count;
            foreach (var s in Subs) s.Append(rows, codes, position);
        }
    }
}
