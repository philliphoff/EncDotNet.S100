using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 §3.4 Error checks on S-57 UOC §12
/// and §15 in <see cref="S58Rules"/>: each case changes the conformant
/// <see cref="S58TestCell"/> in one place and asserts the check fires.
/// </summary>
public class S58AidRulesTests
{
    private static S57SpatialPointer[] Square() => [Ptr(11, usage: 1), Ptr(12, usage: 1), Ptr(13, usage: 1), Ptr(14, usage: 1)];

    private static S57SpatialPointer Isolated(int node) => Ptr(node, Rcnm110, orientation: 255);

    private static readonly (ushort, string)[] Buoy = [Attr("BOYSHP", "2"), Attr("CATLAM", "1"), Attr("COLOUR", "3")];

    private static S57ObjectCode Class(string acronym) => (S57ObjectCode)S57ObjectCatalogue.Iho.GetObjectClass(acronym)!.Code;

    // A point feature on isolated node 30 at (40, 40).
    private static S57FeatureRecord At30(S58TestCell cell, S57ObjectCode code, (ushort, string)[] attributes, params S57FeaturePointer[] pointers)
    {
        cell.Set(Node(30, 40, 40, connected: false));
        return cell.Add(code, S57GeometricPrimitive.Point, 2, [Isolated(30)], attributes, pointers);
    }

    private static S57FeatureRecord Light(S58TestCell cell, params (ushort, string)[] attributes)
        => At30(cell, S57ObjectCode.LIGHTS, [Attr("COLOUR", "1"), .. attributes]);

    private static S57FeaturePointer Pointer(S57FeatureRecord to, S57RelationshipIndicator relationship) => new()
    {
        Name = to.LongName ?? throw new InvalidOperationException(),
        Relationship = relationship,
    };

    // A RECTRC from (20, 50) to (80, 50).
    private static S57FeatureRecord Track(S58TestCell cell)
    {
        cell.Vectors.AddRange([Node(35, 20, 50), Node(36, 80, 50), Edge(45, 35, 36)]);
        return cell.Add(S57ObjectCode.RECTRC, S57GeometricPrimitive.Line, 2, [Ptr(45)], [Attr("CATTRK", "1"), Attr("ORIENT", "90")]);
    }

    private static void Aggregate(S58TestCell cell, params S57FeatureRecord[] members)
        => cell.Add(S57ObjectCode.C_AGGR, S57GeometricPrimitive.None, 2, [], featurePointers: [.. members.Select(m => Pointer(m, S57RelationshipIndicator.Peer))]);

    // One attribute each check prohibits on its object class (S-57 UOC §12).
    private static readonly (string CheckId, string ObjectClass, string Attribute)[] Prohibited =
    [
        ("1730", "BCNCAR", "VERDAT"), ("1731", "BCNISD", "VERACC"), ("1732", "BCNLAT", "VERDAT"), ("1733", "BCNSAW", "VERACC"),
        ("1734", "BCNSPP", "VERDAT"), ("1736", "DAYMAR", "VERACC"), ("1737", "BOYCAR", "VERACC"), ("1738", "BOYINB", "VERACC"),
        ("1739", "BOYISD", "VERACC"), ("1740", "BOYLAT", "VERACC"), ("1741", "BOYSPP", "VERACC"), ("1742", "BOYSAW", "VERACC"),
        ("1744", "LITVES", "HORACC"), ("1745", "LITFLT", "VERACC"), ("1746", "TOPMAR", "MARSYS"), ("1747", "RETRFL", "VERDAT"),
        ("1749", "LIGHTS", "VERACC"), ("1760", "RADSTA", "VERDAT"), ("1761", "RADRFL", "VERACC"),
    ];

    private static readonly Dictionary<string, Action<S58TestCell>> Cases = new Dictionary<string, Action<S58TestCell>>
    {
        ["1721"] = c =>
        {
            var reflector = At30(c, S57ObjectCode.RADRFL, []);
            At30(c, S57ObjectCode.BOYLAT, Buoy, Pointer(reflector, S57RelationshipIndicator.Slave));
        },
        ["1728"] = c =>
        {
            c.Area(S57ObjectCode.M_NSYS, 2, Square(), Attr("ORIENT", "0"));
            c.Area(S57ObjectCode.M_NSYS, 2, Square(), Attr("ORIENT", "10"));
        },
        ["1729"] = c => At30(c, S57ObjectCode.BOYLAT, [Attr("BOYSHP", "2"), Attr("CATLAM", "1"), Attr("COLOUR", "4")]),
        ["1735a"] = c => At30(c, S57ObjectCode.BOYLAT, [.. Buoy, Attr("MARSYS", "1")]),
        ["1735b"] = c => Light(c, Attr("MARSYS", "1")),
        ["1750"] = c =>
        {
            var light = Light(c, Attr("HEIGHT", "5"));
            At30(c, S57ObjectCode.BOYLAT, Buoy, Pointer(light, S57RelationshipIndicator.Slave));
        },
        ["1751"] = c => Light(c, Attr("CATLIT", "5"), Attr("ORIENT", "90")),
        ["1752"] = c => Light(c, Attr("LITCHR", "1"), Attr("SIGPER", "5")),
        ["1754"] = c =>
        {
            c.Area(S57ObjectCode.M_VDAT, 2, Square(), Attr("VERDAT", "24"));
            Light(c, Attr("HEIGHT", "10"), Attr("VERDAT", "24"));
        },
        ["1755"] = c => Light(c, Attr("HEIGHT", "10"), Attr("VERDAT", "3")),
        ["1756"] = c => Light(c, Attr("CATLIT", "4"), Attr("ORIENT", "90")),
        ["1757"] = c => Light(c, Attr("CATLIT", "19")),
        ["1758"] = c => Light(c, Attr("CATLIT", "17")),
        ["1759"] = c => At30(c, S57ObjectCode.RDOSTA, [Attr("CATROS", "1"), Attr("ORIENT", "90")]),
        ["1762"] = c => c.Add(S57ObjectCode.RADRFL, S57GeometricPrimitive.Point, 2, [Isolated(21)]),
        ["1777"] = c => Aggregate(c, c.Of(S57ObjectCode.LNDMRK), Feature(99, 9999, S57ObjectCode.LIGHTS, S57GeometricPrimitive.Point, 2, [Isolated(21)])),
        ["1790a"] = c => Light(c, Attr("CATLIT", "1"), Attr("ORIENT", "90"), Attr("SECTR1", "85"), Attr("SECTR2", "95")),
        ["1790b"] = c => Aggregate(c, Light(c, Attr("CATLIT", "1"), Attr("ORIENT", "90")), Track(c)),
        ["1790c"] = c =>
        {
            var light = Light(c, Attr("CATLIT", "1"), Attr("ORIENT", "90"));
            var beacon = At30(c, S57ObjectCode.BCNSPP, [Attr("BCNSHP", "1"), Attr("CATSPM", "27")], Pointer(light, S57RelationshipIndicator.Slave));
            Aggregate(c, beacon, Track(c));
        },
    }
    .Concat(Prohibited.Select(p => KeyValuePair.Create<string, Action<S58TestCell>>(p.CheckId,
        c => At30(c, Class(p.ObjectClass), [Attr(p.Attribute, "1")]))))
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
    public void The_conformant_cell_passes_every_aid_error_check()
    {
        var findings = S58Rules.Default.Run(S58TestCell.Conformant().Build()).Findings
            .Where(f => Cases.ContainsKey(f.RuleId["S58-".Length..]));

        Assert.Empty(findings);
    }

    [Fact]
    public void Every_implemented_uoc_12_and_15_error_has_a_fixture()
    {
        var checks = S58Rules.Default.Rules
            .Select(r => r.SourceCheck?.CheckId)
            .OfType<string>()
            .Where(id => S58Checks.ById[id] is { Section: "3.4", Class: S58CheckClass.Error } check
                && (check.Clause.StartsWith("12.", StringComparison.Ordinal) || check.Clause == "15"));

        Assert.Empty(checks.Except(Cases.Keys));
    }

    [Fact]
    public void Directional_light_with_orientation_passes()
    {
        var cell = S58TestCell.Conformant();
        Light(cell, Attr("CATLIT", "1,4"), Attr("ORIENT", "90"));

        var findings = S58Rules.Default.Run(cell.Build()).Findings;

        Assert.DoesNotContain(findings, f => f.RuleId is "S58-1751" or "S58-1756");
    }

    [Fact]
    public void Emergency_light_with_its_primary_passes()
    {
        var cell = S58TestCell.Conformant();
        Light(cell, Attr("CATLIT", "17"));
        Light(cell, Attr("LITCHR", "2"), Attr("SIGGRP", "(1)"));

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1758");
    }

    // The conformant cell's M_NSYS gives MARSYS 1 (IALA A).
    [Theory]
    [InlineData("1", "3", null, false)] // port, red, IALA A
    [InlineData("1", "3", "2", true)]   // port, red, IALA B
    [InlineData("1", "4", "2", false)]  // port, green, IALA B
    [InlineData("3", "3,4,3", null, false)] // preferred channel to starboard, mainly red, IALA A
    [InlineData("4", "3,4,3", null, true)]
    [InlineData("1", "4", "9", false)]  // no system
    public void Check_1729_takes_the_lateral_colour_from_the_system(string catlam, string colour, string? marsys, bool fires)
    {
        var cell = S58TestCell.Conformant();
        (ushort, string)[] attributes = [Attr("BOYSHP", "2"), Attr("CATLAM", catlam), Attr("COLOUR", colour), .. marsys is null ? Array.Empty<(ushort, string)>() : [Attr("MARSYS", marsys)]];
        At30(cell, S57ObjectCode.BOYLAT, attributes);

        Assert.Equal(fires, S58Rules.Default.Run(cell.Build()).Findings.Any(f => f.RuleId == "S58-1729"));
    }

    [Fact]
    public void Check_1729_checks_the_topmark_and_light_on_the_mark()
    {
        var cell = S58TestCell.Conformant();
        var topmark = At30(cell, S57ObjectCode.TOPMAR, [Attr("TOPSHP", "1"), Attr("COLOUR", "3")]);
        var light = Light(cell, Attr("LITCHR", "2"));
        At30(cell, S57ObjectCode.BOYLAT, Buoy, Pointer(topmark, S57RelationshipIndicator.Slave), Pointer(light, S57RelationshipIndicator.Slave));

        var findings = S58Rules.Default.Run(cell.Build()).Findings.Where(f => f.RuleId == "S58-1729").ToList();

        Assert.Contains(findings, f => f.Message.Contains("cone point up", StringComparison.Ordinal));
        Assert.Contains(findings, f => f.Message.Contains("its light has COLOUR 1; it should be red (3)", StringComparison.Ordinal));
    }

    [Fact]
    public void Check_1729_checks_a_cardinal_mark()
    {
        var cell = S58TestCell.Conformant();
        var topmark = At30(cell, S57ObjectCode.TOPMAR, [Attr("TOPSHP", "14"), Attr("COLOUR", "2")]);
        At30(cell, S57ObjectCode.BOYCAR, [Attr("BOYSHP", "4"), Attr("CATCAM", "1"), Attr("COLOUR", "2,6"), Attr("COLPAT", "1")], Pointer(topmark, S57RelationshipIndicator.Slave));

        var finding = Assert.Single(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1729");
        Assert.Contains("TOPSHP 14", finding.Message, StringComparison.Ordinal);
    }
}
