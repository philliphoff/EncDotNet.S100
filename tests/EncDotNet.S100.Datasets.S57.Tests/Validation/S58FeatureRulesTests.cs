using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 §3.4 Error checks on S-57 UOC §4 in
/// <see cref="S58Rules"/>: each case changes the conformant
/// <see cref="S58TestCell"/> in one place and asserts the check fires.
/// </summary>
public class S58FeatureRulesTests
{
    private static S57SpatialPointer[] Square() => [Ptr(11, usage: 1), Ptr(12, usage: 1), Ptr(13, usage: 1), Ptr(14, usage: 1)];

    private static S57SpatialPointer Isolated(int node) => Ptr(node, Rcnm110, orientation: 255);

    // A clockwise square of edges 41–44 on nodes 31–34.
    private static S57SpatialPointer[] AddSquare(S58TestCell cell, int x0, int y0, int size)
    {
        cell.Vectors.AddRange(
        [
            Node(31, x0, y0),
            Node(32, x0, y0 + size),
            Node(33, x0 + size, y0 + size),
            Node(34, x0 + size, y0),
            Edge(41, 31, 32),
            Edge(42, 32, 33),
            Edge(43, 33, 34),
            Edge(44, 34, 31),
        ]);
        return [Ptr(41, usage: 1), Ptr(42, usage: 1), Ptr(43, usage: 1), Ptr(44, usage: 1)];
    }

    // A square outside the cell's land (and its coverage).
    private static S57SpatialPointer[] Offshore(S58TestCell cell) => AddSquare(cell, 150, 150, 20);

    private static S57SpatialPointer[] Inland(S58TestCell cell) => AddSquare(cell, 10, 10, 20);

    private static void Water(S58TestCell cell)
    {
        cell.Features.Remove(cell.Of(S57ObjectCode.LNDARE));
        cell.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, "5"), (Drval2, "10"));
    }

    // A DEPARE west of the land, sharing edge 11 with it.
    private static void WestWater(S58TestCell cell)
    {
        cell.Vectors.AddRange([Node(31, -50, 0), Node(32, -50, 100), Edge(41, 31, 32), Edge(42, 32, 2), Edge(43, 1, 31)]);
        cell.Area(S57ObjectCode.DEPARE, 1, [Ptr(41, usage: 1), Ptr(42, usage: 1), Ptr(11, orientation: 2, usage: 1), Ptr(43, usage: 1)], (Drval1, "5"), (Drval2, "10"));
    }

    // A bridge across the cell's water from (20, 5) to (20, 50), on a pylon at its south end.
    private static void BridgeOnPylon(S58TestCell cell, string category)
    {
        Water(cell);
        cell.Vectors.AddRange([Node(35, 20, 5), Node(36, 20, 50), Edge(45, 35, 36)]);
        cell.Add(S57ObjectCode.BRIDGE, S57GeometricPrimitive.Line, 2, [Ptr(45)], [Attr("CATBRG", "1")]);
        cell.Add(S57ObjectCode.PYLONS, S57GeometricPrimitive.Point, 2, [Ptr(35, Rcnm120, orientation: 255)], [Attr("CATPYL", category)]);
    }

    private static S57ObjectCode Class(string acronym) => (S57ObjectCode)S57ObjectCatalogue.Iho.GetObjectClass(acronym)!.Code;

    private static void PointWith(S58TestCell cell, string objectClass, string attribute)
        => cell.Add(Class(objectClass), S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr(attribute, "1")]);

    // One attribute each check prohibits on its object class (S-57 UOC §4).
    private static readonly (string CheckId, string ObjectClass, string Attribute)[] Prohibited =
    [
        ("1564", "CTRPNT", "VERDAT"), ("1567", "COALNE", "VERACC"), ("1570", "SLCONS", "VERDAT"), ("1571", "BERTHS", "VERDAT"),
        ("1572", "DRYDOC", "VERDAT"), ("1575", "FLODOC", "VERACC"), ("1582", "GRIDRN", "HORACC"), ("1583", "MORFAC", "VERDAT"),
        ("1585", "PILPNT", "VERACC"), ("1586", "PONTON", "VERACC"), ("1587", "HULKES", "HORACC"), ("1591", "LNDELV", "VERDAT"),
        ("1593", "SLOGRD", "NATCON"), ("1594", "SLOTOP", "NATQUA"), ("1598", "RAPIDS", "VERACC"), ("1600", "WATFAL", "VERACC"),
        ("1601", "LAKARE", "VERDAT"), ("1608", "VEGATN", "VERACC"), ("1610", "RAILWY", "VERACC"), ("1611", "TUNNEL", "BURDEP"),
        ("1616", "DAMCON", "VERDAT"), ("1618", "DYKCON", "VERACC"), ("1626", "AIRARE", "CONVIS"), ("1627", "RUNWAY", "CONVIS"),
        ("1628", "PRDARE", "VERDAT"), ("1629", "BUAARE", "VERACC"), ("1631", "BUISGL", "VERDAT"), ("1632", "SILTNK", "VERACC"),
        ("1633", "LNDMRK", "VERDAT"), ("1634", "FNCLNE", "VERACC"), ("1635", "FORSTC", "VERDAT"), ("1636", "PYLONS", "VERACC"),
    ];

    private static readonly Dictionary<string, Action<S58TestCell>> Cases = new Dictionary<string, Action<S58TestCell>>
    {
        ["1565"] = c => c.Area(S57ObjectCode.LNDARE, 1, Inland(c)),
        ["1566"] = c =>
        {
            var lake = Inland(c);
            c.Area(S57ObjectCode.LAKARE, 2, lake);
            c.Add(S57ObjectCode.COALNE, S57GeometricPrimitive.Line, 2, [lake[0]]);
        },
        ["1568"] = c => c.Area(S57ObjectCode.SLCONS, 2, Offshore(c)),
        ["1569"] = c => c.Area(S57ObjectCode.SLCONS, 2, Inland(c), Attr("WATLEV", "3")),
        ["1573"] = c => c.Area(S57ObjectCode.DRYDOC, 2, Offshore(c)),
        ["1578"] = c => c.Add(S57ObjectCode.GATCON, S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("VERDAT", "3")]),
        ["1580"] = c =>
        {
            c.Set(Node(30, 150, 150, connected: false));
            c.Add(S57ObjectCode.GATCON, S57GeometricPrimitive.Point, 2, [Isolated(30)]);
        },
        ["1584"] = c => c.Area(S57ObjectCode.MORFAC, 2, Offshore(c), Attr("CATMOR", "1"), Attr("WATLEV", "2")),
        ["1597"] = c =>
        {
            c.Area(S57ObjectCode.RIVERS, 2, Square());
            c.Area(S57ObjectCode.SEAARE, 2, Square());
        },
        ["1605"] = c => c.Area(S57ObjectCode.ICEARE, 2, Offshore(c)),
        ["1613"] = c =>
        {
            c.Area(S57ObjectCode.TUNNEL, 2, Square(), Attr("HORCLR", "5"));
            c.Area(S57ObjectCode.CANALS, 2, Inland(c));
        },
        ["1619"] = c => c.Area(S57ObjectCode.DYKCON, 2, Offshore(c)),
        ["1620"] = c =>
        {
            WestWater(c);
            c.Add(S57ObjectCode.DYKCON, S57GeometricPrimitive.Line, 2, [Ptr(11)]);
        },
        ["1623"] = c => BridgeOnPylon(c, "1"),
        ["1637"] = c => c.Area(S57ObjectCode.PYLONS, 2, Offshore(c), Attr("WATLEV", "2")),
        ["1797"] = c => c.Add(S57ObjectCode.BRIDGE, S57GeometricPrimitive.Point, 2, [Isolated(21)]),
    }
    .Concat(Prohibited.Select(p => KeyValuePair.Create<string, Action<S58TestCell>>(p.CheckId, c => PointWith(c, p.ObjectClass, p.Attribute))))
    .ToDictionary();

    public static TheoryData<string> CheckIds() => [.. Cases.Keys.Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(CheckIds))]
    public void Check_fires_on_its_fixture(string checkId)
    {
        var cell = S58TestCell.Conformant();
        Cases[checkId](cell);

        var report = S58Rules.Default.Run(cell.Build());

        var finding = Assert.Single(report.Findings.Where(f => f.RuleId == $"S58-{checkId}").Take(1));
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
        Assert.False(string.IsNullOrWhiteSpace(finding.Message));
    }

    [Fact]
    public void The_conformant_cell_passes_every_feature_error_check()
    {
        var findings = S58Rules.Default.Run(S58TestCell.Conformant().Build()).Findings
            .Where(f => Cases.ContainsKey(f.RuleId["S58-".Length..]));

        Assert.Empty(findings);
    }

    [Fact]
    public void Every_implemented_uoc_4_error_has_a_fixture()
    {
        var uoc4 = S58Rules.Default.Rules
            .Select(r => r.SourceCheck)
            .OfType<ValidationCheckReference>()
            .Where(c => S58Checks.ById[c.CheckId].Class == S58CheckClass.Error && S58Checks.ById[c.CheckId].Section == "3.4"
                && (S58Checks.ById[c.CheckId].Clause.StartsWith("4.", StringComparison.Ordinal) || c.CheckId == "1797")
                // 1677 (UOC §4.6.7.1 and §9.2.4) has its fixture in S58RouteingRulesTests.
                && c.CheckId != "1677")
            .Select(c => c.CheckId);

        Assert.Empty(uoc4.Except(Cases.Keys));
    }

    [Fact]
    public void Bridge_on_a_pier_passes()
    {
        var cell = S58TestCell.Conformant();
        BridgeOnPylon(cell, "5");

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1623");
    }

    [Fact]
    public void Dyke_shoreline_with_a_construction_line_passes()
    {
        var cell = S58TestCell.Conformant();
        WestWater(cell);
        cell.Add(S57ObjectCode.DYKCON, S57GeometricPrimitive.Line, 2, [Ptr(11)]);
        cell.Add(S57ObjectCode.SLCONS, S57GeometricPrimitive.Line, 2, [Ptr(11)]);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1620");
    }

    [Fact]
    public void Radar_conspicuous_cutting_passes()
    {
        var cell = S58TestCell.Conformant();
        cell.Area(S57ObjectCode.SLOGRD, 2, Inland(cell), Attr("CATSLO", "1"), Attr("CONRAD", "1"));

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1797");
    }
}
