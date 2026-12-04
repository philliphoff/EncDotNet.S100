using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 §3.1 Error checks in
/// <see cref="S58Rules"/>, with the §3.2 Errors 513 and 555b: each case
/// changes the conformant <see cref="S58TestCell"/> in one place and asserts
/// the check fires.
/// </summary>
public class S58LogicalConsistencyRulesTests
{
    private static readonly (ushort, string)[] Landmark = [Attr("CATLMK", "17"), Attr("CONVIS", "1")];

    private static S57SpatialPointer[] Square() => [Ptr(11, usage: 1), Ptr(12, usage: 1), Ptr(13, usage: 1), Ptr(14, usage: 1)];

    private static S57SpatialPointer Isolated(int node) => Ptr(node, Rcnm110, orientation: 255);

    // A clockwise square of edges 41–44 on nodes 31–34.
    private static S57SpatialPointer[] AddSquare(S58TestCell cell, int x0, int y0, int size, int usage = 1)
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
        return [Ptr(41, usage: usage), Ptr(42, usage: usage), Ptr(43, usage: usage), Ptr(44, usage: usage)];
    }

    // Edge 41 from node 31 at (20, 20) to node 32 at (80, 20), inside the land.
    private static S57SpatialPointer InnerLine(S58TestCell cell)
    {
        cell.Vectors.AddRange([Node(31, 20, 20), Node(32, 80, 20), Edge(41, 31, 32)]);
        return Ptr(41);
    }

    // The land becomes water: a DEPARE (5–10 m) in its place.
    private static void Water(S58TestCell cell)
    {
        cell.Features.Remove(cell.Of(S57ObjectCode.LNDARE));
        cell.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, "5"), (Drval2, "10"));
    }

    private static S57FeatureRecord Light(S58TestCell cell, params (ushort, string)[] attributes)
    {
        cell.Set(Node(30, 40, 40, connected: false));
        return cell.Add(S57ObjectCode.LIGHTS, S57GeometricPrimitive.Point, 2, [Isolated(30)], [Attr("CATLIT", "4"), Attr("COLOUR", "1"), .. attributes]);
    }

    private static void LandmarkWith(S58TestCell cell, params (ushort, string)[] attributes)
        => cell.Replace(S57ObjectCode.LNDMRK, attributes: [.. Landmark, .. attributes]);

    private static S57FeaturePointer Pointer(S57FeatureRecord to, S57RelationshipIndicator relationship) => new()
    {
        Name = to.LongName ?? throw new InvalidOperationException(),
        Relationship = relationship,
    };

    private static S57FeatureRecord Point(int rcid, uint fidn, S57ObjectCode code)
        => Feature(rcid, fidn, code, S57GeometricPrimitive.Point, 2, [Isolated(21)]);

    // A chain of master → slave links through new point features; with loop, the last is master of the first.
    private static void MasterChain(S58TestCell cell, int length, bool loop)
    {
        var features = Enumerable.Range(0, length).Select(i => Point(60 + i, 900 + (uint)i, i == 0 ? S57ObjectCode.BCNSPP : S57ObjectCode.LIGHTS)).ToList();
        for (var i = 0; i < length; i++)
        {
            var next = i + 1 < length ? features[i + 1] : loop ? features[0] : null;
            cell.Features.Add(next is null ? features[i] : features[i] with { FeaturePointers = [Pointer(next, S57RelationshipIndicator.Slave)] });
        }
    }

    private static void Aggregate(S58TestCell cell, params S57FeaturePointer[] pointers)
        => cell.Add(S57ObjectCode.C_AGGR, S57GeometricPrimitive.None, 2, [], featurePointers: pointers);

    private static void Obstruction(S58TestCell cell, S57GeometricPrimitive primitive, IEnumerable<S57SpatialPointer> pointers, string waterLevel)
        => cell.Add(S57ObjectCode.OBSTRN, primitive, 2, pointers, [Attr("WATLEV", waterLevel)]);

    private static readonly Dictionary<string, Action<S58TestCell>> Cases = new()
    {
        ["1"] = c => c.Vectors.Add(Edge(41, 1, 2)),
        ["10a"] = c => c.Replace(S57ObjectCode.LNDMRK, [Ptr(21, Rcnm110, orientation: 1)]),
        ["10b"] = c => c.Replace(S57ObjectCode.LNDMRK, [Ptr(21, Rcnm110, orientation: 255, usage: 1)]),
        ["11"] = c => c.Area(S57ObjectCode.BUAARE, 2, AddSquare(c, 10, 10, 20, usage: 3)),
        ["26b"] = c => LandmarkWith(c, Attr("HEIGHT", "-3")),
        ["46"] = c => LandmarkWith(c, Attr("DATSTA", "20200101"), Attr("DATEND", "20190101")),
        ["47a"] = c => Light(c, Attr("SECTR1", "10")),
        ["47b"] = c => Light(c, Attr("SECTR2", "90")),
        ["48"] = c => c.Area(S57ObjectCode.M_SREL, 2, Square(), Attr("SCVAL1", "50000"), Attr("SCVAL2", "10000")),
        ["49"] = c => c.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, "10"), (Drval2, "5")),
        ["50"] = c =>
        {
            c.Vectors.AddRange([Node(31, 10, 10), Node(32, 90, 10), Edge(41, 31, 32, (50, 1_000_000))]);
            c.Add(S57ObjectCode.NAVLNE, S57GeometricPrimitive.Line, 2, [Ptr(41)], [Attr("CATNAV", "1"), Attr("ORIENT", "90")]);
        },
        ["52a"] = c =>
        {
            Water(c);
            c.Add(S57ObjectCode.LNDELV, S57GeometricPrimitive.Line, 2, [Ptr(12)], [Attr("ELEVAT", "10")]);
        },
        ["52b"] = c =>
        {
            Water(c);
            c.Add(S57ObjectCode.LNDELV, S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("ELEVAT", "10")]);
        },
        ["53a"] = c =>
        {
            Water(c);
            c.Area(S57ObjectCode.SLOGRD, 2, AddSquare(c, 10, 10, 20));
        },
        ["53b"] = c =>
        {
            Water(c);
            c.Add(S57ObjectCode.SLOTOP, S57GeometricPrimitive.Line, 2, [Ptr(12)]);
        },
        ["56"] = c =>
        {
            Water(c);
            c.Add(S57ObjectCode.BUAARE, S57GeometricPrimitive.Point, 2, [Isolated(21)]);
        },
        ["57a"] = Water,
        ["57b"] = c =>
        {
            var line = InnerLine(c);
            c.Add(S57ObjectCode.COALNE, S57GeometricPrimitive.Line, 2, [line]);
            c.Add(S57ObjectCode.SLCONS, S57GeometricPrimitive.Line, 2, [line]);
        },
        ["57c"] = WestLand,
        ["57d"] = c =>
        {
            Water(c);
            c.Replace(S57ObjectCode.COALNE, attributes: [Attr("CATCOA", "7")]);
        },
        ["61a"] = c => Obstruction(c, S57GeometricPrimitive.Line, [InnerLine(c)], "3"),
        ["61b"] = c => Obstruction(c, S57GeometricPrimitive.Point, [Isolated(21)], "3"),
        ["61c"] = c => Obstruction(c, S57GeometricPrimitive.Area, AddSquare(c, 10, 10, 20), "3"),
        ["63"] = c => c.Add(S57ObjectCode.RECTRC, S57GeometricPrimitive.Line, 2, [InnerLine(c)], [Attr("CATTRK", "1"), Attr("ORIENT", "90")]),
        ["67a"] = c => c.Add(S57ObjectCode.LNDMRK, S57GeometricPrimitive.Point, 2, [Isolated(21)], Landmark),
        ["67b"] = c =>
        {
            Aggregate(c, Pointer(c.Of(S57ObjectCode.LNDMRK), S57RelationshipIndicator.Peer), Pointer(c.Of(S57ObjectCode.COALNE), S57RelationshipIndicator.Peer));
            Aggregate(c, Pointer(c.Of(S57ObjectCode.COALNE), S57RelationshipIndicator.Peer), Pointer(c.Of(S57ObjectCode.LNDMRK), S57RelationshipIndicator.Peer));
        },
        ["71b"] = c => c.Replace(S57ObjectCode.COALNE, [Ptr(11, mask: 1)]),
        ["72a"] = c => MasterChain(c, 2, loop: true),
        ["72b"] = c => MasterChain(c, 3, loop: false),
        ["76"] = c => c.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, [InnerLine(c)], [(Valdco, "5")]),
        ["79"] = c =>
        {
            c.Vectors.AddRange([Node(31, 10, 50), Node(32, 90, 50), Node(33, 50, 10), Node(34, 50, 90), Edge(41, 31, 32), Edge(42, 33, 34)]);
            c.Add(S57ObjectCode.FNCLNE, S57GeometricPrimitive.Line, 2, [Ptr(41), Ptr(42)]);
        },
        ["81"] = c => c.Vectors.Insert(1, Sounding(23, 60, 60, 70)),
        ["87"] = c => c.Set(Edge(12, 2, 3, (50, 100), (50, 100))),
        ["93a"] = c => Obstruction(c, S57GeometricPrimitive.Area, AddSquare(c, 10, 10, 20), "4"),
        ["93b"] = c => Obstruction(c, S57GeometricPrimitive.Point, [Isolated(21)], "5"),
        ["93c"] = c => Obstruction(c, S57GeometricPrimitive.Line, [InnerLine(c)], "4"),
        ["95"] = c => c.Comment = "Carte révisée",
        ["96"] = c => c.Add(S57ObjectCode.BCNSPP, S57GeometricPrimitive.Point, 2, [Isolated(21)],
            [Attr("BCNSHP", "1"), Attr("CATSPM", "27")], [Pointer(c.Of(S57ObjectCode.LNDMRK), S57RelationshipIndicator.Peer)]),
        ["97"] = c => LandmarkWith(c, Attr("SURSTA", "20200101"), Attr("SUREND", "20190101")),
        ["98"] = c => c.Add(S57ObjectCode.BCNSPP, S57GeometricPrimitive.Point, 2, [Isolated(21)],
            [Attr("BCNSHP", "1"), Attr("CATSPM", "27")], [Pointer(Point(99, 9999, S57ObjectCode.LIGHTS), S57RelationshipIndicator.Slave)]),
        ["513"] = c =>
        {
            c.Replace(S57ObjectCode.M_QUAL, attributes: [Attr("CATZOC", "2"), Attr("POSACC", "5")]);
            LandmarkWith(c, Attr("POSACC", "5.0"));
        },
        ["555b"] = c => c.Vectors.Add(Node(25, 10, 10, connected: false)),
    };

    // A second LNDARE west of the cell's, sharing edge 11 (the coastline).
    private static void WestLand(S58TestCell cell) => WestLand(cell, condition: null);

    private static void WestLand(S58TestCell cell, string? condition)
    {
        cell.Vectors.AddRange([Node(31, -50, 0), Node(32, -50, 100), Edge(41, 31, 32), Edge(42, 32, 2), Edge(43, 1, 31)]);
        cell.Area(S57ObjectCode.LNDARE, 1, [Ptr(41, usage: 1), Ptr(42, usage: 1), Ptr(11, orientation: 2, usage: 1), Ptr(43, usage: 1)],
            condition is null ? [] : [Attr("CONDTN", condition)]);
    }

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
    public void Every_implemented_structure_error_has_a_fixture()
    {
        var errorChecks = S58Rules.Default.Rules
            .Select(r => r.SourceCheck?.CheckId)
            .OfType<string>()
            .Where(id => S58Checks.ById[id] is { Section: "3.1", Class: S58CheckClass.Error } || id is "513" or "555b");

        Assert.Empty(errorChecks.Except(Cases.Keys));
    }

    [Fact]
    public void Straight_navigation_line_passes()
    {
        var cell = S58TestCell.Conformant();
        cell.Vectors.AddRange([Node(31, 10, 10), Node(32, 90, 10), Edge(41, 31, 32, (50, 10))]);
        cell.Add(S57ObjectCode.NAVLNE, S57GeometricPrimitive.Line, 2, [Ptr(41)], [Attr("CATNAV", "1"), Attr("ORIENT", "90")]);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-50");
    }

    [Fact]
    public void Coastline_against_land_being_reclaimed_passes()
    {
        var cell = S58TestCell.Conformant();
        WestLand(cell, condition: "3");

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-57c");
    }

    [Fact]
    public void Light_sectors_from_0_to_90_pass()
    {
        var cell = S58TestCell.Conformant();
        Light(cell, Attr("SECTR1", "0"), Attr("SECTR2", "90"));

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId is "S58-47a" or "S58-47b");
    }

    [Fact]
    public void Light_sectors_from_0_to_360_are_one_bearing()
    {
        var cell = S58TestCell.Conformant();
        Light(cell, Attr("SECTR1", "0"), Attr("SECTR2", "360"));

        var findings = S58Rules.Default.Run(cell.Build()).Findings;

        Assert.Contains(findings, f => f.RuleId == "S58-47a");
        Assert.Contains(findings, f => f.RuleId == "S58-47b");
    }

    [Fact]
    public void Peer_links_from_a_collection_pass()
    {
        var cell = S58TestCell.Conformant();
        Aggregate(cell, Pointer(cell.Of(S57ObjectCode.LNDMRK), S57RelationshipIndicator.Peer), Pointer(cell.Of(S57ObjectCode.COALNE), S57RelationshipIndicator.Peer));

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-96");
    }

    [Fact]
    public void Data_order_of_an_update_file_is_checked_on_the_file()
    {
        var cell = S58TestCell.Conformant();
        cell.Vectors.Add(Node(25, 10, 10, connected: false));
        var update = cell.Build();
        update = update with { DataSetIdentification = update.DataSetIdentification! with { UpdateNumber = "1" } };

        Assert.DoesNotContain(S58Rules.Default.Run(update).Findings, f => f.RuleId == "S58-555b");
        Assert.Contains(S58Rules.UpdateFileRules.Run(update).Findings, f => f.RuleId == "S58-555b");
    }
}
