using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 §3.2 and §3.4 Critical checks in
/// <see cref="S58Rules"/>: each case changes the conformant
/// <see cref="S58TestCell"/> in one place and asserts the check fires.
/// </summary>
public class S58ContentRulesTests
{
    // The checks whose rules came with slice 1; S58RulesTests covers them.
    private static readonly HashSet<string> DatasetChecks =
        ["505", "523", "524", "525", "526", "539", "540a", "1504a", "1504b", "1510a", "1510b", "1513", "1522b", "1523b", "1549"];

    private static readonly (ushort, string)[] Landmark = [Attr("CATLMK", "17"), Attr("CONVIS", "1")];

    private static S57SpatialPointer[] Square(int usage = 1) => [Ptr(11, usage: usage), Ptr(12, usage: usage), Ptr(13, usage: usage), Ptr(14, usage: usage)];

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

    // The land square becomes a depth area.
    private static void Water(S58TestCell cell)
    {
        cell.Features.Remove(cell.Of(S57ObjectCode.LNDARE));
        cell.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, "5"), (Drval2, "10"));
    }

    // A line along edge 12, which runs from (0, 100) east to (100, 100): bearing 90°.
    private static S57FeatureRecord EastLine(S58TestCell cell, S57ObjectCode code, params (ushort, string)[] attributes)
        => cell.Add(code, S57GeometricPrimitive.Line, 2, [Ptr(12)], attributes);

    // A master BCNSPP on node 21 and a slave LIGHTS on new isolated node 30.
    private static void AddAid(S58TestCell cell, (ushort, string)[] master, (ushort, string)[] slave, int lightNode = 30)
    {
        if (lightNode == 30) cell.Set(Node(30, 40, 40, connected: false));
        var light = cell.Add(S57ObjectCode.LIGHTS, S57GeometricPrimitive.Point, 2, [Isolated(lightNode)], [Attr("CATLIT", "4"), Attr("COLOUR", "1"), .. slave]);
        cell.Add(S57ObjectCode.BCNSPP, S57GeometricPrimitive.Point, 2, [Isolated(21)],
            [Attr("BCNSHP", "1"), Attr("CATSPM", "27"), Attr("COLOUR", "1"), .. master],
            [Pointer(light, S57RelationshipIndicator.Slave)]);
    }

    private static S57FeaturePointer Pointer(S57FeatureRecord to, S57RelationshipIndicator relationship) => new()
    {
        Name = to.LongName ?? throw new InvalidOperationException(),
        Relationship = relationship,
    };

    private static S57ObjectCode Class(string acronym) => (S57ObjectCode)S57ObjectCatalogue.Iho.GetObjectClass(acronym)!.Code;

    private static readonly Dictionary<string, Action<S58TestCell>> Cases = new()
    {
        ["500"] = c =>
        {
            c.Set(Node(30, 200, 200, connected: false));
            c.Add(S57ObjectCode.LNDMRK, S57GeometricPrimitive.Point, 2, [Isolated(30)], Landmark);
        },
        ["504"] = c => c.Add(Class("CANBNK"), S57GeometricPrimitive.Line, 2, [Ptr(13)]),
        ["507"] = c => c.Replace(S57ObjectCode.M_QUAL, attributes: []),
        ["511"] = c => c.Replace(S57ObjectCode.LNDMRK, attributes: [.. Landmark, Attr("SCAMAX", "10000")]),
        ["518a"] = c => c.Replace(S57ObjectCode.LNDARE, group: 2),
        ["518b"] = c => c.Replace(S57ObjectCode.COALNE, group: 1),
        ["519a"] = c => c.Features.Remove(c.Of(S57ObjectCode.LNDARE)),
        ["519b"] = c => c.Area(S57ObjectCode.DEPARE, 1, Square(), (Drval1, "5"), (Drval2, "10")),
        ["531"] = c => c.DataSetName = "TEST.000",
        ["533"] = c => c.ExchangePurpose = 2,
        ["534"] = c => c.EditionNumber = "0",
        ["544"] = c => c.Area(S57ObjectCode.M_COVR, 2, Square(), (Catcov, "2")),
        // A CATCOV 2 square beside the cell: the coverage is an L in a 200 × 100 extent.
        ["548a"] = c =>
        {
            c.Vectors.AddRange([Node(31, 100, 0), Node(32, 100, 50), Node(33, 200, 50), Node(34, 200, 0), Edge(41, 31, 32), Edge(42, 32, 33), Edge(43, 33, 34), Edge(44, 34, 31)]);
            c.Area(S57ObjectCode.M_COVR, 2, [Ptr(41, usage: 1), Ptr(42, usage: 1), Ptr(43, usage: 1), Ptr(44, usage: 1)], (Catcov, "2"));
        },
        ["555a"] = c =>
        {
            var edge = c.Vectors.Single(v => v.RecordName.RecordNameCode == Rcnm130 && v.RecordName.RecordId == 11);
            c.Vectors.Remove(edge);
            c.Vectors.Insert(0, edge);
        },
        ["545"] = c => c.Add((S57ObjectCode)999, S57GeometricPrimitive.Point, 2, [Isolated(21)]),
        ["546"] = c => c.Replace(S57ObjectCode.LNDMRK, attributes: [.. Landmark, (9999, "1")]),
        ["547"] = c => c.Replace(S57ObjectCode.LNDMRK, attributes: [.. Landmark, Attr("DRVAL1", "5")]),
        ["548b"] = c => c.Area(S57ObjectCode.M_COVR, 2, Square(), (Catcov, "1")),
        ["551a"] = c => c.Replace(S57ObjectCode.LNDMRK, attributes: [.. Landmark, Attr("OBJNAM", "Tower\u0001")]),
        ["553"] = c => c.Replace(S57ObjectCode.LNDARE, attributes: [Attr("DATSTA", "20200101")]),
        ["554"] = c => c.Add(S57ObjectCode.DEPARE, S57GeometricPrimitive.Line, 1, [Ptr(11)]),
        ["560a"] = c =>
        {
            var landmark = c.Of(S57ObjectCode.LNDMRK);
            c.Features.Add(Feature(99, unchecked((uint)landmark.RecordName.FeatureId), S57ObjectCode.LNDMRK, S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("CATLMK", "3"), Attr("CONVIS", "1")]));
        },
        ["560b"] = c =>
        {
            var landmark = c.Of(S57ObjectCode.LNDMRK);
            c.Features.Add(Feature(99, unchecked((uint)landmark.RecordName.FeatureId), S57ObjectCode.LNDMRK, S57GeometricPrimitive.Point, 2, [Isolated(21)], Landmark));
        },
        ["566"] = c => c.Add(S57ObjectCode.NEWOBJ, S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("CLSDEF", "A Virtual object"), Attr("CLSNAM", "Virtual AtoN")]),
        ["575"] = c => c.DataStructure = 1,
        ["1515a"] = c => c.Replace(S57ObjectCode.LNDMRK, attributes: [.. Landmark, Attr("DATSTA", "2020-01-01")]),
        ["1554a"] = c => c.Replace(S57ObjectCode.LNDARE, attributes: [Attr("SCAMIN", "50000")]),
        ["1554b"] = c => c.Replace(S57ObjectCode.M_QUAL, attributes: [Attr("CATZOC", "2"), Attr("SCAMIN", "50000")]),
        ["1617"] = c => c.Area(S57ObjectCode.DAMCON, 2, AddSquare(c, 25, 150, 20)),
        ["1651"] = c => c.Area(Class("SWPARE"), 2, Square(), Attr("DRVAL1", "5")),
        ["1679"] = c => c.Replace(S57ObjectCode.LNDMRK, attributes: [Attr("CATLMK", "17"), Attr("CONVIS", "1,2")]),
        ["1681"] = c => EastLine(c, S57ObjectCode.RECTRC, Attr("CATTRK", "1"), Attr("ORIENT", "0"), Attr("TRAFIC", "3")),
        ["1683"] = c =>
        {
            var line = EastLine(c, S57ObjectCode.NAVLNE, Attr("CATNAV", "1"), Attr("ORIENT", "90"));
            var track = EastLine(c, S57ObjectCode.RECTRC, Attr("CATTRK", "1"), Attr("ORIENT", "100"), Attr("TRAFIC", "4"));
            c.Add(S57ObjectCode.C_AGGR, S57GeometricPrimitive.None, 2, [], featurePointers:
                [Pointer(line, S57RelationshipIndicator.Peer), Pointer(track, S57RelationshipIndicator.Peer)]);
        },
        ["1694"] = c => EastLine(c, S57ObjectCode.DWRTCL, Attr("CATTRK", "1"), Attr("ORIENT", "0"), Attr("TRAFIC", "3")),
        ["1696"] = c => EastLine(c, S57ObjectCode.RCRTCL, Attr("CATTRK", "1"), Attr("ORIENT", "0"), Attr("TRAFIC", "1")),
        ["1723"] = c => AddAid(c, [], []),
        ["1726"] = c => c.Replace(S57ObjectCode.M_NSYS, attributes: []),
        ["1727"] = c => c.Area(S57ObjectCode.M_NSYS, 2, Square(), Attr("MARSYS", "1")),
        ["1775"] = c =>
        {
            Water(c);
            c.Set(Node(30, 40, 40, connected: false));
            c.Add(S57ObjectCode.LIGHTS, S57GeometricPrimitive.Point, 2, [Isolated(30)], [Attr("CATLIT", "4"), Attr("COLOUR", "1")]);
        },
        ["1789a"] = c => EastLine(c, S57ObjectCode.RECTRC, Attr("CATTRK", "1"), Attr("ORIENT", "45"), Attr("TRAFIC", "4")),
        ["1789b"] = c => EastLine(c, S57ObjectCode.NAVLNE, Attr("CATNAV", "1"), Attr("ORIENT", "45")),
        ["1792"] = c => c.Set(Node(21, 1_900_000_000, 50, connected: false)),
        ["1795a"] = c => AddAid(c, [Attr("DATSTA", "20200101")], [Attr("DATSTA", "20190101")], lightNode: 21),
        ["1795b"] = c => AddAid(c, [Attr("DATEND", "20200101")], [Attr("DATEND", "20210101")], lightNode: 21),
        ["1795c"] = c => AddAid(c, [Attr("DATSTA", "20200101")], [], lightNode: 21),
        ["1795d"] = c => AddAid(c, [Attr("PERSTA", "--0401")], [], lightNode: 21),
        ["1795e"] = c => AddAid(c, [Attr("DATEND", "20200101")], [], lightNode: 21),
        ["1795f"] = c => AddAid(c, [Attr("PEREND", "--1031")], [], lightNode: 21),
        ["1804"] = c =>
        {
            Water(c);
            c.Set(Node(30, 0, 50, connected: false));
            c.Add(S57ObjectCode.OBSTRN, S57GeometricPrimitive.Point, 2, [Isolated(30)], [Attr("VALSOU", "3"), Attr("WATLEV", "3")]);
        },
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
        Assert.Equal(ValidationSeverity.Critical, finding.Severity);
        Assert.False(string.IsNullOrWhiteSpace(finding.Message));
    }

    [Fact]
    public void Every_implemented_content_check_has_a_fixture()
    {
        var contentChecks = S58Rules.Default.Rules
            .Select(r => r.SourceCheck?.CheckId)
            .OfType<string>()
            .Where(id => S58Checks.ById[id] is { Section: "3.2" or "3.4", Class: S58CheckClass.Critical } && !DatasetChecks.Contains(id));

        Assert.Empty(contentChecks.Except(Cases.Keys));
    }

    [Fact]
    public void Colpat_is_only_mandatory_with_several_colours()
    {
        var cell = S58TestCell.Conformant();
        cell.Add(S57ObjectCode.BCNSPP, S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("BCNSHP", "1"), Attr("CATSPM", "27"), Attr("COLOUR", "1")]);
        cell.Add(S57ObjectCode.BCNSPP, S57GeometricPrimitive.Point, 2, [Isolated(21)], [Attr("BCNSHP", "1"), Attr("CATSPM", "27"), Attr("COLOUR", "1,3")]);

        var findings = S58Rules.Default.Run(cell.Build()).Findings.Where(f => f.RuleId == "S58-507").ToList();

        var finding = Assert.Single(findings);
        Assert.Contains("COLPAT", finding.Message, StringComparison.Ordinal);
    }

    // S-57 ENC PS §3.5.2: one of the two attributes is enough, with or without a value.
    [Theory]
    [InlineData("LNDRGN", "CATLND", "OBJNAM")]
    [InlineData("RESARE", "CATREA", "RESTRN")]
    [InlineData("SBDARE", "NATSUR", "NATQUA")]
    [InlineData("SEAARE", "CATSEA", "OBJNAM")]
    public void One_of_two_alternative_attributes_is_mandatory(string objectClass, string first, string second)
    {
        Assert.Empty(MandatoryFindings(objectClass, Attr(first, "1")));
        Assert.Empty(MandatoryFindings(objectClass, Attr(second, "1")));
        Assert.Empty(MandatoryFindings(objectClass, Attr(second, string.Empty)));

        var finding = Assert.Single(MandatoryFindings(objectClass));
        Assert.Contains($"neither {first} nor {second}", finding, StringComparison.Ordinal);
    }

    // S-57 UOC §12.2: an M_NSYS has MARSYS, or ORIENT for a local direction of buoyage.
    [Fact]
    public void M_nsys_needs_marsys_or_orient()
    {
        Assert.Empty(MandatoryFindings("M_NSYS", Attr("MARSYS", "1")));
        Assert.Empty(MandatoryFindings("M_NSYS", Attr("ORIENT", "90")));
        Assert.Contains("neither MARSYS nor ORIENT", Assert.Single(MandatoryFindings("M_NSYS")), StringComparison.Ordinal);
    }

    // S-57 UOC §6.2.1: a wreck of known depth doesn't need CATWRK; WATLEV is always mandatory.
    [Fact]
    public void Wreck_needs_catwrk_or_valsou_and_always_watlev()
    {
        Assert.Empty(MandatoryFindings("WRECKS", Attr("WATLEV", "3"), Attr("VALSOU", "12")));
        Assert.Empty(MandatoryFindings("WRECKS", Attr("WATLEV", "3"), Attr("CATWRK", "1")));
        Assert.Contains("neither CATWRK nor VALSOU", Assert.Single(MandatoryFindings("WRECKS", Attr("WATLEV", "3"))), StringComparison.Ordinal);
        Assert.Contains("no WATLEV", Assert.Single(MandatoryFindings("WRECKS", Attr("VALSOU", "12"))), StringComparison.Ordinal);
    }

    [Fact]
    public void Mandatory_findings_have_a_location_class_and_attribute()
    {
        // No WATLEV, and neither CATWRK nor VALSOU: the second isn't about one attribute.
        var cell = S58TestCell.Conformant();
        var wreck = cell.Add(S57ObjectCode.WRECKS, S57GeometricPrimitive.Point, 2, [Isolated(21)], []);

        var findings = S58Rules.Default.Run(cell.Build()).Findings.Where(f => f.RuleId == "S58-507").ToList();

        Assert.Equal(2, findings.Count);
        Assert.All(findings, f =>
        {
            Assert.NotNull(f.Point);
            Assert.Equal("WRECKS", f.FeatureType);
            Assert.Equal(wreck.LongName?.ToString(), f.RelatedFeatureId);
        });
        Assert.Equal([null, "WATLEV"], findings.Select(f => f.Attribute).Order());
    }

    // S-57 UOC §12.8.1: CATLIT 6 is an air obstruction light and 7 a fog detector light.
    [Theory]
    [InlineData(null, "1", "2", null)]
    [InlineData("6", null, null, null)]
    [InlineData("7", null, null, null)]
    [InlineData("8,6", null, null, null)]
    [InlineData(null, null, "2", "no COLOUR")]
    [InlineData("4", null, "2", "no COLOUR")]
    [InlineData("4", "1", null, "no LITCHR")]
    [InlineData("", "1", null, "no LITCHR")]
    [InlineData(null, "1", null, "neither CATLIT nor LITCHR")]
    public void Light_attributes_depend_on_catlit(string? catlit, string? colour, string? litchr, string? expected)
    {
        (string Acronym, string? Value)[] values = [("CATLIT", catlit), ("COLOUR", colour), ("LITCHR", litchr), ("SIGGRP", "(1)"), ("SIGPER", "5")];

        var findings = MandatoryFindings("LIGHTS", [.. values.Where(v => v.Value is not null).Select(v => Attr(v.Acronym, v.Value ?? string.Empty))]);

        if (expected is null) Assert.Empty(findings);
        else Assert.Contains(expected, Assert.Single(findings), StringComparison.Ordinal);
    }

    // S-57 UOC §4.8.10: a bridge only has mandatory attributes over navigable water.
    [Theory]
    [InlineData(null, null, false)]
    [InlineData("UNSARE", null, false)]
    [InlineData("DEPARE", null, true)]
    [InlineData("DRGARE", null, true)]
    [InlineData("DEPARE", "", false)]
    [InlineData("DEPARE", "1", false)]
    public void Catbrg_is_only_mandatory_over_navigable_water(string? water, string? catbrg, bool reported)
    {
        var cell = S58TestCell.Conformant();
        if (water is not null) cell.Area(Class(water), 1, Square(), Attr("DRVAL1", "5"), Attr("DRVAL2", "10"));
        cell.Vectors.AddRange([Node(35, 20, 5), Node(36, 20, 50), Edge(45, 35, 36)]);
        cell.Add(S57ObjectCode.BRIDGE, S57GeometricPrimitive.Line, 2, [Ptr(45)], catbrg is null ? [] : [Attr("CATBRG", catbrg)]);

        var findings = MandatoryFindings(cell).Where(m => m.Contains("CATBRG", StringComparison.Ordinal)).ToList();

        if (reported) Assert.Contains("no CATBRG", Assert.Single(findings), StringComparison.Ordinal);
        else Assert.Empty(findings);
    }

    // S-57 UOC §4.8.10: over navigable water a fixed bridge needs VERCLR and an opening one VERCCL.
    [Theory]
    [InlineData(true, "1", "no VERCLR")]
    [InlineData(true, "3", "no VERCCL")]
    [InlineData(true, "", null)]
    [InlineData(false, "1", null)]
    [InlineData(false, "3", null)]
    public void Bridge_clearance_depends_on_whether_it_opens(bool overDepthArea, string catbrg, string? expected)
    {
        var cell = S58TestCell.Conformant();
        if (overDepthArea) cell.Area(S57ObjectCode.DEPARE, 1, Square(), Attr("DRVAL1", "5"), Attr("DRVAL2", "10"));
        cell.Vectors.AddRange([Node(35, 20, 5), Node(36, 20, 50), Edge(45, 35, 36)]);
        cell.Add(S57ObjectCode.BRIDGE, S57GeometricPrimitive.Line, 2, [Ptr(45)], [Attr("CATBRG", catbrg)]);

        var findings = MandatoryFindings(cell);

        if (expected is null) Assert.Empty(findings);
        else Assert.Contains(expected, Assert.Single(findings), StringComparison.Ordinal);
    }

    // S-57 ENC PS §3.5.2: mandatory attributes that aren't list or enumerated attributes.
    [Theory]
    [InlineData("EXEZNE", "NATION")]
    [InlineData("LNDELV", "ELEVAT")]
    [InlineData("M_CSCL", "CSCALE")]
    [InlineData("BERTHS", "OBJNAM")]
    [InlineData("CURENT", "CURVEL")]
    [InlineData("TS_PAD", "TS_TSP")]
    public void Non_enumerated_mandatory_attributes_are_reported(string objectClass, string attribute)
    {
        var finding = Assert.Single(MandatoryFindings(objectClass), m => m.Contains($"no {attribute},", StringComparison.Ordinal));
        Assert.Contains($"mandatory on {objectClass}", finding, StringComparison.Ordinal);
        Assert.DoesNotContain(MandatoryFindings(objectClass, Attr(attribute, string.Empty)), m => m.Contains($"no {attribute},", StringComparison.Ordinal));
    }

    [Fact]
    public void Magnetic_variation_needs_its_value_year_and_annual_change()
    {
        Assert.Equal(3, MandatoryFindings("MAGVAR").Count);
        Assert.Empty(MandatoryFindings("MAGVAR", Attr("RYRMGV", "2024"), Attr("VALACM", "-5"), Attr("VALMAG", "2.5")));
    }

    // A depth only matters on an object that isn't partly submerged at high water or always dry.
    [Theory]
    [InlineData("OBSTRN", "3", true)]
    [InlineData("OBSTRN", "2", false)]
    [InlineData("OBSTRN", "1", false)]
    [InlineData("UWTROC", "5", true)]
    [InlineData("MARCUL", "3", true)]
    public void Valsou_is_mandatory_unless_the_object_is_dry(string objectClass, string watlev, bool reported)
    {
        var findings = MandatoryFindings(objectClass, Attr("WATLEV", watlev));

        if (reported) Assert.Contains("no VALSOU", Assert.Single(findings), StringComparison.Ordinal);
        else Assert.Empty(findings);
    }

    [Theory]
    [InlineData("CTNARE", "neither INFORM nor TXTDSC")]
    [InlineData("PRCARE", "neither INFORM nor TXTDSC")]
    [InlineData("M_ACCY", "none of HORACC, POSACC, SOUACC or VERACC")]
    public void Classes_needing_one_of_several_attributes_are_reported(string objectClass, string expected)
    {
        Assert.Contains(expected, Assert.Single(MandatoryFindings(objectClass)), StringComparison.Ordinal);
        Assert.Empty(MandatoryFindings(objectClass, objectClass == "M_ACCY" ? Attr("SOUACC", "1") : Attr("TXTDSC", "AA000001.TXT")));
    }

    // A fixed light has no signal group or period to give; a directional
    // light needs ORIENT; a sector light needs both limits.
    [Theory]
    [InlineData("1", null, null)]
    [InlineData("2", null, "no SIGGRP|no SIGPER")]
    [InlineData("1", "CATLIT=1", "no ORIENT")]
    [InlineData("1", "CATLIT=16", "no ORIENT")]
    [InlineData("1", "SECTR1=10", "no SECTR2")]
    [InlineData("1", "SECTR2=10", "no SECTR1")]
    public void Light_signal_orientation_and_sectors(string litchr, string? extra, string? expected)
    {
        List<(ushort, string)> attributes = [Attr("COLOUR", "1"), Attr("LITCHR", litchr)];
        if (extra?.Split('=') is [var acronym, var value]) attributes.Add(Attr(acronym, value));

        var findings = MandatoryFindings("LIGHTS", [.. attributes]);

        Assert.Equal(expected?.Split('|') ?? [], findings.Select(m => m[m.IndexOf("no ", StringComparison.Ordinal)..m.IndexOf(", which", StringComparison.Ordinal)]).Order());
    }

    // The S58-507 messages for a feature of the class with the attributes, added to the conformant cell.
    private static List<string> MandatoryFindings(string objectClass, params (ushort Attl, string Value)[] attributes)
    {
        var cell = S58TestCell.Conformant();
        cell.Add(Class(objectClass), S57GeometricPrimitive.Point, 2, [Isolated(21)], attributes);
        return MandatoryFindings(cell);
    }

    private static List<string> MandatoryFindings(S58TestCell cell)
        => [.. S58Rules.Default.Run(cell.Build()).Findings.Where(f => f.RuleId == "S58-507").Select(f => f.Message)];

    [Fact]
    public void Sorind_commas_are_one_value()
    {
        var cell = S58TestCell.Conformant();
        cell.Replace(S57ObjectCode.LNDMRK, attributes: [.. Landmark, Attr("SORIND", "US,US,graph,Chart 526")]);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId == "S58-1679");
    }

    [Theory]
    [InlineData("RECTRC", "4", "270")]
    [InlineData("NAVLNE", null, "268")]
    public void Two_way_lines_match_orient_or_its_reciprocal(string acronym, string? trafic, string orient)
    {
        var cell = S58TestCell.Conformant();
        var code = Class(acronym);
        (ushort, string)[] attributes = trafic is null
            ? [Attr("CATNAV", "1"), Attr("ORIENT", orient)]
            : [Attr("CATTRK", "1"), Attr("ORIENT", orient), Attr("TRAFIC", trafic)];
        EastLine(cell, code, attributes);

        Assert.DoesNotContain(S58Rules.Default.Run(cell.Build()).Findings, f => f.RuleId is "S58-1789a" or "S58-1789b");
    }

    [Fact]
    public void One_way_track_against_its_orient_fires_but_along_it_does_not()
    {
        var along = S58TestCell.Conformant();
        EastLine(along, S57ObjectCode.RECTRC, Attr("CATTRK", "1"), Attr("ORIENT", "92"), Attr("TRAFIC", "3"));
        var against = S58TestCell.Conformant();
        EastLine(against, S57ObjectCode.RECTRC, Attr("CATTRK", "1"), Attr("ORIENT", "270"), Attr("TRAFIC", "3"));

        Assert.DoesNotContain(S58Rules.Default.Run(along.Build()).Findings, f => f.RuleId == "S58-1681");
        Assert.Contains(S58Rules.Default.Run(against.Build()).Findings, f => f.RuleId == "S58-1681");
    }

    [Fact]
    public void Light_on_its_structure_node_needs_no_support()
    {
        var cell = S58TestCell.Conformant();
        Water(cell);
        AddAid(cell, [], [], lightNode: 21);

        var findings = S58Rules.Default.Run(cell.Build()).Findings;

        Assert.DoesNotContain(findings, f => f.RuleId is "S58-1775" or "S58-1723");
    }

    [Theory]
    [InlineData("20200101", true)]
    [InlineData("202001", true)]
    [InlineData("2020", true)]
    [InlineData("--0401", true)]
    [InlineData("--04", true)]
    [InlineData("20201301", false)]
    [InlineData("--1301", false)]
    [InlineData("1 Apr", false)]
    public void Date_formats(string value, bool valid)
    {
        var cell = S58TestCell.Conformant();
        cell.Replace(S57ObjectCode.LNDMRK, attributes: [.. Landmark, Attr("PERSTA", value)]);

        var fired = S58Rules.Default.Run(cell.Build()).Findings.Any(f => f.RuleId == "S58-1515a");

        Assert.Equal(!valid, fired);
    }
}
