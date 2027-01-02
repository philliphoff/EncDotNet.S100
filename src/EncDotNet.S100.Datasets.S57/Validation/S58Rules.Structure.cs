using EncDotNet.S100.DataModel;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 §3.1 (S-57 data structure) Critical checks that can be run on
// the parsed cell. The checks that need the ISO 8211 encoding itself (23,
// 26a, 27, 28) or the update files apart from the base (29, 30, 32–36, 38)
// come in a later slice.
public static partial class S58Rules
{
    // ── Records (S-57 Part 3 §2.2, §4.3) ────────────────────────────────

    /// <summary><c>S58-3</c> (C): a record name (RCNM + RCID) is unique in the cell (S-57 Part 3 §2.2).</summary>
    public static IValidationRule<S57Document> UniqueRecordNames { get; } = Rule("3", (doc, rule) =>
        doc.FeatureRecords.Select(f => f.RecordName)
            .Concat(doc.VectorRecords.Select(v => v.RecordName))
            .GroupBy(S58Cell.Key)
            .Where(g => g.Count() > 1)
            .Select(g => rule.Finding(doc, $"Record name RCNM {g.Key.Rcnm}, RCID {g.Key.Rcid} is used by {g.Count()} records.")));

    /// <summary>
    /// <c>S58-4</c> (C): a feature record has RCNM 100, and a vector record
    /// 110, 120, 130 or 140 (S-57 Part 3 §2.2.1, Table 2.2).
    /// </summary>
    public static IValidationRule<S57Document> RecordNameCodes { get; } = Rule("4", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.RecordName.RecordNameCode != S58Cell.RcnmFeature)
            .Select(f => rule.Finding(doc, $"Feature record RCID {f.RecordName.RecordId} has RCNM {f.RecordName.RecordNameCode}; it must be 100."))
            .Concat(doc.VectorRecords
                .Where(v => v.RecordName.RecordNameCode is not (S58Cell.RcnmIsolatedNode or S58Cell.RcnmConnectedNode or S58Cell.RcnmEdge or S58Cell.RcnmFace))
                .Select(v => rule.Finding(doc, $"Vector record RCID {v.RecordName.RecordId} has RCNM {v.RecordName.RecordNameCode}; it must be 110, 120, 130 or 140."))));

    /// <summary><c>S58-5</c> (C): RCID is between 1 and 2³²−2 (S-57 Part 3 §2.2.2).</summary>
    public static IValidationRule<S57Document> RecordIds { get; } = Rule("5", (doc, rule) =>
        new[] { doc.DataSetIdentification?.RecordName, doc.DataSetParameters?.RecordName }.OfType<S57RecordName>()
            .Concat(doc.FeatureRecords.Select(f => f.RecordName))
            .Concat(doc.VectorRecords.Select(v => v.RecordName))
            .Where(n => unchecked((uint)n.RecordId) is 0 or uint.MaxValue)
            .Select(n => rule.Finding(doc, $"RCNM {n.RecordNameCode} record has RCID {unchecked((uint)n.RecordId)}; it must be 1 to 4294967294.")));

    /// <summary>
    /// <c>S58-7</c> (C): a feature's AGEN is 1–65534, FIDN 1–2³²−2 and FIDS
    /// 1–65534 (S-57 Part 3 §4.3.1, §4.3.2).
    /// </summary>
    public static IValidationRule<S57Document> FeatureObjectIdentifiers { get; } = Rule("7", (doc, rule) =>
        doc.FeatureRecords.Where(f =>
            f.RecordName.AgencyCode is < 1 or > 65534
            || unchecked((uint)f.RecordName.FeatureId) is 0 or uint.MaxValue
            || f.RecordName.FeatureSubdivision is < 1 or > 65534)
        .Select(f => rule.Finding(doc,
            $"{Describe(f)} has AGEN {f.RecordName.AgencyCode}, FIDN {unchecked((uint)f.RecordName.FeatureId)}, FIDS {f.RecordName.FeatureSubdivision}; AGEN and FIDS must be 1 to 65534, FIDN 1 to 4294967294.",
            FeatureId(f))));

    /// <summary><c>S58-8</c> (C): a feature doesn't repeat an attribute code in ATTF or NATF (S-57 Part 3 §4.4, §4.5).</summary>
    public static IValidationRule<S57Document> UniqueAttributeCodes { get; } = Rule("8", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => f.Attributes.Concat(f.NationalAttributes)
            .GroupBy(a => a.AttributeCode)
            .Where(g => g.Count() > 1)
            .Select(g => rule.Finding(doc, $"{Describe(f)} has attribute {AttributeName(g.Key)} {g.Count()} times.", FeatureId(f)))));

    // ── Spatial pointers (S-57 Part 3 §4.7) ─────────────────────────────

    /// <summary><c>S58-9a</c> (C): a line feature's FSPT ORNT is 1 or 2 (S-57 Part 3 §4.7.2).</summary>
    public static IValidationRule<S57Document> LineOrientation { get; } =
        PointerRule("9a", S57GeometricPrimitive.Line, "ORNT", p => (int)p.Orientation, [1, 2]);

    /// <summary><c>S58-9b</c> (C): a line feature's FSPT USAG is null (255) (S-57 Part 3 §4.7.2).</summary>
    public static IValidationRule<S57Document> LineUsage { get; } =
        PointerRule("9b", S57GeometricPrimitive.Line, "USAG", p => (int)p.Usage, [255]);

    /// <summary><c>S58-9c</c> (C): a line feature's FSPT MASK is null (255), 1 or 2 (S-57 Part 3 §4.7.2).</summary>
    public static IValidationRule<S57Document> LineMask { get; } =
        PointerRule("9c", S57GeometricPrimitive.Line, "MASK", p => (int)p.Mask, [1, 2, 255]);

    /// <summary><c>S58-10c</c> (C): a point feature's FSPT MASK is 255 (S-57 Part 3 §4.7.1).</summary>
    public static IValidationRule<S57Document> PointMask { get; } =
        PointerRule("10c", S57GeometricPrimitive.Point, "MASK", p => (int)p.Mask, [255]);

    /// <summary><c>S58-88a</c> (C): an area feature's FSPT ORNT is 1 or 2 (S-57 Part 3 §4.7.3).</summary>
    public static IValidationRule<S57Document> AreaOrientation { get; } =
        PointerRule("88a", S57GeometricPrimitive.Area, "ORNT", p => (int)p.Orientation, [1, 2]);

    /// <summary><c>S58-88b</c> (C): an area feature's FSPT USAG is 1, 2 or 3 (S-57 Part 3 §4.7.3).</summary>
    public static IValidationRule<S57Document> AreaUsage { get; } =
        PointerRule("88b", S57GeometricPrimitive.Area, "USAG", p => (int)p.Usage, [1, 2, 3]);

    /// <summary><c>S58-88c</c> (C): an area feature's FSPT MASK is 1, 2 or 255 (S-57 Part 3 §4.7.3).</summary>
    public static IValidationRule<S57Document> AreaMask { get; } =
        PointerRule("88c", S57GeometricPrimitive.Area, "MASK", p => (int)p.Mask, [1, 2, 255]);

    /// <summary>
    /// <c>S58-12</c> (C): every feature other than a C_AGGR or C_ASSO
    /// collection references a spatial record (S-57 Part 3 §4.7).
    /// </summary>
    public static IValidationRule<S57Document> FeaturesHaveGeometry { get; } = Rule("12", (doc, rule) =>
        doc.FeatureRecords
            .Where(f => f.ObjectCode is not (S57ObjectCode.C_AGGR or S57ObjectCode.C_ASSO) && f.SpatialPointers.Count == 0)
            .Select(f => rule.Finding(doc, $"{Describe(f)} references no spatial record.", FeatureId(f))));

    /// <summary>
    /// <c>S58-13a</c> (C): a line feature references its edges in sequence:
    /// edges that would chain in another order are reported here, not as
    /// 13b (S-57 Part 3 §4.7.2).
    /// </summary>
    public static IValidationRule<S57Document> LineEdgesInSequence { get; } = Rule("13a", (doc, rule) =>
        LineBreaks(doc, outOfSequence: true).Select(b => rule.Finding(doc,
            $"{Describe(b.Feature)} references its edges out of sequence (edge {b.Next} after edge {b.Previous}).",
            FeatureId(b.Feature))));

    /// <summary>
    /// <c>S58-13b</c> (C): each edge of a line feature starts, in the
    /// direction ORNT gives, at the node where the one before it finishes
    /// (S-57 Part 3 §5.1.3.2).
    /// </summary>
    public static IValidationRule<S57Document> LineEdgesChained { get; } = Rule("13b", (doc, rule) =>
        LineBreaks(doc, outOfSequence: false).Select(b => rule.Finding(doc,
            $"{Describe(b.Feature)}: edge {b.Next} doesn't start where edge {b.Previous} finishes.",
            FeatureId(b.Feature))));

    /// <summary>
    /// <c>S58-13c</c> (C): an area boundary references its edges in
    /// sequence; edges that would chain in another order are reported here,
    /// not as 13d (S-57 Part 3 §4.7.2, §4.7.3).
    /// </summary>
    public static IValidationRule<S57Document> RingEdgesInSequence { get; } = Rule("13c", (doc, rule) =>
        RingBreaks(doc, outOfSequence: true).Select(b => rule.Finding(doc,
            $"{Describe(b.Feature)}: a boundary references its edges out of sequence (edge {b.Next} after edge {b.Previous}).",
            FeatureId(b.Feature))));

    /// <summary>
    /// <c>S58-13d</c> (C): each edge of an area boundary starts where the one
    /// before it finishes (S-57 Part 3 §4.7.2, §4.7.3).
    /// </summary>
    public static IValidationRule<S57Document> RingEdgesChained { get; } = Rule("13d", (doc, rule) =>
        RingBreaks(doc, outOfSequence: false).Select(b => rule.Finding(doc,
            $"{Describe(b.Feature)}: a boundary's edge {b.Next} doesn't start where edge {b.Previous} finishes.",
            FeatureId(b.Feature))));

    // ── Area boundaries (S-57 Part 3 §4.7.3) ────────────────────────────

    /// <summary><c>S58-14</c> (C): an area's exterior boundary shares at most one node with each interior boundary (S-57 Part 3 §4.7.3).</summary>
    public static IValidationRule<S57Document> ExteriorSharesOneNodeWithInterior { get; } = Rule("14", (doc, rule) =>
        Areas(doc).SelectMany(a =>
        {
            var exterior = a.Rings.FirstOrDefault(r => r.IsExterior);
            if (exterior is null) return [];
            var nodes = exterior.NodeKeys;
            return a.Rings.Where(r => !r.IsExterior && r.NodeKeys.Count(nodes.Contains) > 1)
                .Select(_ => rule.Finding(doc, $"{Describe(a.Feature)}: an interior boundary shares more than one node with the exterior boundary.", FeatureId(a.Feature)));
        }));

    /// <summary><c>S58-15</c> (C): every boundary of an area closes (S-57 Part 3 §4.7.3.1).</summary>
    public static IValidationRule<S57Document> BoundariesClose { get; } = Rule("15", (doc, rule) =>
        Areas(doc).SelectMany(a => a.Rings.Where(r => !r.IsClosed)
            .Select(r => rule.Finding(doc, r.IsExterior
                ? (ValidationMessage)$"{Describe(a.Feature)}: the exterior boundary starting at edge {r.Edges[0].Pointer.Name.RecordId} doesn't close."
                : $"{Describe(a.Feature)}: the interior boundary starting at edge {r.Edges[0].Pointer.Name.RecordId} doesn't close.", FeatureId(a.Feature)))));

    /// <summary><c>S58-16</c> (C): an area's exterior boundary runs clockwise (S-57 Part 3 §4.7.3.2).</summary>
    public static IValidationRule<S57Document> ExteriorClockwise { get; } = Rule("16", (doc, rule) =>
        Areas(doc).SelectMany(a => a.Rings.Where(r => r.IsExterior && Clockwise(r) == false)
            .Select(_ => rule.Finding(doc, $"{Describe(a.Feature)}: the exterior boundary runs counter-clockwise.", FeatureId(a.Feature)))));

    /// <summary><c>S58-17</c> (C): an area's interior boundaries run counter-clockwise (S-57 Part 3 §4.7.3.2).</summary>
    public static IValidationRule<S57Document> InteriorCounterClockwise { get; } = Rule("17", (doc, rule) =>
        Areas(doc).SelectMany(a => a.Rings.Where(r => !r.IsExterior && Clockwise(r) == true)
            .Select(_ => rule.Finding(doc, $"{Describe(a.Feature)}: an interior boundary runs clockwise.", FeatureId(a.Feature)))));

    /// <summary><c>S58-18a</c> (C): an area has exactly one exterior boundary (S-57 Part 3 §4.7.3.2, §4.7.3.3).</summary>
    public static IValidationRule<S57Document> OneExteriorBoundary { get; } = Rule("18a", (doc, rule) =>
        Areas(doc).Where(a => a.Rings.Count > 0 && a.Rings.Count(r => r.IsExterior) != 1)
            .Select(a => rule.Finding(doc, $"{Describe(a.Feature)} has {a.Rings.Count(r => r.IsExterior)} exterior boundaries.", FeatureId(a.Feature))));

    /// <summary><c>S58-18b</c> (C): an area references its exterior boundary first (S-57 Part 3 §4.7.3).</summary>
    public static IValidationRule<S57Document> ExteriorFirst { get; } = Rule("18b", (doc, rule) =>
        Areas(doc).Where(a => a.Rings.Count > 0 && !a.Rings[0].IsExterior && a.Rings.Any(r => r.IsExterior))
            .Select(a => rule.Finding(doc, $"{Describe(a.Feature)} references an interior boundary before its exterior boundary.", FeatureId(a.Feature))));

    /// <summary>
    /// <c>S58-18c</c> (C): a boundary inside an area's outer boundary is
    /// marked interior (USAG 2) (S-57 Part 3 §4.7.3.2, §4.7.3.3).
    /// </summary>
    public static IValidationRule<S57Document> InteriorUsage { get; } = Rule("18c", (doc, rule) =>
        Areas(doc).SelectMany(a =>
        {
            var polygons = a.Rings.Select(r => (Ring: r, Polygon: r.Polygon())).Where(p => p.Polygon is not null).ToList();
            if (polygons.Count < 2) return [];
            var outer = polygons.MaxBy(p => p.Polygon!.Area);
            var prepared = PreparedGeometryFactory.Prepare(outer.Polygon!);
            return polygons.Where(p => !ReferenceEquals(p.Ring, outer.Ring)
                    && p.Ring.Edges.Any(e => e.Pointer.Usage != S57UsageIndicator.Interior)
                    && prepared.Covers(p.Polygon!))
                .Select(_ => rule.Finding(doc, $"{Describe(a.Feature)}: a boundary inside the exterior boundary isn't marked USAG 2 (interior).", FeatureId(a.Feature)));
        }));

    /// <summary><c>S58-78</c> (C): an area's boundaries don't cross themselves or each other (S-57 Part 3 §4.7.3).</summary>
    public static IValidationRule<S57Document> BoundaryDoesNotCross { get; } = Rule("78", (doc, rule) =>
        Areas(doc).SelectMany(a =>
        {
            var rings = a.Rings.Select(r => r.Coordinates()).OfType<Coordinate[]>().ToList();
            return S58Cell.ProperCrossing(rings, (_, _) => true) is { } crossing
                ? new[] { rule.Finding(doc, $"{Describe(a.Feature)}: its boundary crosses itself.", FeatureId(a.Feature), Position(doc, crossing)) }
                : [];
        }));

    /// <summary><c>S58-80a</c> (C): an interior boundary isn't inside another interior boundary (S-57 Part 3 §4.7.3).</summary>
    public static IValidationRule<S57Document> InteriorNotWithinInterior { get; } = Rule("80a", (doc, rule) =>
        Areas(doc).SelectMany(a =>
        {
            var holes = a.Rings.Where(r => !r.IsExterior).Select(r => r.Polygon()).OfType<Polygon>().ToList();
            return holes.Where(h => holes.Any(o => !ReferenceEquals(o, h) && h.Within(o)))
                .Select(_ => rule.Finding(doc, $"{Describe(a.Feature)}: an interior boundary is inside another interior boundary.", FeatureId(a.Feature)));
        }));

    /// <summary><c>S58-80b</c> (C): every interior boundary is inside the exterior boundary (S-57 Part 3 §4.7.3).</summary>
    public static IValidationRule<S57Document> InteriorWithinExterior { get; } = Rule("80b", (doc, rule) =>
        Areas(doc).SelectMany(a =>
        {
            if (a.Rings.FirstOrDefault(r => r.IsExterior)?.Polygon() is not { } shell) return [];
            var holes = a.Rings.Where(r => !r.IsExterior).Select(r => r.Polygon()).OfType<Polygon>().ToList();
            if (holes.Count == 0) return [];
            var prepared = PreparedGeometryFactory.Prepare(shell);
            return holes.Where(h => !prepared.Covers(h))
                .Select(_ => rule.Finding(doc, $"{Describe(a.Feature)}: an interior boundary is outside the exterior boundary.", FeatureId(a.Feature)));
        }));

    /// <summary><c>S58-80c</c> (C): the exterior boundary isn't inside an interior boundary (S-57 Part 3 §4.7.3).</summary>
    public static IValidationRule<S57Document> ExteriorNotWithinInterior { get; } = Rule("80c", (doc, rule) =>
        Areas(doc).SelectMany(a =>
        {
            if (a.Rings.FirstOrDefault(r => r.IsExterior)?.Polygon() is not { } shell) return [];
            return a.Rings.Where(r => !r.IsExterior).Select(r => r.Polygon()).OfType<Polygon>()
                .Where(h => shell.Within(h))
                .Select(_ => rule.Finding(doc, $"{Describe(a.Feature)}: the exterior boundary is inside an interior boundary.", FeatureId(a.Feature)));
        }));

    // ── Feature references ──────────────────────────────────────────────

    /// <summary>
    /// <c>S58-20a</c> (C): a feature's geometric primitive is one S-57
    /// Appendix A permits for its object class (S-57 Part 3 §4.2.1).
    /// </summary>
    public static IValidationRule<S57Document> PermittedPrimitive { get; } = Rule("20a", (doc, rule) =>
        doc.FeatureRecords.Where(f => S57ObjectCatalogue.Iho.GetObjectClass((int)f.ObjectCode) is { } c && !Permits(c.Primitives, f.Primitive))
            .Select(f => rule.Finding(doc, f.Primitive switch
            {
                S57GeometricPrimitive.Point => $"{Describe(f)} is a point, which its class doesn't permit.",
                S57GeometricPrimitive.Line => $"{Describe(f)} is a line, which its class doesn't permit.",
                S57GeometricPrimitive.Area => $"{Describe(f)} is an area, which its class doesn't permit.",
                _ => $"{Describe(f)} has no geometry (PRIM {(int)f.Primitive}), which its class doesn't permit.",
            }, FeatureId(f))));

    /// <summary>
    /// <c>S58-20b</c> (C): every isolated node and edge is referenced by a
    /// feature, and every connected node by an edge or a feature (S-57 Part 2 §1).
    /// </summary>
    public static IValidationRule<S57Document> NoOrphanSpatialRecords { get; } = Rule("20b", (doc, rule) =>
    {
        var referenced = doc.FeatureRecords.SelectMany(f => f.SpatialPointers).Select(p => S58Cell.Key(p.Name)).ToHashSet();
        var byEdges = doc.VectorRecords.Where(v => v.RecordName.RecordNameCode == S58Cell.RcnmEdge)
            .SelectMany(v => v.VectorPointers).Select(p => S58Cell.Key(p.Name)).ToHashSet();
        return doc.VectorRecords
            .Where(v => v.RecordName.RecordNameCode is S58Cell.RcnmIsolatedNode or S58Cell.RcnmEdge or S58Cell.RcnmConnectedNode)
            .Where(v => !referenced.Contains(S58Cell.Key(v.RecordName))
                && (v.RecordName.RecordNameCode != S58Cell.RcnmConnectedNode || !byEdges.Contains(S58Cell.Key(v.RecordName))))
            .Select(v => rule.Finding(doc, $"{VectorName(v.RecordName)} isn't referenced by any feature.", point: NodePosition(doc, v)));
    });

    /// <summary><c>S58-24</c> (C): a SOUNDG references 3D sounding coordinates (SG3D) (S-57 Part 3 §5.1.4.1).</summary>
    public static IValidationRule<S57Document> SoundingsHaveDepths { get; } = Rule("24", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        return doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SOUNDG)
            .Where(f => f.SpatialPointers.Count == 0 || f.SpatialPointers.Any(p => !cell.Vectors.TryGetValue(S58Cell.Key(p.Name), out var v) || v.Soundings.Count == 0))
            .Select(f => rule.Finding(doc, $"{Describe(f)} doesn't reference an SG3D field.", FeatureId(f)));
    });

    /// <summary><c>S58-82</c> (C): a line or area feature references each edge once (S-57 Part 3 §4.7).</summary>
    public static IValidationRule<S57Document> EdgeReferencedOnce { get; } = Rule("82", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.Primitive is S57GeometricPrimitive.Line or S57GeometricPrimitive.Area)
            .SelectMany(f => f.SpatialPointers.GroupBy(p => S58Cell.Key(p.Name)).Where(g => g.Count() > 1)
                .Select(g => rule.Finding(doc, $"{Describe(f)} references edge {g.Key.Rcid} {g.Count()} times.", FeatureId(f)))));

    /// <summary><c>S58-86</c> (C): a point feature references one vector record (S-57 Part 3 §4.7.1).</summary>
    public static IValidationRule<S57Document> PointReferencesOneNode { get; } = Rule("86", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Point && f.SpatialPointers.Count > 1)
            .Select(f => rule.Finding(doc, $"{Describe(f)} references {f.SpatialPointers.Count} vector records.", FeatureId(f))));

    /// <summary><c>S58-89a</c> (C): a master references each slave once (S-57 Part 3 §6.3).</summary>
    public static IValidationRule<S57Document> SlaveReferencedOnce { get; } = Rule("89a", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => f.FeaturePointers.Where(p => p.Relationship == S57RelationshipIndicator.Slave)
            .GroupBy(p => p.Name).Where(g => g.Count() > 1)
            .Select(g => rule.Finding(doc, $"Master {Describe(f)} references slave {g.Key} {g.Count()} times.", FeatureId(f)))));

    /// <summary><c>S58-89b</c> (C): a slave has one master (S-57 Part 3 §6.3).</summary>
    public static IValidationRule<S57Document> OneMaster { get; } = Rule("89b", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => f.FeaturePointers.Where(p => p.Relationship == S57RelationshipIndicator.Slave).Select(p => (Master: f, Slave: p.Name)))
            .GroupBy(x => x.Slave)
            .Where(g => g.Select(x => x.Master.LongName).Distinct().Count() > 1)
            .Select(g => rule.Finding(doc, $"Slave {g.Key} has {g.Select(x => x.Master.LongName).Distinct().Count()} masters.", g.Key.ToString())));

    // ── Vector records (S-57 Part 3 §5.1, §7.7) ─────────────────────────

    /// <summary><c>S58-2</c> (C): every edge has a beginning and an end node (S-57 Part 3 §5.1.3).</summary>
    public static IValidationRule<S57Document> EdgesHaveNodes { get; } = Rule("2", (doc, rule) =>
        Edges(doc).Where(v => !v.VectorPointers.Any(p => p.Topology == S57TopologyIndicator.Beginning)
                || !v.VectorPointers.Any(p => p.Topology == S57TopologyIndicator.End))
            .Select(v => rule.Finding(doc, $"Edge {v.RecordName.RecordId} has no beginning or no end node.")));

    /// <summary><c>S58-21</c> (C): only edges have VRPT fields (S-57 Part 3 §5.1.3).</summary>
    public static IValidationRule<S57Document> VectorPointersOnEdgesOnly { get; } = Rule("21", (doc, rule) =>
        doc.VectorRecords.Where(v => v.RecordName.RecordNameCode != S58Cell.RcnmEdge && v.VectorPointers.Count > 0)
            .Select(v => rule.Finding(doc, $"{VectorName(v.RecordName)} has a VRPT field; only edges do.", point: NodePosition(doc, v))));

    /// <summary><c>S58-22</c> (C): an edge's VRPT gives its beginning node before its end node (S-57 Part 3 §5.1.3.2).</summary>
    public static IValidationRule<S57Document> BeginningNodeFirst { get; } = Rule("22", (doc, rule) =>
        Edges(doc).Where(v =>
        {
            var begin = S58Cell.IndexOf(v.VectorPointers, S57TopologyIndicator.Beginning);
            var end = S58Cell.IndexOf(v.VectorPointers, S57TopologyIndicator.End);
            return begin >= 0 && end >= 0 && end < begin;
        }).Select(v => rule.Finding(doc, $"Edge {v.RecordName.RecordId} references its end node before its beginning node.")));

    /// <summary><c>S58-25a</c> (C): an edge begins and ends at connected nodes (RCNM 120) (S-57 Part 3 §5.1.4.4).</summary>
    public static IValidationRule<S57Document> EdgeNodesConnected { get; } = Rule("25a", (doc, rule) =>
        Edges(doc).Where(v => v.VectorPointers
                .Where(p => p.Topology is S57TopologyIndicator.Beginning or S57TopologyIndicator.End)
                .Any(p => p.Name.RecordNameCode != S58Cell.RcnmConnectedNode))
            .Select(v => rule.Finding(doc, $"Edge {v.RecordName.RecordId} has a beginning or end node that isn't a connected node.")));

    /// <summary>
    /// <c>S58-25c</c> (C): an edge's VRPT references its beginning and end
    /// nodes, and those node records exist (S-57 Part 3 §5.1.4.4).
    /// </summary>
    public static IValidationRule<S57Document> EdgeNodesReferenced { get; } = Rule("25c", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        return Edges(doc).Where(v =>
            {
                var begin = S58Cell.IndexOf(v.VectorPointers, S57TopologyIndicator.Beginning);
                var end = S58Cell.IndexOf(v.VectorPointers, S57TopologyIndicator.End);
                return begin < 0 || end < 0
                    || !cell.Vectors.ContainsKey(S58Cell.Key(v.VectorPointers[begin].Name))
                    || !cell.Vectors.ContainsKey(S58Cell.Key(v.VectorPointers[end].Name));
            })
            .Select(v => rule.Finding(doc, $"Edge {v.RecordName.RecordId} doesn't reference its beginning and end nodes with VRPT."));
    });

    /// <summary><c>S58-31</c> (C): an edge's SG2D doesn't repeat its beginning or end node (S-57 Part 3 §7.7.1.6).</summary>
    public static IValidationRule<S57Document> EdgeDoesNotRepeatNodes { get; } = Rule("31", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        return cell.Edges.Where(e => e.Value.Coordinates.Length > 2
                && (e.Value.Coordinates[1].Equals2D(e.Value.Coordinates[0]) || e.Value.Coordinates[^2].Equals2D(e.Value.Coordinates[^1])))
            .Select(e => rule.Finding(doc, $"Edge {e.Key.Rcid} has an SG2D coordinate equal to its beginning or end node.", point: Position(doc, e.Value.Coordinates[0])));
    });

    /// <summary>
    /// <c>S58-84a</c> (C): a connected node is the beginning or end of an
    /// edge (S-57 Part 3 §5.1.4.4).
    /// </summary>
    public static IValidationRule<S57Document> ConnectedNodesOnEdges { get; } = Rule("84a", (doc, rule) =>
    {
        var onEdges = NodesOnEdges(doc);
        return doc.VectorRecords.Where(v => v.RecordName.RecordNameCode == S58Cell.RcnmConnectedNode && !onEdges.Contains(S58Cell.Key(v.RecordName)))
            .Select(v => rule.Finding(doc, $"Connected node {v.RecordName.RecordId} isn't the beginning or end of any edge.", point: NodePosition(doc, v)));
    });

    /// <summary>
    /// <c>S58-84b</c> (C): an isolated node isn't used as the beginning or
    /// end of an edge (S-57 Part 3 §5.1.4.4). A node merely at the same
    /// position as another is check 83, not this one.
    /// </summary>
    public static IValidationRule<S57Document> IsolatedNodesOffEdges { get; } = Rule("84b", (doc, rule) =>
    {
        var onEdges = NodesOnEdges(doc);
        return doc.VectorRecords.Where(v => v.RecordName.RecordNameCode == S58Cell.RcnmIsolatedNode && onEdges.Contains(S58Cell.Key(v.RecordName)))
            .Select(v => rule.Finding(doc, $"Isolated node {v.RecordName.RecordId} is the beginning or end of an edge.", point: NodePosition(doc, v)));
    });

    /// <summary><c>S58-99</c> (C): an SG3D field holds at most 8,250 soundings (S-57 Part 3 §8.4.2).</summary>
    public static IValidationRule<S57Document> SoundingsPerRecord { get; } = Rule("99", (doc, rule) =>
        doc.VectorRecords.Where(v => v.Soundings.Count > 8250)
            .Select(v => rule.Finding(doc, $"{VectorName(v.RecordName)} has {v.Soundings.Count} soundings; at most 8250 are allowed.")));

    /// <summary><c>S58-100</c> (C): an SG2D field holds at most 12,375 coordinates (S-57 Part 3 §8.4.2).</summary>
    public static IValidationRule<S57Document> CoordinatesPerEdge { get; } = Rule("100", (doc, rule) =>
        doc.VectorRecords.Where(v => v.Coordinates2D.Count > 12375)
            .Select(v => rule.Finding(doc, $"{VectorName(v.RecordName)} has {v.Coordinates2D.Count} coordinates; at most 12375 are allowed.")));

    /// <summary><c>S58-101</c> (C): an FSPT field holds at most 12,375 pointers (S-57 Part 3 §8.4.2).</summary>
    public static IValidationRule<S57Document> PointersPerFeature { get; } = Rule("101", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.SpatialPointers.Count > 12375)
            .Select(f => rule.Finding(doc, $"{Describe(f)} references {f.SpatialPointers.Count} spatial records; at most 12375 are allowed.", FeatureId(f))));

    // ── Skin of the earth and depth contours ────────────────────────────

    /// <summary>
    /// <c>S58-42</c> (C): an edge of the skin of the earth (Group 1 areas) is
    /// used twice, once in each direction, unless it is on the edge of the
    /// data (an M_COVR with CATCOV 1) (S-57 Appendix B.1 §3.10.1).
    /// </summary>
    public static IValidationRule<S57Document> SkinOfTheEarthEdgesShared { get; } = Rule("42", (doc, rule) =>
    {
        var limits = doc.FeatureRecords
            .Where(f => f.ObjectCode == S57ObjectCode.M_COVR && S58Cell.Attribute(f, "CATCOV") is null or "1")
            .SelectMany(f => f.SpatialPointers).Select(p => S58Cell.Key(p.Name)).ToHashSet();
        return doc.FeatureRecords
            .Where(f => f.Group == 1 && f.Primitive == S57GeometricPrimitive.Area)
            .SelectMany(f => f.SpatialPointers.Where(p => p.Name.RecordNameCode == S58Cell.RcnmEdge))
            .GroupBy(p => S58Cell.Key(p.Name))
            .Where(g => !limits.Contains(g.Key)
                && (g.Count() != 2 || g.Select(p => p.Orientation).Distinct().Count() != 2))
            .Select(g => rule.Finding(doc, $"Skin-of-the-earth edge {g.Key.Rcid} is used {g.Count()} times by Group 1 areas, not twice in opposite directions."));
    });

    /// <summary>
    /// <c>S58-54a</c> (C): a FORSTC, LNDMRK or SILTNK stands on a supporting
    /// object: a BRIDGE, COALNE, DAMCON, FLODOC, HULKES, LNDARE, OFSPLF,
    /// PILPNT, PONTON, PYLONS, SLCONS or UWTROC, or a MORFAC with CATMOR 1,
    /// 2 or 5 (logical consistency).
    /// </summary>
    public static IValidationRule<S57Document> StructuresSupported { get; } = Rule("54a", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var supports = new STRtree<Geometry>();
        foreach (var f in doc.FeatureRecords.Where(IsSupport))
        {
            if (cell.Geometry(f) is { } g) supports.Insert(g.EnvelopeInternal, g);
        }
        return doc.FeatureRecords
            .Where(f => f.ObjectCode is S57ObjectCode.FORSTC or S57ObjectCode.LNDMRK or S57ObjectCode.SILTNK)
            .Select(f => (Feature: f, Geometry: cell.Geometry(f)))
            .Where(x => x.Geometry is not null && !Supported(x.Geometry, supports))
            .Select(x => rule.Finding(doc, $"{Describe(x.Feature)} isn't on a supporting object.", FeatureId(x.Feature), Position(doc, x.Geometry!.Coordinate)));

        static bool IsSupport(S57FeatureRecord f)
            => f.ObjectCode is S57ObjectCode.BRIDGE or S57ObjectCode.COALNE or S57ObjectCode.DAMCON or S57ObjectCode.FLODOC
                or S57ObjectCode.HULKES or S57ObjectCode.LNDARE or S57ObjectCode.OFSPLF or S57ObjectCode.PILPNT
                or S57ObjectCode.PONTON or S57ObjectCode.PYLONS or S57ObjectCode.SLCONS or S57ObjectCode.UWTROC
            || (f.ObjectCode == S57ObjectCode.MORFAC && S58Cell.Attribute(f, "CATMOR") is "1" or "2" or "5");
    });

    /// <summary>
    /// <c>S58-74</c> (C): a depth contour that doesn't share an edge with the
    /// skin of the earth and lies inside a DEPARE has a VALDCO within the
    /// area's DRVAL1–DRVAL2 (logical consistency).
    /// </summary>
    public static IValidationRule<S57Document> ContourDepthInDepthArea { get; } = Rule("74", (doc, rule) =>
        FloatingContours(doc, S57ObjectCode.DEPARE, (valdco, area) =>
            S58Cell.Number(area, "DRVAL1") is { } d1 && S58Cell.Number(area, "DRVAL2") is { } d2 && (valdco < d1 || valdco > d2))
        .Select(x => rule.Finding(doc, $"{Describe(x.Contour)} (VALDCO {x.Valdco}) lies in {Describe(x.Area)} outside its depth range.", FeatureId(x.Contour))));

    /// <summary>
    /// <c>S58-75</c> (C): a depth contour that doesn't share an edge with the
    /// skin of the earth and lies inside a DRGARE isn't shallower than its
    /// DRVAL1 (logical consistency).
    /// </summary>
    public static IValidationRule<S57Document> ContourDepthInDredgedArea { get; } = Rule("75", (doc, rule) =>
        FloatingContours(doc, S57ObjectCode.DRGARE, (valdco, area) => S58Cell.Number(area, "DRVAL1") is { } d1 && valdco < d1)
        .Select(x => rule.Finding(doc, $"{Describe(x.Contour)} (VALDCO {x.Valdco}) lies in {Describe(x.Area)} and is shallower than its DRVAL1.", FeatureId(x.Contour))));

    /// <summary>
    /// <c>S58-77</c> (C): depth contours don't cross each other, inside a
    /// segment or at a shared vertex; contours that only touch are fine
    /// (logical consistency).
    /// </summary>
    public static IValidationRule<S57Document> ContoursDoNotCross { get; } = Rule("77", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var contours = doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.DEPCNT).ToList();
        var lines = new List<Coordinate[]>();
        var owner = new List<int>();
        for (int i = 0; i < contours.Count; i++)
        {
            foreach (var sequence in cell.LineSequences(contours[i]))
            {
                lines.Add(sequence);
                owner.Add(i);
            }
        }
        return S58Cell.Crossings(lines, (a, b) => owner[a] != owner[b], atVertices: true)
            .GroupBy(c => (Math.Min(owner[c.A], owner[c.B]), Math.Max(owner[c.A], owner[c.B])))
            .Select(g => rule.Finding(doc,
                $"{Describe(contours[g.Key.Item1])} and {Describe(contours[g.Key.Item2])} cross.",
                FeatureId(contours[g.Key.Item1]),
                Position(doc, g.First().Point)));
    });

    /// <summary>The §3.1 rules in this file, in check order.</summary>
    private static IValidationRule<S57Document>[] StructureRules =>
    [
        EdgesHaveNodes,
        UniqueRecordNames,
        RecordNameCodes,
        RecordIds,
        FeatureObjectIdentifiers,
        UniqueAttributeCodes,
        LineOrientation,
        LineUsage,
        LineMask,
        PointMask,
        FeaturesHaveGeometry,
        LineEdgesInSequence,
        LineEdgesChained,
        RingEdgesInSequence,
        RingEdgesChained,
        ExteriorSharesOneNodeWithInterior,
        BoundariesClose,
        ExteriorClockwise,
        InteriorCounterClockwise,
        OneExteriorBoundary,
        ExteriorFirst,
        InteriorUsage,
        PermittedPrimitive,
        NoOrphanSpatialRecords,
        VectorPointersOnEdgesOnly,
        BeginningNodeFirst,
        SoundingsHaveDepths,
        EdgeNodesConnected,
        EdgeNodesReferenced,
        EdgeDoesNotRepeatNodes,
        SkinOfTheEarthEdgesShared,
        StructuresSupported,
        ContourDepthInDepthArea,
        ContourDepthInDredgedArea,
        ContoursDoNotCross,
        BoundaryDoesNotCross,
        InteriorNotWithinInterior,
        InteriorWithinExterior,
        ExteriorNotWithinInterior,
        EdgeReferencedOnce,
        ConnectedNodesOnEdges,
        IsolatedNodesOffEdges,
        PointReferencesOneNode,
        AreaOrientation,
        AreaUsage,
        AreaMask,
        SlaveReferencedOnce,
        OneMaster,
        SoundingsPerRecord,
        CoordinatesPerEdge,
        PointersPerFeature,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    private static IValidationRule<S57Document> PointerRule(
        string checkId, S57GeometricPrimitive primitive, string subfield, Func<S57SpatialPointer, int> value, int[] allowed)
        => Rule(checkId, (doc, rule) =>
            doc.FeatureRecords.Where(f => f.Primitive == primitive)
                .SelectMany(f => f.SpatialPointers.Select(value).Where(v => !allowed.Contains(v)).Distinct()
                    .Select(v => rule.Finding(doc, allowed.Length == 1
                        ? (ValidationMessage)$"{Describe(f)} has an FSPT {subfield} of {v}; it must be {allowed[0]}."
                        : $"{Describe(f)} has an FSPT {subfield} of {v}; it must be one of {string.Join(", ", allowed)}.", FeatureId(f)))));

    private sealed record Break(S57FeatureRecord Feature, int Previous, int Next);

    // Consecutive edges that don't chain. When the edges are connected but a
    // pair shares no node, the edges are out of sequence (13a, 13c): the
    // first such pair is reported. Otherwise each break is a 13b or 13d.
    private static IEnumerable<Break> Breaks(S57FeatureRecord feature, List<S58Cell.DirectedEdge> edges, bool outOfSequence)
    {
        var breaks = new List<(S58Cell.DirectedEdge Previous, S58Cell.DirectedEdge Next)>();
        for (int i = 0; i + 1 < edges.Count; i++)
        {
            if (edges[i].Finish != edges[i + 1].Start) breaks.Add((edges[i], edges[i + 1]));
        }
        if (breaks.Count == 0) return [];
        var sequence = breaks.Any(b => !b.Previous.Touches(b.Next)) && S58Cell.Connected(edges);
        if (sequence != outOfSequence) return [];
        var reported = sequence ? breaks.Where(b => !b.Previous.Touches(b.Next)).Take(1) : breaks;
        return reported.Select(b => new Break(feature, b.Previous.Pointer.Name.RecordId, b.Next.Pointer.Name.RecordId));
    }

    private static IEnumerable<Break> LineBreaks(S57Document doc, bool outOfSequence)
    {
        var cell = S58Cell.For(doc);
        return doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Line)
            .SelectMany(f => Breaks(f, cell.DirectedEdges(f), outOfSequence));
    }

    private static IEnumerable<Break> RingBreaks(S57Document doc, bool outOfSequence)
        => Areas(doc).SelectMany(a => a.Rings.SelectMany(r => Breaks(a.Feature, r.Edges, outOfSequence)));

    private static IEnumerable<(S57FeatureRecord Feature, List<S58Cell.Ring> Rings)> Areas(S57Document doc)
    {
        var cell = S58Cell.For(doc);
        return doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area).Select(f => (f, cell.Rings(f)));
    }

    // Whether a closed, chained ring runs clockwise (x = longitude, y =
    // latitude); null when it can't be measured.
    private static bool? Clockwise(S58Cell.Ring ring)
        => ring.Coordinates() is { } c ? !NetTopologySuite.Algorithm.Orientation.IsCCW(c) : null;

    private static IEnumerable<S57VectorRecord> Edges(S57Document doc)
        => doc.VectorRecords.Where(v => v.RecordName.RecordNameCode == S58Cell.RcnmEdge);

    private static HashSet<(int, int)> NodesOnEdges(S57Document doc)
        => Edges(doc).SelectMany(v => v.VectorPointers.Where(p => p.Topology is S57TopologyIndicator.Beginning or S57TopologyIndicator.End))
            .Select(p => S58Cell.Key(p.Name)).ToHashSet();

    private static bool Permits(S57PermittedPrimitives permitted, S57GeometricPrimitive primitive) => primitive switch
    {
        S57GeometricPrimitive.Point => permitted.HasFlag(S57PermittedPrimitives.Point),
        S57GeometricPrimitive.Line => permitted.HasFlag(S57PermittedPrimitives.Line),
        S57GeometricPrimitive.Area => permitted.HasFlag(S57PermittedPrimitives.Area),
        _ => permitted == S57PermittedPrimitives.None,
    };

    // A structure is supported when a candidate covers it, allowing one
    // coordinate unit (1/COMF) for positions that should coincide.
    private static bool Supported(Geometry? geometry, STRtree<Geometry> supports)
    {
        if (geometry is null) return true;
        var search = geometry.EnvelopeInternal.Copy();
        search.ExpandBy(1);
        var candidates = supports.Query(search);
        if (candidates.Count == 0) return false;
        if (geometry is Point point) return candidates.Any(c => c.IsWithinDistance(point, 1));
        return candidates.Any(c => c.Covers(geometry))
            || S58Cell.Factory.BuildGeometry(candidates).Union().Buffer(1).Covers(geometry);
    }

    // Depth contours that share no edge with a Group 1 area, paired with each
    // area of the given class that contains them and fails the test.
    private static IEnumerable<(S57FeatureRecord Contour, double Valdco, S57FeatureRecord Area)> FloatingContours(
        S57Document doc, S57ObjectCode areaClass, Func<double, S57FeatureRecord, bool> fails)
    {
        var cell = S58Cell.For(doc);
        var skinEdges = doc.FeatureRecords.Where(f => f.Group == 1)
            .SelectMany(f => f.SpatialPointers).Select(p => S58Cell.Key(p.Name)).ToHashSet();
        var areas = new STRtree<(S57FeatureRecord Feature, Geometry Geometry)>();
        foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == areaClass && f.Primitive == S57GeometricPrimitive.Area))
        {
            if (cell.Geometry(f) is { } g) areas.Insert(g.EnvelopeInternal, (f, g));
        }

        foreach (var contour in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.DEPCNT))
        {
            if (S58Cell.Number(contour, "VALDCO") is not { } valdco) continue;
            if (contour.SpatialPointers.Any(p => skinEdges.Contains(S58Cell.Key(p.Name)))) continue;
            if (cell.Geometry(contour) is not { } line) continue;
            foreach (var (area, polygon) in areas.Query(line.EnvelopeInternal))
            {
                if (polygon.Contains(line) && fails(valdco, area))
                    yield return (contour, valdco, area);
            }
        }
    }

    private static string Describe(S57FeatureRecord f)
    {
        var acronym = ClassName(f);
        return f.LongName is { } name ? $"{acronym} {name}" : $"{acronym} (RCID {f.RecordName.RecordId})";
    }

    private static string ClassName(S57FeatureRecord f) => ClassName(f.ObjectCode);

    private static string ClassName(S57ObjectCode code)
        => S57ObjectCatalogue.Iho.GetObjectClass((int)code)?.Acronym ?? ((int)code).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string? FeatureId(S57FeatureRecord f) => f.LongName?.ToString();

    private static string AttributeName(int code)
        => S57ObjectCatalogue.Iho.GetAttribute(code)?.Acronym ?? code.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // A name that goes into other messages.
    private static ValidationMessage VectorName(S57RecordName name) => name.RecordNameCode switch
    {
        S58Cell.RcnmIsolatedNode => $"Isolated node {name.RecordId}",
        S58Cell.RcnmConnectedNode => $"Connected node {name.RecordId}",
        S58Cell.RcnmEdge => $"Edge {name.RecordId}",
        S58Cell.RcnmFace => $"Face {name.RecordId}",
        _ => $"Vector record RCNM {name.RecordNameCode}, RCID {name.RecordId}",
    };

    private static GeoPosition? NodePosition(S57Document doc, S57VectorRecord vector)
        => S58Cell.For(doc).Nodes.TryGetValue(S58Cell.Key(vector.RecordName), out var c) ? Position(doc, c) : null;

    // Cell units to degrees (S-57 Part 3 §7.7.1.1: lon = X / COMF, lat = Y / COMF).
    private static GeoPosition? Position(S57Document doc, Coordinate? coordinate)
    {
        if (coordinate is null) return null;
        var comf = doc.CoordinateMultiplicationFactor > 0 ? doc.CoordinateMultiplicationFactor : 10_000_000;
        return new GeoPosition(coordinate.Y / comf, coordinate.X / comf);
    }
}
