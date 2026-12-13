using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 §3.4 Warning checks on S-57 UOC §2
/// to §5 in <see cref="S58Rules"/>: each case changes the conformant
/// <see cref="S58TestCell"/> in one place and asserts the check fires.
/// </summary>
public class S58CatalogueWarningRulesTests
{
    private static readonly (ushort, string)[] Landmark = [Attr("CATLMK", "17"), Attr("CONVIS", "1")];

    // The checks in this batch: §3.4 Warnings on UOC §2–§5 and 1500a/b.
    private static readonly HashSet<string> Batch =
    [
        "1500a", "1500b", "1516", "1524", "1542", "1548", "1551b", "1563", "1577", "1581", "1589", "1590", "1592", "1595",
        "1599a", "1599b", "1602", "1604", "1606", "1607a", "1607b", "1609", "1614", "1625", "1630", "1644", "1646",
        "1765a", "1765b", "1767", "1770a", "1770b", "1770c", "1771", "1779", "1805", "1808",
    ];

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

    private static void Water(S58TestCell cell, string drval1 = "5", string drval2 = "10")
    {
        cell.Features.Remove(cell.Of(S57ObjectCode.LNDARE));
        cell.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, drval1), (Drval2, drval2));
    }

    // A point feature on isolated node 30 at (40, 40), clear of the landmark.
    private static S57FeatureRecord At30(S58TestCell cell, S57ObjectCode code, params (ushort, string)[] attributes)
    {
        cell.Set(Node(30, 40, 40, connected: false));
        return cell.Add(code, S57GeometricPrimitive.Point, 2, [Isolated(30)], attributes);
    }

    // An area of the class and a SEAARE on the same ring.
    private static void SameAsSea(S58TestCell cell, S57ObjectCode code)
    {
        var ring = AddSquare(cell, 10, 10, 20);
        cell.Area(code, 2, ring);
        cell.Area(S57ObjectCode.SEAARE, 2, ring);
    }

    // A coastline on edge 41 of an area of the class.
    private static void CoastAlong(S58TestCell cell, S57ObjectCode code, params (ushort, string)[] attributes)
    {
        cell.Area(code, 2, AddSquare(cell, 10, 10, 20), attributes);
        cell.Add(S57ObjectCode.COALNE, S57GeometricPrimitive.Line, 2, [Ptr(41)]);
    }

    // The conformant sounding (5 m at (60, 60)) marked deeper than its area's range.
    private static void DeepSounding(S58TestCell cell) => cell.Replace(S57ObjectCode.SOUNDG, attributes: [Attr("EXPSOU", "3")]);

    private static S57AttributeValue Value(string acronym, string value)
        => new() { AttributeCode = S57ObjectCatalogue.Iho.GetAttribute(acronym)!.Code, Value = value };

    private static readonly Dictionary<string, Action<S58TestCell>> Cases = new()
    {
        ["1500a"] = c => c.Area(S57ObjectCode.CBLARE, 2, AddSquare(c, 10, 10, 20)),
        ["1500b"] = c => At30(c, S57ObjectCode.SBDARE, Attr("NATSUR", "4")),
        ["1516"] = c => c.Replace(S57ObjectCode.LNDMRK, attributes: [.. Landmark, Attr("STATUS", "5")]),
        ["1524"] = c => c.Area(S57ObjectCode.M_QUAL, 2, AddSquare(c, 10, 10, 20), Attr("CATZOC", "6"), Attr("DRVAL1", "5")),
        ["1542"] = c =>
        {
            c.Area(S57ObjectCode.M_ACCY, 2, Square(), Attr("POSACC", "10"));
            c.Set(Edge(11, 1, 2) with { Attributes = [Value("POSACC", "10")] });
        },
        ["1548"] = c => c.Replace(S57ObjectCode.LNDMRK, attributes: [.. Landmark, Attr("SORIND", "US,US,graph,Chart 1")]),
        ["1551b"] = c => c.Area(S57ObjectCode.M_CSCL, 2, Square(), Attr("CSCALE", "50000")),
        ["1563"] = c =>
        {
            c.Features.Remove(c.Of(S57ObjectCode.LNDARE));
            c.Area(S57ObjectCode.LAKARE, 2, AddSquare(c, 10, 10, 20));
        },
        ["1577"] = c => SameAsSea(c, S57ObjectCode.DOCARE),
        ["1581"] = c => SameAsSea(c, S57ObjectCode.LOKBSN),
        ["1589"] = c => c.Replace(S57ObjectCode.LNDMRK, attributes: [.. Landmark, Attr("CONDTN", "1")]),
        ["1590"] = c =>
        {
            Water(c);
            At30(c, S57ObjectCode.LNDRGN);
        },
        ["1592"] = c => CoastAlong(c, S57ObjectCode.LNDRGN, Attr("CATLND", "2")),
        ["1595"] = c => c.Add(S57ObjectCode.SLOTOP, S57GeometricPrimitive.Line, 2, [Ptr(11)], [Attr("CATSLO", "6")]),
        ["1599a"] = c => At30(c, S57ObjectCode.RAPIDS),
        ["1599b"] = c =>
        {
            Water(c);
            At30(c, S57ObjectCode.RAPIDS);
        },
        ["1602"] = c => SameAsSea(c, S57ObjectCode.LAKARE),
        ["1604"] = c => CoastAlong(c, S57ObjectCode.LNDRGN, Attr("CATLND", "15")),
        ["1606"] = c => CoastAlong(c, S57ObjectCode.ICEARE, Attr("CATICE", "5")),
        ["1607a"] = c => CoastAlong(c, S57ObjectCode.VEGATN, Attr("CATVEG", "7")),
        ["1607b"] = c => c.Area(S57ObjectCode.VEGATN, 2, AddSquare(c, 10, 10, 20), Attr("CATVEG", "7")),
        ["1609"] = c => SameAsSea(c, S57ObjectCode.CANALS),
        ["1614"] = c =>
        {
            c.Area(S57ObjectCode.TUNNEL, 2, AddSquare(c, 30, 30, 20));
            At30(c, S57ObjectCode.BUISGL, Attr("FUNCTN", "20"));
        },
        ["1625"] = c =>
        {
            var airport = c.Area(S57ObjectCode.AIRARE, 2, AddSquare(c, 10, 10, 20));
            c.Add(S57ObjectCode.C_AGGR, S57GeometricPrimitive.None, 2, [],
                featurePointers: [new S57FeaturePointer { Name = airport.LongName ?? throw new InvalidOperationException(), Relationship = S57RelationshipIndicator.Peer }]);
        },
        ["1630"] = c =>
        {
            c.Area(S57ObjectCode.BUAARE, 2, Square());
            c.Area(S57ObjectCode.LAKARE, 2, AddSquare(c, 10, 10, 20));
        },
        ["1644"] = c => Water(c),
        ["1646"] = c => c.Area(S57ObjectCode.DRGARE, 1, AddSquare(c, 10, 10, 20), (Drval1, "5"), (Drval2, "5")),
        ["1765a"] = c => c.Area(S57ObjectCode.M_ACCY, 2, AddSquare(c, 150, 150, 20), Attr("POSACC", "5")),
        ["1765b"] = c => c.Area(S57ObjectCode.M_ACCY, 2, AddSquare(c, 10, 10, 20), Attr("POSACC", "5")),
        ["1767"] = c =>
        {
            var ring = AddSquare(c, 10, 10, 20);
            c.Area(S57ObjectCode.SBDARE, 2, ring, Attr("WATLEV", "4"));
            c.Area(S57ObjectCode.DEPARE, 1, ring, (Drval1, "-1"), (Drval2, "0"));
            c.Area(S57ObjectCode.DEPARE, 1, ring, (Drval1, "0"), (Drval2, "5"));
        },
        ["1770a"] = c =>
        {
            Water(c);
            DeepSounding(c);
        },
        ["1770b"] = c =>
        {
            c.Area(S57ObjectCode.DRGARE, 1, Square(), (Drval1, "2"), (Drval2, "8"));
            DeepSounding(c);
        },
        ["1770c"] = c =>
        {
            c.Area(S57ObjectCode.DRGARE, 1, Square(), (Drval1, "8"));
            DeepSounding(c);
        },
        ["1771"] = c =>
        {
            var ring = AddSquare(c, 10, 10, 20);
            c.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, ring, [Attr("VALDCO", "10")]);
            c.Area(S57ObjectCode.DEPARE, 1, ring, (Drval1, "5"), (Drval2, "10"));
            c.Area(S57ObjectCode.DEPARE, 1, ring, (Drval1, "0"), (Drval2, "5"));
        },
        ["1779"] = c => c.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, "5"), (Drval2, "5")),
        ["1805"] = c =>
        {
            Water(c);
            c.Area(S57ObjectCode.SMCFAC, 2, AddSquare(c, 10, 10, 20), Attr("CATSCF", "1"));
        },
        ["1808"] = c => c.Area(S57ObjectCode.M_QUAL, 2, AddSquare(c, 10, 10, 20), Attr("CATZOC", "2")),
    };

    public static TheoryData<string> CheckIds() => [.. Cases.Keys.Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(CheckIds))]
    public void Check_fires_on_its_fixture(string checkId)
    {
        var cell = S58TestCell.Conformant();
        Cases[checkId](cell);

        var report = S58Rules.Default.Run(cell.Build());

        var finding = Assert.Single(report.Findings.Where(f => f.RuleId == $"S58-{checkId}").Take(1));
        Assert.Equal(ValidationSeverity.Warning, finding.Severity);
        Assert.False(string.IsNullOrWhiteSpace(finding.Message));
    }

    [Fact]
    public void The_conformant_cell_passes_every_catalogue_warning_check()
    {
        var findings = S58Rules.Default.Run(S58TestCell.Conformant().Build()).Findings
            .Where(f => Cases.ContainsKey(f.RuleId["S58-".Length..]));

        Assert.Empty(findings);
    }

    [Fact]
    public void Every_check_in_the_batch_has_a_fixture()
    {
        var implemented = S58Rules.Default.Rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().ToHashSet();

        Assert.All(Batch, id => Assert.Equal(S58CheckClass.Warning, S58Checks.ById[id].Class));
        Assert.Subset(implemented, Batch);
        Assert.Equal(Batch.Order(), Cases.Keys.Order());
    }

    [Fact]
    public void Contour_with_the_smaller_depth_limit_passes()
    {
        var cell = S58TestCell.Conformant();
        var ring = AddSquare(cell, 10, 10, 20);
        cell.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, ring, [Attr("VALDCO", "5")]);
        cell.Area(S57ObjectCode.DEPARE, 1, ring, (Drval1, "5"), (Drval2, "10"));
        cell.Area(S57ObjectCode.DEPARE, 1, ring, (Drval1, "0"), (Drval2, "5"));

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1771");
    }

    [Fact]
    public void Navigable_inland_water_passes()
    {
        var cell = S58TestCell.Conformant();
        Water(cell);
        cell.Area(S57ObjectCode.RIVERS, 2, AddSquare(cell, 10, 10, 20));

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1563");
    }

    [Fact]
    public void Deep_sounding_below_its_area_passes()
    {
        var cell = S58TestCell.Conformant();
        Water(cell, drval1: "2", drval2: "4");
        DeepSounding(cell);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1770a");
    }
}
