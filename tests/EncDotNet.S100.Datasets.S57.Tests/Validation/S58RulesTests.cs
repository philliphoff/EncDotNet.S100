using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 Ed 8.0.0 pack (<see cref="S58Rules"/>):
/// the §3.2 DSID/DSPM and meta-object checks and check 2000 (§3.5). Fixtures
/// are built in memory; no real S-57 cells are needed.
/// </summary>
public class S58RulesTests
{
    // ── Fixture helpers ────────────────────────────────────────────────

    private static S57DataSetIdentification Dsid(
        string name = "TEST.000", byte profile = 1, string issueDate = "20260528", string updateApplicationDate = "20260528") => new()
        {
            DataSetName = name,
            EditionNumber = "1",
            UpdateNumber = "0",
            IssueDate = issueDate,
            UpdateApplicationDate = updateApplicationDate,
            ApplicationProfile = profile,
        };

    private static S57DataSetParameters Dspm(
        int hdat = 2, int vdat = 3, int sdat = 23, int cscl = 50_000, int duni = 1, int huni = 1, int puni = 1, int coun = 1) => new()
        {
            HorizontalDatum = hdat,
            VerticalDatum = vdat,
            SoundingDatum = sdat,
            CompilationScale = cscl,
            DepthUnits = duni,
            HeightUnits = huni,
            PositionalUnits = puni,
            CoordinateUnits = coun,
            CoordinateMultiplicationFactor = 10_000_000,
            SoundingMultiplicationFactor = 10,
        };

    private static S57FeatureRecord Feat(
        uint recordId,
        S57ObjectCode objectCode,
        IEnumerable<(ushort Attl, string Value)>? attributes = null,
        ushort producingAgency = 540,
        uint featureIdentificationNumber = 1,
        ushort featureIdentificationSubdivision = 0,
        byte primitive = 255,
        IEnumerable<S57SpatialPointer>? spatialPointers = null)
        => new()
        {
            RecordName = new S57RecordName
            {
                RecordNameCode = 100,
                RecordId = (int)recordId,
                AgencyCode = producingAgency,
                FeatureId = (int)featureIdentificationNumber,
                FeatureSubdivision = featureIdentificationSubdivision,
            },
            Primitive = (S57GeometricPrimitive)primitive,
            ObjectCode = objectCode,
            Attributes = (attributes ?? []).Select(a => new S57AttributeValue { AttributeCode = a.Attl, Value = a.Value }).ToList(),
            NationalAttributes = [],
            SpatialPointers = (spatialPointers ?? Array.Empty<S57SpatialPointer>()).ToArray(),
        };

    private static S57FeatureRecord[] MetaObjects() =>
    [
        Feat(1, S57ObjectCode.M_COVR, featureIdentificationNumber: 1),
        Feat(2, S57ObjectCode.M_NSYS, featureIdentificationNumber: 2),
        Feat(3, S57ObjectCode.M_QUAL, featureIdentificationNumber: 3),
    ];

    private const byte RcnmConnectedNode = 120;

    private static S57VectorRecord Node(uint id, int y, int x)
        => new()
        {
            RecordName = new S57RecordName { RecordNameCode = RcnmConnectedNode, RecordId = (int)id },
            VectorPointers = [],
            Coordinates2D = [new S57Coordinate2D { X = x, Y = y }],
            Soundings = [],
            Attributes = [],
        };

    private static S57SpatialPointer NodePointer(uint nodeId) => new()
    {
        Name = new S57RecordName { RecordNameCode = RcnmConnectedNode, RecordId = (int)nodeId },
        Orientation = (S57Orientation)1,
        Usage = (S57UsageIndicator)0,
        Mask = (S57MaskingIndicator)0,
    };

    private static S57Document BuildDocument(
        S57DataSetIdentification? dsid = null,
        S57DataSetParameters? dspm = null,
        IEnumerable<S57FeatureRecord>? features = null,
        IEnumerable<S57VectorRecord>? vectorRecords = null)
        => new()
        {
            DataSetIdentification = dsid,
            DataSetParameters = dspm,
            VectorRecords = (vectorRecords ?? Array.Empty<S57VectorRecord>()).ToArray(),
            FeatureRecords = (features ?? MetaObjects()).ToArray(),
        };

    private static S57Document Conformant(
        S57DataSetIdentification? dsid = null, S57DataSetParameters? dspm = null, IEnumerable<S57FeatureRecord>? features = null)
        => BuildDocument(dsid ?? Dsid(), dspm ?? Dspm(), features);

    // The fixtures here are minimal cells (meta objects with no geometry),
    // so these tests run every rule but the §3.1 structure checks, which
    // S58StructureRulesTests covers on a cell with real topology.
    private static readonly ValidationRuleSet<S57Document> DatasetRules = new(
        S58Rules.Default.Rules.Where(r => S58Checks.ById[r.SourceCheck?.CheckId ?? string.Empty].Section != "3.1"));

    private static IReadOnlyList<ValidationFinding> Run(S57Document doc, string ruleId)
        => [.. DatasetRules.Run(doc).Findings.Where(f => f.RuleId == ruleId)];

    // ── Whole pack ─────────────────────────────────────────────────────

    [Fact]
    public void Conformant_cell_has_no_findings()
    {
        var report = DatasetRules.Run(Conformant());

        Assert.Empty(report.Findings);
        Assert.Equal(DatasetRules.Rules.Count, report.RulesEvaluated);
    }

    [Fact]
    public void Every_rule_cites_its_S58_check_and_takes_its_class()
    {
        foreach (var rule in S58Rules.Default.Rules)
        {
            var check = Assert.IsType<ValidationCheckReference>(rule.SourceCheck);
            Assert.Equal("S-58", check.Standard);
            Assert.Equal("8.0.0", check.Edition);
            Assert.Equal($"S58-{check.CheckId}", rule.RuleId);
            Assert.False(string.IsNullOrEmpty(check.Clause));
        }

        Assert.Equal(ValidationSeverity.Critical, S58Rules.HorizontalDatum.DefaultSeverity);
        Assert.Equal(ValidationSeverity.Error, S58Rules.VerticalDatumAllowed.DefaultSeverity);
        Assert.Equal(ValidationSeverity.Error, S58Rules.AllowedAttributeValues.DefaultSeverity);
    }

    [Fact]
    public void Validate_runs_the_default_pack()
    {
        var doc = BuildDocument();

        Assert.Equal(S58Rules.Default.Run(doc).Findings.Count, S58Rules.Validate(doc).Findings.Count);
    }

    // ── 540a, 505 ──────────────────────────────────────────────────────

    [Fact]
    public void Check540a_reports_each_missing_record_and_skips_the_field_checks()
    {
        var report = DatasetRules.Run(BuildDocument());

        var findings = report.Findings.Where(f => f.RuleId == "S58-540a").ToList();
        Assert.Equal(2, findings.Count);
        Assert.All(findings, f => Assert.Equal(ValidationSeverity.Critical, f.Severity));
        Assert.Contains(findings, f => f.Message.Contains("DSID", StringComparison.Ordinal));
        Assert.Contains(findings, f => f.Message.Contains("DSPM", StringComparison.Ordinal));
        Assert.All(report.Findings, f => Assert.Equal("S58-540a", f.RuleId));
    }

    [Theory]
    [InlineData(S57ObjectCode.M_COVR)]
    [InlineData(S57ObjectCode.M_NSYS)]
    [InlineData(S57ObjectCode.M_QUAL)]
    public void Check505_reports_a_missing_mandatory_meta_object(S57ObjectCode missing)
    {
        var doc = Conformant(features: MetaObjects().Where(f => f.ObjectCode != missing));

        var finding = Assert.Single(Run(doc, "S58-505"));
        Assert.Equal(ValidationSeverity.Critical, finding.Severity);
        Assert.Contains(missing.ToString(), finding.Message, StringComparison.Ordinal);
    }

    // ── DSPM subfields ─────────────────────────────────────────────────

    [Theory]
    [InlineData("S58-523")]
    [InlineData("S58-524")]
    [InlineData("S58-525")]
    [InlineData("S58-526")]
    [InlineData("S58-1513")]
    public void Dspm_datum_and_unit_checks_report_a_wrong_value(string ruleId)
    {
        var doc = Conformant(dspm: ruleId switch
        {
            "S58-523" => Dspm(hdat: 75),
            "S58-524" => Dspm(duni: 2),
            "S58-525" => Dspm(puni: 2),
            "S58-526" => Dspm(coun: 2),
            _ => Dspm(huni: 2),
        });

        var finding = Assert.Single(DatasetRules.Run(doc).Findings);
        Assert.Equal(ruleId, finding.RuleId);
        Assert.Equal(ValidationSeverity.Critical, finding.Severity);
        Assert.Equal("TEST.000", finding.DatasetId);
    }

    [Fact]
    public void Check1504_reports_an_empty_vertical_datum_as_critical_and_a_low_water_one_as_error()
    {
        var empty = Assert.Single(DatasetRules.Run(Conformant(dspm: Dspm(vdat: 0))).Findings);
        Assert.Equal("S58-1504a", empty.RuleId);
        Assert.Equal(ValidationSeverity.Critical, empty.Severity);

        var lowWater = Assert.Single(DatasetRules.Run(Conformant(dspm: Dspm(vdat: 23))).Findings);
        Assert.Equal("S58-1504b", lowWater.RuleId);
        Assert.Equal(ValidationSeverity.Error, lowWater.Severity);
    }

    [Fact]
    public void Check1510_reports_an_empty_sounding_datum_as_critical_and_a_high_water_one_as_error()
    {
        var empty = Assert.Single(DatasetRules.Run(Conformant(dspm: Dspm(sdat: 0))).Findings);
        Assert.Equal("S58-1510a", empty.RuleId);
        Assert.Equal(ValidationSeverity.Critical, empty.Severity);

        var highWater = Assert.Single(DatasetRules.Run(Conformant(dspm: Dspm(sdat: 16))).Findings);
        Assert.Equal("S58-1510b", highWater.RuleId);
        Assert.Equal(ValidationSeverity.Error, highWater.Severity);
    }

    [Fact]
    public void Check1549_reports_an_empty_compilation_scale()
    {
        var finding = Assert.Single(DatasetRules.Run(Conformant(dspm: Dspm(cscl: 0))).Findings);

        Assert.Equal("S58-1549", finding.RuleId);
        Assert.Equal(ValidationSeverity.Critical, finding.Severity);
        Assert.Contains("CSCL", finding.Message, StringComparison.Ordinal);
    }

    // ── DSID subfields ─────────────────────────────────────────────────

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void Check539_allows_only_the_EN_and_ER_profiles(int profile, bool fires)
    {
        var doc = Conformant(dsid: Dsid(profile: (byte)profile));

        Assert.Equal(fires, Run(doc, "S58-539").Count == 1);
    }

    [Fact]
    public void Check1522b_reports_an_update_application_date_on_an_update_cell()
    {
        var update = Conformant(dsid: Dsid(name: "TEST.001", profile: 2));
        var clean = Conformant(dsid: Dsid(name: "TEST.001", profile: 2, updateApplicationDate: ""));

        Assert.Equal(ValidationSeverity.Critical, Assert.Single(Run(update, "S58-1522b")).Severity);
        Assert.Empty(Run(clean, "S58-1522b"));
        Assert.Empty(Run(Conformant(), "S58-1522b"));
    }

    [Fact]
    public void Check1523b_reports_a_base_cell_issued_before_its_update_application_date()
    {
        var early = Conformant(dsid: Dsid(issueDate: "20260101", updateApplicationDate: "20260528"));
        var later = Conformant(dsid: Dsid(issueDate: "20260601", updateApplicationDate: "20260528"));

        Assert.Equal(ValidationSeverity.Critical, Assert.Single(Run(early, "S58-1523b")).Severity);
        Assert.Empty(Run(later, "S58-1523b"));
    }

    // ── 2000 ───────────────────────────────────────────────────────────

    // Attribute codes (S-57 Appendix A, Chapter 2).
    private const ushort Catcbl = 11;
    private const ushort Status = 149;
    private const ushort Colour = 75;

    [Fact]
    public void Check2000_reports_a_value_the_table_disallows_on_the_object_class()
    {
        // CATCBL on CBLSUB allows 1, 4, 5 and 6; 3 (transmission line) isn't one.
        var cable = Feat(10, S57ObjectCode.CBLSUB, [(Catcbl, "3")], featureIdentificationNumber: 10);
        var doc = Conformant(features: [.. MetaObjects(), cable]);

        var finding = Assert.Single(Run(doc, "S58-2000"));
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
        Assert.Contains("CATCBL = 3", finding.Message, StringComparison.Ordinal);
        Assert.Contains("CBLSUB", finding.Message, StringComparison.Ordinal);
        Assert.Equal(cable.LongName?.ToString(), finding.RelatedFeatureId);
        Assert.False(finding.IsExpected);
    }

    [Fact]
    public void Check2000_passes_allowed_and_empty_values()
    {
        var allowed = Feat(10, S57ObjectCode.CBLSUB, [(Catcbl, "6")], featureIdentificationNumber: 10);
        var empty = Feat(11, S57ObjectCode.CBLSUB, [(Catcbl, "")], featureIdentificationNumber: 11);

        Assert.Empty(Run(Conformant(features: [.. MetaObjects(), allowed, empty]), "S58-2000"));
    }

    [Fact]
    public void Check2000_lists_every_disallowed_value_of_a_list_attribute_once()
    {
        // STATUS on RAILWY allows only some values; 13 and 14 (not in the table) are disallowed.
        var row = S58Check2000.ByAttributeAndObjectClass[("STATUS", "RAILWY")];
        Assert.DoesNotContain(13, row.Values);
        var railway = Feat(10, S57ObjectCode.RAILWY, [(Status, $"{row.Values[0]},13,14")], featureIdentificationNumber: 10);

        var finding = Assert.Single(Run(Conformant(features: [.. MetaObjects(), railway]), "S58-2000"));
        Assert.Contains("STATUS = 13, 14", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Check2000_star_row_allows_any_value()
    {
        // RESTRN on RESARE is "*". 16 is a Supplement No. 3 value the
        // EncDotNet.S57 catalogue doesn't list; it must still pass.
        const ushort restrn = 131;
        var area = Feat(10, S57ObjectCode.RESARE, [(restrn, "7,16")], featureIdentificationNumber: 10);
        var beacon = Feat(11, S57ObjectCode.BCNCAR, [(Colour, "2,6")], featureIdentificationNumber: 11);

        Assert.Empty(Run(Conformant(features: [.. MetaObjects(), area, beacon]), "S58-2000"));
    }

    [Fact]
    public void Check2000_marks_an_expected_finding_with_its_clause()
    {
        var cable = Feat(10, S57ObjectCode.CBLSUB, [(Catcbl, "3")], featureIdentificationNumber: 10);
        var other = Feat(11, S57ObjectCode.CBLSUB, [(Catcbl, "3")], featureIdentificationNumber: 11);
        var expected = new S58ExpectedFindings();
        expected.Add("2000", cable.LongName ?? throw new InvalidOperationException(), "CATCBL", "S-65 Annex C §14.2");

        var report = S58Rules.For(expected).Run(Conformant(features: [.. MetaObjects(), cable, other]));

        var findings = report.Findings.Where(f => f.RuleId == "S58-2000").ToList();
        Assert.Equal(2, findings.Count);
        Assert.Equal("S-65 Annex C §14.2", Assert.Single(findings, f => f.IsExpected).ExpectedBy);
        Assert.Equal(1, report.Counts.Expected);
        Assert.Equal(1, report.Counts.Error);
    }

    [Fact]
    public void Expected_findings_can_not_be_added_to_the_shared_empty_set()
        => Assert.Throws<InvalidOperationException>(() =>
            S58ExpectedFindings.None.Add("2000", new S57LongName(1, 1, 1), "STATUS", "x"));

    // ── Delegation: translated S-101 findings rebadged ─────────────────

    [Fact]
    public void Delegation_Translated_S101_Findings_Are_Rebadged_With_S101_As_S57_Prefix()
    {
        // Two BCNCAR point features sharing the same FOID triple. The S-57 →
        // S-101 translator keeps the FOID, so S158-101-101_0005 (FOID uniqueness)
        // fires on the translated S101Document. S57DatasetProcessor.Validate()
        // rebadges those findings with the "S101-as-S57/" prefix until the
        // S-58 pack covers what they stand in for (#1825).
        var node = Node(1, 100, 200);
        var doc = BuildDocument(
            dsid: Dsid(),
            dspm: Dspm(),
            vectorRecords: new[] { node },
            features: new[]
            {
                Feat(1, S57ObjectCode.BCNCAR,
                     producingAgency: 540, featureIdentificationNumber: 42,
                     primitive: 1, spatialPointers: new[] { NodePointer(1) }),
                Feat(2, S57ObjectCode.BCNCAR,
                     producingAgency: 540, featureIdentificationNumber: 42,
                     primitive: 1, spatialPointers: new[] { NodePointer(1) }),
            });

        var translated = new S57ToS101Translator().Translate(doc);
        Assert.Equal(2, translated.Features.Count);

        var view = S101DatasetView.From(translated, decoder: null);
        var s101Report = S101DatasetRules.Default.Run(view);

        Assert.Contains(s101Report.Findings, f => f.RuleId == "S158-101-101_0005");
    }
}
