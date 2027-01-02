using System.Buffers.Binary;
using EncDotNet.Iso8211;
using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using static EncDotNet.S100.Datasets.S57.Tests.Validation.S58TestCell;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Synthetic-fixture tests for the S-58 checks on the ISO 8211 subfield
/// encoding (<see cref="S58Rules.EncodingRules"/>): 26a, 27, 28, 90b, 90c and
/// 520f. Each test writes the conformant cell with <see cref="S57DocumentWriter"/>
/// and changes one field or field description.
/// </summary>
public class S58EncodingRulesTests
{
    private const string BaseName = "AA5TEST1.000";
    private const ushort Nobjnm = 301;

    [Fact]
    public void A_written_conformant_cell_passes()
        => Assert.Empty(Findings(Written(Conformant())));

    [Fact]
    public void Read_keeps_the_ddr_and_counts_the_records()
    {
        var file = S58EncodedFile.Read(BaseName, false, Written(Conformant()));

        Assert.Contains(file.Fields, f => f.Tag == "FRID" && f.Subfields[0] == new S58SubfieldDescription("RCNM", "b11"));
        Assert.NotNull(file.DeclaredCounts);
        Assert.Equal(file.DeclaredCounts, file.Counts);
        Assert.True(file.Counts.Geo > 0 && file.Counts.Meta > 0 && file.Counts.Edges > 0);
        Assert.Empty(file.Problems);
    }

    [Fact]
    public void Check_26a_fires_on_a_coded_subfield_outside_its_values()
    {
        // FRID: RCNM(1) RCID(4) PRIM(1) …; PRIM 7 isn't point, line, area or none.
        var file = Recode(Written(Conformant()), (tag, data) => tag == "FRID" ? With(data, 5, 7) : data);

        AssertFires("26a", Findings(file), "FRID PRIM is 7");
    }

    [Fact]
    public void Check_26a_fires_on_cartographic_records_declared_in_dssi()
    {
        // DSSI: DSTR AALL NALL (1 byte each), then NOMR, NOCR … (4 bytes each).
        var file = Recode(Written(Conformant()), (tag, data) => tag == "DSSI" ? WithUInt32(data, 7, 2) : data);
        var findings = Findings(file);

        AssertFires("26a", findings, "DSSI NOCR is 2");
        AssertFires("28", findings, "NOCR is 2");
    }

    [Fact]
    public void Check_26a_fires_on_a_wrong_s57_edition()
        => AssertFires("26a", Findings(Written(Conformant(), dsid => dsid with { S57EditionNumber = "03.0" })), "STED");

    [Fact]
    public void Check_27_fires_on_a_ddr_format_that_is_not_s57s()
    {
        var file = Recode(Written(Conformant()), describe: d => d.Tag == "DSID" ? Reformat(d, "RCNM", new Iso8211SubfieldFormat { FormatType = Iso8211SubfieldFormatType.UnsignedInteger, Width = 2 }) : d);

        AssertFires("27", Findings(file), "RCNM b12, where S-57 has RCNM b11");
    }

    [Fact]
    public void Check_27_fires_on_a_field_that_does_not_split_into_its_subfields()
    {
        var file = Recode(Written(Conformant()), (tag, data) => tag == "FOID" ? [.. data, 0] : data);

        AssertFires("27", Findings(file), "FOID holds 9 bytes");
    }

    [Fact]
    public void Check_27_fires_on_a_date_that_is_not_yyyymmdd()
        => AssertFires("27", Findings(Written(Conformant(), dsid => dsid with { IssueDate = "2026-1-1" })), "DSID ISDT");

    [Fact]
    public void Check_27_fires_on_a_comment_that_is_not_basic_text()
        => AssertFires("27", Findings(Written(Conformant(), dsid => dsid with { Comment = "Côte" })), "DSID COMT");

    [Fact]
    public void Check_28_fires_on_a_record_count_that_does_not_match()
    {
        // NOED is the seventh count, after DSTR, AALL and NALL.
        var file = Recode(Written(Conformant()), (tag, data) => tag == "DSSI" ? WithUInt32(data, 3 + 6 * 4, 999) : data);

        AssertFires("28", Findings(file), "DSSI NOED is 999");
    }

    [Fact]
    public void Check_28_counts_an_inland_m_nsys_as_a_meta_record()
    {
        // The inland ENC catalogue codes m_nsys 17018 (PRSP 10). The
        // catalogue in EncDotNet.S57 files it as geo, and so does its writer's
        // DSSI, so compare with the maritime cell's M_NSYS.
        var cell = Conformant();
        var nsys = cell.Of(S57ObjectCode.M_NSYS);
        cell.Features[cell.Features.IndexOf(nsys)] = nsys with { ObjectCode = (S57ObjectCode)17018 };
        var inland = S58EncodedFile.Read(BaseName, false, Written(cell, dsid => dsid with { ProductSpecification = 10 }));
        var maritime = S58EncodedFile.Read(BaseName, false, Written(Conformant()));

        Assert.Equal(maritime.Counts, inland.Counts);
    }

    [Fact]
    public void Check_90b_fires_on_a_base_file_that_describes_update_controls()
    {
        var file = Recode(Written(Conformant()), extra: [Control("FFPC")]);

        AssertFires("90b", Findings(file), "FFPC");
        Assert.DoesNotContain(Findings(file, isUpdate: true), f => f.RuleId is "S58-90b" or "S58-90c");
    }

    [Fact]
    public void Check_90c_fires_on_an_update_file_that_describes_a_field_an_enc_does_not_use()
    {
        var file = Recode(Written(Conformant()), extra: [Control("DSPR")]);

        AssertFires("90c", Findings(file, isUpdate: true), "DSPR");
    }

    [Fact]
    public void Natf_at_lexical_level_2_with_two_byte_terminators_passes()
        => Assert.Empty(Findings(Written(NationalName(2))));

    [Fact]
    public void Check_520f_fires_on_one_byte_terminators_at_lexical_level_2()
    {
        var level1 = Fields(Written(NationalName(1)), "NATF").Single();
        var file = Recode(Written(NationalName(2)), (tag, data) => tag == "NATF" ? level1 : data);

        AssertFires("520f", Findings(file), "NATF");
    }

    [Fact]
    public void Check_520f_fires_on_two_byte_terminators_at_lexical_level_1()
    {
        var level2 = Fields(Written(NationalName(2)), "NATF").Single();
        var file = Recode(Written(NationalName(1)), (tag, data) => tag == "NATF" ? level2 : data);

        AssertFires("520f", Findings(file), "NATF");
    }

    [Fact]
    public void A_systematic_problem_is_reported_a_limited_number_of_times()
    {
        var file = Recode(Written(Conformant()), (tag, data) => tag == "FRID" ? With(data, 5, 7) : data);
        var cell = Conformant();
        for (var i = 0; i < 30; i++) cell.Features.Add(cell.Features[^1] with { RecordName = new S57RecordName { RecordNameCode = 100, RecordId = 1000 + i } });
        var many = Recode(Written(cell), (tag, data) => tag == "FRID" ? With(data, 5, 7) : data);

        Assert.True(Findings(many).Count(f => f.RuleId == "S58-26a") <= 21);
        Assert.Contains(Findings(many), f => f.RuleId == "S58-26a" && f.Message.Contains("more records", StringComparison.Ordinal));
        Assert.NotEmpty(Findings(file));
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static IReadOnlyList<ValidationFinding> Findings(byte[] content, bool isUpdate = false)
        => S58Rules.EncodingRules.Run(S58EncodedFile.Read(isUpdate ? "AA5TEST1.001" : BaseName, isUpdate, content)).Findings;

    private static void AssertFires(string check, IReadOnlyList<ValidationFinding> findings, string fragment)
        => Assert.Contains(findings, f => f.RuleId == $"S58-{check}" && f.Message.Contains(fragment, StringComparison.Ordinal));

    private static S58TestCell NationalName(int level)
    {
        var cell = Conformant();
        cell.NatfLexicalLevel = level;
        var landmark = cell.Of(S57ObjectCode.LNDMRK);
        cell.Features[cell.Features.IndexOf(landmark)] = landmark with { NationalAttributes = [new S57AttributeValue { AttributeCode = Nobjnm, Value = "Phare" }] };
        return cell;
    }

    // The writer encodes base cells, whose records are all inserts.
    private static byte[] Written(S58TestCell cell, Func<S57DataSetIdentification, S57DataSetIdentification>? dsid = null)
    {
        var doc = cell.Build();
        return S57DocumentWriter.Write(doc with
        {
            DataSetIdentification = doc.DataSetIdentification is { } id && dsid is not null ? dsid(id) : doc.DataSetIdentification,
            FeatureRecords = [.. doc.FeatureRecords.Select(f => f with { UpdateInstruction = S57UpdateInstruction.Insert })],
            VectorRecords = [.. doc.VectorRecords.Select(v => v with { UpdateInstruction = S57UpdateInstruction.Insert })],
        });
    }

    private static IEnumerable<byte[]> Fields(byte[] content, string tag)
        => Iso8211DocumentReader.Read(content).DataRecords.SelectMany(r => r.Fields).Where(f => f.Tag == tag).Select(f => f.Data.ToArray());

    // Writes the file again with its data fields and field descriptions
    // changed. EncDotNet.Iso8211 hands out field data without the field
    // terminator and appends one when writing.
    private static byte[] Recode(
        byte[] content, Func<string, byte[], byte[]>? field = null,
        Func<Iso8211FieldDefinition, Iso8211FieldDefinition>? describe = null, IEnumerable<Iso8211FieldDefinition>? extra = null)
    {
        var document = Iso8211DocumentReader.Read(content);
        var options = new Iso8211WriterOptions();
        var ddrRecord = document.DataDescriptiveRecord ?? throw new InvalidOperationException("The file has no DDR.");
        var ddr = Iso8211DataDescriptiveRecordReader.Read(ddrRecord);
        var builder = new Iso8211DocumentBuilder().AddRecord(Iso8211DataDescriptiveRecordWriter.BuildDdr(
            ddr.FieldDefinitions.Select(d => describe?.Invoke(d) ?? d).Concat(extra ?? []),
            ddrRecord.Leader.FieldControlLength, options));
        foreach (var record in document.DataRecords)
        {
            var rebuilt = new Iso8211RecordBuilder(options);
            foreach (var f in record.Fields)
                rebuilt.AddField(f.Tag, field?.Invoke(f.Tag, f.Data.ToArray()) ?? f.Data.ToArray());
            builder.AddRecord(rebuilt);
        }
        return Iso8211DocumentWriter.Write(builder.Build(), options);
    }

    private static Iso8211FieldDefinition Reformat(Iso8211FieldDefinition definition, string label, Iso8211SubfieldFormat format)
    {
        var subfields = definition.SubfieldDefinitions.Select(s => s.Name == label ? s with { Format = format } : s).ToList();
        return definition with { SubfieldDefinitions = subfields, FormatControls = FormatControls(subfields) };
    }

    private static string FormatControls(IEnumerable<Iso8211SubfieldDefinition> subfields)
        => "(" + string.Join(",", subfields.Select(s => s.Format.FormatType switch
        {
            Iso8211SubfieldFormatType.UnsignedInteger => $"b1{s.Format.ByteSize}",
            Iso8211SubfieldFormatType.CharacterData => s.Format.IsVariableLength ? "A" : $"A({s.Format.Width})",
            Iso8211SubfieldFormatType.Real => $"R({s.Format.Width})",
            Iso8211SubfieldFormatType.BitString => $"B({s.Format.ByteSize * 8})",
            Iso8211SubfieldFormatType.SignedInteger => $"b2{s.Format.ByteSize}",
            _ => "A",
        })) + ")";

    private static Iso8211FieldDefinition Control(string tag)
    {
        var u1 = new Iso8211SubfieldFormat { FormatType = Iso8211SubfieldFormatType.UnsignedInteger, Width = 1 };
        var u2 = new Iso8211SubfieldFormat { FormatType = Iso8211SubfieldFormatType.UnsignedInteger, Width = 2 };
        List<Iso8211SubfieldDefinition> subfields =
        [
            new() { Name = "UI", Format = u1, Index = 0 },
            new() { Name = "IX", Format = u2, Index = 1 },
            new() { Name = "NC", Format = u2, Index = 2 },
        ];
        return new Iso8211FieldDefinition
        {
            Tag = tag,
            DataStructureCode = Iso8211DataStructureCode.Vector,
            DataTypeCode = Iso8211DataTypeCode.MixedDataTypes,
            FieldName = tag,
            ArrayDescriptor = "UI!IX!NC",
            FormatControls = FormatControls(subfields),
            SubfieldDefinitions = subfields,
        };
    }

    private static byte[] With(byte[] data, int offset, byte value)
    {
        var copy = data.ToArray();
        copy[offset] = value;
        return copy;
    }

    private static byte[] WithUInt32(byte[] data, int offset, uint value)
    {
        var copy = data.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(offset), value);
        return copy;
    }
}
