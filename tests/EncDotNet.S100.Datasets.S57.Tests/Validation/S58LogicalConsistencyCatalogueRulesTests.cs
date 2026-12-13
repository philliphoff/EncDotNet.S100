using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 §3.4 Error checks that cite logical
/// consistency in <see cref="S58Rules"/>: each case changes the conformant
/// <see cref="S58TestCell"/> in one place and asserts the check fires.
/// </summary>
public class S58LogicalConsistencyCatalogueRulesTests
{
    private static readonly (ushort, string)[] Landmark = [Attr("CATLMK", "17"), Attr("CONVIS", "1")];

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
    private static S57FeatureRecord At30(S58TestCell cell, S57ObjectCode code, (ushort, string)[] attributes, params S57FeaturePointer[] pointers)
    {
        cell.Set(Node(30, 40, 40, connected: false));
        return cell.Add(code, S57GeometricPrimitive.Point, 2, [Isolated(30)], attributes, pointers);
    }

    private static S57FeatureRecord Light(S58TestCell cell, params (ushort, string)[] attributes)
        => At30(cell, S57ObjectCode.LIGHTS, [Attr("COLOUR", "1"), .. attributes]);

    private static S57FeaturePointer Slave(S57FeatureRecord to) => new()
    {
        Name = to.LongName ?? throw new InvalidOperationException(),
        Relationship = S57RelationshipIndicator.Slave,
    };

    private static void SharedTrack(S58TestCell cell, string navigationOrient, string trackOrient)
    {
        cell.Vectors.AddRange([Node(35, 20, 50), Node(36, 80, 50), Edge(45, 35, 36)]);
        cell.Add(S57ObjectCode.NAVLNE, S57GeometricPrimitive.Line, 2, [Ptr(45)], [Attr("CATNAV", "3"), Attr("ORIENT", navigationOrient)]);
        cell.Add(S57ObjectCode.RECTRC, S57GeometricPrimitive.Line, 2, [Ptr(45)], [Attr("CATTRK", "1"), Attr("ORIENT", trackOrient)]);
    }

    private static readonly Dictionary<string, Action<S58TestCell>> Cases = new()
    {
        ["1672"] = c => c.Area(S57ObjectCode.LNDMRK, 2, AddSquare(c, 40, 40, 20), Landmark),
        ["1783a"] = c =>
        {
            Water(c);
            c.Area(S57ObjectCode.OBSTRN, 2, AddSquare(c, 10, 10, 20), Attr("WATLEV", "4"));
        },
        ["1783b"] = c =>
        {
            Water(c);
            c.Area(S57ObjectCode.OBSTRN, 2, AddSquare(c, 10, 10, 20), Attr("WATLEV", "5"));
        },
        ["1785"] = c => c.Replace(S57ObjectCode.LNDMRK, attributes: [.. Landmark, Attr("CONDTN", "4")]),
        ["1787"] = c => SharedTrack(c, "90", "45"),
        ["1793"] = c =>
        {
            var first = Light(c, Attr("LITVIS", "7"));
            var second = Light(c, Attr("LITVIS", "6"));
            At30(c, S57ObjectCode.BCNSPP, [Attr("BCNSHP", "1"), Attr("CATSPM", "27")], Slave(first), Slave(second));
        },
        ["1794"] = c => At30(c, S57ObjectCode.BOYLAT, [Attr("BOYSHP", "2"), Attr("CATLAM", "1")], Slave(Light(c, Attr("CATLIT", "1"), Attr("ORIENT", "90")))),
        ["1809a"] = c =>
        {
            Water(c, drval1: "-2", drval2: "0");
            c.Area(S57ObjectCode.M_SDAT, 2, Square(), Attr("VERDAT", "3"));
        },
        ["1810"] = c => Light(c, Attr("LITCHR", "2"), Attr("SIGGRP", "(1)"), Attr("VALNMR", "15")),
    };

    public static TheoryData<string> CheckIds() => [.. Cases.Keys];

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
    public void The_conformant_cell_passes_every_logical_consistency_error_check()
    {
        var findings = S58Rules.Default.Run(S58TestCell.Conformant().Build()).Findings
            .Where(f => Cases.ContainsKey(f.RuleId["S58-".Length..]));

        Assert.Empty(findings);
    }

    [Fact]
    public void Every_implemented_logical_consistency_error_has_a_fixture()
    {
        var checks = S58Rules.Default.Rules
            .Select(r => r.SourceCheck?.CheckId)
            .OfType<string>()
            .Where(id => S58Checks.ById[id] is { Section: "3.4", Class: S58CheckClass.Error } check
                && (check.Clause.StartsWith("Logical", StringComparison.Ordinal) || check.Clause.StartsWith("Appendix", StringComparison.Ordinal)));

        Assert.Empty(checks.Except(Cases.Keys));
    }

    [Fact]
    public void Reciprocal_track_orientation_passes()
    {
        var cell = S58TestCell.Conformant();
        SharedTrack(cell, "90", "270");

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1787");
    }

    [Fact]
    public void Major_light_on_its_structure_passes()
    {
        var cell = S58TestCell.Conformant();
        var light = Light(cell, Attr("LITCHR", "2"), Attr("SIGGRP", "(1)"), Attr("VALNMR", "15"));
        At30(cell, S57ObjectCode.LNDMRK, [.. Landmark], Slave(light));

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1810");
    }

    [Fact]
    public void Windmill_without_wings_passes()
    {
        var cell = S58TestCell.Conformant();
        cell.Replace(S57ObjectCode.LNDMRK, attributes: [Attr("CATLMK", "18"), Attr("CONVIS", "1"), Attr("CONDTN", "4")]);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1785");
    }
}
