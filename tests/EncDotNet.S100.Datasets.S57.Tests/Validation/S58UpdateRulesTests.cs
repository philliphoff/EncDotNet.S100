using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 Critical checks on update files and on
/// the ISO 8211 encoding: 29, 30, 32–35 (<see cref="S58Rules.UpdateStepRules"/>),
/// 36a and 36b (<see cref="S58Rules.UpdateFileRules"/>) and 38, 536 and 540b
/// (<see cref="S58Rules.EncodingRules"/>).
/// </summary>
public class S58UpdateRulesTests
{
    private const string UpdateName = "AA5TEST1.001";

    // The conformant cell's LNDARE (record 4) has edges 11–14; its LNDMRK
    // (record 6) stands on isolated node 21.
    private const int LandRecord = 4;
    private const int LandmarkRecord = 6;

    private static S57Document Cell() => Conformant().Build();

    private static S57FeatureRecord CellFeature(int rcid) => Cell().FeatureRecords.Single(f => f.RecordName.RecordId == rcid);

    /// <summary>A modify record for feature <paramref name="rcid"/> with nothing in it yet.</summary>
    private static S57FeatureRecord Modify(int rcid, int version = 2)
    {
        var f = CellFeature(rcid);
        return f with
        {
            UpdateInstruction = S57UpdateInstruction.Modify,
            RecordVersion = version,
            Attributes = [],
            NationalAttributes = [],
            SpatialPointers = [],
            FeaturePointers = [],
        };
    }

    private static S57FieldUpdateControl Control(S57UpdateInstruction instruction, int index, int count)
        => new() { UpdateInstruction = instruction, Index = (ushort)index, Count = (ushort)count };

    private static S57Document Update(IEnumerable<S57FeatureRecord>? features = null, IEnumerable<S57VectorRecord>? vectors = null) => new()
    {
        DataSetIdentification = new S57DataSetIdentification
        {
            RecordName = new S57RecordName { RecordNameCode = 10, RecordId = 1 },
            DataSetName = UpdateName,
            ExchangePurpose = 2,
            EditionNumber = "1",
            UpdateNumber = "1",
            IssueDate = "20261202",
            UpdateApplicationDate = string.Empty,
            ApplicationProfile = 2,
            DataStructure = 2,
        },
        VectorRecords = [.. vectors ?? []],
        FeatureRecords = [.. features ?? []],
    };

    // A conformant update: the landmark gets a height and a new light on a
    // new isolated node joins it.
    private static S57Document ConformantUpdate()
    {
        var node = Node(30, 40, 40, connected: false) with { UpdateInstruction = S57UpdateInstruction.Insert, RecordVersion = 1 };
        var light = Feature(20, 100, S57ObjectCode.LIGHTS, S57GeometricPrimitive.Point, 2, [Ptr(30, Rcnm110, orientation: 255)],
            [Attr("CATLIT", "4"), Attr("COLOUR", "1")]) with
        { UpdateInstruction = S57UpdateInstruction.Insert };
        var landmark = Modify(LandmarkRecord) with { Attributes = [new S57AttributeValue { AttributeCode = Attr("HEIGHT", "10").Attl, Value = "10" }] };
        return Update([light, landmark], [node]);
    }

    private static IReadOnlyList<ValidationFinding> Step(S57Document update)
        => S58Rules.UpdateStepRules.Run(new S58UpdateStep(Cell(), update, UpdateName)).Findings;

    private static void AssertFires(string checkId, IReadOnlyList<ValidationFinding> findings)
    {
        var finding = Assert.Single(findings.Where(f => f.RuleId == $"S58-{checkId}").Take(1));
        Assert.Equal(ValidationSeverity.Critical, finding.Severity);
        Assert.False(string.IsNullOrWhiteSpace(finding.Message));
    }

    // ── Conformant ──────────────────────────────────────────────────────

    [Fact]
    public void A_conformant_update_passes()
    {
        var update = ConformantUpdate();

        Assert.Empty(Step(update));
        Assert.DoesNotContain(S58Rules.UpdateFileRules.Run(update).Findings, f => f.RuleId is "S58-36a" or "S58-36b");
    }

    [Fact]
    public void Repeated_changes_to_one_record_follow_on()
    {
        // Two changes to the land in one update: versions 2 and 3, and the
        // second index counts the edge the first inserted.
        var first = Modify(LandRecord) with
        {
            SpatialPointerControl = Control(S57UpdateInstruction.Insert, 5, 1),
            SpatialPointers = [Ptr(11, usage: 1)],
        };
        var second = Modify(LandRecord, version: 3) with
        {
            SpatialPointerControl = Control(S57UpdateInstruction.Delete, 5, 1),
        };

        Assert.Empty(Step(Update([first, second])));
    }

    // ── Update steps ────────────────────────────────────────────────────

    [Fact]
    public void Check_29_fires_when_a_control_counts_more_pointers_than_the_field_holds()
    {
        var land = Modify(LandRecord) with
        {
            SpatialPointerControl = Control(S57UpdateInstruction.Insert, 5, 2),
            SpatialPointers = [Ptr(11, usage: 1)],
        };

        AssertFires("29", Step(Update([land])));
    }

    [Fact]
    public void Check_29_fires_when_a_delete_runs_past_the_end_of_the_array()
    {
        var land = Modify(LandRecord) with { SpatialPointerControl = Control(S57UpdateInstruction.Delete, 3, 3) };

        AssertFires("29", Step(Update([land])));
    }

    [Fact]
    public void Check_30_fires_on_an_index_outside_the_array()
    {
        var land = Modify(LandRecord) with
        {
            SpatialPointerControl = Control(S57UpdateInstruction.Insert, 7, 1),
            SpatialPointers = [Ptr(11, usage: 1)],
        };

        var findings = Step(Update([land]));

        AssertFires("30", findings);
        Assert.DoesNotContain(findings, f => f.RuleId == "S58-29");
    }

    [Fact]
    public void Check_30_fires_on_a_coordinate_index_of_zero()
    {
        var edge = Edge(11, 1, 2) with
        {
            UpdateInstruction = S57UpdateInstruction.Modify,
            RecordVersion = 2,
            VectorPointers = [],
            CoordinateControl = Control(S57UpdateInstruction.Insert, 0, 1),
            Coordinates2D = [new S57Coordinate2D { X = 0, Y = 50 }],
        };

        AssertFires("30", Step(Update(vectors: [edge])));
    }

    [Theory]
    [InlineData(99, 100, S57UpdateInstruction.Modify)]
    [InlineData(LandRecord, 100, S57UpdateInstruction.Insert)]
    [InlineData(LandRecord, 255, S57UpdateInstruction.Modify)]
    public void Check_32_fires_on_a_record_name_that_does_not_fit(int rcid, int rcnm, S57UpdateInstruction instruction)
    {
        var land = Modify(LandRecord) with
        {
            RecordName = CellFeature(LandRecord).RecordName with { RecordId = rcid, RecordNameCode = rcnm },
            UpdateInstruction = instruction,
            RecordVersion = instruction == S57UpdateInstruction.Insert ? 1 : 2,
            Attributes = [new S57AttributeValue { AttributeCode = Attr("OBJNAM", "Isle").Attl, Value = "Isle" }],
        };

        AssertFires("32", Step(Update([land])));
    }

    [Fact]
    public void Check_33_fires_on_an_attribute_code_outside_the_catalogue()
    {
        var landmark = Modify(LandmarkRecord) with { Attributes = [new S57AttributeValue { AttributeCode = 65535, Value = "1" }] };

        AssertFires("33", Step(Update([landmark])));
    }

    [Fact]
    public void Check_34_fires_on_a_pointer_to_a_missing_record()
    {
        var land = Modify(LandRecord) with
        {
            SpatialPointerControl = Control(S57UpdateInstruction.Insert, 5, 1),
            SpatialPointers = [Ptr(999, usage: 1)],
        };

        AssertFires("34", Step(Update([land])));
    }

    [Fact]
    public void Check_34_does_not_fire_on_a_pointer_to_a_record_the_update_inserts()
        => Assert.DoesNotContain(Step(ConformantUpdate()), f => f.RuleId == "S58-34");

    [Fact]
    public void Check_35_fires_on_a_version_out_of_sequence()
    {
        var landmark = Modify(LandmarkRecord, version: 3) with { Attributes = [new S57AttributeValue { AttributeCode = Attr("HEIGHT", "10").Attl, Value = "10" }] };

        AssertFires("35", Step(Update([landmark])));
    }

    // ── Update files ────────────────────────────────────────────────────

    [Fact]
    public void Check_36a_fires_on_a_delete_that_holds_attributes()
    {
        var landmark = CellFeature(LandmarkRecord) with { UpdateInstruction = S57UpdateInstruction.Delete, RecordVersion = 2, SpatialPointers = [] };

        AssertFires("36a", S58Rules.UpdateFileRules.Run(Update([landmark])).Findings);
    }

    [Fact]
    public void Check_36b_fires_on_a_modify_that_holds_nothing()
        => AssertFires("36b", S58Rules.UpdateFileRules.Run(Update([Modify(LandmarkRecord)])).Findings);

    [Fact]
    public void Checks_36a_and_36b_skip_a_base_cell()
        => Assert.DoesNotContain(S58Rules.UpdateFileRules.Run(Cell()).Findings, f => f.RuleId is "S58-36a" or "S58-36b");

    // ── Encoding ────────────────────────────────────────────────────────

    private static readonly string[] DataSet = ["0001", "DSID", "DSSI"];

    private static IReadOnlyList<ValidationFinding> Encoding(bool isUpdate, params string[][] records)
        => S58Rules.EncodingRules.Run(S58EncodedFile.FromRecords(UpdateName, isUpdate, [DataSet, .. records])).Findings;

    [Fact]
    public void A_conformant_encoding_passes()
        => Assert.Empty(Encoding(true, ["0001", "VRID", "VRPC", "VRPT", "SGCC", "SG2D"], ["0001", "FRID", "FOID", "FSPC", "FSPT"]));

    [Fact]
    public void Check_555a_fires_on_a_feature_record_before_a_vector_record()
        => AssertFires("555a", Encoding(false, ["0001", "FRID", "FOID"], ["0001", "VRID", "SG2D"]));

    [Fact]
    public void Check_555a_fires_on_a_node_after_an_edge_in_an_update_but_not_on_deletes()
    {
        var edge = Edge(11, 1, 2) with { UpdateInstruction = S57UpdateInstruction.Modify, RecordVersion = 2, VectorPointers = [], Coordinates2D = [new S57Coordinate2D { X = 0, Y = 50 }], CoordinateControl = Control(S57UpdateInstruction.Insert, 1, 1) };
        var node = Node(30, 40, 40, connected: false) with { UpdateInstruction = S57UpdateInstruction.Insert, RecordVersion = 1 };
        var deleted = Node(21, 50, 50, connected: false) with { UpdateInstruction = S57UpdateInstruction.Delete, RecordVersion = 2, Coordinates2D = [] };

        AssertFires("555a", S58Rules.UpdateFileRules.Run(Update(vectors: [edge, node])).Findings);
        Assert.DoesNotContain(S58Rules.UpdateFileRules.Run(Update(vectors: [edge, deleted])).Findings, f => f.RuleId == "S58-555a");
    }

    [Fact]
    public void Check_38_fires_on_a_repeated_control_field_in_an_update()
    {
        var findings = Encoding(true, ["0001", "FRID", "FOID", "FFPC", "FFPC", "FFPT"]);

        AssertFires("38", findings);
        AssertFires("536", findings);
    }

    [Fact]
    public void Check_536_fires_on_a_repeated_field()
        => AssertFires("536", Encoding(false, ["0001", "FRID", "FOID", "ATTF", "ATTF"]));

    [Fact]
    public void Check_540b_fires_on_a_prohibited_field()
        => AssertFires("540b", Encoding(false, ["0001", "DSPM", "DSPR"]));

    [Fact]
    public void Check_540b_fires_on_a_prohibited_record()
        => AssertFires("540b", Encoding(false, ["0001", "CATD"]));

    [Fact]
    public void Encoded_file_reads_the_field_tags_of_a_written_cell()
    {
        var file = S58EncodedFile.Read("AA5TEST1.000", false, Written(Cell()));

        Assert.Equal("DSID", file.Records[0].Kind);
        Assert.Contains(file.Records, r => r.Kind == "FRID" && r.Tags.Contains("FSPT"));
        Assert.Empty(S58Rules.EncodingRules.Run(file).Findings);
    }

    // ── Exchange sets ───────────────────────────────────────────────────

    // The writer encodes base cells, whose records are all inserts.
    private static byte[] Written(S57Document cell) => S57DocumentWriter.Write(cell with
    {
        FeatureRecords = [.. cell.FeatureRecords.Select(f => f with { UpdateInstruction = S57UpdateInstruction.Insert })],
        VectorRecords = [.. cell.VectorRecords.Select(v => v with { UpdateInstruction = S57UpdateInstruction.Insert })],
    });

    [Fact]
    public void ValidateExchangeSet_walks_each_cell_update_sequence()
    {
        var landmark = Modify(LandmarkRecord, version: 3) with { Attributes = [new S57AttributeValue { AttributeCode = Attr("HEIGHT", "10").Attl, Value = "10" }] };
        var update = Update([landmark]);
        var set = new S58ExchangeSet
        {
            DirectoryName = S58ExchangeSet.RootDirectoryName,
            Files =
            [
                new S58ExchangeSetFile("AA5TEST1.000", entry: null, Cell(), Written(Cell())),
                new S58ExchangeSetFile(UpdateName, entry: null, update),
            ],
        };

        var report = S58Rules.ValidateExchangeSet(set);

        Assert.Contains(report.Findings, f => f.RuleId == "S58-35" && f.DatasetId == UpdateName);
        Assert.DoesNotContain(report.Findings, f => f.RuleId is "S58-536" or "S58-540b" or "S58-38");
    }
}
