using EncDotNet.S100.Validation;
using EncDotNet.S57;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Union;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 Critical checks 23 (§3.1), 548a and 555a (§3.2) on the
// parsed cell, and 555a's record-kind order on the ISO 8211 encoding.
public static partial class S58Rules
{
    /// <summary>
    /// <c>S58-23</c> (C, §3.1): coordinates are <c>SG2D</c> or <c>SG3D</c>
    /// fields; a vector record holds no arc or curve (<c>ARCC</c> with
    /// <c>AR2D</c>, <c>EL2D</c> or <c>CT2D</c>) (S-57 Part 3 §5.1.4).
    /// </summary>
    public static IValidationRule<S57Document> CoordinatesArePoints { get; } = Rule("23", (doc, rule) =>
        doc.VectorRecords.Where(v => v.ArcCurves.Count > 0)
            .Select(v => rule.Finding(doc, $"{VectorName(v.RecordName)} holds {v.ArcCurves.Count} arc or curve definition(s); ENC coordinates are SG2D or SG3D.", point: NodePosition(doc, v))));

    /// <summary>
    /// <c>S58-548a</c> (C, §3.2): the <c>M_COVR</c> meta objects (CATCOV 1 and
    /// 2 together) cover the whole cell, the rectangle their extent spans
    /// (S-57 Appendix B.1 §3.4). A gap wider than one coordinate unit fails.
    /// </summary>
    public static IValidationRule<S57Document> CoverageFillsCell { get; } = Rule("548a", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var areas = doc.FeatureRecords
            .Where(f => f.ObjectCode == S57ObjectCode.M_COVR && f.Primitive == S57GeometricPrimitive.Area)
            .Select(cell.ValidGeometry)
            .OfType<Geometry>()
            .ToList();
        if (areas.Count == 0) return [];
        var union = UnaryUnionOp.Union(areas);
        var extent = union.EnvelopeInternal;
        var gap = S58Cell.Factory.ToGeometry(extent).Difference(union);
        // A sliver one coordinate unit wide along the boundary is rounding.
        if (gap.IsEmpty || gap.Area <= 2 * (extent.Width + extent.Height)) return [];
        var at = gap.InteriorPoint is { IsEmpty: false } p ? Position(doc, p.Coordinate) : null;
        return [rule.Finding(doc, $"The M_COVR objects leave {gap.Area / extent.Area:P2} of the cell's extent uncovered; CATCOV 1 and 2 together cover the whole cell.", point: at)];
    });

    /// <summary>
    /// <c>S58-555a</c> (C, §3.2): vector records list nodes before edges, and
    /// feature records list meta and geo features before collections (S-57
    /// ENC PS §6.1.1). The orders 555b checks are its exceptions. A delete
    /// record in an update is left out. Records an applied update appended
    /// aren't in file order, so the rule skips a cell whose DSID <c>UPDN</c>
    /// isn't 0; <see cref="UpdateFileRules"/> runs it on each update file and
    /// <see cref="EncodingRules"/> checks that vector records come before
    /// feature records.
    /// </summary>
    public static IValidationRule<S57Document> BaseCellRecordOrder { get; } = Rule("555a", (doc, rule) =>
        UpdateNumberOf(doc) is null or 0 ? RecordOrder(doc, rule) : []);

    /// <summary><c>S58-555a</c> (C, §3.2) for an update file read on its own; see <see cref="BaseCellRecordOrder"/>.</summary>
    public static IValidationRule<S57Document> UpdateFileRecordOrder { get; } = Rule("555a", (doc, rule) =>
        UpdateNumberOf(doc) is null or 0 ? [] : RecordOrder(doc, rule));

    /// <summary>
    /// <c>S58-555a</c> (C, §3.2) on the encoding: the data set records (DSID,
    /// then DSPM) come first, then the vector records, then the feature
    /// records (S-57 ENC PS §6.1.1).
    /// </summary>
    public static IValidationRule<S58EncodedFile> RecordKindOrder { get; } = EncodedRule("555a", (file, rule) =>
    {
        S58EncodedRecord? previous = null;
        foreach (var record in file.Records)
        {
            if (previous is not null && KindRank(record.Kind) < KindRank(previous.Kind))
                return [rule.Finding(file.Name, $"Record {record.Number} ({record.Kind}) comes after record {previous.Number} ({previous.Kind}); data set records come first, then vector records, then feature records.")];
            if (previous is null || KindRank(record.Kind) > KindRank(previous.Kind)) previous = record;
        }
        return [];
    });

    private static IValidationRule<S57Document>[] CellStructureRules =>
    [
        CoordinatesArePoints,
        CoverageFillsCell,
        BaseCellRecordOrder,
    ];

    private static int KindRank(string? kind) => kind switch
    {
        "DSID" => 0,
        "DSPM" => 1,
        "VRID" => 2,
        "FRID" => 3,
        _ => 4,
    };

    private static IEnumerable<ValidationFinding> RecordOrder(S57Document doc, CheckRule rule)
    {
        var findings = new List<ValidationFinding>();
        var edge = doc.VectorRecords.FirstOrDefault(v => v.RecordName.RecordNameCode == S58Cell.RcnmEdge && v.UpdateInstruction != S57UpdateInstruction.Delete);
        if (edge is not null)
        {
            var node = doc.VectorRecords
                .SkipWhile(v => !ReferenceEquals(v, edge))
                .FirstOrDefault(v => v.RecordName.RecordNameCode is S58Cell.RcnmIsolatedNode or S58Cell.RcnmConnectedNode && v.UpdateInstruction != S57UpdateInstruction.Delete);
            if (node is not null)
                findings.Add(rule.Finding(doc, $"{VectorName(node.RecordName)} comes after {VectorName(edge.RecordName)}; nodes come before edges."));
        }

        var collection = doc.FeatureRecords.FirstOrDefault(f => IsCollection(f) && f.UpdateInstruction != S57UpdateInstruction.Delete);
        if (collection is not null)
        {
            var feature = doc.FeatureRecords
                .SkipWhile(f => !ReferenceEquals(f, collection))
                .FirstOrDefault(f => !IsCollection(f) && f.UpdateInstruction != S57UpdateInstruction.Delete);
            if (feature is not null)
                findings.Add(rule.Finding(doc, $"{Describe(feature)} comes after the collection {Describe(collection)}; meta and geo features come before collections.", FeatureId(feature)));
        }
        return findings;
    }
}
