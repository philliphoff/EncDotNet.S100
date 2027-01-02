using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 Warning checks of §3.1 (S-57 data structure and logical
// consistency) and §3.2 (ENC Product Specification) that can be run on the
// parsed cell. Left for later: 90b and 90c compare the DDR of an EN or ER
// file with the file structure, and the reader doesn't keep the DDR.
public static partial class S58Rules
{
    // ── Tables ──────────────────────────────────────────────────────────

    // Check 45a and 45b: the line classes that may share their geometry with
    // another line of the same class when their attributes differ.
    private static readonly HashSet<S57ObjectCode> SharedLineClasses =
    [
        S57ObjectCode.BERTHS, S57ObjectCode.CBLOHD, S57ObjectCode.CBLSUB, S57ObjectCode.CONVYR,
        S57ObjectCode.DWRTCL, S57ObjectCode.FERYRT, S57ObjectCode.MARCUL, S57ObjectCode.MORFAC,
        S57ObjectCode.NAVLNE, S57ObjectCode.PIPSOL, S57ObjectCode.RCRTCL, S57ObjectCode.RECTRC,
    ];

    // Check 55: the water areas a point or line LNDARE may lie in on land.
    private static readonly S57ObjectCode[] LandWaterAreas =
    [
        S57ObjectCode.CANALS, S57ObjectCode.DOCARE, S57ObjectCode.LAKARE, S57ObjectCode.LOKBSN, S57ObjectCode.RIVERS,
    ];

    // Check 65: the light attributes that, all equal, make two coincident lights the same light.
    private static readonly string[] LightCharacter = ["CATLIT", "EXCLIT", "LITCHR", "SIGPER", "SIGGRP"];

    // Check 521a–d: each text attribute and its national-language twin.
    private static readonly (string CheckId, string Text, string National)[] NationalTwins =
    [
        ("521a", "OBJNAM", "NOBJNM"), ("521b", "INFORM", "NINFOM"), ("521c", "PILDST", "NPLDST"), ("521d", "TXTDSC", "NTXTDS"),
    ];

    // ── Edges and nodes (19, 71a, 83, 515, 571) ─────────────────────────

    /// <summary>
    /// <c>S58-19</c> (W, §3.1): an area's edge on the data limit (an edge of
    /// an <c>M_COVR</c> with <c>CATCOV</c> 1 that no other such
    /// <c>M_COVR</c> uses) has <c>USAG</c> 3 (S-57 Part 3 §4.7.3.3).
    /// </summary>
    public static IValidationRule<S57Document> DataLimitEdgesTruncated { get; } = Rule("19", (doc, rule) =>
    {
        var limit = DataLimitEdges(doc);
        return doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area && f.ObjectCode != S57ObjectCode.M_COVR)
            .SelectMany(f => FirstPointer(f, p => limit.Contains(S58Cell.Key(p.Name)) && p.Usage != S57UsageIndicator.ExteriorTruncated) is { } edge
                ? [rule.Finding(doc, $"{Describe(f)} uses edge {edge.Name.RecordId} on the data limit with USAG {(int)edge.Usage}, not 3.", FeatureId(f))]
                : Array.Empty<ValidationFinding>());
    });

    /// <summary>
    /// <c>S58-71a</c> (W, §3.1): an area away from the coverage boundary
    /// doesn't have every edge masked (<c>USAG</c> 3 or <c>MASK</c> 1).
    /// </summary>
    public static IValidationRule<S57Document> AreasNotWhollyMasked { get; } = Rule("71a", (doc, rule) =>
    {
        var coverage = doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.M_COVR)
            .SelectMany(f => f.SpatialPointers).Select(p => S58Cell.Key(p.Name)).ToHashSet();
        return doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area && f.ObjectCode != S57ObjectCode.M_COVR
                && f.SpatialPointers.Count > 0
                && f.SpatialPointers.All(p => p.Usage == S57UsageIndicator.ExteriorTruncated || p.Mask == S57MaskingIndicator.Mask)
                && !f.SpatialPointers.Any(p => coverage.Contains(S58Cell.Key(p.Name))))
            .Select(f => rule.Finding(doc, $"{Describe(f)} masks all of its edges but isn't on the coverage boundary.", FeatureId(f), At(doc, S58Cell.For(doc), f)));
    });

    /// <summary>
    /// <c>S58-83</c> (W, §3.1): no two nodes, isolated or connected, are at
    /// the same position. Sounding records are left to check 81.
    /// </summary>
    public static IValidationRule<S57Document> NodesNotCoincident { get; } = Rule("83", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        return cell.Nodes.Where(n => !(cell.Vectors.TryGetValue(n.Key, out var v) && v.Soundings.Count > 0))
            .GroupBy(n => (n.Value.X, n.Value.Y))
            .Where(g => g.Count() > 1)
            .Select(g => rule.Finding(doc,
                $"Nodes at the same position: {string.Join(", ", g.Select(n => $"{(n.Key.Rcnm == S58Cell.RcnmIsolatedNode ? "VI" : "VC")} {n.Key.Rcid}"))}.",
                point: Position(doc, g.First().Value)));
    });

    /// <summary>
    /// <c>S58-515</c> (W, §3.2): an edge pointer with <c>USAG</c> 3 (truncated
    /// by the data limit) has <c>MASK</c> 255 (S-57 ENC PS §3.8).
    /// </summary>
    public static IValidationRule<S57Document> TruncatedEdgesNotMasked { get; } = Rule("515", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => FirstPointer(f, p => p.Usage == S57UsageIndicator.ExteriorTruncated && p.Mask != S57MaskingIndicator.NotApplicable) is { } edge
            ? [rule.Finding(doc, $"{Describe(f)} uses edge {edge.Name.RecordId} with USAG 3 and MASK {(int)edge.Mask}, not 255.", FeatureId(f))]
            : Array.Empty<ValidationFinding>()));

    /// <summary>
    /// <c>S58-571</c> (W, §3.2): an edge's vertices are at least 0.3 mm apart
    /// at the compilation scale (DSPM <c>CSCL</c>) (S-57 ENC PS §3.8).
    /// </summary>
    /// <remarks>
    /// One finding per cell gives the number of such edges and the first.
    /// An edge with no <c>SG2D</c> vertices between its nodes isn't checked.
    /// Ground distances use a spherical Earth, which is close enough for a
    /// density check. A cell without a compilation scale isn't checked.
    /// </remarks>
    public static IValidationRule<S57Document> VertexDensity { get; } = Rule("571", (doc, rule) =>
    {
        if (doc.DataSetParameters is not { CompilationScale: > 0 } dspm) return [];
        var minimum = 0.0003 * dspm.CompilationScale;
        var cell = S58Cell.For(doc);
        var dense = new List<(int Edge, double Metres, GeoPosition At)>();
        foreach (var (key, edge) in cell.Edges)
        {
            var c = edge.Coordinates;
            if (c.Length < 3) continue;
            for (var i = 0; i + 1 < c.Length; i++)
            {
                if (Position(doc, c[i]) is not { } a || Position(doc, c[i + 1]) is not { } b) continue;
                var metres = Haversine(a, b);
                if (metres <= 0 || metres >= minimum) continue;
                dense.Add((key.Rcid, metres, a));
                break;
            }
        }
        if (dense.Count == 0) return [];
        var first = dense[0];
        return [rule.Finding(doc, $"{dense.Count} edges have vertices closer than 0.3 mm at 1:{dspm.CompilationScale} ({minimum:0.#} m); edge {first.Edge} has two {first.Metres:0.##} m apart.", point: first.At)];
    });

    // ── Lines that should be one (40, 45a, 45b, 548c) ──────────────────

    /// <summary>
    /// <c>S58-40</c> (W, §3.1): two lines of the same class and attributes
    /// that end at the same connected node, with no other line there, are
    /// one feature.
    /// </summary>
    /// <remarks>
    /// A node where three or more edges meet is a junction, where another
    /// boundary may end, and isn't checked.
    /// </remarks>
    public static IValidationRule<S57Document> LinesChained { get; } = Rule("40", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var atNode = new Dictionary<(int, int), List<(S57FeatureRecord Feature, bool End)>>();
        foreach (var f in doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Line && GeoFeature(f)))
        {
            var count = new Dictionary<(int, int), int>();
            foreach (var e in cell.DirectedEdges(f))
            {
                count[e.Edge.Begin] = count.GetValueOrDefault(e.Edge.Begin) + 1;
                count[e.Edge.End] = count.GetValueOrDefault(e.Edge.End) + 1;
            }
            foreach (var (node, n) in count)
            {
                if (!atNode.TryGetValue(node, out var list)) atNode[node] = list = [];
                list.Add((f, n % 2 == 1));
            }
        }

        var degree = new Dictionary<(int, int), int>();
        foreach (var edge in cell.Edges.Values)
        {
            degree[edge.Begin] = degree.GetValueOrDefault(edge.Begin) + 1;
            degree[edge.End] = degree.GetValueOrDefault(edge.End) + 1;
        }

        var findings = new List<ValidationFinding>();
        foreach (var (node, list) in atNode)
        {
            if (list.Count != 2 || !list[0].End || !list[1].End || degree.GetValueOrDefault(node) != 2) continue;
            var (a, b) = (list[0].Feature, list[1].Feature);
            if (a.ObjectCode != b.ObjectCode || Encoding(a) != Encoding(b)) continue;
            findings.Add(rule.Finding(doc, $"{Describe(a)} and {Describe(b)} have the same class and attributes and meet end to end; chain them into one feature.",
                FeatureId(a), cell.Nodes.TryGetValue(node, out var c) ? Position(doc, c) : null));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-45a</c> (W, §3.1): a line shares no edge with another line of
    /// its class, except for the classes check 45b covers.
    /// </summary>
    public static IValidationRule<S57Document> LinesOfAClassNotCoincident { get; } =
        CoincidentLineClassRule("45a", c => !SharedLineClasses.Contains(c), sameAttributes: false);

    /// <summary>
    /// <c>S58-45b</c> (W, §3.1): a BERTHS, CBLOHD, CBLSUB, CONVYR, DWRTCL,
    /// FERYRT, MARCUL, MORFAC, NAVLNE, PIPSOL, RCRTCL or RECTRC line shares
    /// no edge with another of its class with the same attributes.
    /// </summary>
    public static IValidationRule<S57Document> SameLinesNotCoincident { get; } =
        CoincidentLineClassRule("45b", SharedLineClasses.Contains, sameAttributes: true);

    /// <summary>
    /// <c>S58-548c</c> (W, §3.2): two <c>M_COVR</c> with the same attributes
    /// don't share a boundary edge; they are one coverage (S-57 ENC PS §2.2).
    /// </summary>
    public static IValidationRule<S57Document> CoverageNotSplit { get; } = Rule("548c", (doc, rule) =>
        SharedEdgePairs(S58Cell.For(doc), f => f.ObjectCode == S57ObjectCode.M_COVR && f.Primitive == S57GeometricPrimitive.Area)
            .Where(p => Encoding(p.A) == Encoding(p.B))
            .Select(p => rule.Finding(doc, $"{Describe(p.A)} shares a boundary with {Describe(p.B)}, which has the same attributes.", FeatureId(p.A))));

    // ── Depths (43, 44a–44d) ────────────────────────────────────────────

    /// <summary>
    /// <c>S58-43</c> (W, §3.1): a <c>DEPCNT</c> runs along the boundary
    /// between two Group 1 areas, unless it lies in an <c>UNSARE</c> or
    /// <c>DRGARE</c>. Edges on the data limit count as shared.
    /// </summary>
    public static IValidationRule<S57Document> ContoursBoundDepthAreas { get; } = Rule("43", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        var limit = DataLimitEdges(doc);
        var findings = new List<ValidationFinding>();
        foreach (var contour in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.DEPCNT))
        {
            var loose = contour.SpatialPointers.Any(p => !limit.Contains(S58Cell.Key(p.Name))
                && (users.GetValueOrDefault(S58Cell.Key(p.Name))?.Count(o => o.Group == 1 && o.Primitive == S57GeometricPrimitive.Area) ?? 0) < 2);
            if (!loose || cell.ValidGeometry(contour) is not { } g) continue;
            if (CoveredBy(cell, g, [S57ObjectCode.UNSARE, S57ObjectCode.DRGARE])) continue;
            findings.Add(rule.Finding(doc, $"{Describe(contour)} doesn't run between two Group 1 areas.", FeatureId(contour), At(doc, cell, contour)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-44a</c> (W, §3.1): a <c>DEPARE</c> that isn't an isolated
    /// shallow area has a <c>DRVAL1</c> that is a contour value
    /// (<c>VALDCO</c>) in the cell or shallower than every contour (S-57
    /// Appendix B.1 Annex A §5.4.3).
    /// </summary>
    public static IValidationRule<S57Document> ShallowLimitIsContour { get; } = DepthLimitRule("44a", shallow: true, isolated: false);

    /// <summary>
    /// <c>S58-44b</c> (W, §3.1): a <c>DEPARE</c> that isn't an isolated deep
    /// area has a <c>DRVAL2</c> that is a contour value in the cell or the
    /// deepest <c>DRVAL2</c> in the cell.
    /// </summary>
    public static IValidationRule<S57Document> DeepLimitIsContour { get; } = DepthLimitRule("44b", shallow: false, isolated: false);

    /// <summary>
    /// <c>S58-44c</c> (W, §3.1): an isolated shallow area's <c>DRVAL1</c> is
    /// a contour value, shallower than every contour, or its shallowest
    /// sounding.
    /// </summary>
    public static IValidationRule<S57Document> IsolatedShallowLimit { get; } = DepthLimitRule("44c", shallow: true, isolated: true);

    /// <summary>
    /// <c>S58-44d</c> (W, §3.1): an isolated deep area's <c>DRVAL2</c> is a
    /// contour value, the deepest <c>DRVAL2</c> in the cell, or its deepest
    /// sounding.
    /// </summary>
    public static IValidationRule<S57Document> IsolatedDeepLimit { get; } = DepthLimitRule("44d", shallow: false, isolated: true);

    // ── Land, water and support (51a, 51b, 54b, 54c, 55, 58–60, 62, 64) ─

    /// <summary><c>S58-51a</c> (W, §3.1): a <c>COALNE</c> shares no edge with a line <c>SLCONS</c>.</summary>
    public static IValidationRule<S57Document> CoastlineNotOnLineConstruction { get; } = Rule("51a", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        return Coastlines(doc).Where(f => SharesEdge(f, users, s => s.ObjectCode == S57ObjectCode.SLCONS && s.Primitive == S57GeometricPrimitive.Line))
            .Select(f => rule.Finding(doc, $"{Describe(f)} runs along a line SLCONS.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary>
    /// <c>S58-51b</c> (W, §3.1): a <c>COALNE</c> shares no edge with an area
    /// <c>SLCONS</c> that dries (<c>WATLEV</c> 1, 2 or not given) and lies on land.
    /// </summary>
    public static IValidationRule<S57Document> CoastlineNotOnInlandConstruction { get; } = Rule("51b", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        return Coastlines(doc).Where(f => SharesEdge(f, users, s => s.ObjectCode == S57ObjectCode.SLCONS && s.Primitive == S57GeometricPrimitive.Area
                && S58Cell.Number(s, "WATLEV") is null or 1 or 2
                && cell.ValidGeometry(s) is { } g && LandCover(cell)?.Covers(g) == true))
            .Select(f => rule.Finding(doc, $"{Describe(f)} runs along a dry area SLCONS that lies on land.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary>
    /// <c>S58-54b</c> (W, §3.1): a <c>DAYMAR</c> that isn't a slave stands on
    /// a supporting object, as check 54a defines one.
    /// </summary>
    public static IValidationRule<S57Document> DaymarkSupported { get; } = Rule("54b", (doc, rule) =>
    {
        var slaves = new HashSet<S57FeatureRecord>(MasterSlaves(doc).Select(p => p.Slave), ReferenceEqualityComparer.Instance);
        return Unsupported(doc, f => f.ObjectCode == S57ObjectCode.DAYMAR && !slaves.Contains(f), forBuildings: false)
            .Select(f => rule.Finding(doc, $"{Describe(f)} isn't a slave and isn't on a supporting object.", FeatureId(f), At(doc, S58Cell.For(doc), f)));
    });

    /// <summary>
    /// <c>S58-54c</c> (W, §3.1): a <c>BUISGL</c> or <c>CRANES</c> stands on a
    /// BRIDGE, COALNE, DAMCON, FLODOC, HRBFAC, LNDARE, OFSPLF, PILPNT,
    /// PONTON, PYLONS or SLCONS, or a MORFAC with CATMOR 1, 2 or 5.
    /// </summary>
    public static IValidationRule<S57Document> BuildingSupported { get; } = Rule("54c", (doc, rule) =>
        Unsupported(doc, f => f.ObjectCode is S57ObjectCode.BUISGL or S57ObjectCode.CRANES, forBuildings: true)
            .Select(f => rule.Finding(doc, $"{Describe(f)} isn't on a supporting object.", FeatureId(f), At(doc, S58Cell.For(doc), f))));

    /// <summary>
    /// <c>S58-55</c> (W, §3.1): a point or line <c>LNDARE</c> doesn't lie on
    /// an area <c>LNDARE</c>, except in a CANALS, DOCARE, LAKARE, LOKBSN or
    /// RIVERS.
    /// </summary>
    public static IValidationRule<S57Document> LandMarksOffLand { get; } = Rule("55", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        return doc.FeatureRecords.Where(f => IsLand(f) && f.Primitive is S57GeometricPrimitive.Point or S57GeometricPrimitive.Line)
            .Where(f => cell.ValidGeometry(f) is { } g && InsideLand(cell, g) && !CoveredBy(cell, g, LandWaterAreas))
            .Select(f => rule.Finding(doc, $"{Describe(f)} lies on an area LNDARE.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary><c>S58-58</c> (W, §3.1): a line <c>SBDARE</c> shares no edge with an area <c>SBDARE</c>.</summary>
    public static IValidationRule<S57Document> SeabedLineNotOnArea { get; } = LineOnOwnAreaRule("58", S57ObjectCode.SBDARE);

    /// <summary><c>S58-59</c> (W, §3.1): a line <c>OBSTRN</c> shares no edge with an area <c>OBSTRN</c>.</summary>
    public static IValidationRule<S57Document> ObstructionLineNotOnArea { get; } = LineOnOwnAreaRule("59", S57ObjectCode.OBSTRN);

    /// <summary><c>S58-60</c> (W, §3.1): a <c>CBLSUB</c> doesn't cross or lie in an area <c>LNDARE</c>.</summary>
    public static IValidationRule<S57Document> SubmarineCableOffLand { get; } = Rule("60", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var land = Index(cell, doc.FeatureRecords.Where(f => IsLand(f) && f.Primitive == S57GeometricPrimitive.Area));
        return InteriorsMeet(cell, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.CBLSUB), land)
            .Select(m => rule.Finding(doc, $"{Describe(m.Feature)} runs into {Describe(m.Other)}.", FeatureId(m.Feature), At(doc, cell, m.Feature)));
    });

    /// <summary>
    /// <c>S58-62</c> (W, §3.1): where an area PONTON, HULKES or FLODOC shares
    /// an edge with a line COALNE or SLCONS, an area LNDARE uses that edge too.
    /// </summary>
    public static IValidationRule<S57Document> FloatingStructureEdgesOnLand { get; } = Rule("62", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area
            && f.ObjectCode is S57ObjectCode.PONTON or S57ObjectCode.HULKES or S57ObjectCode.FLODOC))
        {
            var edge = FirstPointer(f, p => users.TryGetValue(S58Cell.Key(p.Name), out var list)
                && list.Any(o => o.ObjectCode is S57ObjectCode.COALNE or S57ObjectCode.SLCONS && o.Primitive == S57GeometricPrimitive.Line)
                && !list.Any(o => IsLand(o) && o.Primitive == S57GeometricPrimitive.Area));
            if (edge is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(f)} shares edge {edge.Value.Name.RecordId} with a coastline or shoreline construction that no LNDARE bounds.", FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-64</c> (W, §3.1): an <c>ACHARE</c> other than a small-craft
    /// mooring area (<c>CATACH</c> 8) doesn't lie in or overlap an area where
    /// anchoring is prohibited (<c>RESTRN</c> 1). One wholly inside the
    /// anchorage passes.
    /// </summary>
    public static IValidationRule<S57Document> AnchorageNotWhereProhibited { get; } = Rule("64", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var prohibited = Index(cell, doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area && GeoFeature(f) && Values(f, "RESTRN").Contains("1")));
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.ACHARE && f.Primitive == S57GeometricPrimitive.Area && !Values(f, "CATACH").Contains("8")))
        {
            if (cell.ValidGeometry(f) is not { } g) continue;
            var cover = Cover(cell, f, g);
            var hit = prohibited.Query(g.EnvelopeInternal)
                .FirstOrDefault(p => !ReferenceEquals(p.Feature, f) && Interior(cell, p.Feature, p.Geometry)?.Intersects(g) == true && !cover.Covers(p.Geometry));
            if (hit.Feature is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(f)} lies in or overlaps {Describe(hit.Feature)}, where anchoring is prohibited (RESTRN 1).", FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });

    // ── Lights (65) ─────────────────────────────────────────────────────

    /// <summary>
    /// <c>S58-65</c> (W, §3.1): two lights in use at the same node with the
    /// same CATLIT, EXCLIT, LITCHR, SIGPER and SIGGRP don't have overlapping
    /// sectors (a light without sector limits shows all round).
    /// </summary>
    public static IValidationRule<S57Document> CoincidentLightSectors { get; } = Rule("65", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var findings = new List<ValidationFinding>();
        var lights = Lights(doc).Where(f => f.Primitive == S57GeometricPrimitive.Point && f.SpatialPointers.Count > 0
            && !Values(f, "STATUS").Any(v => v is "4" or "6" or "11"));
        foreach (var group in lights.GroupBy(f => S58Cell.Key(f.SpatialPointers[0].Name)))
        {
            var list = group.ToList();
            for (var i = 0; i < list.Count; i++)
            {
                for (var j = i + 1; j < list.Count; j++)
                {
                    if (!LightCharacter.All(a => S58Cell.Attribute(list[i], a) == S58Cell.Attribute(list[j], a))) continue;
                    if (!SectorsOverlap(list[i], list[j])) continue;
                    findings.Add(rule.Finding(doc, $"{Describe(list[i])} and {Describe(list[j])} are at the same position with the same character and overlapping sectors.", FeatureId(list[i]), At(doc, cell, list[i])));
                }
            }
        }
        return findings;
    });

    // ── Attribute values (73a, 73b, 503, 521a–521d, 543b, 543e, 543f, 562)

    /// <summary><c>S58-73a</c> (W, §3.1): no attribute value starts or ends with a space.</summary>
    public static IValidationRule<S57Document> ValuesNotPadded { get; } = Rule("73a", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => f.Attributes.Concat(f.NationalAttributes)
            .Where(a => a.Value is { Length: > 0 } v && (v[0] == ' ' || v[^1] == ' '))
            .Select(a => rule.Finding(doc, $"{Describe(f)} has {AttributeName(a.AttributeCode)} with a leading or trailing space.", FeatureId(f)))));

    /// <summary><c>S58-73b</c> (W, §3.1): no list attribute value contains a space.</summary>
    public static IValidationRule<S57Document> ListValuesWithoutSpaces { get; } = Rule("73b", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => f.Attributes
            .Where(a => a.Value is { } v && v.Contains(' ')
                && S57ObjectCatalogue.Iho.TryGetAttribute(a.AttributeCode, out var d) && d.Type == S57AttributeType.List)
            .Select(a => rule.Finding(doc, $"{Describe(f)} has list attribute {AttributeName(a.AttributeCode)} '{a.Value}' with a space.", FeatureId(f)))));

    /// <summary>
    /// <c>S58-503</c> (W, §3.2): each feature's FOID is unique in the cell
    /// (S-57 ENC PS §3.1); checks 560a and 560b say when a shared FOID is wrong.
    /// </summary>
    public static IValidationRule<S57Document> FoidsUnique { get; } = Rule("503", (doc, rule) =>
        SharedFoids(doc).Select(g => rule.Finding(doc, $"{g.Count()} features share FOID {g.Key}.", g.Key.ToString())));

    /// <summary>
    /// <c>S58-521a</c>–<c>S58-521d</c> (W, §3.2): OBJNAM, INFORM, PILDST and
    /// TXTDSC differ from their national-language twins NOBJNM, NINFOM,
    /// NPLDST and NTXTDS (S-57 ENC PS §3.11.1).
    /// </summary>
    public static IReadOnlyList<IValidationRule<S57Document>> NationalTwinRules { get; } =
        [.. NationalTwins.Select(t => Rule(t.CheckId, (doc, rule) =>
            doc.FeatureRecords.Where(f => Known(f, t.Text, national: false) is { } text && Known(f, t.National, national: true) == text)
                .Select(f => rule.Finding(doc, $"{Describe(f)} has the same value in {t.Text} and {t.National}.", FeatureId(f)))))];

    /// <summary>
    /// <c>S58-543b</c> (W, §3.2): the first TS_TSP value, the reference
    /// station's identifier, is letters and digits only when given (S-57
    /// Appendix A code 159).
    /// </summary>
    public static IValidationRule<S57Document> TidalStreamPanelStationId { get; } = Rule("543b", (doc, rule) =>
        TidalStreamPanels(doc).Where(p => p.Value.Split(',')[0].Trim() is { Length: > 0 } id && !id.All(char.IsAsciiLetterOrDigit))
            .Select(p => rule.Finding(doc, $"{Describe(p.Feature)} has a TS_TSP reference station identifier with characters other than letters and digits.", FeatureId(p.Feature))));

    /// <summary>
    /// <c>S58-543e</c> (W, §3.2): each TS_TSP stream orientation (values 4,
    /// 6, … 28) is a whole number from 0 to 360.
    /// </summary>
    public static IValidationRule<S57Document> TidalStreamPanelOrientations { get; } = Rule("543e", (doc, rule) =>
        TidalStreamPanels(doc).Where(p => PanelValues(p.Value, first: 3).Any(v => !int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n > 360))
            .Select(p => rule.Finding(doc, $"{Describe(p.Feature)} has a TS_TSP stream orientation that isn't a whole number from 0 to 360.", FeatureId(p.Feature))));

    /// <summary>
    /// <c>S58-543f</c> (W, §3.2): each TS_TSP stream rate (values 5, 7, … 29)
    /// is a number from 0.0 to 20.0.
    /// </summary>
    public static IValidationRule<S57Document> TidalStreamPanelRates { get; } = Rule("543f", (doc, rule) =>
        TidalStreamPanels(doc).Where(p => PanelValues(p.Value, first: 4).Any(v => !double.TryParse(v, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var r) || r > 20))
            .Select(p => rule.Finding(doc, $"{Describe(p.Feature)} has a TS_TSP stream rate that isn't a number from 0.0 to 20.0.", FeatureId(p.Feature))));

    /// <summary>
    /// <c>S58-562</c> (W, §3.2): a <c>NEWOBJ</c>'s INFORM starts with its
    /// CLSNAM and contains its CLSDEF (S-57 Supplement 3 §4.3.3.1).
    /// </summary>
    public static IValidationRule<S57Document> NewObjectInformation { get; } = Rule("562", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.NEWOBJ
                && S58Cell.Attribute(f, "CLSNAM") is { } name && S58Cell.Attribute(f, "CLSDEF") is { } definition
                && !(S58Cell.Attribute(f, "INFORM") is { } inform && inform.StartsWith(name, StringComparison.Ordinal) && inform.Contains(definition, StringComparison.Ordinal)))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has an INFORM that doesn't start with its CLSNAM and contain its CLSDEF.", FeatureId(f))));

    /// <summary>The §3.1 and §3.2 Warning rules, in check order.</summary>
    private static IValidationRule<S57Document>[] StructureWarningRules =>
    [
        DataLimitEdgesTruncated,
        LinesChained,
        ContoursBoundDepthAreas,
        ShallowLimitIsContour,
        DeepLimitIsContour,
        IsolatedShallowLimit,
        IsolatedDeepLimit,
        LinesOfAClassNotCoincident,
        SameLinesNotCoincident,
        CoastlineNotOnLineConstruction,
        CoastlineNotOnInlandConstruction,
        DaymarkSupported,
        BuildingSupported,
        LandMarksOffLand,
        SeabedLineNotOnArea,
        ObstructionLineNotOnArea,
        SubmarineCableOffLand,
        FloatingStructureEdgesOnLand,
        AnchorageNotWhereProhibited,
        CoincidentLightSectors,
        AreasNotWhollyMasked,
        ValuesNotPadded,
        ListValuesWithoutSpaces,
        NodesNotCoincident,
        FoidsUnique,
        TruncatedEdgesNotMasked,
        .. NationalTwinRules,
        TidalStreamPanelStationId,
        TidalStreamPanelOrientations,
        TidalStreamPanelRates,
        CoverageNotSplit,
        NewObjectInformation,
        VertexDensity,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    // Edges on the data limit: used by an M_COVR with CATCOV 1 and by no
    // other M_COVR with CATCOV 1.
    private static HashSet<(int, int)> DataLimitEdges(S57Document doc)
        => S58Cell.For(doc).Memo("data-limit-edges", () => doc.FeatureRecords
            .Where(f => f.ObjectCode == S57ObjectCode.M_COVR && S58Cell.Attribute(f, "CATCOV") is null or "1")
            .SelectMany(f => f.SpatialPointers.Select(p => S58Cell.Key(p.Name)).Distinct())
            .GroupBy(k => k)
            .Where(g => g.Count() == 1)
            .Select(g => g.Key)
            .ToHashSet());

    // Pairs of selected features that share an edge, each pair once.
    private static IEnumerable<(S57FeatureRecord A, S57FeatureRecord B)> SharedEdgePairs(S58Cell cell, Func<S57FeatureRecord, bool> select)
    {
        var seen = new HashSet<(S57FeatureRecord, S57FeatureRecord)>();
        foreach (var list in EdgeUsers(cell).Values)
        {
            var chosen = list.Where(select).ToList();
            for (var i = 0; i < chosen.Count; i++)
            {
                for (var j = i + 1; j < chosen.Count; j++)
                {
                    if (seen.Add((chosen[i], chosen[j])) && !seen.Contains((chosen[j], chosen[i]))) yield return (chosen[i], chosen[j]);
                }
            }
        }
    }

    private static IValidationRule<S57Document> CoincidentLineClassRule(string checkId, Func<S57ObjectCode, bool> classes, bool sameAttributes)
        => Rule(checkId, (doc, rule) =>
            SharedEdgePairs(S58Cell.For(doc), f => f.Primitive == S57GeometricPrimitive.Line && GeoFeature(f) && classes(f.ObjectCode))
                .Where(p => p.A.ObjectCode == p.B.ObjectCode && (!sameAttributes || Encoding(p.A) == Encoding(p.B)))
                .Select(p => rule.Finding(doc, sameAttributes
                    ? (ValidationMessage)$"{Describe(p.A)} shares an edge with {Describe(p.B)}, which has the same attributes."
                    : $"{Describe(p.A)} shares an edge with {Describe(p.B)}, of the same class.", FeatureId(p.A), At(doc, S58Cell.For(doc), p.A))));

    private static IValidationRule<S57Document> LineOnOwnAreaRule(string checkId, S57ObjectCode code) => Rule(checkId, (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        return doc.FeatureRecords.Where(f => f.ObjectCode == code && f.Primitive == S57GeometricPrimitive.Line
                && SharesEdge(f, users, o => o.ObjectCode == code && o.Primitive == S57GeometricPrimitive.Area))
            .Select(f => rule.Finding(doc, $"{Describe(f)} runs along the edge of an area of its own class.", FeatureId(f), At(doc, cell, f)));
    });

    // The selected features that no supporting object covers: the check 54a
    // supports, or for buildings and cranes (54c) the same without HULKES
    // and UWTROC and with HRBFAC.
    private static IEnumerable<S57FeatureRecord> Unsupported(S57Document doc, Func<S57FeatureRecord, bool> select, bool forBuildings)
    {
        var cell = S58Cell.For(doc);
        var supports = new STRtree<Geometry>();
        foreach (var f in doc.FeatureRecords.Where(IsSupport))
        {
            if (cell.Geometry(f) is { } g) supports.Insert(g.EnvelopeInternal, g);
        }
        return doc.FeatureRecords.Where(select).Where(f => cell.Geometry(f) is { } g && !Supported(g, supports));

        bool IsSupport(S57FeatureRecord f) => f.ObjectCode switch
        {
            S57ObjectCode.BRIDGE or S57ObjectCode.COALNE or S57ObjectCode.DAMCON or S57ObjectCode.FLODOC or S57ObjectCode.LNDARE
                or S57ObjectCode.OFSPLF or S57ObjectCode.PILPNT or S57ObjectCode.PONTON or S57ObjectCode.PYLONS or S57ObjectCode.SLCONS => true,
            S57ObjectCode.HULKES or S57ObjectCode.UWTROC => !forBuildings,
            S57ObjectCode.HRBFAC => forBuildings,
            S57ObjectCode.MORFAC => S58Cell.Attribute(f, "CATMOR") is "1" or "2" or "5",
            _ => false,
        };
    }

    private static IValidationRule<S57Document> DepthLimitRule(string checkId, bool shallow, bool isolated) => Rule(checkId, (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var contours = doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.DEPCNT)
            .Select(f => S58Cell.Number(f, "VALDCO")).OfType<double>().ToList();
        if (contours.Count == 0) return [];
        var areas = doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.DEPARE && f.Primitive == S57GeometricPrimitive.Area).ToList();
        var shallowest = contours.Min();
        var deepest = areas.Select(f => S58Cell.Number(f, "DRVAL2")).OfType<double>().DefaultIfEmpty(double.NaN).Max();
        var attribute = shallow ? "DRVAL1" : "DRVAL2";
        var findings = new List<ValidationFinding>();
        foreach (var area in areas)
        {
            if (S58Cell.Number(area, attribute) is not { } value) continue;
            if (IsolatedArea(cell, area, shallow) != isolated) continue;
            if (contours.Any(c => Math.Abs(c - value) < 1e-6)) continue;
            if (shallow ? value < shallowest : Math.Abs(value - deepest) < 1e-6) continue;
            if (isolated && ExtremeSounding(doc, cell, area, shallow) is { } sounding && Math.Abs(sounding - value) < 1e-6) continue;
            findings.Add(rule.Finding(doc, (shallow, isolated) switch
            {
                (true, true) => $"{Describe(area)} has DRVAL1 {value}, which isn't a contour value in the cell and isn't shallower than all of them, nor its shallowest sounding.",
                (true, false) => $"{Describe(area)} has DRVAL1 {value}, which isn't a contour value in the cell and isn't shallower than all of them.",
                (false, true) => $"{Describe(area)} has DRVAL2 {value}, which isn't a contour value in the cell or the deepest DRVAL2, nor its deepest sounding.",
                _ => $"{Describe(area)} has DRVAL2 {value}, which isn't a contour value in the cell or the deepest DRVAL2.",
            },
                FeatureId(area), At(doc, cell, area)));
        }
        return findings;
    });

    // An isolated shallow (deep) area: a DEPARE that one DEPCNT bounds all
    // round, with DRVAL1 no deeper than (DRVAL2 deeper than) its VALDCO (S-58
    // §3.1 footnotes 1 and 2).
    private static bool IsolatedArea(S58Cell cell, S57FeatureRecord area, bool shallow)
    {
        if (shallow) return IsolatedShallowArea(cell, area);
        var users = EdgeUsers(cell);
        var contours = area.SpatialPointers
            .Select(p => users.GetValueOrDefault(S58Cell.Key(p.Name))?.Where(o => o.ObjectCode == S57ObjectCode.DEPCNT).ToHashSet(ReferenceEqualityComparer.Instance))
            .ToList();
        if (contours.Count == 0 || contours.Any(c => c is null || c.Count == 0)) return false;
        var common = contours.Skip(1).Aggregate(contours[0]!, (a, c) => { a.IntersectWith(c!); return a; });
        return common.OfType<S57FeatureRecord>().Any(c => S58Cell.Number(c, "VALDCO") is { } valdco && S58Cell.Number(area, "DRVAL2") > valdco);
    }

    // The shallowest (deepest) sounding inside an area, or null when it has none.
    private static double? ExtremeSounding(S57Document doc, S58Cell cell, S57FeatureRecord area, bool shallowest)
    {
        if (cell.ValidGeometry(area) is not { } g) return null;
        var cover = Cover(cell, area, g);
        var somf = doc.SoundingMultiplicationFactor > 0 ? doc.SoundingMultiplicationFactor : 10;
        var depths = doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SOUNDG)
            .SelectMany(f => Soundings(cell, f, somf))
            .Where(s => g.EnvelopeInternal.Contains(s.Point.Coordinate) && cover.Covers(s.Point))
            .Select(s => s.Depth)
            .ToList();
        return depths.Count == 0 ? null : shallowest ? depths.Min() : depths.Max();
    }

    // Two lights' sectors overlap by more than a bearing: a light without
    // sector limits shows all round. Sectors run clockwise from SECTR1 to SECTR2.
    private static bool SectorsOverlap(S57FeatureRecord a, S57FeatureRecord b)
    {
        if (Sector(a) is not { } sa || Sector(b) is not { } sb) return true;
        return Modulo(sb.Start - sa.Start) < sa.Length || Modulo(sa.Start - sb.Start) < sb.Length;

        static (double Start, double Length)? Sector(S57FeatureRecord f)
            => S58Cell.Number(f, "SECTR1") is { } s1 && S58Cell.Number(f, "SECTR2") is { } s2
                ? (Modulo(s1), Modulo(s2 - s1) is var l && l == 0 ? 360 : l)
                : null;

        static double Modulo(double d) => ((d % 360) + 360) % 360;
    }

    // The TS_TSP values from index first in steps of two: the 13 stream
    // orientations (first 3) or rates (first 4); empty slots are left to 543a.
    private static IEnumerable<string> PanelValues(string panel, int first)
    {
        var parts = panel.Split(',');
        for (var i = first; i < parts.Length; i += 2)
        {
            if (parts[i].Trim() is { Length: > 0 } value) yield return value;
        }
    }

    private static double Haversine(GeoPosition a, GeoPosition b)
    {
        const double radius = 6_371_008.8;
        var dLat = double.DegreesToRadians(b.Latitude - a.Latitude);
        var dLon = double.DegreesToRadians(b.Longitude - a.Longitude);
        var h = Math.Pow(Math.Sin(dLat / 2), 2)
            + (Math.Cos(double.DegreesToRadians(a.Latitude)) * Math.Cos(double.DegreesToRadians(b.Latitude)) * Math.Pow(Math.Sin(dLon / 2), 2));
        return 2 * radius * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }
}
