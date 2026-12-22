using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 §3.2 Error checks in
/// <see cref="S58Rules"/>: each case changes the conformant
/// <see cref="S58TestCell"/> in one place and asserts the check fires.
/// </summary>
public class S58ProductSpecificationRulesTests
{
    private static readonly (ushort, string)[] Landmark = [Attr("CATLMK", "17"), Attr("CONVIS", "1")];

    private static readonly (ushort, string)[] Beacon = [Attr("BCNSHP", "1"), Attr("CATSPM", "27")];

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

    // M_QUAL shrinks to a 20 × 20 square in the cell's south-west.
    private static void SmallQuality(S58TestCell cell)
        => cell.Replace(S57ObjectCode.M_QUAL, pointers: AddSquare(cell, 10, 10, 20));

    // A light on new isolated node 30 at (40, 40).
    private static S57FeatureRecord Light(S58TestCell cell, params (ushort, string)[] attributes)
    {
        cell.Set(Node(30, 40, 40, connected: false));
        return cell.Add(S57ObjectCode.LIGHTS, S57GeometricPrimitive.Point, 2, [Isolated(30)], [Attr("CATLIT", "4"), Attr("COLOUR", "1"), .. attributes]);
    }

    private static void Master(S58TestCell cell, S57ObjectCode code, S57GeometricPrimitive primitive, IEnumerable<S57SpatialPointer> pointers, S57FeatureRecord slave)
        => cell.Add(code, primitive, 2, pointers, featurePointers: [Pointer(slave, S57RelationshipIndicator.Slave)]);

    private static S57FeaturePointer Pointer(S57FeatureRecord to, S57RelationshipIndicator relationship) => new()
    {
        Name = to.LongName ?? throw new InvalidOperationException(),
        Relationship = relationship,
    };

    private static void Aggregate(S58TestCell cell, S57GeometricPrimitive primitive, params S57FeaturePointer[] pointers)
        => cell.Add(S57ObjectCode.C_AGGR, primitive, 2, [], featurePointers: pointers);

    private static void LandmarkWith(S58TestCell cell, params (ushort, string)[] attributes)
        => cell.Replace(S57ObjectCode.LNDMRK, attributes: [.. Landmark, .. attributes]);

    [Fact]
    public void Attribute_findings_name_the_class_and_attribute_and_have_a_location()
    {
        var cell = Conformant();
        cell.Replace(S57ObjectCode.M_QUAL, attributes: [Attr("CATZOC", "")]);

        var report = S58Rules.Default.Run(cell.Build());

        var finding = Assert.Single(report.Findings, f => f.RuleId == "S58-509");
        Assert.Equal("M_QUAL", finding.FeatureType);
        Assert.Equal("CATZOC", finding.Attribute);
        Assert.NotNull(finding.RelatedFeatureId);
        Assert.True(finding.Point is not null || finding.BoundingBox is not null);
        var rule = Assert.Single(report.Rules, r => r.RuleId == "S58-509");
        Assert.NotEmpty(rule.Description);
        Assert.Equal("509", rule.SourceCheck?.CheckId);
    }

    private static void NationalOnLandmark(S58TestCell cell, string acronym)
    {
        cell.Features.Remove(cell.Of(S57ObjectCode.LNDMRK));
        cell.Add(S57ObjectCode.LNDMRK, S57GeometricPrimitive.Point, 2, [Isolated(21)], Landmark, nationalAttributes: [Attr(acronym, "Texte")]);
    }

    private static string TidalPanel(string station, string name, string level)
        => string.Join(",", [station, name, level, .. Enumerable.Repeat("1", 26)]);

    private static S57ObjectCode Class(string acronym) => (S57ObjectCode)S57ObjectCatalogue.Iho.GetObjectClass(acronym)!.Code;

    private static readonly Dictionary<string, Action<S58TestCell>> Cases = new()
    {
        ["501"] = c => c.Area(S57ObjectCode.M_COVR, 2, AddSquare(c, 100, 0, 50), (Catcov, "2")),
        ["508a"] = c => c.Add(S57ObjectCode.BCNSPP, S57GeometricPrimitive.Point, 2, [Isolated(21)], [.. Beacon, Attr("COLOUR", "1,3")]),
        ["508b"] = c => c.Add(S57ObjectCode.BCNSPP, S57GeometricPrimitive.Point, 2, [Isolated(21)], [.. Beacon, Attr("COLOUR", "1"), Attr("COLPAT", "1")]),
        ["509"] = c => c.Replace(S57ObjectCode.M_QUAL, attributes: [Attr("CATZOC", "")]),
        ["512"] = c => LandmarkWith(c, Attr("HEIGHT", "020.50")),
        ["516a"] = c => Master(c, S57ObjectCode.BCNSPP, S57GeometricPrimitive.Point, [Isolated(21)], Light(c)),
        ["516b"] = c => Master(c, S57ObjectCode.FNCLNE, S57GeometricPrimitive.Line, [Ptr(12)], Light(c)),
        ["516c"] = c => Master(c, Class("BUISGL"), S57GeometricPrimitive.Area, AddSquare(c, 5, 5, 20), Light(c)),
        ["517a"] = c => Aggregate(c, S57GeometricPrimitive.None, Pointer(c.Of(S57ObjectCode.LNDMRK), S57RelationshipIndicator.Peer)),
        ["517b"] = c =>
        {
            var self = Feature(99, 9999, S57ObjectCode.C_AGGR, S57GeometricPrimitive.None, 2, []);
            c.Features.Add(Feature(99, 9999, S57ObjectCode.C_AGGR, S57GeometricPrimitive.None, 2, [], featurePointers:
                [Pointer(self, S57RelationshipIndicator.Peer), Pointer(c.Of(S57ObjectCode.LNDMRK), S57RelationshipIndicator.Peer)]));
        },
        ["517c"] = c => Aggregate(c, S57GeometricPrimitive.Point,
            Pointer(c.Of(S57ObjectCode.LNDMRK), S57RelationshipIndicator.Peer), Pointer(c.Of(S57ObjectCode.COALNE), S57RelationshipIndicator.Peer)),
        ["517e"] = c => Aggregate(c, S57GeometricPrimitive.None,
            Pointer(c.Of(S57ObjectCode.LNDMRK), S57RelationshipIndicator.Slave), Pointer(c.Of(S57ObjectCode.COALNE), S57RelationshipIndicator.Peer)),
        ["517f"] = c => Aggregate(c, S57GeometricPrimitive.None,
            Pointer(c.Of(S57ObjectCode.LNDMRK), S57RelationshipIndicator.Peer), Pointer(c.Of(S57ObjectCode.LNDMRK), S57RelationshipIndicator.Peer)),
        ["520a"] = c => c.AttfLexicalLevel = 2,
        ["520b"] = c => c.NatfLexicalLevel = 3,
        ["520d"] = c => LandmarkWith(c, Attr("OBJNAM", "Tower Ω")),
        ["520e"] = c =>
        {
            c.AttfLexicalLevel = 0;
            LandmarkWith(c, Attr("OBJNAM", "Tour é"));
        },
        ["522"] = c => NationalOnLandmark(c, "NOBJNM"),
        ["541b"] = c => Light(c, Attr("LITCHR", "2"), Attr("SIGGRP", "2")),
        ["542"] = c => c.Add(S57ObjectCode.FOGSIG, S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("CATFOG", "1"), Attr("SIGGRP", "2")]),
        ["543a"] = c => c.Add(Class("TS_PAD"), S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("TS_TSP", "ST1,Dover,HW")]),
        ["543c"] = c => c.Add(Class("TS_PAD"), S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("TS_TSP", TidalPanel("ST1", "123", "HW"))]),
        ["543d"] = c => c.Add(Class("TS_PAD"), S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("TS_TSP", TidalPanel("ST1", "Dover", "MW"))]),
        ["549"] = c =>
        {
            c.Features.Remove(c.Of(S57ObjectCode.LNDARE));
            c.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, "5"), (Drval2, "10"));
            SmallQuality(c);
        },
        ["550"] = c =>
        {
            c.Features.Remove(c.Of(S57ObjectCode.LNDARE));
            c.Area(S57ObjectCode.UNSARE, 1, Square());
            SmallQuality(c);
        },
        ["551b"] = c => LandmarkWith(c, Attr("OBJNAM", "Tower\u007f")),
        ["557"] = c => Light(c, Attr("SIGSEQ", "1.0+(2.0")),
        ["558"] = c => Light(c, Attr("SIGSEQ", "1.0+(2.0)"), Attr("SIGPER", "5")),
        ["559a"] = c => LandmarkWith(c, Attr("STATUS", "1,7")),
        ["559b"] = c => LandmarkWith(c, Attr("STATUS", "3,4")),
        ["559c"] = c => LandmarkWith(c, Attr("STATUS", "4,9")),
        ["559d"] = c => LandmarkWith(c, Attr("STATUS", "5,11")),
        ["559e"] = c => LandmarkWith(c, Attr("STATUS", "9,11")),
        ["559f"] = c => LandmarkWith(c, Attr("STATUS", "16,17")),
        ["559g"] = c => LandmarkWith(c, Attr("STATUS", "8,14")),
        ["567"] = c => LandmarkWith(c, Attr("FUNCTN", "20,20")),
        ["568"] = c => LandmarkWith(c, Attr("PERSTA", "--0401"), Attr("PEREND", "--0401")),
        ["569"] = c => LandmarkWith(c, Attr("PERSTA", "--0401")),
        ["570"] = c => LandmarkWith(c, Attr("PEREND", "--1031")),
        ["572"] = c => NationalOnLandmark(c, "NINFOM"),
        ["573"] = c => NationalOnLandmark(c, "NPLDST"),
        ["574"] = c => NationalOnLandmark(c, "NTXTDS"),
        ["576"] = c => c.Area(S57ObjectCode.M_QUAL, 2, Square(), Attr("CATZOC", "2")),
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
    public void The_conformant_cell_passes_every_product_specification_error_check()
    {
        var findings = S58Rules.Default.Run(S58TestCell.Conformant().Build()).Findings
            .Where(f => Cases.ContainsKey(f.RuleId["S58-".Length..]));

        Assert.Empty(findings);
    }

    [Fact]
    public void Every_implemented_product_specification_error_has_a_fixture()
    {
        var errorChecks = S58Rules.Default.Rules
            .Select(r => r.SourceCheck?.CheckId)
            .OfType<string>()
            .Where(id => S58Checks.ById[id] is { Section: "3.2", Class: S58CheckClass.Error })
            // 513 and 555b have their fixtures in S58LogicalConsistencyRulesTests.
            .Where(id => id is not ("513" or "555b"));

        Assert.Empty(errorChecks.Except(Cases.Keys));
    }

    [Theory]
    [InlineData("0.5")]
    [InlineData("10")]
    [InlineData("-2.5")]
    [InlineData("0")]
    public void Significant_zeros_are_not_padding(string height)
    {
        var cell = S58TestCell.Conformant();
        LandmarkWith(cell, Attr("HEIGHT", height));

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-512");
    }

    [Fact]
    public void Light_category_may_be_empty()
    {
        // S-58 limits 509's LIGHTS row to air obstruction and fog detector lights.
        var cell = S58TestCell.Conformant();
        cell.Set(Node(30, 40, 40, connected: false));
        cell.Add(S57ObjectCode.LIGHTS, S57GeometricPrimitive.Point, 2, [Isolated(30)], [Attr("CATLIT", ""), Attr("COLOUR", "1")]);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-509");
    }

    [Fact]
    public void One_of_the_alternative_attributes_is_enough()
    {
        var cell = S58TestCell.Conformant();
        cell.Replace(S57ObjectCode.M_NSYS, attributes: [Attr("MARSYS", "1"), Attr("ORIENT", "")]);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-509");
    }

    [Fact]
    public void Seabed_colours_need_no_pattern()
    {
        var cell = S58TestCell.Conformant();
        cell.Add(S57ObjectCode.SBDARE, S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("NATSUR", "4,1"), Attr("COLOUR", "7,8")]);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-508a");
    }

    [Theory]
    [InlineData("02.0+(03.0)", "5")]
    [InlineData("0.5+(1.0),0.5+(3.0)", "5")]
    [InlineData("1+(2)", "3.0")]
    public void Matching_signal_sequences_pass(string sequence, string period)
    {
        var cell = S58TestCell.Conformant();
        Light(cell, Attr("SIGSEQ", sequence), Attr("SIGPER", period));

        var findings = S58Rules.Default.Run(cell.Build()).Findings;

        Assert.DoesNotContain(findings, f => f.RuleId is "S58-557" or "S58-558");
    }

    [Fact]
    public void A_slave_on_its_line_master_passes()
    {
        var cell = S58TestCell.Conformant();
        cell.Set(Node(30, 40, 100, connected: false));
        var light = cell.Add(S57ObjectCode.LIGHTS, S57GeometricPrimitive.Point, 2, [Isolated(30)], [Attr("CATLIT", "4"), Attr("COLOUR", "1")]);
        Master(cell, S57ObjectCode.FNCLNE, S57GeometricPrimitive.Line, [Ptr(12)], light);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-516b");
    }

    [Fact]
    public void A_complete_tidal_stream_panel_passes()
    {
        var cell = S58TestCell.Conformant();
        cell.Add(Class("TS_PAD"), S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("TS_TSP", TidalPanel("ST1", "Le Havre", "HW"))]);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId.StartsWith("S58-543", StringComparison.Ordinal));
    }
}
