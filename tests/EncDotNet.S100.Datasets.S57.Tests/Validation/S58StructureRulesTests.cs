using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 §3.1 Critical checks in
/// <see cref="S58Rules"/>: each case breaks the conformant
/// <see cref="S58TestCell"/> in one place and asserts the check fires.
/// </summary>
public class S58StructureRulesTests
{
    // Inner square, clockwise: nodes 31–34, edges 41–44.
    private static void AddInnerSquare(S58TestCell cell, int x0 = 25, int y0 = 25, int size = 50, int nodeBase = 31, int edgeBase = 41)
    {
        cell.Vectors.AddRange(
        [
            Node(nodeBase, x0, y0),
            Node(nodeBase + 1, x0, y0 + size),
            Node(nodeBase + 2, x0 + size, y0 + size),
            Node(nodeBase + 3, x0 + size, y0),
            Edge(edgeBase, nodeBase, nodeBase + 1),
            Edge(edgeBase + 1, nodeBase + 1, nodeBase + 2),
            Edge(edgeBase + 2, nodeBase + 2, nodeBase + 3),
            Edge(edgeBase + 3, nodeBase + 3, nodeBase),
        ]);
    }

    // The inner square's edges: clockwise (forward) or counter-clockwise (reversed).
    private static S57SpatialPointer[] InnerRing(int usage, bool clockwise, int edgeBase = 41)
        => clockwise
            ? [Ptr(edgeBase, usage: usage), Ptr(edgeBase + 1, usage: usage), Ptr(edgeBase + 2, usage: usage), Ptr(edgeBase + 3, usage: usage)]
            : [Ptr(edgeBase + 3, orientation: 2, usage: usage), Ptr(edgeBase + 2, orientation: 2, usage: usage), Ptr(edgeBase + 1, orientation: 2, usage: usage), Ptr(edgeBase, orientation: 2, usage: usage)];

    private static S57SpatialPointer[] Square(int usage = 1) => [Ptr(11, usage: usage), Ptr(12, usage: usage), Ptr(13, usage: usage), Ptr(14, usage: usage)];

    private static void AddContour(S58TestCell cell, int edge, (int X, int Y) from, (int X, int Y) to, int nodeBase, string valdco)
    {
        cell.Vectors.AddRange([Node(nodeBase, from.X, from.Y), Node(nodeBase + 1, to.X, to.Y), Edge(edge, nodeBase, nodeBase + 1)]);
        cell.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, [Ptr(edge)], [(Valdco, valdco)]);
    }

    private static readonly Dictionary<string, Action<S58TestCell>> Cases = new()
    {
        ["2"] = c => c.Set(EdgeWith(12, [Vp(3, S57TopologyIndicator.End)])),
        ["3"] = c => c.Vectors.Add(Node(21, 10, 10, connected: false)),
        ["4"] = c => c.Vectors.Add(new S57VectorRecord
        {
            RecordName = new S57RecordName { RecordNameCode = 150, RecordId = 99 },
            VectorPointers = [],
            Coordinates2D = [],
            Soundings = [],
            Attributes = [],
        }),
        ["5"] = c => c.Vectors.Add(Node(0, 10, 10, connected: false)),
        ["7"] = c => c.Features.Add(Feature(50, 900, S57ObjectCode.COALNE, S57GeometricPrimitive.Line, 2, [Ptr(12)], fids: 0)),
        ["8"] = c => c.Replace(S57ObjectCode.LNDMRK, attributes: [(116, "A"), (116, "B")]),
        ["9a"] = c => c.Replace(S57ObjectCode.COALNE, [Ptr(11, orientation: 255)]),
        ["9b"] = c => c.Replace(S57ObjectCode.COALNE, [Ptr(11, usage: 1)]),
        ["9c"] = c => c.Replace(S57ObjectCode.COALNE, [Ptr(11, mask: 3)]),
        ["10c"] = c => c.Replace(S57ObjectCode.LNDMRK, [Ptr(21, Rcnm110, orientation: 255, mask: 1)]),
        ["12"] = c => c.Add(S57ObjectCode.BUAARE, S57GeometricPrimitive.Area, 2, []),
        ["13a"] = c => c.Add(S57ObjectCode.RIVERS, S57GeometricPrimitive.Line, 2, [Ptr(11), Ptr(13), Ptr(12)]),
        ["13b"] = c => c.Add(S57ObjectCode.RIVERS, S57GeometricPrimitive.Line, 2, [Ptr(11), Ptr(13)]),
        ["13c"] = c => c.Add(S57ObjectCode.BUAARE, S57GeometricPrimitive.Area, 2, [Ptr(11, usage: 1), Ptr(13, usage: 1), Ptr(12, usage: 1), Ptr(14, usage: 1)]),
        ["13d"] = c => c.Add(S57ObjectCode.BUAARE, S57GeometricPrimitive.Area, 2, [Ptr(11, usage: 1), Ptr(13, usage: 1)]),
        ["14"] = c =>
        {
            c.Vectors.AddRange([Node(5, 40, 60), Edge(51, 1, 5), Edge(52, 5, 3), Edge(53, 3, 1, (60, 40))]);
            c.Add(S57ObjectCode.BUAARE, S57GeometricPrimitive.Area, 2, [.. Square(), Ptr(51, usage: 2), Ptr(52, usage: 2), Ptr(53, usage: 2)]);
        },
        ["15"] = c => c.Add(S57ObjectCode.BUAARE, S57GeometricPrimitive.Area, 2, [Ptr(11, usage: 1), Ptr(12, usage: 1), Ptr(13, usage: 1)]),
        ["16"] = c => c.Add(S57ObjectCode.BUAARE, S57GeometricPrimitive.Area, 2,
            [Ptr(14, orientation: 2, usage: 1), Ptr(13, orientation: 2, usage: 1), Ptr(12, orientation: 2, usage: 1), Ptr(11, orientation: 2, usage: 1)]),
        ["17"] = c =>
        {
            AddInnerSquare(c);
            c.Add(S57ObjectCode.BUAARE, S57GeometricPrimitive.Area, 2, [.. Square(), .. InnerRing(2, clockwise: true)]);
        },
        ["18a"] = c =>
        {
            AddInnerSquare(c);
            c.Add(S57ObjectCode.BUAARE, S57GeometricPrimitive.Area, 2, [.. Square(), .. InnerRing(1, clockwise: false)]);
        },
        ["18b"] = c =>
        {
            AddInnerSquare(c);
            c.Add(S57ObjectCode.BUAARE, S57GeometricPrimitive.Area, 2, [.. InnerRing(2, clockwise: false), .. Square()]);
        },
        ["18c"] = c =>
        {
            AddInnerSquare(c);
            c.Add(S57ObjectCode.BUAARE, S57GeometricPrimitive.Area, 2, [.. Square(), .. InnerRing(1, clockwise: false)]);
        },
        ["20a"] = c => c.Replace(S57ObjectCode.SOUNDG, [Ptr(11)], S57GeometricPrimitive.Line),
        ["20b"] = c => c.Vectors.Add(Node(99, 10, 10, connected: false)),
        ["21"] = c => c.Set(new S57VectorRecord
        {
            RecordName = new S57RecordName { RecordNameCode = Rcnm120, RecordId = 1 },
            VectorPointers = [Vp(2, S57TopologyIndicator.Beginning)],
            Coordinates2D = [new S57Coordinate2D { X = 0, Y = 0 }],
            Soundings = [],
            Attributes = [],
        }),
        ["22"] = c => c.Set(EdgeWith(12, [Vp(3, S57TopologyIndicator.End), Vp(2, S57TopologyIndicator.Beginning)])),
        ["23"] = c => c.Set(Edge(11, 1, 2) with { ArcCurves = [new S57ArcCurve { Type = (S57ArcCurveType)1 }] }),
        ["24"] = c => c.Replace(S57ObjectCode.SOUNDG, [Ptr(21, Rcnm110, orientation: 255)]),
        ["25a"] = c => c.Set(EdgeWith(12, [Vp(21, S57TopologyIndicator.Beginning, Rcnm110), Vp(3, S57TopologyIndicator.End)])),
        ["25c"] = c => c.Set(EdgeWith(12, [])),
        ["31"] = c => c.Set(Edge(12, 2, 3, (0, 100), (50, 100))),
        ["42"] = c => c.Replace(S57ObjectCode.M_COVR, attributes: [(Catcov, "2")]),
        ["54a"] = c => c.Set(Node(21, 150, 150, connected: false)),
        ["74"] = c =>
        {
            c.Area(S57ObjectCode.DEPARE, 2, Square(), (Drval1, "0"), (Drval2, "5"));
            AddContour(c, 61, (20, 20), (20, 80), 51, "10");
        },
        ["75"] = c =>
        {
            c.Area(S57ObjectCode.DRGARE, 2, Square(), (Drval1, "10"));
            AddContour(c, 61, (20, 20), (20, 80), 51, "5");
        },
        ["77"] = c =>
        {
            AddContour(c, 61, (20, 20), (80, 80), 51, "5");
            AddContour(c, 62, (20, 80), (80, 20), 53, "10");
        },
        ["78"] = c =>
        {
            c.Vectors.AddRange(
            [
                Node(71, 200, 0), Node(72, 300, 100), Node(73, 300, 0), Node(74, 200, 100),
                Edge(81, 71, 72), Edge(82, 72, 73), Edge(83, 73, 74), Edge(84, 74, 71),
            ]);
            c.Add(S57ObjectCode.BUAARE, S57GeometricPrimitive.Area, 2, [Ptr(81, usage: 1), Ptr(82, usage: 1), Ptr(83, usage: 1), Ptr(84, usage: 1)]);
        },
        ["80a"] = c =>
        {
            AddInnerSquare(c);
            AddInnerSquare(c, 40, 40, 20, 35, 45);
            c.Add(S57ObjectCode.BUAARE, S57GeometricPrimitive.Area, 2, [.. Square(), .. InnerRing(2, clockwise: false), .. InnerRing(2, clockwise: false, edgeBase: 45)]);
        },
        ["80b"] = c =>
        {
            AddInnerSquare(c, 200, 200);
            c.Add(S57ObjectCode.BUAARE, S57GeometricPrimitive.Area, 2, [.. Square(), .. InnerRing(2, clockwise: false)]);
        },
        ["80c"] = c =>
        {
            AddInnerSquare(c);
            c.Add(S57ObjectCode.BUAARE, S57GeometricPrimitive.Area, 2,
                [.. InnerRing(1, clockwise: true), Ptr(14, orientation: 2, usage: 2), Ptr(13, orientation: 2, usage: 2), Ptr(12, orientation: 2, usage: 2), Ptr(11, orientation: 2, usage: 2)]);
        },
        ["82"] = c => c.Replace(S57ObjectCode.COALNE, [Ptr(11), Ptr(11)]),
        ["84a"] = c => c.Vectors.Add(Node(99, 10, 10)),
        ["84b"] = c => c.Set(EdgeWith(12, [Vp(21, S57TopologyIndicator.Beginning, Rcnm110), Vp(3, S57TopologyIndicator.End)])),
        ["86"] = c =>
        {
            c.Vectors.Add(Node(23, 40, 40, connected: false));
            c.Replace(S57ObjectCode.LNDMRK, [Ptr(21, Rcnm110, orientation: 255), Ptr(23, Rcnm110, orientation: 255)]);
        },
        ["88a"] = c => c.Replace(S57ObjectCode.LNDARE, [Ptr(11, orientation: 255, usage: 1), Ptr(12, usage: 1), Ptr(13, usage: 1), Ptr(14, usage: 1)]),
        ["88b"] = c => c.Replace(S57ObjectCode.LNDARE, [Ptr(11, usage: 255), Ptr(12, usage: 1), Ptr(13, usage: 1), Ptr(14, usage: 1)]),
        ["88c"] = c => c.Replace(S57ObjectCode.LNDARE, [Ptr(11, usage: 1, mask: 3), Ptr(12, usage: 1), Ptr(13, usage: 1), Ptr(14, usage: 1)]),
        ["89a"] = c =>
        {
            var slave = c.Add(S57ObjectCode.DAYMAR, S57GeometricPrimitive.Point, 2, [Ptr(21, Rcnm110, orientation: 255)]);
            AddMaster(c, slave, slave);
        },
        ["89b"] = c =>
        {
            var slave = c.Add(S57ObjectCode.DAYMAR, S57GeometricPrimitive.Point, 2, [Ptr(21, Rcnm110, orientation: 255)]);
            AddMaster(c, slave);
            AddMaster(c, slave);
        },
        ["99"] = c => c.Set(new S57VectorRecord
        {
            RecordName = new S57RecordName { RecordNameCode = Rcnm110, RecordId = 22 },
            VectorPointers = [],
            Coordinates2D = [],
            Soundings = [.. Enumerable.Range(0, 8251).Select(i => new S57Sounding { X = 60, Y = 60, Depth = 5 })],
            Attributes = [],
        }),
        ["100"] = c => c.Set(Edge(12, 2, 3, [.. Enumerable.Range(0, 12376).Select(i => (1 + (i % 98), 100 + (i % 2)))])),
        ["101"] = c => c.Replace(S57ObjectCode.COALNE, [.. Enumerable.Repeat(Ptr(11), 12376)]),
    };

    private static void AddMaster(S58TestCell cell, params S57FeatureRecord[] slaves)
        => cell.Add(S57ObjectCode.BCNSPP, S57GeometricPrimitive.Point, 2, [Ptr(21, Rcnm110, orientation: 255)],
            featurePointers: slaves.Select(s => new S57FeaturePointer
            {
                Name = s.LongName ?? throw new InvalidOperationException(),
                Relationship = S57RelationshipIndicator.Slave,
            }));

    public static TheoryData<string> CheckIds() => [.. Cases.Keys];

    [Fact]
    public void Conformant_cell_passes_every_check()
    {
        var report = S58Rules.Default.Run(S58TestCell.Conformant().Build());

        Assert.Empty(report.Findings);
    }

    [Theory]
    [MemberData(nameof(CheckIds))]
    public void Check_fires_on_its_fixture(string checkId)
    {
        var cell = S58TestCell.Conformant();
        Cases[checkId](cell);

        var report = S58Rules.Default.Run(cell.Build());

        var finding = Assert.Single(report.Findings.Where(f => f.RuleId == $"S58-{checkId}").Take(1));
        Assert.Equal(ValidationSeverity.Critical, finding.Severity);
        Assert.False(string.IsNullOrWhiteSpace(finding.Message));
    }

    [Fact]
    public void Every_implemented_structure_check_has_a_fixture()
    {
        var structureChecks = S58Rules.Default.Rules
            .Select(r => r.SourceCheck?.CheckId)
            .OfType<string>()
            .Where(id => S58Checks.ById[id] is { Section: "3.1", Class: S58CheckClass.Critical });

        Assert.Empty(structureChecks.Except(Cases.Keys));
    }

    [Fact]
    public void Contours_that_only_touch_at_a_vertex_do_not_cross()
    {
        // Two contours meet at (50, 50) and turn back: they touch, not cross.
        var cell = S58TestCell.Conformant();
        cell.Vectors.AddRange([Node(51, 20, 20), Node(52, 20, 80), Edge(61, 51, 52, (50, 50)), Node(53, 80, 20), Node(54, 80, 80), Edge(62, 53, 54, (50, 50))]);
        cell.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, [Ptr(61)], [(Valdco, "5")]);
        cell.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, [Ptr(62)], [(Valdco, "10")]);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-77");
    }

    [Fact]
    public void Contours_crossing_at_a_shared_vertex_cross()
    {
        var cell = S58TestCell.Conformant();
        cell.Vectors.AddRange([Node(51, 20, 20), Node(52, 80, 80), Edge(61, 51, 52, (50, 50)), Node(53, 20, 80), Node(54, 80, 20), Edge(62, 53, 54, (50, 50))]);
        cell.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, [Ptr(61)], [(Valdco, "5")]);
        cell.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, [Ptr(62)], [(Valdco, "10")]);

        var finding = Assert.Single(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-77");
        Assert.NotNull(finding.Point);
    }

    [Fact]
    public void Out_of_sequence_line_is_reported_once_as_13a_not_13b()
    {
        var cell = S58TestCell.Conformant();
        Cases["13a"](cell);

        var report = S58Rules.Default.Run(cell.Build());

        Assert.Single(report.Findings, f => f.RuleId == "S58-13a");
        Assert.DoesNotContain(report.Findings, f => f.RuleId == "S58-13b");
    }
}
