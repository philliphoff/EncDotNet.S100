using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 §3.4 Error checks on S-57 UOC §2 and
/// §3 in <see cref="S58Rules"/>: each case changes the conformant
/// <see cref="S58TestCell"/> in one place and asserts the check fires.
/// </summary>
public class S58ObjectCatalogueRulesTests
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

    // Edge 45 from (20, 5) to (20, 50): it crosses the boundary of the square AddSquare(c, 10, 10, 20).
    private static S57SpatialPointer CrossingLine(S58TestCell cell)
    {
        cell.Vectors.AddRange([Node(35, 20, 5), Node(36, 20, 50), Edge(45, 35, 36)]);
        return Ptr(45);
    }

    private static void LandmarkWith(S58TestCell cell, params (ushort, string)[] attributes)
        => cell.Replace(S57ObjectCode.LNDMRK, attributes: [.. Landmark, .. attributes]);

    private static void Quality(S58TestCell cell, params (ushort, string)[] attributes)
        => cell.Replace(S57ObjectCode.M_QUAL, attributes: [Attr("CATZOC", "2"), .. attributes]);

    // The conformant M_QUAL with CATZOC 2 (A2) in place of 6 (U).
    private static S58TestCell QualityThen(S58TestCell cell)
    {
        Quality(cell);
        return cell;
    }

    private static S57FeatureRecord Point(S58TestCell cell, S57ObjectCode code, params (ushort, string)[] attributes)
        => cell.Add(code, S57GeometricPrimitive.Point, 2, [Isolated(21)], attributes);

    private static void SmallSoundingDatum(S58TestCell cell, int x0, int y0, int size)
        => cell.Area(S57ObjectCode.M_SDAT, 2, AddSquare(cell, x0, y0, size), Attr("VERDAT", "24"));

    private static S57FeaturePointer Peer(S57FeatureRecord to) => new()
    {
        Name = to.LongName ?? throw new InvalidOperationException(),
        Relationship = S57RelationshipIndicator.Peer,
    };

    private static readonly Dictionary<string, Action<S58TestCell>> Cases = new()
    {
        ["1502"] = c => c.Set(Node(21, 50, 50, connected: false) with
        {
            Attributes = [new S57AttributeValue { AttributeCode = (ushort)S57ObjectCatalogue.Iho.GetAttribute("HORDAT")!.Code, Value = "2" }],
        }),
        ["1503"] = c => LandmarkWith(c, Attr("VERDAT", "3")),
        ["1505"] = c => c.Area(S57ObjectCode.M_VDAT, 2, Square(), Attr("VERDAT", "3")),
        ["1506"] = c =>
        {
            c.Area(S57ObjectCode.M_VDAT, 2, AddSquare(c, 10, 10, 20), Attr("VERDAT", "24"));
            c.Add(S57ObjectCode.CBLOHD, S57GeometricPrimitive.Line, 2, [CrossingLine(c)], [Attr("VERCLR", "10")]);
        },
        ["1507"] = c =>
        {
            c.Area(S57ObjectCode.M_VDAT, 2, Square(), Attr("VERDAT", "24"));
            c.Area(S57ObjectCode.M_VDAT, 2, Square(), Attr("VERDAT", "25"));
        },
        ["1508"] = c =>
        {
            c.Area(S57ObjectCode.M_SDAT, 2, Square(), Attr("VERDAT", "24"));
            c.Area(S57ObjectCode.M_SDAT, 2, Square(), Attr("VERDAT", "25"));
        },
        ["1511"] = c => c.Area(S57ObjectCode.M_SDAT, 2, Square(), Attr("VERDAT", "23")),
        ["1512a"] = c =>
        {
            SmallSoundingDatum(c, 10, 10, 20);
            c.Set(Sounding(22, 60, 60, 50) with { Soundings = [new S57Sounding { X = 20, Y = 20, Depth = 50 }, new S57Sounding { X = 60, Y = 60, Depth = 50 }] });
        },
        ["1512b"] = c =>
        {
            SmallSoundingDatum(c, 10, 10, 20);
            c.Add(S57ObjectCode.DEPCNT, S57GeometricPrimitive.Line, 2, [CrossingLine(c)], [(Valdco, "5")]);
        },
        ["1512c"] = c => SmallSoundingDatum(c, 40, 40, 20),
        ["1515b"] = c => LandmarkWith(c, Attr("SORDAT", "20201301")),
        ["1517"] = c => LandmarkWith(c, Attr("TIMSTA", "1260")),
        ["1525"] = c => Quality(c, Attr("POSACC", "5"), Attr("DRVAL1", "10")),
        ["1529"] = c =>
        {
            Quality(c, Attr("TECSOU", "3"));
            LandmarkWith(c, Attr("TECSOU", "3"));
        },
        ["1530"] = c =>
        {
            Quality(c);
            LandmarkWith(c, Attr("SOUACC", "1.0"));
        },
        ["1531"] = c => Quality(c, Attr("POSACC", "30")),
        ["1532"] = c =>
        {
            Quality(c, Attr("SURSTA", "20200101"));
            c.Area(S57ObjectCode.M_SREL, 2, Square(), Attr("SURSTA", "20190101"));
        },
        ["1533"] = c => QualityThen(c).Area(S57ObjectCode.DRGARE, 2, AddSquare(c, 10, 10, 20), (Drval1, "10"), Attr("SOUACC", "2")),
        ["1534"] = c => Point(QualityThen(c), S57ObjectCode.UWTROC, Attr("VALSOU", "5"), Attr("SOUACC", "2")),
        ["1535"] = c =>
        {
            Quality(c, Attr("SOUACC", "0.5"));
            Point(c, S57ObjectCode.UWTROC, Attr("VALSOU", "5"), Attr("SOUACC", "0.5"));
        },
        ["1536"] = c => Point(QualityThen(c), S57ObjectCode.WRECKS, Attr("VALSOU", "5"), Attr("SOUACC", "2")),
        ["1537"] = c =>
        {
            Quality(c, Attr("SOUACC", "0.5"));
            Point(c, S57ObjectCode.WRECKS, Attr("VALSOU", "5"), Attr("SOUACC", "0.5"));
        },
        ["1538"] = c => Point(QualityThen(c), S57ObjectCode.OBSTRN, Attr("VALSOU", "5"), Attr("SOUACC", "2")),
        ["1539"] = c =>
        {
            Quality(c, Attr("SOUACC", "0.5"));
            Point(c, S57ObjectCode.OBSTRN, Attr("VALSOU", "5"), Attr("SOUACC", "0.5"));
        },
        ["1541"] = c =>
        {
            c.Area(S57ObjectCode.M_SREL, 2, Square(), Attr("QUASOU", "1"));
            c.Replace(S57ObjectCode.SOUNDG, attributes: [Attr("QUASOU", "1")]);
        },
        ["1544"] = c => c.Area(S57ObjectCode.M_ACCY, 2, Square(), Attr("POSACC", "5"), Attr("SOUACC", "1")),
        ["1545"] = c => LandmarkWith(c, Attr("HORACC", "1")),
        ["1546"] = c => LandmarkWith(c, Attr("VERACC", "1")),
        ["1550"] = c => c.Area(S57ObjectCode.M_CSCL, 2, Square(), Attr("CSCALE", "50000")),
        ["1551a"] = c =>
        {
            c.Area(S57ObjectCode.M_CSCL, 2, Square(), Attr("CSCALE", "20000"));
            c.Area(S57ObjectCode.M_CSCL, 2, Square(), Attr("CSCALE", "10000"));
        },
        ["1553"] = c => LandmarkWith(c, Attr("SCAMIN", "50000")),
        ["1557"] = c => Point(c, S57ObjectCode.T_HMON, Attr("T_MTOD", "3")),
        ["1558"] = c => Point(c, S57ObjectCode.T_NHMN, Attr("T_MTOD", "1")),
        ["1559"] = c => Point(c, S57ObjectCode.T_NHMN, Attr("T_MTOD", "3")),
        ["1560"] = c => Point(c, S57ObjectCode.TS_PRH, Attr("T_MTOD", "3")),
        ["1561"] = c => Point(c, S57ObjectCode.TS_PNH, Attr("T_MTOD", "1")),
        ["1562"] = c => Point(c, S57ObjectCode.TS_PNH, Attr("T_MTOD", "3")),
        ["1764"] = c => LandmarkWith(c, Attr("STATUS", "1"), Attr("PERSTA", "--0401"), Attr("PEREND", "--1031")),
        ["1766"] = c => LandmarkWith(c, Attr("TXTDSC", "AA000001.TXT,AA000002.TXT")),
        ["1798"] = c => LandmarkWith(c, Attr("INFORM", new string('a', 301))),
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
    public void The_conformant_cell_passes_every_object_catalogue_error_check()
    {
        var findings = S58Rules.Default.Run(S58TestCell.Conformant().Build()).Findings
            .Where(f => Cases.ContainsKey(f.RuleId["S58-".Length..]));

        Assert.Empty(findings);
    }

    [Fact]
    public void Every_implemented_object_catalogue_error_has_a_fixture()
    {
        var errorChecks = S58Rules.Default.Rules
            .Select(r => r.SourceCheck?.CheckId)
            .OfType<string>()
            .Where(id => S58Checks.ById[id] is { Section: "3.4", Class: S58CheckClass.Error } check
                && (check.Clause.StartsWith("2.", StringComparison.Ordinal) || check.Clause.StartsWith("3.", StringComparison.Ordinal)))
            // 1504b and 1510b came with the DSPM checks in S58RulesTests.
            .Where(id => id is not ("1504b" or "1510b"));

        Assert.Empty(errorChecks.Except(Cases.Keys));
    }

    [Theory]
    [InlineData("120000")]
    [InlineData("235959Z")]
    [InlineData("083000+0100")]
    public void S57_times_pass(string time)
    {
        var cell = S58TestCell.Conformant();
        LandmarkWith(cell, Attr("TIMSTA", time));

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1517");
    }

    [Fact]
    public void Rock_sounding_better_than_its_zone_passes()
    {
        var cell = S58TestCell.Conformant();
        Point(cell, S57ObjectCode.UWTROC, Attr("VALSOU", "5"), Attr("SOUACC", "0.3"));

        var findings = S58Rules.Default.Run(cell.Build()).Findings;

        Assert.DoesNotContain(findings, f => f.RuleId is "S58-1534" or "S58-1535");
    }

    [Fact]
    public void Scamin_smaller_than_the_compilation_scale_passes()
    {
        var cell = S58TestCell.Conformant();
        LandmarkWith(cell, Attr("SCAMIN", "90000"));

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1553");
    }

    [Fact]
    public void Scamin_is_compared_with_the_local_compilation_scale()
    {
        var cell = S58TestCell.Conformant();
        cell.Area(S57ObjectCode.M_CSCL, 2, Square(), Attr("CSCALE", "100000"));
        LandmarkWith(cell, Attr("SCAMIN", "90000"));

        Assert.Contains(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1553");
    }

    [Fact]
    public void Soundings_inside_one_datum_pass()
    {
        var cell = S58TestCell.Conformant();
        SmallSoundingDatum(cell, 50, 50, 20);

        var findings = S58Rules.Default.Run(cell.Build()).Findings;

        Assert.DoesNotContain(findings, f => f.RuleId is "S58-1512a" or "S58-1512c");
    }

    [Fact]
    public void Non_harmonic_prediction_associated_with_a_time_series_passes()
    {
        var cell = S58TestCell.Conformant();
        var prediction = Point(cell, S57ObjectCode.T_NHMN, Attr("T_MTOD", "3"));
        var series = Point(cell, S57ObjectCode.T_TIMS);
        cell.Add(S57ObjectCode.C_ASSO, S57GeometricPrimitive.None, 2, [], featurePointers: [Peer(prediction), Peer(series)]);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1559");
    }
}
