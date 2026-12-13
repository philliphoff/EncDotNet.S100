using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 §3.4 Error checks on S-57 UOC §5 and
/// §6 in <see cref="S58Rules"/>: each case changes the conformant
/// <see cref="S58TestCell"/> in one place and asserts the check fires.
/// </summary>
public class S58DepthRulesTests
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

    // The land becomes a DEPARE; the cell's sounding (5 m) lies in it.
    private static void Water(S58TestCell cell, string drval1 = "5", string drval2 = "10")
    {
        cell.Features.Remove(cell.Of(S57ObjectCode.LNDARE));
        cell.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, drval1), (Drval2, drval2));
    }

    // A DRGARE around node 21 at (50, 50).
    private static void Dredged(S58TestCell cell, params (ushort, string)[] attributes)
    {
        Water(cell);
        cell.Area(S57ObjectCode.DRGARE, 1, AddSquare(cell, 40, 40, 20), attributes);
    }

    private static void Hazard(S58TestCell cell, S57ObjectCode code, string valsou, string? expsou = null)
        => cell.Add(code, S57GeometricPrimitive.Point, 2, [Isolated(21)],
            expsou is null ? [Attr("VALSOU", valsou)] : [Attr("VALSOU", valsou), Attr("EXPSOU", expsou)]);

    private static void Quality(S58TestCell cell, params (ushort, string)[] attributes)
        => cell.Replace(S57ObjectCode.M_QUAL, attributes: [Attr("CATZOC", "2"), .. attributes]);

    private static S57ObjectCode Class(string acronym) => (S57ObjectCode)S57ObjectCatalogue.Iho.GetObjectClass(acronym)!.Code;

    // One attribute each check prohibits on its object class (S-57 UOC §5, §6).
    private static readonly (string CheckId, string ObjectClass, string Attribute)[] Prohibited =
    [
        ("1639", "DEPCNT", "VERDAT"), ("1640", "SOUNDG", "VERDAT"), ("1642", "DEPARE", "SOUACC"), ("1647", "DRGARE", "VERDAT"),
        ("1650", "SWPARE", "VERDAT"), ("1656", "UWTROC", "VERDAT"), ("1658", "WRECKS", "VERLEN"), ("1664", "OBSTRN", "VERACC"),
    ];

    // The EXPSOU checks, by object class: within range in a DEPARE and a
    // DRGARE, shoaler, and deeper than a DEPARE, a DRGARE range and a DRGARE
    // depth. UWTROC has no shoaler check (1773 is a Warning).
    private static readonly (S57ObjectCode Code, string Within, string WithinDredged, string? Shoaler, string Deeper, string DeeperRange, string DeeperDepth)[] Hazards =
    [
        (S57ObjectCode.WRECKS, "1659a", "1659b", "1660", "1661a", "1661b", "1661c"),
        (S57ObjectCode.OBSTRN, "1665a", "1665b", "1666", "1667a", "1667b", "1667c"),
        (S57ObjectCode.UWTROC, "1772a", "1772b", null, "1774a", "1774b", "1774c"),
    ];

    private static IEnumerable<KeyValuePair<string, Action<S58TestCell>>> HazardCases()
    {
        foreach (var h in Hazards)
        {
            yield return new(h.Within, c => { Water(c); Hazard(c, h.Code, "3"); });
            yield return new(h.WithinDredged, c => { Dredged(c, (Drval1, "5"), (Drval2, "10")); Hazard(c, h.Code, "3"); });
            if (h.Shoaler is { } shoaler) yield return new(shoaler, c => { Water(c); Hazard(c, h.Code, "7", "2"); });
            yield return new(h.Deeper, c => { Water(c); Hazard(c, h.Code, "8", "3"); });
            yield return new(h.DeeperRange, c => { Dredged(c, (Drval1, "5"), (Drval2, "10")); Hazard(c, h.Code, "8", "3"); });
            yield return new(h.DeeperDepth, c => { Dredged(c, (Drval1, "5")); Hazard(c, h.Code, "4", "3"); });
        }
    }

    private static readonly Dictionary<string, Action<S58TestCell>> Cases = new Dictionary<string, Action<S58TestCell>>
    {
        ["1641"] = c => c.Add(S57ObjectCode.UWTROC, S57GeometricPrimitive.Point, 2, [Isolated(22)], [Attr("WATLEV", "3")]),
        ["1649"] = c =>
        {
            Quality(c, Attr("SOUACC", "0.5"));
            c.Area(S57ObjectCode.DRGARE, 2, AddSquare(c, 10, 10, 20), (Drval1, "5"), Attr("SOUACC", "1"));
        },
        ["1652"] = c =>
        {
            Quality(c, (Drval1, "12"));
            c.Area(S57ObjectCode.SWPARE, 2, Square(), (Drval1, "10"));
        },
        ["1653"] = c =>
        {
            Quality(c, Attr("SOUACC", "0.5"));
            c.Area(S57ObjectCode.SWPARE, 2, AddSquare(c, 10, 10, 20), (Drval1, "10"), Attr("SOUACC", "0.5"));
        },
        ["1654"] = c => c.Area(S57ObjectCode.SWPARE, 2, AddSquare(c, 10, 10, 20), (Drval1, "10"), Attr("TECSOU", "1")),
        ["1655"] = c =>
        {
            Quality(c, Attr("POSACC", "5"));
            c.Area(S57ObjectCode.SWPARE, 2, Square(), (Drval1, "10"));
        },
        ["1768a"] = c => Water(c),
        ["1768b"] = c => Water(c, drval1: "6"),
        ["1782"] = c =>
        {
            c.Area(S57ObjectCode.SWPARE, 2, Square(), (Drval1, "10"));
            c.Area(S57ObjectCode.SWPARE, 2, Square(), (Drval1, "12"));
        },
    }
    .Concat(Prohibited.Select(p => KeyValuePair.Create<string, Action<S58TestCell>>(p.CheckId,
        c => c.Add(Class(p.ObjectClass), S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr(p.Attribute, "1")]))))
    .Concat(HazardCases())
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
    public void The_conformant_cell_passes_every_depth_error_check()
    {
        var findings = S58Rules.Default.Run(S58TestCell.Conformant().Build()).Findings
            .Where(f => Cases.ContainsKey(f.RuleId["S58-".Length..]));

        Assert.Empty(findings);
    }

    [Fact]
    public void Every_implemented_uoc_5_and_6_error_has_a_fixture()
    {
        var checks = S58Rules.Default.Rules
            .Select(r => r.SourceCheck?.CheckId)
            .OfType<string>()
            .Where(id => S58Checks.ById[id] is { Section: "3.4", Class: S58CheckClass.Error } check
                && (check.Clause.StartsWith("5.", StringComparison.Ordinal) || check.Clause.StartsWith("6.", StringComparison.Ordinal)));

        Assert.Empty(checks.Except(Cases.Keys));
    }

    [Fact]
    public void Hazard_within_its_depth_range_passes()
    {
        var cell = S58TestCell.Conformant();
        Water(cell);
        Hazard(cell, S57ObjectCode.WRECKS, "7");

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1659a");
    }

    [Fact]
    public void Hazard_deeper_than_its_depth_area_passes()
    {
        var cell = S58TestCell.Conformant();
        Water(cell);
        Hazard(cell, S57ObjectCode.OBSTRN, "12", "3");

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1667a");
    }

    [Fact]
    public void Sounding_on_the_minimum_of_an_isolated_shallow_area_passes()
    {
        var cell = S58TestCell.Conformant();
        Water(cell);
        cell.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, [Ptr(11), Ptr(12), Ptr(13), Ptr(14)], [(Valdco, "5")]);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1768a");
    }
}
