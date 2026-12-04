using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 §3.4 Warning checks on S-57 UOC §6
/// to §12 and logical consistency in <see cref="S58Rules"/>: each case
/// changes the conformant <see cref="S58TestCell"/> in one place and
/// asserts the check fires.
/// </summary>
public class S58FeatureWarningRulesTests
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

    // Edge 45 from node 35 (20, 50) to node 36 (80, 50).
    private static S57SpatialPointer[] Crossing(S58TestCell cell)
    {
        cell.Vectors.AddRange([Node(35, 20, 50), Node(36, 80, 50), Edge(45, 35, 36)]);
        return [Ptr(45)];
    }

    private static S57FeatureRecord Line(S58TestCell cell, S57ObjectCode code, params (ushort, string)[] attributes)
        => cell.Add(code, S57GeometricPrimitive.Line, 2, Crossing(cell), attributes);

    private static void Water(S58TestCell cell, string drval1 = "5", string drval2 = "10")
    {
        cell.Features.Remove(cell.Of(S57ObjectCode.LNDARE));
        cell.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, drval1), (Drval2, drval2));
    }

    // A point feature on isolated node 30 at (40, 40), clear of the landmark.
    private static S57FeatureRecord At30(S58TestCell cell, S57ObjectCode code, (ushort, string)[] attributes, params S57FeaturePointer[] pointers)
    {
        cell.Set(Node(30, 40, 40, connected: false));
        return cell.Add(code, S57GeometricPrimitive.Point, 2, [Isolated(30)], attributes, pointers);
    }

    private static S57FeaturePointer Pointer(S57FeatureRecord to, S57RelationshipIndicator relationship) => new()
    {
        Name = to.LongName ?? throw new InvalidOperationException(),
        Relationship = relationship,
    };

    private static S57FeaturePointer Slave(S57FeatureRecord to) => Pointer(to, S57RelationshipIndicator.Slave);

    private static void Aggregate(S58TestCell cell, params S57FeatureRecord[] members)
        => cell.Add(S57ObjectCode.C_AGGR, S57GeometricPrimitive.None, 2, [], featurePointers: [.. members.Select(m => Pointer(m, S57RelationshipIndicator.Peer))]);

    private static S57FeatureRecord Light(S58TestCell cell, params (ushort, string)[] attributes)
        => At30(cell, S57ObjectCode.LIGHTS, [Attr("COLOUR", "1"), .. attributes]);

    private static readonly (ushort, string)[] Beacon = [Attr("BCNSHP", "1"), Attr("CATSPM", "27")];

    private static readonly Dictionary<string, Action<S58TestCell>> Cases = new()
    {
        ["1657"] = c => At30(c, S57ObjectCode.UWTROC, [Attr("VALSOU", "5"), Attr("WATLEV", "4")]),
        ["1663"] = c => At30(c, S57ObjectCode.WRECKS, [Attr("VALSOU", "5"), Attr("WATLEV", "5"), Attr("CATWRK", "2")]),
        ["1668"] = c => At30(c, S57ObjectCode.OBSTRN, [Attr("CATOBS", "1"), Attr("PRODCT", "1")]),
        ["1669"] = c => At30(c, S57ObjectCode.OBSTRN, [Attr("VALSOU", "5"), Attr("WATLEV", "4")]),
        ["1670"] = c =>
        {
            Water(c);
            c.Area(S57ObjectCode.OBSTRN, 2, AddSquare(c, 30, 30, 20), Attr("VALSOU", "3"), Attr("WATLEV", "3"));
            At30(c, S57ObjectCode.OBSTRN, [Attr("VALSOU", "2"), Attr("WATLEV", "3")]);
        },
        ["1671"] = c =>
        {
            c.Area(S57ObjectCode.SBDARE, 2, AddSquare(c, 10, 10, 20), Attr("NATSUR", "4"));
            c.Add(S57ObjectCode.SBDARE, S57GeometricPrimitive.Line, 2, [Ptr(41)], [Attr("NATSUR", "4"), Attr("SORDAT", "20200101")]);
        },
        ["1673b"] = c => At30(c, S57ObjectCode.SBDARE, [Attr("NATSUR", "4,")]),
        ["1673c"] = c => At30(c, S57ObjectCode.SBDARE, [Attr("NATSUR", "4,,1")]),
        ["1673d"] = c => At30(c, S57ObjectCode.SBDARE, [Attr("NATSUR", "4,1"), Attr("NATQUA", "1")]),
        ["1673e"] = c => At30(c, S57ObjectCode.SBDARE, [Attr("NATSUR", "9/4")]),
        ["1674"] = c =>
        {
            Water(c, drval1: "-1", drval2: "0");
            c.Area(S57ObjectCode.SBDARE, 2, AddSquare(c, 10, 10, 20), Attr("NATSUR", "4"));
        },
        ["1682"] = c => Line(c, S57ObjectCode.RECTRC, Attr("CATTRK", "1"), Attr("ORIENT", "90")),
        ["1693"] = c => Aggregate(c, Line(c, S57ObjectCode.DWRTCL, Attr("OBJNAM", "Deep route"), Attr("TRAFIC", "1"))),
        ["1702"] = c => Line(c, S57ObjectCode.CBLSUB, Attr("STATUS", "4"), Attr("CATCBL", "1")),
        ["1709"] = c => Line(c, S57ObjectCode.PIPSOL, Attr("STATUS", "4"), Attr("CATPIP", "2")),
        ["1712"] = c => Line(c, S57ObjectCode.PIPOHD, Attr("STATUS", "4"), Attr("PRODCT", "3")),
        ["1719"] = c => At30(c, S57ObjectCode.MARCUL, [Attr("WATLEV", "4"), Attr("VALSOU", "5")]),
        ["1722a"] = c => Light(c),
        ["1722b"] = c =>
        {
            At30(c, S57ObjectCode.BCNSPP, Beacon);
            At30(c, S57ObjectCode.DAYMAR, [Attr("TOPSHP", "1")]);
        },
        ["1724"] = c => At30(c, S57ObjectCode.BCNSPP, [.. Beacon, Attr("OBJNAM", "Point")], Slave(Light(c, Attr("OBJNAM", "Point")))),
        ["1725"] = c => At30(c, S57ObjectCode.FOGSIG, [Attr("CATFOG", "1")], Slave(Light(c))),
        ["1773"] = c =>
        {
            Water(c);
            At30(c, S57ObjectCode.UWTROC, [Attr("VALSOU", "7"), Attr("EXPSOU", "2"), Attr("WATLEV", "3")]);
        },
        ["1776"] = c => Light(c, Attr("LITCHR", "9"), Attr("SIGGRP", "(1)")),
        ["1778a"] = c => Light(c, Attr("CATLIT", "1"), Attr("SECTR1", "0"), Attr("SECTR2", "30")),
        ["1778b"] = c => Light(c, Attr("CATLIT", "1")),
        ["1780"] = c => At30(c, S57ObjectCode.SBDARE, [Attr("NATSUR", "1"), Attr("NATQUA", "1")]),
        ["1781"] = c => At30(c, S57ObjectCode.LNDMRK, [Attr("CATLMK", "17"), Attr("CONVIS", "1")], Slave(Light(c))),
        ["1784"] = c => c.Set(Edge(11, 1, 2) with { Attributes = [new S57AttributeValue { AttributeCode = S57ObjectCatalogue.Iho.GetAttribute("QUAPOS")!.Code, Value = "" }] }),
        ["1786"] = c =>
        {
            Water(c);
            c.Area(S57ObjectCode.OBSTRN, 2, AddSquare(c, 10, 10, 20), Attr("WATLEV", "2"));
        },
        ["1788"] = c =>
        {
            var line = Crossing(c);
            c.Add(S57ObjectCode.NAVLNE, S57GeometricPrimitive.Line, 2, line, [Attr("CATNAV", "3"), Attr("ORIENT", "90")]);
            c.Add(S57ObjectCode.RECTRC, S57GeometricPrimitive.Line, 2, line, [Attr("CATTRK", "1"), Attr("ORIENT", "90")]);
        },
        ["1799"] = c => Line(c, S57ObjectCode.BRIDGE, Attr("CATBRG", "1"), Attr("VERCCL", "10")),
        ["1800"] = c => Line(c, S57ObjectCode.BRIDGE, Attr("CATBRG", "2"), Attr("VERCLR", "10")),
        ["1803"] = c => At30(c, S57ObjectCode.BCNSPP, [.. Beacon, Attr("SCAMIN", "10000")], Slave(Light(c, Attr("SCAMIN", "20000")))),
        ["1806"] = c =>
        {
            var ring = AddSquare(c, 10, 10, 20);
            c.Area(S57ObjectCode.CTNARE, 2, ring);
            c.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, ring, [Attr("VALDCO", "5")]);
        },
        ["1807"] = c => At30(c, S57ObjectCode.BOYLAT, [Attr("BOYSHP", "2"), Attr("CATLAM", "1")]),
        ["1809b"] = c =>
        {
            Water(c, drval1: "-2", drval2: "0");
            c.Area(S57ObjectCode.M_SDAT, 2, Square(), Attr("VERDAT", "26"));
        },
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
    public void The_conformant_cell_passes_every_feature_warning_check()
    {
        var findings = S58Rules.Default.Run(S58TestCell.Conformant().Build()).Findings
            .Where(f => Cases.ContainsKey(f.RuleId["S58-".Length..]));

        Assert.Empty(findings);
    }

    [Fact]
    public void Every_implemented_section_3_4_warning_has_a_fixture()
    {
        var fixtures = Cases.Keys.Concat(S58CatalogueWarningRulesTests.CheckIds().Select(row => row.Data));
        var checks = S58Rules.Default.Rules
            .Select(r => r.SourceCheck?.CheckId)
            .OfType<string>()
            .Where(id => S58Checks.ById[id] is { Section: "3.4", Class: S58CheckClass.Warning });

        Assert.Empty(checks.Except(fixtures));
    }

    [Fact]
    public void Rock_with_a_listed_combination_passes()
    {
        var cell = S58TestCell.Conformant();
        At30(cell, S57ObjectCode.UWTROC, [Attr("VALSOU", "5"), Attr("WATLEV", "3"), Attr("SOUACC", "1")]);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1657");
    }

    [Fact]
    public void Light_on_its_structure_passes()
    {
        var cell = S58TestCell.Conformant();
        At30(cell, S57ObjectCode.BCNSPP, Beacon, Slave(Light(cell, Attr("LITCHR", "9"), Attr("SIGGRP", "()"))));

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId is "S58-1722a" or "S58-1776");
    }
}
