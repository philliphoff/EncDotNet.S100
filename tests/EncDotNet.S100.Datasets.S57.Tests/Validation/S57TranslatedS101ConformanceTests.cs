using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Features;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.Validation;
using EncDotNet.S57;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Checks that the S-57 → S-101 translation is itself conformant: running the
/// S-101 rule pack (with the bundled S-101 Feature Catalogue) over the
/// translated document reports nothing the source cell does not contain.
/// Covers the three translation artefacts NOAA cells exposed — complex
/// sub-attributes without a parent index (S158-100-100_0004), ring paths walked
/// without their edge orientation (S158-100-100_0024), and features derived from one
/// S-57 object sharing its FOID (S158-101-101_0005).
/// </summary>
public class S57TranslatedS101ConformanceTests
{
    private const ushort ObjlBridge = 11;
    private const ushort ObjlBoylat = 17;
    private const ushort ObjlDepare = 42;
    private const ushort ObjlDaymar = 39;
    private const ushort ObjlMCovr = 302;
    private const ushort ObjlMQual = 308;
    private const ushort ObjlTopmar = 144;
    private const ushort ObjlWrecks = 159;
    private const int AttlCatbrg = 9;
    private const int AttlCatcov = 18;
    private const int AttlCatwrk = 71;
    private const int AttlCatzoc = 72;
    private const int AttlColour = 75;
    private const int AttlColpat = 76;
    private const int AttlDrval1 = 87;
    private const int AttlInform = 102;
    private const int AttlObjnam = 116;
    private const int AttlTopshp = 171;
    private const int AttlTxtdsc = 158;
    private const int AttlValsou = 179;
    private const int AttlVerclr = 181;

    private static readonly Lazy<FeatureCatalogueDecoder> Decoder = new(() =>
    {
        using var stream = Specification.TryOpenFeatureCatalogue("S-101")
            ?? throw new InvalidOperationException("Bundled S-101 Feature Catalogue not found.");
        return new FeatureCatalogueDecoder(FeatureCatalogueReader.Read(stream));
    });

    // ── Fixture helpers ────────────────────────────────────────────────

    private static S57Document Document(IEnumerable<S57VectorRecord> vectors, IEnumerable<S57FeatureRecord> features)
        => new()
        {
            DataSetIdentification = new S57DataSetIdentification
            {
                DataSetName = "TEST.000",
                EditionNumber = "1",
                UpdateNumber = "0",
                IssueDate = "20260101",
            },
            DataSetParameters = new S57DataSetParameters
            {
                CompilationScale = 50_000,
                CoordinateMultiplicationFactor = 10_000_000,
                SoundingMultiplicationFactor = 10,
            },
            VectorRecords = vectors.ToArray(),
            FeatureRecords = features.ToArray(),
        };

    private static S57RecordName Name(int rcnm, int id) => new() { RecordNameCode = rcnm, RecordId = id };

    private static S57VectorRecord Node(int id, int y, int x) => new()
    {
        RecordName = Name(S57RecordNameCodes.ConnectedNode, id),
        VectorPointers = [],
        Coordinates2D = [new S57Coordinate2D { X = x, Y = y }],
        Soundings = [],
        Attributes = [],
    };

    private static S57VectorRecord Edge(int id, int beginNode, int endNode) => new()
    {
        RecordName = Name(S57RecordNameCodes.Edge, id),
        VectorPointers =
        [
            new S57VectorPointer
            {
                Name = Name(S57RecordNameCodes.ConnectedNode, beginNode),
                Orientation = S57Orientation.Forward,
                Topology = (S57TopologyIndicator)1,
            },
            new S57VectorPointer
            {
                Name = Name(S57RecordNameCodes.ConnectedNode, endNode),
                Orientation = S57Orientation.Forward,
                Topology = (S57TopologyIndicator)2,
            },
        ],
        Coordinates2D = [],
        Soundings = [],
        Attributes = [],
    };

    private static S57SpatialPointer EdgeRef(int edgeId, S57Orientation orientation = S57Orientation.Forward,
        S57UsageIndicator usage = S57UsageIndicator.Exterior) => new()
        {
            Name = Name(S57RecordNameCodes.Edge, edgeId),
            Orientation = orientation,
            Usage = usage,
        };

    private static S57SpatialPointer NodeRef(int nodeId) => new()
    {
        Name = Name(S57RecordNameCodes.ConnectedNode, nodeId),
        Orientation = S57Orientation.Forward,
    };

    private static S57FeatureRecord Feature(
        int recordId, S57GeometricPrimitive primitive, ushort objectClass,
        IEnumerable<S57SpatialPointer> spatial, int fidn = 1, int fids = 0,
        params S57AttributeValue[] attributes) => new()
        {
            RecordName = new S57RecordName
            {
                RecordNameCode = 100,
                RecordId = recordId,
                AgencyCode = 550,
                FeatureId = fidn,
                FeatureSubdivision = fids,
            },
            Primitive = primitive,
            ObjectCode = (S57ObjectCode)objectClass,
            Attributes = attributes,
            NationalAttributes = [],
            SpatialPointers = spatial.ToArray(),
            FeaturePointers = [],
        };

    private static S57AttributeValue Attr(int code, string value) => new() { AttributeCode = code, Value = value };

    // A unit square (nodes 1..4, edges 10..13 running anticlockwise).
    private static IEnumerable<S57VectorRecord> Square() =>
    [
        Node(1, 0, 0), Node(2, 0, 1000), Node(3, 1000, 1000), Node(4, 1000, 0),
        Edge(10, 1, 2), Edge(11, 2, 3), Edge(12, 3, 4), Edge(13, 4, 1),
    ];

    private static IEnumerable<S57SpatialPointer> SquareRing() => [EdgeRef(10), EdgeRef(11), EdgeRef(12), EdgeRef(13)];

    private static ValidationReport Validate(S101Document document)
        => S101DatasetRules.Default.Run(S101DatasetView.From(document, Decoder.Value));

    private static string Describe(ValidationReport report)
        => string.Join("; ", report.Findings.Select(f => $"{f.RuleId}: {f.Message}"));

    private static string Code(S101Document doc, S101Attribute row) => doc.AttributeTypeCatalogue[row.NumericCode];

    // ── S158-100-100_0004: complex sub-attributes carry their parent index

    [Fact]
    public void ZoneOfConfidence_SubAttributes_Point_At_Their_Parent_Complex()
    {
        // CATZOC 1 (A1) yields zoneOfConfidence { categoryOfZoneOfConfidenceInData,
        // horizontalPositionUncertainty { uncertaintyFixed, ... },
        // verticalUncertainty { uncertaintyFixed, uncertaintyVariableFactor } }.
        var s101 = new S57ToS101Translator().Translate(Document(
            Square(),
            [Feature(1, S57GeometricPrimitive.Area, ObjlMQual, SquareRing(), attributes: Attr(AttlCatzoc, "1"))]));

        var rows = Assert.Single(s101.Features).Attributes;
        int Position(string code) => rows.ToList().FindIndex(r => Code(s101, r) == code) + 1;

        var zoc = Position("zoneOfConfidence");
        var horizontal = Position("horizontalPositionUncertainty");
        var vertical = Position("verticalUncertainty");
        Assert.Equal(0, rows[zoc - 1].ParentIndex);
        Assert.Equal(zoc, rows[Position("categoryOfZoneOfConfidenceInData") - 1].ParentIndex);
        Assert.Equal(zoc, rows[horizontal - 1].ParentIndex);
        Assert.Equal(zoc, rows[vertical - 1].ParentIndex);
        Assert.Equal(horizontal, rows[horizontal].ParentIndex);
        Assert.All(rows.Skip(vertical), r => Assert.Equal(vertical, r.ParentIndex));

        var report = Validate(s101);
        Assert.DoesNotContain(report.Findings, f => f.RuleId is "S158-100-100_0004" or "S158-100-100_0073");
    }

    [Fact]
    public void FeatureName_SubAttributes_Point_At_FeatureName_And_Simple_Attributes_Stay_Top_Level()
    {
        var s101 = new S57ToS101Translator().Translate(Document(
            [Node(1, 0, 0)],
            [Feature(1, S57GeometricPrimitive.Point, ObjlBoylat, [NodeRef(1)],
                attributes: [Attr(AttlObjnam, "Green 3"), Attr(75, "4")])]));

        var rows = Assert.Single(s101.Features).Attributes;
        var featureName = rows.ToList().FindIndex(r => Code(s101, r) == "featureName") + 1;
        Assert.True(featureName > 0);
        Assert.Equal(0, rows[featureName - 1].ParentIndex);
        Assert.All(
            rows.Where(r => Code(s101, r) is "name" or "language"),
            r => Assert.Equal(featureName, r.ParentIndex));
        Assert.All(rows.Where(r => Code(s101, r) == "colour"), r => Assert.Equal(0, r.ParentIndex));

        Assert.DoesNotContain(Validate(s101).Findings, f => f.RuleId is "S158-100-100_0004" or "S158-100-100_0073");
    }

    [Fact]
    public void Colour_Pattern_List_Keeps_Its_First_Value()
    {
        // S-57 COLPAT is a list; S-101 colourPattern is [0..1] (S-65 Annex B §2.4).
        var diagnostics = new S57TranslationDiagnostics();
        var s101 = new S57ToS101Translator().Translate(Document(
            [Node(1, 0, 0)],
            [Feature(1, S57GeometricPrimitive.Point, ObjlDaymar, [NodeRef(1)],
                attributes: [Attr(AttlColour, "1,3,4"), Attr(AttlColpat, "2,6"), Attr(AttlTopshp, "19")])]),
            diagnostics);

        var rows = Assert.Single(s101.Features).Attributes;
        Assert.Equal("2", Assert.Single(rows, r => Code(s101, r) == "colourPattern").Value);
        Assert.Equal(["1", "3", "4"], rows.Where(r => Code(s101, r) == "colour").Select(r => r.Value));
        Assert.Equal(1, diagnostics.RuleDroppedAttributes[AttlColpat]);
        Assert.DoesNotContain(Validate(s101).Findings, f => f.RuleId == "S158-100-100_0004");
    }

    [Fact]
    public void Topmark_Colour_Pattern_List_Keeps_Its_First_Value()
    {
        var buoy = Feature(1, S57GeometricPrimitive.Point, ObjlBoylat, [NodeRef(1)]);
        var topmark = Feature(2, S57GeometricPrimitive.Point, ObjlTopmar, [NodeRef(1)], fidn: 2,
            attributes: [Attr(AttlTopshp, "1"), Attr(AttlColour, "1,3"), Attr(AttlColpat, "2,6")]);
        var diagnostics = new S57TranslationDiagnostics();
        var s101 = new S57ToS101Translator().Translate(Document(
            [Node(1, 0, 0)],
            [
                buoy with
                {
                    FeaturePointers =
                    [
                        new S57FeaturePointer { Name = new S57LongName(550, 2, 0), Relationship = S57RelationshipIndicator.Slave },
                    ],
                },
                topmark,
            ]), diagnostics);

        var rows = Assert.Single(s101.Features).Attributes;
        Assert.Equal("2", Assert.Single(rows, r => Code(s101, r) == "colourPattern").Value);
        Assert.Equal(1, diagnostics.RuleDroppedAttributes[AttlColpat]);
    }

    // ── S158-100-100_0012: text on a class without AdditionalInformation ─

    [Fact]
    public void Text_On_A_Meta_Feature_Goes_On_The_Feature_Itself()
    {
        // QualityOfBathymetricData binds `information` but no
        // AdditionalInformation association (S-65 Annex B §2.3).
        var diagnostics = new S57TranslationDiagnostics();
        var s101 = new S57ToS101Translator().Translate(Document(
            Square(),
            [Feature(1, S57GeometricPrimitive.Area, ObjlMQual, SquareRing(),
                attributes: [Attr(AttlCatzoc, "1"), Attr(AttlInform, "Surveyed"), Attr(AttlTxtdsc, "US5TEST.TXT")])]),
            diagnostics);

        var feature = Assert.Single(s101.Features);
        Assert.Empty(feature.InformationAssociations);
        Assert.Empty(s101.InformationTypes);
        Assert.Equal(0, diagnostics.NauticalInformationTypesEmitted);

        var rows = feature.Attributes;
        var information = rows.ToList().FindIndex(r => Code(s101, r) == "information") + 1;
        Assert.True(information > 0);
        var children = rows.Where(r => r.ParentIndex == information).ToDictionary(r => Code(s101, r), r => r.Value);
        Assert.Equal("Surveyed", children["text"]);
        Assert.Equal("US5TEST.TXT", children["fileReference"]);
        Assert.Equal("eng", children["language"]);

        Assert.DoesNotContain(Validate(s101).Findings, f => f.RuleId is "S158-100-100_0004" or "S158-100-100_0012");
    }

    // ── S158-101-101_1251: a Wreck has a sounding or a category ─────────

    [Theory]
    [InlineData("2", "7.5", "valueOfSounding", "7.5", AttlCatwrk)]
    [InlineData("2", "", "categoryOfWreck", "2", AttlValsou)]
    [InlineData("", "", "categoryOfWreck", "", AttlValsou)]
    public void Wreck_Keeps_Its_Sounding_Or_Its_Category(
        string catwrk, string valsou, string keptCode, string keptValue, int droppedAttribute)
    {
        // S-65 Annex B Ed 2.0.0 §6.2.1.
        var diagnostics = new S57TranslationDiagnostics();
        var s101 = new S57ToS101Translator().Translate(
            WreckCell(Attr(AttlCatwrk, catwrk), Attr(AttlValsou, valsou)), diagnostics);

        var row = Assert.Single(
            Assert.Single(s101.Features).Attributes,
            r => Code(s101, r) is "valueOfSounding" or "categoryOfWreck");
        Assert.Equal((keptCode, keptValue), (Code(s101, row), row.Value));
        Assert.Equal(1, diagnostics.RuleDroppedAttributes[(ushort)droppedAttribute]);
        Assert.DoesNotContain(Validate(s101).Findings, f => f.RuleId == "S158-101-101_1251");
    }

    [Fact]
    public void Inland_Wreck_Keeps_Both_Its_Sounding_And_Its_Category()
    {
        // The S-65 Annex B rule is for S-101; S-158:101 doesn't cover S-401.
        var s401 = S57ToS101Translator.ForTarget(S57TranslationTarget.S401)
            .Translate(WreckCell(Attr(AttlCatwrk, "2"), Attr(AttlValsou, "7.5")));

        var codes = Assert.Single(s401.Features).Attributes.Select(r => Code(s401, r)).ToList();
        Assert.Contains("valueOfSounding", codes);
        Assert.Contains("categoryOfWreck", codes);
    }

    private static S57Document WreckCell(params S57AttributeValue[] attributes) => Document(
        [Node(1, 0, 0)],
        [Feature(1, S57GeometricPrimitive.Point, ObjlWrecks, [NodeRef(1)], attributes: attributes)]);

    // ── S158-100-100_0030: no spatial record without a feature ──────────

    [Fact]
    public void Edges_Only_An_Untranslated_Object_Uses_Are_Left_Out()
    {
        // The M_COVR with CATCOV 2 isn't translated. It shares edge 11 with the
        // covered square and is the only user of nodes 5 and 6 and edges 14 to 16.
        var diagnostics = new S57TranslationDiagnostics();
        var s101 = new S57ToS101Translator().Translate(Document(
            [.. Square(), Node(5, 0, 2000), Node(6, 1000, 2000), Edge(14, 2, 5), Edge(15, 5, 6), Edge(16, 6, 3)],
            [
                Feature(1, S57GeometricPrimitive.Area, ObjlMCovr, SquareRing(), fidn: 1, attributes: Attr(AttlCatcov, "1")),
                Feature(2, S57GeometricPrimitive.Area, ObjlMCovr,
                    [EdgeRef(14), EdgeRef(15), EdgeRef(16), EdgeRef(11, S57Orientation.Reverse)],
                    fidn: 2, attributes: Attr(AttlCatcov, "2")),
            ]), diagnostics);

        Assert.Equal(4, s101.Points.Count);
        Assert.Equal(4, s101.CurveSegments.Count);
        Assert.Equal(5, diagnostics.UnusedSpatialRecordsRemoved);
        Assert.DoesNotContain(Validate(s101).Findings, f => f.RuleId is "S158-100-100_0030" or "S158-100-100_0010");
    }

    // ── S158-101-101_0005: derived features get their own FIDS ─────────

    [Fact]
    public void Bridge_Span_Takes_The_Next_Free_Subdivision_And_Bridge_Keeps_The_S57_Identifier()
    {
        var diagnostics = new S57TranslationDiagnostics();
        var s101 = new S57ToS101Translator().Translate(Document(
            [Node(1, 0, 0), Node(2, 100, 100), Edge(10, 1, 2)],
            [Feature(1, S57GeometricPrimitive.Line, ObjlBridge, [EdgeRef(10)], fidn: 77, fids: 5,
                attributes: [Attr(AttlCatbrg, "1"), Attr(AttlVerclr, "12.4")])]),
            diagnostics);

        var bridge = Assert.Single(s101.Features, f => s101.FeatureTypeCatalogue[f.FeatureTypeCode] == "Bridge");
        var span = Assert.Single(s101.Features, f => s101.FeatureTypeCatalogue[f.FeatureTypeCode] == "SpanFixed");
        Assert.Equal((550, 77u, 5), (bridge.ProducingAgency, bridge.FeatureIdentificationNumber, bridge.FeatureIdentificationSubdivision));
        Assert.Equal((550, 77u, 6), (span.ProducingAgency, span.FeatureIdentificationNumber, span.FeatureIdentificationSubdivision));
        Assert.Equal(1, diagnostics.DerivedFeatureIdentifiersAssigned);

        Assert.DoesNotContain(Validate(s101).Findings, f => f.RuleId == "S158-101-101_0005");
    }

    [Fact]
    public void Derived_Subdivision_Skips_One_Another_Feature_Already_Uses()
    {
        // A second S-57 object already holds FIDS 6, so the span moves on to 7.
        var s101 = new S57ToS101Translator().Translate(Document(
            [Node(1, 0, 0), Node(2, 100, 100), Edge(10, 1, 2), Node(3, 500, 500)],
            [
                Feature(1, S57GeometricPrimitive.Line, ObjlBridge, [EdgeRef(10)], fidn: 77, fids: 5,
                    attributes: [Attr(AttlCatbrg, "1"), Attr(AttlVerclr, "12.4")]),
                Feature(2, S57GeometricPrimitive.Point, ObjlBoylat, [NodeRef(3)], fidn: 77, fids: 6),
            ]));

        var span = Assert.Single(s101.Features, f => s101.FeatureTypeCatalogue[f.FeatureTypeCode] == "SpanFixed");
        Assert.Equal(7, span.FeatureIdentificationSubdivision);
        Assert.DoesNotContain(Validate(s101).Findings, f => f.RuleId == "S158-101-101_0005");
    }

    [Fact]
    public void Source_Duplicate_Foids_Are_Kept_And_Reported_With_A_Location()
    {
        // Two distinct S-57 objects sharing a FOID is a source data error the
        // translation must not hide.
        var s101 = new S57ToS101Translator().Translate(Document(
            [Node(1, 474_000_000, -1_226_000_000), Node(2, 474_100_000, -1_226_100_000)],
            [
                Feature(1, S57GeometricPrimitive.Point, ObjlBoylat, [NodeRef(1)], fidn: 9),
                Feature(2, S57GeometricPrimitive.Point, ObjlBoylat, [NodeRef(2)], fidn: 9),
            ]));

        var finding = Assert.Single(Validate(s101).Findings, f => f.RuleId == "S158-101-101_0005");
        Assert.NotNull(finding.Point);
        Assert.Equal(47.41, finding.Point!.Value.Latitude, 6);
        Assert.Equal(-122.61, finding.Point!.Value.Longitude, 6);
    }

    // ── S158-100-100_0024: rings are walked in their encoded orientation

    [Fact]
    public void Area_With_Reversed_Edges_And_Two_Holes_Has_Closed_Rings()
    {
        // Exterior: the square with edge 11 stored the other way round (so the
        // ring walks it in reverse). Two separate triangular holes, each
        // listed with USAG = interior, one of them with a reversed edge too.
        var vectors = new List<S57VectorRecord>
        {
            Node(1, 0, 0), Node(2, 0, 1000), Node(3, 1000, 1000), Node(4, 1000, 0),
            Edge(10, 1, 2), Edge(11, 3, 2), Edge(12, 3, 4), Edge(13, 4, 1),
            Node(5, 100, 100), Node(6, 100, 300), Node(7, 300, 200),
            Edge(20, 5, 6), Edge(21, 6, 7), Edge(22, 7, 5),
            Node(8, 600, 600), Node(9, 600, 800), Node(14, 800, 700),
            Edge(30, 8, 9), Edge(31, 14, 9), Edge(32, 14, 8),
        };
        S57SpatialPointer Hole(int edge, S57Orientation o = S57Orientation.Forward)
            => EdgeRef(edge, o, S57UsageIndicator.Interior);
        var s101 = new S57ToS101Translator().Translate(Document(
            vectors,
            [Feature(1, S57GeometricPrimitive.Area, ObjlDepare,
                [
                    EdgeRef(10), EdgeRef(11, S57Orientation.Reverse), EdgeRef(12), EdgeRef(13),
                    Hole(20), Hole(21), Hole(22),
                    Hole(30), Hole(31, S57Orientation.Reverse), Hole(32),
                ],
                attributes: [Attr(AttlDrval1, "5"), Attr(88, "10")])]));

        var surface = Assert.Single(s101.Surfaces.Values);
        Assert.Equal(3, surface.RingAssociations.Count);

        var report = Validate(s101);
        Assert.DoesNotContain(report.Findings, f => f.RuleId is "S158-100-100_0024" or "S158-100-100_0143");
        // The lone DepthArea has no DataCoverage, so the S-158:101 coverage
        // checks report; the S-158:100 ring and curve checks must pass.
        Assert.DoesNotContain(report.Findings, f => f.RuleId is "S158-100-100_0021" or "S158-100-100_0034" or "S158-100-100_0145"
            or "S158-100-100_0146" or "S158-100-100_0147" or "S158-100-100_0148");
    }
}
