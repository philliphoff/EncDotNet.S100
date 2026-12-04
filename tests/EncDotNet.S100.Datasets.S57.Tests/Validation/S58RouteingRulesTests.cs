using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 §3.4 Error checks on S-57 UOC §7–§11
/// in <see cref="S58Rules"/>: each case changes the conformant
/// <see cref="S58TestCell"/> in one place and asserts the check fires.
/// </summary>
public class S58RouteingRulesTests
{
    private static S57SpatialPointer Isolated(int node) => Ptr(node, Rcnm110, orientation: 255);

    // A clockwise square of edges 41–44 on nodes 31–34, inside the cell.
    private static S57SpatialPointer[] Inland(S58TestCell cell)
    {
        cell.Vectors.AddRange(
        [
            Node(31, 10, 10),
            Node(32, 10, 30),
            Node(33, 30, 30),
            Node(34, 30, 10),
            Edge(41, 31, 32),
            Edge(42, 32, 33),
            Edge(43, 33, 34),
            Edge(44, 34, 31),
        ]);
        return [Ptr(41, usage: 1), Ptr(42, usage: 1), Ptr(43, usage: 1), Ptr(44, usage: 1)];
    }

    // Edge 45 from (20, 50) to (80, 50), clear of the cell's edges.
    private static S57SpatialPointer InnerLine(S58TestCell cell)
    {
        cell.Vectors.AddRange([Node(35, 20, 50), Node(36, 80, 50), Edge(45, 35, 36)]);
        return Ptr(45);
    }

    private static S57ObjectCode Class(string acronym) => (S57ObjectCode)S57ObjectCatalogue.Iho.GetObjectClass(acronym)!.Code;

    private static void Line(S58TestCell cell, S57ObjectCode code, params (ushort, string)[] attributes)
        => cell.Add(code, S57GeometricPrimitive.Line, 2, [InnerLine(cell)], attributes);

    private static void TwoAreas(S58TestCell cell, S57ObjectCode first, S57ObjectCode second)
    {
        var square = Inland(cell);
        cell.Area(first, 2, square);
        cell.Area(second, 2, square);
    }

    // One attribute each check prohibits on its object class (S-57 UOC §7–§11).
    private static readonly (string CheckId, string ObjectClass, string Attribute)[] Prohibited =
    [
        ("1675", "SNDWAV", "VERACC"), ("1678", "RECTRC", "DRVAL2"), ("1691", "DWRTPT", "VERDAT"), ("1695", "DWRTCL", "DRVAL2"),
        ("1697", "RCRTCL", "VERDAT"), ("1698", "TWRTPT", "DRVAL2"), ("1699", "FAIRWY", "VERDAT"), ("1701", "CBLSUB", "VERDAT"),
        ("1708", "PIPSOL", "VERACC"), ("1713", "PIPARE", "CONDTN"), ("1715", "OFSPLF", "VERDAT"), ("1716", "OSPARE", "VERACC"),
        ("1717", "FSHFAC", "VERACC"), ("1718", "MARCUL", "VERDAT"), ("1720", "ICEARE", "VERACC"),
    ];

    private static readonly Dictionary<string, Action<S58TestCell>> Cases = new Dictionary<string, Action<S58TestCell>>
    {
        ["1673a"] = c => c.Add(S57ObjectCode.SBDARE, S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("NATSUR", "4 1")]),
        ["1677"] = c => c.Add(S57ObjectCode.MORFAC, S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("CATMOR", "1"), Attr("BOYSHP", "1")]),
        ["1684"] = c => c.Add(S57ObjectCode.BCNSPP, S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("BCNSHP", "1"), Attr("CATSPM", "17")]),
        ["1685a"] = c => Line(c, S57ObjectCode.TSSBND),
        ["1685b"] = c =>
        {
            var square = Inland(c);
            c.Area(S57ObjectCode.TSEZNE, 2, square);
            c.Area(S57ObjectCode.TSSLPT, 2, square, Attr("ORIENT", "90"));
            c.Add(S57ObjectCode.TSSBND, S57GeometricPrimitive.Line, 2, [Ptr(41)]);
        },
        ["1686"] = c => Line(c, S57ObjectCode.TSELNE),
        ["1687"] = c => c.Area(S57ObjectCode.TSEZNE, 2, Inland(c)),
        ["1688"] = c => c.Area(S57ObjectCode.TSSCRS, 2, Inland(c)),
        ["1689"] = c => TwoAreas(c, S57ObjectCode.TSSCRS, S57ObjectCode.TSEZNE),
        ["1690"] = c => TwoAreas(c, S57ObjectCode.TSSRON, S57ObjectCode.TSEZNE),
        ["1692"] = c => c.Area(S57ObjectCode.DWRTPT, 2, Inland(c), Attr("ORIENT", "90")),
        ["1700"] = c => TwoAreas(c, S57ObjectCode.TESARE, S57ObjectCode.EXEZNE),
        ["1703"] = c => Line(c, S57ObjectCode.CBLSUB, Attr("CATCBL", "3")),
        ["1704"] = c => Line(c, S57ObjectCode.CBLOHD, Attr("VERDAT", "3")),
        ["1706"] = c => Line(c, S57ObjectCode.CBLSUB, Attr("CONDTN", "2")),
        ["1707"] = c => c.Area(S57ObjectCode.CBLARE, 2, Inland(c), Attr("CATCBL", "6")),
        ["1791a"] = c => Line(c, S57ObjectCode.NAVLNE, Attr("CATNAV", "3"), Attr("ORIENT", "90")),
        ["1791b"] = c => Line(c, S57ObjectCode.RECTRC, Attr("CATTRK", "1"), Attr("ORIENT", "90")),
    }
    .Concat(Prohibited.Select(p => KeyValuePair.Create<string, Action<S58TestCell>>(p.CheckId,
        c => c.Add(Class(p.ObjectClass), S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr(p.Attribute, "1")]))))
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
    public void The_conformant_cell_passes_every_routeing_error_check()
    {
        var findings = S58Rules.Default.Run(S58TestCell.Conformant().Build()).Findings
            .Where(f => Cases.ContainsKey(f.RuleId["S58-".Length..]));

        Assert.Empty(findings);
    }

    [Fact]
    public void Every_implemented_uoc_7_to_11_error_has_a_fixture()
    {
        string[] sections = ["7.", "8.", "9.", "10.", "11."];
        var checks = S58Rules.Default.Rules
            .Select(r => r.SourceCheck?.CheckId)
            .OfType<string>()
            .Where(id => S58Checks.ById[id] is { Section: "3.4", Class: S58CheckClass.Error } check
                && sections.Any(s => check.Clause.StartsWith(s, StringComparison.Ordinal))
                && S58Checks.ById[id].Class == S58CheckClass.Error);

        Assert.Empty(checks.Except(Cases.Keys));
    }

    [Fact]
    public void Leading_line_on_its_track_passes()
    {
        var cell = S58TestCell.Conformant();
        var line = InnerLine(cell);
        cell.Add(S57ObjectCode.NAVLNE, S57GeometricPrimitive.Line, 2, [line], [Attr("CATNAV", "3"), Attr("ORIENT", "90")]);
        cell.Add(S57ObjectCode.RECTRC, S57GeometricPrimitive.Line, 2, [line], [Attr("CATTRK", "1"), Attr("ORIENT", "90")]);

        var findings = S58Rules.Default.Run(cell.Build()).Findings;

        Assert.DoesNotContain(findings, f => f.RuleId is "S58-1791a" or "S58-1791b");
    }

    [Fact]
    public void Separation_zone_between_two_lanes_passes()
    {
        var cell = S58TestCell.Conformant();
        var square = Inland(cell);
        cell.Area(S57ObjectCode.TSEZNE, 2, square);
        cell.Area(S57ObjectCode.TSSLPT, 2, [square[0]], Attr("ORIENT", "90"));
        cell.Area(S57ObjectCode.TSSLPT, 2, [square[2]], Attr("ORIENT", "270"));

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1687");
    }

    [Theory]
    [InlineData("4")]
    [InlineData("4,1/2")]
    public void Separated_seabed_natures_pass(string natsur)
    {
        var cell = S58TestCell.Conformant();
        cell.Add(S57ObjectCode.SBDARE, S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("NATSUR", natsur)]);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1673a");
    }
}
