using EncDotNet.Iso8211;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>
/// Reads the ISO 8211 records of an S-101 file for the S-158:101 checks on its
/// encoding that <see cref="S101DocumentReader"/> doesn't keep: the order of
/// the records and the update control fields of S-101 Annex B §6 (<c>FRID</c>
/// with <c>FOID</c>, <c>CCID</c> with <c>CUCO</c> and <c>CCOC</c>,
/// <c>COCC</c> with <c>C2IL</c>).
/// </summary>
internal static class S101EncodingChecks
{
    /// <summary>One problem: the check it fails, what's wrong and the record it is about.</summary>
    public sealed record Problem(string CheckId, ValidationMessage Message, string? RelatedId = null);

    // Record order (S-101 Annex B-1): the dataset record, the CRS record,
    // information types, points, multi points, curves, composite curves,
    // surfaces, then features.
    private static readonly string[] RecordOrder = ["DSID", "CSID", "IRID", "PRID", "MRID", "CRID", "CCID", "SRID", "FRID"];

    private const byte Insert = 1;
    private const byte Delete = 2;
    private const byte Modify = 3;

    /// <summary>
    /// The encoding problems of the file <paramref name="content"/>.
    /// <paramref name="before"/> is the dataset the file updates (the base
    /// cell with the earlier updates applied), for check 101_2016; it is
    /// <see langword="null"/> for a base cell.
    /// </summary>
    public static IReadOnlyList<Problem> Check(byte[] content, S101Document? before)
    {
        var problems = new List<Problem>();
        Iso8211DataDescriptiveRecord? ddr = null;
        (int Rank, string Tag)? last = null;
        var orderReported = false;

        IEnumerable<Iso8211Record> records;
        try
        {
            records = Iso8211DocumentReader.Read(content).Records;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return problems;
        }

        foreach (var record in records)
        {
            if (record.IsDataDescriptiveRecord)
            {
                ddr ??= Iso8211DataDescriptiveRecordReader.Read(record);
                continue;
            }
            if (ddr is null) break;

            var tag = record.Fields.Select(f => f.Tag).FirstOrDefault(t => t != "0001");
            if (tag is not null && Array.IndexOf(RecordOrder, tag) is >= 0 and var rank)
            {
                if (!orderReported && last is { } previous && rank < previous.Rank)
                {
                    problems.Add(new Problem("101_2020", $"Record {tag} follows record {previous.Tag}; S-101 Annex B-1 puts {tag} records first."));
                    orderReported = true;
                }
                if (last is null || rank > last.Value.Rank) last = (rank, tag);
            }

            switch (tag)
            {
                case "FRID":
                    CheckFeature(record, ddr, problems);
                    break;
                case "CCID":
                    CheckCompositeCurve(record, ddr, before, problems);
                    break;
                case "CRID":
                    CheckCurve(record, ddr, problems);
                    break;
            }
        }

        return problems;
    }

    // 101_2017 and 101_2018 (S-101 Annex B-6.1.29): an inserted feature has a
    // FOID; a deleted or modified one doesn't.
    private static void CheckFeature(Iso8211Record record, Iso8211DataDescriptiveRecord ddr, List<Problem> problems)
    {
        if (Read(record, ddr, "FRID") is not { } frid) return;
        var rcid = frid.TryGetSubfield<uint>("RCID", out var id) ? id : 0;
        if (!frid.TryGetSubfield<byte>("RUIN", out var ruin)) return;
        var hasFoid = record.GetFieldByTag("FOID") is not null;
        var related = $"feature:{rcid}";
        if (ruin == Insert && !hasFoid)
            problems.Add(new Problem("101_2017", $"Feature record {rcid} is inserted without a FOID field.", related));
        if (ruin is Delete or Modify && hasFoid)
            problems.Add(new Problem("101_2018", ruin == Delete
                ? (ValidationMessage)$"Feature record {rcid} is deleted with a FOID field, which only an insert carries."
                : $"Feature record {rcid} is modified with a FOID field, which only an insert carries.", related));
    }

    // 101_2010–101_2016 (S-101 Annex B-6.1.25): a composite curve's CUCO and
    // CCOC fields agree with its update instruction.
    private static void CheckCompositeCurve(Iso8211Record record, Iso8211DataDescriptiveRecord ddr, S101Document? before, List<Problem> problems)
    {
        if (Read(record, ddr, "CCID") is not { } ccid) return;
        var rcid = ccid.TryGetSubfield<uint>("RCID", out var id) ? id : 0;
        if (!ccid.TryGetSubfield<byte>("RUIN", out var ruin)) return;
        var related = $"curve:{rcid}";

        var components = 0;
        if (ddr.GetFieldDefinition("CUCO") is { } cucoDefinition)
        {
            foreach (var field in record.GetFieldsByTag("CUCO"))
                components += new Iso8211FieldReader(cucoDefinition, field.Data).GetSubfieldValues<uint>("RRID").Count();
        }
        var hasCuco = record.GetFieldByTag("CUCO") is not null;
        var hasCcoc = record.GetFieldByTag("CCOC") is not null;

        if (ruin == Insert && !hasCuco)
            problems.Add(new Problem("101_2010", $"Composite curve record {rcid} is inserted without a CUCO field.", related));
        if (ruin == Delete && hasCuco)
            problems.Add(new Problem("101_2011", $"Composite curve record {rcid} is deleted with a CUCO field.", related));
        if (ruin == Modify && !hasCcoc)
            problems.Add(new Problem("101_2012", $"Composite curve record {rcid} is modified without a CCOC field.", related));
        if (ruin is Insert or Delete && hasCcoc)
            problems.Add(new Problem("101_2013", ruin == Insert
                ? (ValidationMessage)$"Composite curve record {rcid} is inserted with a CCOC field, which only a modify carries."
                : $"Composite curve record {rcid} is deleted with a CCOC field, which only a modify carries.", related));

        if (Read(record, ddr, "CCOC") is not { } ccoc) return;
        if (!ccoc.TryGetSubfield<byte>("CCUI", out var ccui)) return;
        ccoc.TryGetSubfield<ushort>("CCIX", out var ccix);
        ccoc.TryGetSubfield<ushort>("NCCO", out var ncco);

        if (ccui == Delete && hasCuco)
            problems.Add(new Problem("101_2014", $"Composite curve record {rcid} deletes curve components with a CUCO field.", related));
        if (ccui is Insert or Modify && ncco != components)
            problems.Add(new Problem("101_2015", $"Composite curve record {rcid} has CCOC NCCO {ncco}, but its CUCO field gives {components} curve components.", related));

        // CCIX is 1-based. An insert may add after the last component; a delete
        // or modify addresses NCCO existing components.
        int? count = before is not null && before.CompositeCurves.TryGetValue(rcid, out var target) ? target.CurveComponents.Count : null;
        var valid = ccix >= 1 && count switch
        {
            null => true,
            { } n when ccui == Insert => ccix <= n + 1,
            { } n => ccix + Math.Max((int)ncco, 1) - 1 <= n,
        };
        if (!valid)
            problems.Add(new Problem("101_2016", count is { } c
                ? (ValidationMessage)$"Composite curve record {rcid} has CCOC CCIX {ccix} (NCCO {ncco}), outside its {c} curve components."
                : $"Composite curve record {rcid} has CCOC CCIX {ccix}; the index starts at 1.", related));
    }

    // 101_2008 (S-101 Annex B-6.1.18): a COCC that deletes coordinates carries no C2IL.
    private static void CheckCurve(Iso8211Record record, Iso8211DataDescriptiveRecord ddr, List<Problem> problems)
    {
        if (Read(record, ddr, "COCC") is not { } cocc || !cocc.TryGetSubfield<byte>("COUI", out var coui)) return;
        if (coui != Delete || record.GetFieldByTag("C2IL") is null) return;
        var rcid = Read(record, ddr, "CRID") is { } crid && crid.TryGetSubfield<uint>("RCID", out var id) ? id : 0;
        problems.Add(new Problem("101_2008", $"Curve record {rcid} deletes coordinates (COCC COUI 2) and carries a C2IL field.", $"curve:{rcid}"));
    }

    private static Iso8211FieldReader? Read(Iso8211Record record, Iso8211DataDescriptiveRecord ddr, string tag)
        => record.GetFieldByTag(tag) is { } field && ddr.GetFieldDefinition(tag) is { } definition
            ? new Iso8211FieldReader(definition, field.Data)
            : null;
}
