using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 §3.1 and §3.2 Warning checks in
/// <see cref="S58Rules"/>: each case changes the conformant
/// <see cref="S58TestCell"/> in one place and asserts the check fires.
/// </summary>
public class S58StructureWarningRulesTests
{
    private static readonly (ushort, string)[] Landmark = [Attr("CATLMK", "17"), Attr("CONVIS", "1")];

    private static S57SpatialPointer[] Square() => [Ptr(11, usage: 1), Ptr(12, usage: 1), Ptr(13, usage: 1), Ptr(14, usage: 1)];

    private static S57SpatialPointer Isolated(int node) => Ptr(node, Rcnm110, orientation: 255);

    private static S57ObjectCode Class(string acronym) => (S57ObjectCode)S57ObjectCatalogue.Iho.GetObjectClass(acronym)!.Code;

    // A clockwise square of edges 41–44 on nodes 31–34.
    private static S57SpatialPointer[] AddSquare(S58TestCell cell, int x0, int y0, int size, int mask = 255)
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
        return [Ptr(41, usage: 1, mask: mask), Ptr(42, usage: 1, mask: mask), Ptr(43, usage: 1, mask: mask), Ptr(44, usage: 1, mask: mask)];
    }

    // Edge 45 from node 35 (20, 50) to node 36 (80, 50).
    private static S57SpatialPointer[] Crossing(S58TestCell cell, params (int X, int Y)[] vertices)
    {
        cell.Vectors.AddRange([Node(35, 20, 50), Node(36, 80, 50), Edge(45, 35, 36, vertices)]);
        return [Ptr(45)];
    }

    // Edges 45 (node 35 → 36) and 46 (node 36 → 37), meeting at (50, 70).
    private static void TwoLines(S58TestCell cell, S57ObjectCode code, params (ushort, string)[] attributes)
    {
        cell.Vectors.AddRange([Node(35, 20, 70), Node(36, 50, 70), Node(37, 80, 70), Edge(45, 35, 36), Edge(46, 36, 37)]);
        cell.Add(code, S57GeometricPrimitive.Line, 2, [Ptr(45)], attributes);
        cell.Add(code, S57GeometricPrimitive.Line, 2, [Ptr(46)], attributes);
    }

    private static void Water(S58TestCell cell)
    {
        cell.Features.Remove(cell.Of(S57ObjectCode.LNDARE));
        cell.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, "5"), (Drval2, "10"));
    }

    // A point feature on isolated node 30 at (40, 40), clear of the landmark.
    private static S57FeatureRecord At30(S58TestCell cell, S57ObjectCode code, params (ushort, string)[] attributes)
    {
        cell.Set(Node(30, 40, 40, connected: false));
        return cell.Add(code, S57GeometricPrimitive.Point, 2, [Isolated(30)], attributes);
    }

    // An isolated area (square 41–44) one DEPCNT of VALDCO 5 bounds, with a
    // second contour (VALDCO 2) so the shallowest contour is 2.
    private static void IsolatedArea(S58TestCell cell, string drval1, string drval2)
    {
        var ring = AddSquare(cell, 10, 10, 20);
        cell.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, ring, [Attr("VALDCO", "5")]);
        cell.Area(S57ObjectCode.DEPARE, 1, ring, (Drval1, drval1), (Drval2, drval2));
        cell.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, Crossing(cell), [Attr("VALDCO", "2")]);
    }

    private static string TidalPanel(string id, string orientation, string rate)
        => string.Join(",", [id, "Dover", "HW", .. Enumerable.Repeat($"{orientation},{rate}", 13)]);

    private static readonly Dictionary<string, Action<S58TestCell>> Cases = new()
    {
        ["19"] = c => c.Area(S57ObjectCode.SBDARE, 2, Square()),
        ["40"] = c => TwoLines(c, S57ObjectCode.CBLOHD),
        ["43"] = c => c.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, Crossing(c), [Attr("VALDCO", "5")]),
        ["44a"] = c =>
        {
            c.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, Crossing(c), [Attr("VALDCO", "5")]);
            c.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, "7"), (Drval2, "10"));
        },
        ["44b"] = c =>
        {
            c.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, Crossing(c), [Attr("VALDCO", "5")]);
            c.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, "5"), (Drval2, "8"));
            c.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, "5"), (Drval2, "10"));
        },
        ["44c"] = c => IsolatedArea(c, drval1: "3", drval2: "5"),
        ["44d"] = c =>
        {
            IsolatedArea(c, drval1: "5", drval2: "12");
            c.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, "2"), (Drval2, "20"));
        },
        ["45a"] = c => c.Add(S57ObjectCode.COALNE, S57GeometricPrimitive.Line, 2, [Ptr(11)], [Attr("CATCOA", "1")]),
        ["45b"] = c =>
        {
            var line = Crossing(c);
            c.Add(S57ObjectCode.CBLSUB, S57GeometricPrimitive.Line, 2, line, [Attr("CATCBL", "1")]);
            c.Add(S57ObjectCode.CBLSUB, S57GeometricPrimitive.Line, 2, line, [Attr("CATCBL", "1")]);
        },
        ["51a"] = c => c.Add(S57ObjectCode.SLCONS, S57GeometricPrimitive.Line, 2, [Ptr(11)]),
        ["51b"] = c =>
        {
            c.Area(S57ObjectCode.SLCONS, 2, AddSquare(c, 10, 10, 20));
            c.Add(S57ObjectCode.COALNE, S57GeometricPrimitive.Line, 2, [Ptr(41)]);
        },
        ["54b"] = c =>
        {
            Water(c);
            At30(c, S57ObjectCode.DAYMAR, Attr("TOPSHP", "1"));
        },
        ["54c"] = c =>
        {
            Water(c);
            At30(c, S57ObjectCode.BUISGL, Attr("FUNCTN", "20"));
        },
        ["55"] = c => At30(c, S57ObjectCode.LNDARE),
        ["58"] = c =>
        {
            c.Area(S57ObjectCode.SBDARE, 2, AddSquare(c, 10, 10, 20), Attr("NATSUR", "4"));
            c.Add(S57ObjectCode.SBDARE, S57GeometricPrimitive.Line, 2, [Ptr(41)], [Attr("NATSUR", "4")]);
        },
        ["59"] = c =>
        {
            c.Area(S57ObjectCode.OBSTRN, 2, AddSquare(c, 10, 10, 20));
            c.Add(S57ObjectCode.OBSTRN, S57GeometricPrimitive.Line, 2, [Ptr(41)]);
        },
        ["60"] = c => c.Add(S57ObjectCode.CBLSUB, S57GeometricPrimitive.Line, 2, Crossing(c)),
        ["62"] = c =>
        {
            Water(c);
            c.Area(S57ObjectCode.PONTON, 2, AddSquare(c, 10, 10, 20));
            c.Add(S57ObjectCode.SLCONS, S57GeometricPrimitive.Line, 2, [Ptr(41)]);
        },
        ["64"] = c =>
        {
            c.Area(S57ObjectCode.RESARE, 2, Square(), Attr("RESTRN", "1"));
            c.Area(S57ObjectCode.ACHARE, 2, AddSquare(c, 10, 10, 20), Attr("CATACH", "1"));
        },
        ["65"] = c =>
        {
            At30(c, S57ObjectCode.LIGHTS, Attr("COLOUR", "1"), Attr("LITCHR", "2"), Attr("SIGGRP", "(1)"));
            At30(c, S57ObjectCode.LIGHTS, Attr("COLOUR", "3"), Attr("LITCHR", "2"), Attr("SIGGRP", "(1)"));
        },
        ["71a"] = c => c.Area(S57ObjectCode.SBDARE, 2, AddSquare(c, 10, 10, 20, mask: 1)),
        ["73a"] = c => c.Replace(S57ObjectCode.LNDMRK, attributes: [.. Landmark, Attr("OBJNAM", "Tower ")]),
        ["73b"] = c => c.Replace(S57ObjectCode.LNDMRK, attributes: [Attr("CATLMK", "17, 18"), Attr("CONVIS", "1")]),
        ["83"] = c => c.Vectors.Insert(2, Node(30, 50, 50, connected: false)),
        ["503"] = c =>
        {
            var landmark = c.Of(S57ObjectCode.LNDMRK);
            c.Features.Add(Feature(99, unchecked((uint)landmark.RecordName.FeatureId), S57ObjectCode.LNDMRK, S57GeometricPrimitive.Point, 2, [Isolated(21)], Landmark));
        },
        ["515"] = c => c.Area(S57ObjectCode.SBDARE, 2, [Ptr(11, usage: 3, mask: 1), Ptr(12, usage: 3), Ptr(13, usage: 3), Ptr(14, usage: 3)]),
        ["521a"] = c => c.Add(S57ObjectCode.LNDMRK, S57GeometricPrimitive.Point, 2, [Isolated(21)], [.. Landmark, Attr("OBJNAM", "Tour")], nationalAttributes: [Attr("NOBJNM", "Tour")]),
        ["521b"] = c => c.Add(S57ObjectCode.LNDMRK, S57GeometricPrimitive.Point, 2, [Isolated(21)], [.. Landmark, Attr("INFORM", "Note")], nationalAttributes: [Attr("NINFOM", "Note")]),
        ["521c"] = c => c.Add(S57ObjectCode.PILBOP, S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("PILDST", "Port")], nationalAttributes: [Attr("NPLDST", "Port")]),
        ["521d"] = c => c.Add(S57ObjectCode.LNDMRK, S57GeometricPrimitive.Point, 2, [Isolated(21)], [.. Landmark, Attr("TXTDSC", "GB000001.TXT")], nationalAttributes: [Attr("NTXTDS", "GB000001.TXT")]),
        ["543b"] = c => c.Add(Class("TS_PAD"), S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("TS_TSP", TidalPanel("ST-1", "90", "1.5"))]),
        ["543e"] = c => c.Add(Class("TS_PAD"), S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("TS_TSP", TidalPanel("ST1", "400", "1.5"))]),
        ["543f"] = c => c.Add(Class("TS_PAD"), S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("TS_TSP", TidalPanel("ST1", "90", "25.0"))]),
        ["548c"] = c =>
        {
            c.Vectors.AddRange([Node(37, 200, 100), Node(38, 200, 0), Edge(47, 3, 37), Edge(48, 37, 38), Edge(49, 38, 4)]);
            c.Area(S57ObjectCode.M_COVR, 2, [Ptr(47, usage: 1), Ptr(48, usage: 1), Ptr(49, usage: 1), Ptr(13, orientation: 2, usage: 1)], (Catcov, "1"));
        },
        ["562"] = c => c.Add(S57ObjectCode.NEWOBJ, S57GeometricPrimitive.Point, 2, [Isolated(21)],
            [Attr("CLSNAM", "Buoy park"), Attr("CLSDEF", "Area where buoys are stored"), Attr("INFORM", "Stored buoys"), Attr("SYMINS", "SY(NEWOBJ01)")]),
        ["571"] = c => c.Add(S57ObjectCode.CBLSUB, S57GeometricPrimitive.Line, 2, Crossing(c, (30, 50), (31, 50))),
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
    public void The_conformant_cell_passes_every_structure_warning_check()
    {
        var findings = S58Rules.Default.Run(S58TestCell.Conformant().Build()).Findings
            .Where(f => Cases.ContainsKey(f.RuleId["S58-".Length..]));

        Assert.Empty(findings);
    }

    [Fact]
    public void Every_implemented_section_3_1_and_3_2_warning_has_a_fixture()
    {
        var checks = S58Rules.Default.Rules
            .Select(r => r.SourceCheck?.CheckId)
            .OfType<string>()
            .Where(id => S58Checks.ById[id] is { Section: "3.1" or "3.2", Class: S58CheckClass.Warning });

        Assert.Empty(checks.Except(Cases.Keys));
    }

    [Fact]
    public void Lines_meeting_at_a_junction_pass()
    {
        var cell = S58TestCell.Conformant();
        TwoLines(cell, S57ObjectCode.CBLOHD);
        cell.Vectors.AddRange([Node(38, 50, 90), Edge(47, 36, 38)]);
        cell.Add(S57ObjectCode.CBLOHD, S57GeometricPrimitive.Line, 2, [Ptr(47)], [Attr("VERCLR", "20")]);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-40");
    }

    [Fact]
    public void Prohibited_area_inside_an_anchorage_passes()
    {
        var cell = S58TestCell.Conformant();
        cell.Area(S57ObjectCode.ACHARE, 2, Square(), Attr("CATACH", "1"));
        cell.Area(S57ObjectCode.RESARE, 2, AddSquare(cell, 10, 10, 20), Attr("RESTRN", "1"));

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-64");
    }

    [Fact]
    public void Coincident_lights_with_separate_sectors_pass()
    {
        var cell = S58TestCell.Conformant();
        At30(cell, S57ObjectCode.LIGHTS, Attr("COLOUR", "1"), Attr("LITCHR", "2"), Attr("SECTR1", "0"), Attr("SECTR2", "90"));
        At30(cell, S57ObjectCode.LIGHTS, Attr("COLOUR", "3"), Attr("LITCHR", "2"), Attr("SECTR1", "90"), Attr("SECTR2", "180"));

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-65");
    }

    [Fact]
    public void Depth_area_limits_on_contours_pass()
    {
        var cell = S58TestCell.Conformant();
        cell.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, Crossing(cell), [Attr("VALDCO", "5")]);
        cell.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, "5"), (Drval2, "10"));

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId is "S58-44a" or "S58-44b");
    }
}
