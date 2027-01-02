using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using NetTopologySuite.Algorithm;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 Error checks of §3.1 (S-57 data structure and logical
// consistency) that can be run on the parsed cell, and the §3.2 Errors 513
// and 555b. Left for later: 26b needs the attribute value ranges of S-57
// Appendix A Ch. 2, which the object catalogue doesn't carry; 28 needs the
// DSSI record counts, which the reader doesn't expose. 94 and 502 are about
// one file of an exchange set and are in ExchangeSetRules.
public static partial class S58Rules
{
    // ── Tables ──────────────────────────────────────────────────────────

    // Check 513: the attributes a meta object carries for the geo objects it
    // covers (S-57 Appendix B.1 §3.5.6, UOC §2.2): the same attribute with
    // the same value on a covered geo object repeats the meta object.
    private static readonly (S57ObjectCode Meta, string[] Attributes)[] MetaAttributes =
    [
        (S57ObjectCode.M_ACCY, ["POSACC", "SOUACC"]),
        (S57ObjectCode.M_QUAL, ["POSACC", "SOUACC", "SURSTA", "SUREND", "TECSOU"]),
        (S57ObjectCode.M_SREL, ["QUAPOS", "QUASOU", "SURSTA", "SUREND", "TECSOU"]),
        (S57ObjectCode.M_VDAT, ["VERDAT"]),
    ];

    // Check 76: areas a depth contour may not cross or lie in.
    private static readonly HashSet<S57ObjectCode> ContourBarriers =
    [
        S57ObjectCode.FLODOC, S57ObjectCode.HULKES, S57ObjectCode.LNDARE, S57ObjectCode.PONTON,
    ];

    // Check 63: lines and areas a recommended track may not meet.
    private static readonly HashSet<S57ObjectCode> TrackBarriers =
    [
        S57ObjectCode.FLODOC, S57ObjectCode.HULKES, S57ObjectCode.LNDARE, S57ObjectCode.PONTON,
    ];

    // ── Edges and soundings (1, 10a, 10b, 11, 79, 81, 87) ───────────────

    /// <summary>
    /// <c>S58-1</c> (E, §3.1): no edge runs along another edge, or along
    /// another part of itself, for a segment or more (S-57 Part 2 §2.2.1.2).
    /// </summary>
    public static IValidationRule<S57Document> EdgesNotDuplicated { get; } = Rule("1", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var names = cell.Edges.Keys.ToList();
        var lines = names.Select(k => cell.Edges[k].Coordinates).ToList();
        var index = new STRtree<(int Line, int Segment)>();
        for (var l = 0; l < lines.Count; l++)
        {
            for (var s = 0; s + 1 < lines[l].Length; s++) index.Insert(new Envelope(lines[l][s], lines[l][s + 1]), (l, s));
        }

        var reported = new HashSet<(int, int)>();
        var findings = new List<ValidationFinding>();
        var intersector = new RobustLineIntersector();
        for (var l = 0; l < lines.Count; l++)
        {
            for (var s = 0; s + 1 < lines[l].Length; s++)
            {
                foreach (var (ol, os) in index.Query(new Envelope(lines[l][s], lines[l][s + 1])))
                {
                    if (ol < l || (ol == l && os <= s)) continue;
                    intersector.ComputeIntersection(lines[l][s], lines[l][s + 1], lines[ol][os], lines[ol][os + 1]);
                    if (intersector.IntersectionNum != 2 || intersector.GetIntersection(0).Equals2D(intersector.GetIntersection(1))) continue;
                    if (!reported.Add((l, ol))) continue;
                    var a = names[l].Rcid;
                    var b = names[ol].Rcid;
                    ValidationMessage message = l == ol
                        ? (ValidationMessage)$"Edge {a} runs back along itself."
                        : $"Edges {a} and {b} run along each other.";
                    findings.Add(rule.Finding(doc, message, point: Position(doc, intersector.GetIntersection(0))));
                }
            }
        }
        return findings;
    });

    /// <summary><c>S58-10a</c> (E, §3.1): a point feature's FSPT <c>ORNT</c> is 255 (S-57 Part 3 §4.7.1).</summary>
    public static IValidationRule<S57Document> PointOrientation { get; } =
        PointerRule("10a", S57GeometricPrimitive.Point, "ORNT", p => (int)p.Orientation, [255]);

    /// <summary><c>S58-10b</c> (E, §3.1): a point feature's FSPT <c>USAG</c> is 255 (S-57 Part 3 §4.7.1).</summary>
    public static IValidationRule<S57Document> PointUsage { get; } =
        PointerRule("10b", S57GeometricPrimitive.Point, "USAG", p => (int)p.Usage, [255]);

    /// <summary>
    /// <c>S58-11</c> (E, §3.1): an edge an area references with <c>USAG</c> 3
    /// (exterior, truncated by the data limit) is also an edge of an
    /// <c>M_COVR</c> (S-57 Part 3 §4.7.3.3).
    /// </summary>
    public static IValidationRule<S57Document> TruncatedEdgesOnCoverage { get; } = Rule("11", (doc, rule) =>
    {
        var coverage = doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.M_COVR)
            .SelectMany(f => f.SpatialPointers).Select(p => S58Cell.Key(p.Name)).ToHashSet();
        return doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area)
            .SelectMany(f => f.SpatialPointers
                .Where(p => p.Usage == S57UsageIndicator.ExteriorTruncated && !coverage.Contains(S58Cell.Key(p.Name)))
                .Select(p => p.Name.RecordId).Distinct()
                .Select(edge => rule.Finding(doc, $"{Describe(f)} uses edge {edge} with USAG 3 (truncated by the data limit), but no M_COVR uses that edge.", FeatureId(f))));
    });

    /// <summary>
    /// <c>S58-79</c> (E, §3.1): where two edges of a line feature cross, they
    /// cross at a connected node (S-57 topology).
    /// </summary>
    public static IValidationRule<S57Document> LineEdgesCrossAtNodes { get; } = Rule("79", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var nodes = cell.Nodes.Where(n => n.Key.Rcnm == S58Cell.RcnmConnectedNode).Select(n => (n.Value.X, n.Value.Y)).ToHashSet();
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Line))
        {
            var edges = cell.DirectedEdges(f);
            if (edges.Count < 2) continue;
            var lines = edges.Select(e => e.Edge.Coordinates).ToList();
            var crossing = S58Cell.Crossings(lines, (a, b) => a != b && !ReferenceEquals(edges[a].Edge, edges[b].Edge), atVertices: true)
                .FirstOrDefault(c => !nodes.Contains((c.Point.X, c.Point.Y)));
            if (crossing.Point is null) continue;
            findings.Add(rule.Finding(doc,
                $"{Describe(f)}: edges {edges[crossing.A].Pointer.Name.RecordId} and {edges[crossing.B].Pointer.Name.RecordId} cross where there is no connected node.",
                FeatureId(f), Position(doc, crossing.Point)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-81</c> (E, §3.1): no two soundings (<c>SG3D</c> entries) have
    /// the same horizontal position (S-57 topology).
    /// </summary>
    public static IValidationRule<S57Document> SoundingsNotCoincident { get; } = Rule("81", (doc, rule) =>
        doc.VectorRecords.SelectMany(v => v.Soundings.Select(s => (Vector: v, Sounding: s)))
            .GroupBy(x => (x.Sounding.X, x.Sounding.Y))
            .Where(g => g.Count() > 1)
            .Select(g => rule.Finding(doc,
                $"{g.Count()} soundings share one position, in the vector records with RCID {string.Join(", ", g.Select(x => x.Vector.RecordName.RecordId).Distinct())}.",
                point: Position(doc, new Coordinate(g.Key.X, g.Key.Y)))));

    /// <summary>
    /// <c>S58-87</c> (E, §3.1): no two consecutive <c>SG2D</c> vertices of an
    /// edge are the same (S-57 Part 3 §4.7.2).
    /// </summary>
    public static IValidationRule<S57Document> EdgeVerticesDistinct { get; } = Rule("87", (doc, rule) =>
    {
        var findings = new List<ValidationFinding>();
        foreach (var edge in Edges(doc))
        {
            var c = edge.Coordinates2D;
            for (var i = 0; i + 1 < c.Count; i++)
            {
                if (c[i].X != c[i + 1].X || c[i].Y != c[i + 1].Y) continue;
                findings.Add(rule.Finding(doc, $"{VectorName(edge.RecordName)} repeats vertex {i + 1} as vertex {i + 2}.", point: Position(doc, new Coordinate(c[i].X, c[i].Y))));
                break;
            }
        }
        return findings;
    });

    // ── Attribute logic (46, 47a, 47b, 48, 49, 97) ──────────────────────

    /// <summary><c>S58-46</c> (E, §3.1): <c>DATEND</c> is after <c>DATSTA</c> when both are known.</summary>
    public static IValidationRule<S57Document> EndDateAfterStartDate { get; } = Rule("46", (doc, rule) =>
        doc.FeatureRecords.Where(f => Comparable(S58Cell.Attribute(f, "DATEND"), S58Cell.Attribute(f, "DATSTA")) <= 0)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has DATEND {S58Cell.Attribute(f, "DATEND")}, not after its DATSTA {S58Cell.Attribute(f, "DATSTA")}.", FeatureId(f))));

    /// <summary>
    /// <c>S58-47a</c> (E, §3.1): a <c>LIGHTS</c> or <c>RTPBCN</c> with
    /// <c>SECTR1</c> has a known <c>SECTR2</c> other than <c>SECTR1</c> (0 and
    /// 360 are the same bearing).
    /// </summary>
    public static IValidationRule<S57Document> SecondSectorLimit { get; } = SectorRule("47a", "SECTR1", "SECTR2");

    /// <summary>
    /// <c>S58-47b</c> (E, §3.1): a <c>LIGHTS</c> or <c>RTPBCN</c> with
    /// <c>SECTR2</c> has a known <c>SECTR1</c> other than <c>SECTR2</c>.
    /// </summary>
    public static IValidationRule<S57Document> FirstSectorLimit { get; } = SectorRule("47b", "SECTR2", "SECTR1");

    /// <summary><c>S58-48</c> (E, §3.1): an <c>M_SREL</c>'s <c>SCVAL2</c> isn't less than its <c>SCVAL1</c>.</summary>
    public static IValidationRule<S57Document> SurveyScaleOrder { get; } = Rule("48", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.M_SREL
                && S58Cell.Number(f, "SCVAL1") is { } v1 && S58Cell.Number(f, "SCVAL2") is { } v2 && v2 < v1)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has SCVAL2 {S58Cell.Attribute(f, "SCVAL2")}, less than its SCVAL1 {S58Cell.Attribute(f, "SCVAL1")}.", FeatureId(f))));

    /// <summary><c>S58-49</c> (E, §3.1): <c>DRVAL2</c> isn't less than <c>DRVAL1</c> when both are known.</summary>
    public static IValidationRule<S57Document> DepthRangeOrder { get; } = Rule("49", (doc, rule) =>
        doc.FeatureRecords.Where(f => S58Cell.Number(f, "DRVAL1") is { } d1 && S58Cell.Number(f, "DRVAL2") is { } d2 && d2 < d1)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has DRVAL2 {S58Cell.Attribute(f, "DRVAL2")}, less than its DRVAL1 {S58Cell.Attribute(f, "DRVAL1")}.", FeatureId(f), At(doc, S58Cell.For(doc), f))));

    /// <summary><c>S58-97</c> (E, §3.1): <c>SUREND</c> isn't before <c>SURSTA</c> when both are known.</summary>
    public static IValidationRule<S57Document> SurveyDateOrder { get; } = Rule("97", (doc, rule) =>
        doc.FeatureRecords.Where(f => Comparable(S58Cell.Attribute(f, "SUREND"), S58Cell.Attribute(f, "SURSTA")) < 0)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has SUREND {S58Cell.Attribute(f, "SUREND")}, before its SURSTA {S58Cell.Attribute(f, "SURSTA")}.", FeatureId(f))));

    // ── Straight tracks (50) ────────────────────────────────────────────

    /// <summary>
    /// <c>S58-50</c> (E, §3.1): a <c>RECTRC</c> line based on fixed marks
    /// (<c>CATTRK</c> 1) and a <c>NAVLNE</c> run along one straight line,
    /// rhumb line or great circle.
    /// </summary>
    /// <remarks>
    /// A vertex counts as on the line within 0.5 mm at the compilation scale
    /// (DSPM <c>CSCL</c>), or 10 m when the scale isn't given.
    /// </remarks>
    public static IValidationRule<S57Document> TracksAreStraight { get; } = Rule("50", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var tolerance = doc.DataSetParameters is { CompilationScale: > 0 } dspm ? 0.0005 * dspm.CompilationScale : 10;
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Line
            && (f.ObjectCode == S57ObjectCode.NAVLNE || (f.ObjectCode == S57ObjectCode.RECTRC && S58Cell.Number(f, "CATTRK") == 1))))
        {
            var sequences = cell.LineSequences(f);
            if (sequences.Count != 1 || sequences[0].Length < 3) continue;
            var positions = sequences[0].Select(c => Position(doc, c)).OfType<GeoPosition>().ToList();
            if (positions.Count < 3 || positions[0] == positions[^1]) continue;
            var rhumb = positions.Skip(1).SkipLast(1).Max(p => RhumbOffset(positions[0], positions[^1], p));
            var greatCircle = positions.Skip(1).SkipLast(1).Max(p => GreatCircleOffset(positions[0], positions[^1], p));
            if (Math.Min(rhumb, greatCircle) <= tolerance) continue;
            findings.Add(rule.Finding(doc, $"{Describe(f)} bends: a vertex lies {Math.Min(rhumb, greatCircle):0.#} m off the straight line between its ends.", FeatureId(f), positions[0]));
        }
        return findings;
    });

    // ── Land and water (52a–53b, 56, 57a–57d, 61a–61c, 63, 76, 93a–93c) ─

    /// <summary><c>S58-52a</c> (E, §3.1): a line <c>LNDELV</c> lies on land (an area <c>LNDARE</c>).</summary>
    public static IValidationRule<S57Document> LineElevationOnLand { get; } =
        OnLandRule("52a", f => f.ObjectCode == S57ObjectCode.LNDELV && f.Primitive == S57GeometricPrimitive.Line);

    /// <summary>
    /// <c>S58-52b</c> (E, §3.1): a point <c>LNDELV</c> touches a <c>LNDARE</c>
    /// or a drying or partly submerged area <c>WRECKS</c> (<c>WATLEV</c> 1 or 2).
    /// </summary>
    public static IValidationRule<S57Document> PointElevationOnLand { get; } = Rule("52b", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var supports = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.LNDARE
            || (f.ObjectCode == S57ObjectCode.WRECKS && f.Primitive == S57GeometricPrimitive.Area && S58Cell.Number(f, "WATLEV") is 1 or 2)));
        return doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.LNDELV && f.Primitive == S57GeometricPrimitive.Point)
            .Where(f => cell.ValidGeometry(f) is { } g && !supports.Query(Expand(g.EnvelopeInternal)).Any(s => s.Geometry.IsWithinDistance(g, 1)))
            .Select(f => rule.Finding(doc, $"{Describe(f)} isn't on a LNDARE or on a drying wreck.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary><c>S58-53a</c> (E, §3.1): a <c>SLOGRD</c> lies on land (an area <c>LNDARE</c>).</summary>
    public static IValidationRule<S57Document> SlopingGroundOnLand { get; } =
        OnLandRule("53a", f => f.ObjectCode == S57ObjectCode.SLOGRD);

    /// <summary>
    /// <c>S58-53b</c> (E, §3.1): a <c>SLOTOP</c> lies on land (an area
    /// <c>LNDARE</c>). A slope top along the land's edge passes.
    /// </summary>
    public static IValidationRule<S57Document> SlopeTopOnLand { get; } =
        OnLandRule("53b", f => f.ObjectCode == S57ObjectCode.SLOTOP);

    /// <summary><c>S58-56</c> (E, §3.1): a <c>BUAARE</c> lies on land (a <c>LNDARE</c>).</summary>
    public static IValidationRule<S57Document> BuiltUpAreaOnLand { get; } =
        OnLandRule("56", f => f.ObjectCode == S57ObjectCode.BUAARE);

    /// <summary>
    /// <c>S58-57a</c> (E, §3.1): a coastline other than mangrove (<c>CATCOA</c>
    /// ≠ 7) shares an edge with a <c>LNDARE</c> or lies on land (S-57
    /// Appendix B.1 Annex A §4.5).
    /// </summary>
    public static IValidationRule<S57Document> CoastlineBoundsLand { get; } = Rule("57a", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        return Coastlines(doc).Where(f => S58Cell.Number(f, "CATCOA") != 7
                && !SharesEdge(f, users, IsLand) && cell.ValidGeometry(f) is { } g && !OnLand(cell, g))
            .Select(f => rule.Finding(doc, $"{Describe(f)} neither bounds a LNDARE nor lies on land.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary>
    /// <c>S58-57b</c> (E, §3.1): a coastline inside land, or with land on
    /// both sides, doesn't share an edge with a <c>SLCONS</c> or <c>DRYDOC</c>
    /// that is built (<c>CONDTN</c> not 1, 3 or 5) (S-57 Appendix B.1 Annex A
    /// §4.6.10).
    /// </summary>
    public static IValidationRule<S57Document> InlandCoastlineOnStructure { get; } = Rule("57b", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        return Coastlines(doc).Where(f => SharesEdge(f, users, s => s.ObjectCode is S57ObjectCode.SLCONS or S57ObjectCode.DRYDOC && !UnderConstruction(s))
                && (LandOnBothSides(f, users).Count > 0 || (cell.ValidGeometry(f) is { } g && InsideLand(cell, g))))
            .Select(f => rule.Finding(doc, $"{Describe(f)} lies inside land and on a built shoreline construction or dry dock.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary>
    /// <c>S58-57c</c> (E, §3.1): a coastline doesn't have land on both sides
    /// unless one of the two <c>LNDARE</c> is being built (<c>CONDTN</c> 1, 3
    /// or 5) (S-57 Appendix B.1 Annex A §4.6.10).
    /// </summary>
    public static IValidationRule<S57Document> CoastlineHasWaterSide { get; } = Rule("57c", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        return Coastlines(doc).Where(f => LandOnBothSides(f, users) is { Count: > 0 } sides && !sides.Any(UnderConstruction))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has LNDARE on both sides.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary>
    /// <c>S58-57d</c> (E, §3.1): a mangrove coastline (<c>CATCOA</c> 7) shares
    /// an edge with a <c>LNDARE</c> or a mangrove <c>VEGATN</c> area
    /// (<c>CATVEG</c> 7), or lies on land (S-57 Appendix B.1 Annex A §4.7.11).
    /// </summary>
    public static IValidationRule<S57Document> MangroveCoastlineBounds { get; } = Rule("57d", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        return Coastlines(doc).Where(f => S58Cell.Number(f, "CATCOA") == 7
                && !SharesEdge(f, users, s => IsLand(s) || (s.ObjectCode == S57ObjectCode.VEGATN && s.Primitive == S57GeometricPrimitive.Area && Values(s, "CATVEG").Contains("7")))
                && cell.ValidGeometry(f) is { } g && !OnLand(cell, g))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is mangrove coastline but bounds neither a LNDARE nor a mangrove VEGATN.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary>
    /// <c>S58-61a</c> (E, §3.1): a line that is always under water
    /// (<c>WATLEV</c> 3) doesn't run into land or into an area that dries
    /// (a <c>DEPARE</c> with <c>DRVAL2</c> ≤ 0).
    /// </summary>
    public static IValidationRule<S57Document> SubmergedLineInWater { get; } =
        DryAreaRule("61a", S57GeometricPrimitive.Line, [3], intertidal: true,
            (f, area) => $"{Describe(f)} is always under water (WATLEV 3) but runs into {Describe(area)}.");

    /// <summary>
    /// <c>S58-61b</c> (E, §3.1): a point that is always under water
    /// (<c>WATLEV</c> 3) lies in a <c>DEPARE</c> deeper than 0 (<c>DRVAL2</c>
    /// &gt; 0), a <c>DRGARE</c> or an <c>UNSARE</c>, and not on a point or
    /// line <c>LNDARE</c>.
    /// </summary>
    public static IValidationRule<S57Document> SubmergedPointInWater { get; } = Rule("61b", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var water = Index(cell, doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area
            && ((f.ObjectCode == S57ObjectCode.DEPARE && S58Cell.Number(f, "DRVAL2") > 0)
                || f.ObjectCode is S57ObjectCode.DRGARE or S57ObjectCode.UNSARE)));
        var landMarks = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.LNDARE && f.Primitive != S57GeometricPrimitive.Area));
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Point && S58Cell.Number(f, "WATLEV") == 3))
        {
            if (cell.ValidGeometry(f) is not { } g) continue;
            var search = Expand(g.EnvelopeInternal);
            var inWater = water.Query(search).Any(w => w.Geometry.IsWithinDistance(g, 1));
            var onLand = landMarks.Query(search).Any(l => l.Geometry.IsWithinDistance(g, 1));
            if (inWater && !onLand) continue;
            findings.Add(rule.Finding(doc, onLand
                ? (ValidationMessage)$"{Describe(f)} is always under water (WATLEV 3) but lies on a point or line LNDARE."
                : $"{Describe(f)} is always under water (WATLEV 3) but isn't in a DEPARE deeper than 0, a DRGARE or an UNSARE.",
                FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-61c</c> (E, §3.1): an area that is always under water
    /// (<c>WATLEV</c> 3) doesn't overlap land or an area that dries.
    /// </summary>
    public static IValidationRule<S57Document> SubmergedAreaInWater { get; } =
        DryAreaRule("61c", S57GeometricPrimitive.Area, [3], intertidal: true,
            (f, area) => $"{Describe(f)} is always under water (WATLEV 3) but overlaps {Describe(area)}.");

    /// <summary>
    /// <c>S58-63</c> (E, §3.1): a <c>RECTRC</c> doesn't meet a line or area
    /// <c>LNDARE</c>, <c>PONTON</c>, <c>HULKES</c> or <c>FLODOC</c>, or a
    /// feature that dries (<c>WATLEV</c> 1 or 2).
    /// </summary>
    public static IValidationRule<S57Document> TrackClearOfObstructions { get; } = Rule("63", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var barriers = Index(cell, doc.FeatureRecords.Where(f => (TrackBarriers.Contains(f.ObjectCode) && f.Primitive is S57GeometricPrimitive.Line or S57GeometricPrimitive.Area)
            || (GeoFeature(f) && S58Cell.Number(f, "WATLEV") is 1 or 2)));
        var findings = new List<ValidationFinding>();
        foreach (var track in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.RECTRC))
        {
            if (cell.ValidGeometry(track) is not { } g) continue;
            var hit = barriers.Query(g.EnvelopeInternal).FirstOrDefault(b => b.Geometry.Intersects(g));
            if (hit.Feature is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(track)} meets {Describe(hit.Feature)}.", FeatureId(track), Position(doc, g.Intersection(hit.Geometry).Coordinate)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-76</c> (E, §3.1): a <c>DEPCNT</c> doesn't cross or lie in an
    /// area <c>FLODOC</c>, <c>HULKES</c>, <c>LNDARE</c> or <c>PONTON</c>.
    /// </summary>
    public static IValidationRule<S57Document> ContourInWater { get; } = Rule("76", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var barriers = Index(cell, doc.FeatureRecords.Where(f => ContourBarriers.Contains(f.ObjectCode) && f.Primitive == S57GeometricPrimitive.Area));
        return InteriorsMeet(cell, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.DEPCNT), barriers)
            .Select(m => rule.Finding(doc, $"{Describe(m.Feature)} runs into {Describe(m.Other)}.", FeatureId(m.Feature), At(doc, cell, m.Feature)));
    });

    /// <summary>
    /// <c>S58-93a</c> (E, §3.1): an area that covers and uncovers or is awash
    /// (<c>WATLEV</c> 4 or 5) doesn't overlap an area <c>LNDARE</c>.
    /// </summary>
    public static IValidationRule<S57Document> TidalAreaOffLand { get; } =
        DryAreaRule("93a", S57GeometricPrimitive.Area, [4, 5], intertidal: false,
            (f, area) => $"{Describe(f)} covers and uncovers or is awash (WATLEV 4 or 5) but overlaps {Describe(area)}.");

    /// <summary>
    /// <c>S58-93b</c> (E, §3.1): a point that covers and uncovers or is awash
    /// (<c>WATLEV</c> 4 or 5) doesn't lie on a <c>LNDARE</c>.
    /// </summary>
    public static IValidationRule<S57Document> TidalPointOffLand { get; } = Rule("93b", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var land = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.LNDARE));
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Point && S58Cell.Number(f, "WATLEV") is 4 or 5))
        {
            if (cell.ValidGeometry(f) is not { } g) continue;
            var hit = land.Query(g.EnvelopeInternal).FirstOrDefault(l => Prepared(cell, l.Feature, l.Geometry).Covers(g));
            if (hit.Feature is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(f)} covers and uncovers or is awash (WATLEV {S58Cell.Attribute(f, "WATLEV")}) but lies on {Describe(hit.Feature)}.", FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-93c</c> (E, §3.1): a line that covers and uncovers or is awash
    /// (<c>WATLEV</c> 4 or 5) doesn't cross or lie in an area <c>LNDARE</c>.
    /// </summary>
    public static IValidationRule<S57Document> TidalLineOffLand { get; } =
        DryAreaRule("93c", S57GeometricPrimitive.Line, [4, 5], intertidal: false,
            (f, area) => $"{Describe(f)} covers and uncovers or is awash (WATLEV 4 or 5) but runs into {Describe(area)}.");

    // ── Duplicates, masking and relationships (67a–72b, 96, 98) ─────────

    /// <summary>
    /// <c>S58-67a</c> (E, §3.1): no two features have the same object class,
    /// attributes and geometry (the same spatial pointers).
    /// </summary>
    public static IValidationRule<S57Document> FeaturesNotDuplicated { get; } = Rule("67a", (doc, rule) =>
        doc.FeatureRecords.Where(f => (int)f.ObjectCode < 400 && f.SpatialPointers.Count > 0)
            .GroupBy(f => $"{(int)f.Primitive}|{Encoding(f)}|{string.Join(";", f.SpatialPointers.Select(p => $"{p.Name.RecordNameCode}/{p.Name.RecordId}/{(int)p.Orientation}/{(int)p.Usage}/{(int)p.Mask}").Order(StringComparer.Ordinal))}")
            .Where(g => g.Count() > 1)
            .SelectMany(g => g.Skip(1).Select(f => rule.Finding(doc, $"{Describe(f)} duplicates {Describe(g.First())}.", FeatureId(f), At(doc, S58Cell.For(doc), f)))));

    /// <summary>
    /// <c>S58-67b</c> (E, §3.1): no two collection objects reference the same
    /// set of features.
    /// </summary>
    public static IValidationRule<S57Document> CollectionsNotDuplicated { get; } = Rule("67b", (doc, rule) =>
        Collections(doc).Where(c => c.FeaturePointers.Count > 0)
            .GroupBy(c => string.Join(";", c.FeaturePointers.Select(p => p.Name.ToString()).Distinct().Order(StringComparer.Ordinal)))
            .Where(g => g.Count() > 1)
            .SelectMany(g => g.Skip(1).Select(c => rule.Finding(doc, $"{Describe(c)} references the same features as {Describe(g.First())}.", FeatureId(c)))));

    /// <summary><c>S58-71b</c> (E, §3.1): a line feature masks none of its edges (FSPT <c>MASK</c> 1).</summary>
    public static IValidationRule<S57Document> LinesNotMasked { get; } = Rule("71b", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Line && f.SpatialPointers.Any(p => p.Mask == S57MaskingIndicator.Mask))
            .Select(f => rule.Finding(doc, $"{Describe(f)} masks edge {f.SpatialPointers.First(p => p.Mask == S57MaskingIndicator.Mask).Name.RecordId}; line features don't mask edges.", FeatureId(f))));

    /// <summary>
    /// <c>S58-72a</c> (E, §3.1): master–slave and collection relationships
    /// don't form a loop.
    /// </summary>
    public static IValidationRule<S57Document> RelationshipsWithoutLoops { get; } = Rule("72a", (doc, rule) =>
        RelationshipLoops(doc).Select(loop => rule.Finding(doc,
            $"Relationships form a loop: {string.Join(" → ", loop.Select(Describe))} → {Describe(loop[0])}.", FeatureId(loop[0]))));

    /// <summary>
    /// <c>S58-72b</c> (E, §3.1): no feature is both a slave and a master
    /// (S-57 Appendix B.1 §12.1.2).
    /// </summary>
    public static IValidationRule<S57Document> SlaveIsNotMaster { get; } = Rule("72b", (doc, rule) =>
    {
        var pairs = MasterSlaves(doc).ToList();
        var masters = new HashSet<S57FeatureRecord>(pairs.Select(p => p.Master), ReferenceEqualityComparer.Instance);
        var slaves = new HashSet<S57FeatureRecord>(pairs.Select(p => p.Slave), ReferenceEqualityComparer.Instance);
        return slaves.Where(masters.Contains)
            .Select(f => rule.Finding(doc, $"{Describe(f)} is a slave and a master.", FeatureId(f)));
    });

    /// <summary>
    /// <c>S58-96</c> (E, §3.1): a peer relationship (FFPT <c>RIND</c> 3)
    /// involves a collection object (S-57 Part 3 §6.2).
    /// </summary>
    public static IValidationRule<S57Document> PeerRelationshipsInCollections { get; } = Rule("96", (doc, rule) =>
    {
        var byFoid = ByFoid(doc);
        return doc.FeatureRecords.Where(f => !IsCollection(f))
            .SelectMany(f => f.FeaturePointers
                .Where(p => p.Relationship == S57RelationshipIndicator.Peer && byFoid.TryGetValue(Foid(p.Name), out var to) && !IsCollection(to))
                .Select(p => rule.Finding(doc, $"{Describe(f)} has a peer relationship (RIND 3) with {Describe(byFoid[Foid(p.Name)])}; only collections take peers.", FeatureId(f))));
    });

    /// <summary><c>S58-98</c> (E, §3.1): every feature a relationship (FFPT) names is in the cell.</summary>
    public static IValidationRule<S57Document> RelatedFeaturesExist { get; } = Rule("98", (doc, rule) =>
    {
        var byFoid = ByFoid(doc);
        return doc.FeatureRecords.SelectMany(f => f.FeaturePointers
            .Where(p => !byFoid.ContainsKey(Foid(p.Name)))
            .Select(p => rule.Finding(doc, $"{Describe(f)} references feature {p.Name}, which isn't in the cell.", FeatureId(f))));
    });

    // ── Text and data order (95, 513, 555b) ─────────────────────────────

    /// <summary>
    /// <c>S58-95</c> (E, §3.1): the DSID and DSPM comments (<c>COMT</c>) are
    /// lexical level 0, ASCII (S-57 Part 3 §2.4).
    /// </summary>
    public static IValidationRule<S57Document> CommentsAreAscii { get; } = Rule("95", (doc, rule) =>
    {
        var findings = new List<ValidationFinding>();
        if (LexicalLevel(doc.DataSetIdentification?.Comment) > 0)
            findings.Add(rule.Finding(doc, $"The DSID comment (COMT) has characters outside lexical level 0 (ASCII)."));
        if (LexicalLevel(doc.DataSetParameters?.Comment) > 0)
            findings.Add(rule.Finding(doc, $"The DSPM comment (COMT) has characters outside lexical level 0 (ASCII)."));
        return findings;
    });

    /// <summary>
    /// <c>S58-513</c> (E, §3.2): a geo object doesn't repeat the value a meta
    /// object that covers it gives the same attribute (S-57 ENC PS §3.5.6).
    /// </summary>
    /// <remarks>
    /// The attributes compared are the ones the meta objects carry for the
    /// data they cover: <c>M_ACCY</c> <c>POSACC</c> and <c>SOUACC</c>;
    /// <c>M_QUAL</c> <c>POSACC</c>, <c>SOUACC</c>, <c>SURSTA</c>,
    /// <c>SUREND</c> and <c>TECSOU</c>; <c>M_SREL</c> <c>QUAPOS</c>,
    /// <c>QUASOU</c>, <c>SURSTA</c>, <c>SUREND</c> and <c>TECSOU</c>; and
    /// <c>M_VDAT</c> <c>VERDAT</c>.
    /// </remarks>
    public static IValidationRule<S57Document> MetaValuesNotRepeated { get; } = Rule("513", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var findings = new List<ValidationFinding>();
        foreach (var (meta, attributes) in MetaAttributes)
        {
            foreach (var attribute in attributes)
            {
                var carriers = doc.FeatureRecords.Where(f => f.ObjectCode == meta && f.Primitive == S57GeometricPrimitive.Area && S58Cell.Attribute(f, attribute) is not null).ToList();
                if (carriers.Count == 0) continue;
                var index = Index(cell, carriers);
                foreach (var f in GeoFeatures(doc))
                {
                    if (S58Cell.Attribute(f, attribute) is not { } value || cell.ValidGeometry(f) is not { } g) continue;
                    var cover = index.Query(g.EnvelopeInternal)
                        .FirstOrDefault(m => SameValue(S58Cell.Attribute(m.Feature, attribute), value) && m.Geometry.Covers(g));
                    if (cover.Feature is null) continue;
                    findings.Add(rule.Finding(doc, $"{Describe(f)} has {attribute} {value}, which {Describe(cover.Feature)} already gives the area it lies in.", FeatureId(f), At(doc, cell, f)));
                }
            }
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-555b</c> (E, §3.2): a base cell lists its isolated nodes with
    /// soundings (<c>SG3D</c>) first, then the other isolated nodes, then
    /// the connected nodes, and its meta features before its geo features
    /// (S-57 ENC PS §6.1.1).
    /// </summary>
    /// <remarks>
    /// Updates applied to a cell append their records, so this rule skips a
    /// cell whose DSID <c>UPDN</c> isn't 0; <see cref="UpdateFileRules"/>
    /// runs the same check on each update file.
    /// </remarks>
    public static IValidationRule<S57Document> BaseCellDataOrder { get; } = Rule("555b", (doc, rule) =>
        UpdateNumberOf(doc) is null or 0 ? DataOrder(doc, rule) : []);

    /// <summary>
    /// <c>S58-555b</c> (E, §3.2) for an update file read on its own: it lists
    /// its records in the order <see cref="BaseCellDataOrder"/> checks.
    /// </summary>
    public static IValidationRule<S57Document> UpdateFileDataOrder { get; } = Rule("555b", (doc, rule) =>
        UpdateNumberOf(doc) is null or 0 ? [] : DataOrder(doc, rule));

    /// <summary>The §3.1 Error rules and §3.2 Errors 513 and 555b, in check order.</summary>
    private static IValidationRule<S57Document>[] LogicalConsistencyErrorRules =>
    [
        EdgesNotDuplicated,
        PointOrientation,
        PointUsage,
        TruncatedEdgesOnCoverage,
        EndDateAfterStartDate,
        SecondSectorLimit,
        FirstSectorLimit,
        SurveyScaleOrder,
        DepthRangeOrder,
        TracksAreStraight,
        LineElevationOnLand,
        PointElevationOnLand,
        SlopingGroundOnLand,
        SlopeTopOnLand,
        BuiltUpAreaOnLand,
        CoastlineBoundsLand,
        InlandCoastlineOnStructure,
        CoastlineHasWaterSide,
        MangroveCoastlineBounds,
        SubmergedLineInWater,
        SubmergedPointInWater,
        SubmergedAreaInWater,
        TrackClearOfObstructions,
        FeaturesNotDuplicated,
        CollectionsNotDuplicated,
        LinesNotMasked,
        RelationshipsWithoutLoops,
        SlaveIsNotMaster,
        ContourInWater,
        LineEdgesCrossAtNodes,
        SoundingsNotCoincident,
        EdgeVerticesDistinct,
        TidalAreaOffLand,
        TidalPointOffLand,
        TidalLineOffLand,
        CommentsAreAscii,
        PeerRelationshipsInCollections,
        SurveyDateOrder,
        RelatedFeaturesExist,
        MetaValuesNotRepeated,
        BaseCellDataOrder,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    private static IValidationRule<S57Document> SectorRule(string checkId, string given, string other) => Rule(checkId, (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode is S57ObjectCode.LIGHTS or S57ObjectCode.RTPBCN
                && S58Cell.Number(f, given) is { } a
                && (S58Cell.Number(f, other) is not { } b || AngleBetween(a, b) < 1e-9))
            .Select(f => rule.Finding(doc, S58Cell.Attribute(f, other) is null
                ? (ValidationMessage)$"{Describe(f)} has {given} {S58Cell.Attribute(f, given)} but no {other}."
                : $"{Describe(f)} has {given} and {other} on the same bearing ({S58Cell.Attribute(f, given)}).", FeatureId(f), At(doc, S58Cell.For(doc), f))));

    private static bool IsLand(S57FeatureRecord f) => f.ObjectCode == S57ObjectCode.LNDARE;

    private static bool IsCollection(S57FeatureRecord f) => (int)f.ObjectCode is >= 400 and < 500;

    private static bool GeoFeature(S57FeatureRecord f) => (int)f.ObjectCode < 300 && f.Primitive != S57GeometricPrimitive.None;

    private static bool UnderConstruction(S57FeatureRecord f) => S58Cell.Number(f, "CONDTN") is 1 or 3 or 5;

    private static IEnumerable<S57FeatureRecord> Coastlines(S57Document doc)
        => doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.COALNE && f.Primitive == S57GeometricPrimitive.Line);

    // The features that reference each edge, built once per cell.
    private static Dictionary<(int, int), List<S57FeatureRecord>> EdgeUsers(S58Cell cell)
        => cell.Memo("edge-users", () =>
        {
            var users = new Dictionary<(int, int), List<S57FeatureRecord>>();
            foreach (var f in cell.Document.FeatureRecords)
            {
                foreach (var p in f.SpatialPointers)
                {
                    if (p.Name.RecordNameCode != S58Cell.RcnmEdge) continue;
                    var key = S58Cell.Key(p.Name);
                    if (!users.TryGetValue(key, out var list)) users[key] = list = [];
                    if (!list.Contains(f)) list.Add(f);
                }
            }
            return users;
        });

    private static bool SharesEdge(S57FeatureRecord f, Dictionary<(int, int), List<S57FeatureRecord>> users, Func<S57FeatureRecord, bool> other)
        => f.SpatialPointers.Any(p => users.TryGetValue(S58Cell.Key(p.Name), out var list) && list.Any(o => !ReferenceEquals(o, f) && other(o)));

    // The area LNDAREs on either side of a coastline edge that has land on
    // both sides; empty when no edge does.
    private static List<S57FeatureRecord> LandOnBothSides(S57FeatureRecord coastline, Dictionary<(int, int), List<S57FeatureRecord>> users)
    {
        foreach (var p in coastline.SpatialPointers)
        {
            if (!users.TryGetValue(S58Cell.Key(p.Name), out var list)) continue;
            var land = list.Where(o => IsLand(o) && o.Primitive == S57GeometricPrimitive.Area).ToList();
            if (land.Count >= 2) return land;
        }
        return [];
    }

    // The union of the area LNDAREs, built once per cell.
    private static Geometry? LandArea(S58Cell cell)
        => cell.Memo("land-area", () => Union(cell.Document.FeatureRecords
            .Where(f => IsLand(f) && f.Primitive == S57GeometricPrimitive.Area)
            .Select(cell.ValidGeometry)));

    // The land grown by one unit (the 1/COMF tolerance) and prepared.
    private static IPreparedGeometry? LandCover(S58Cell cell)
        => cell.Memo("land-cover", () => LandArea(cell) is { } land ? PreparedGeometryFactory.Prepare(land.Buffer(1)) : null);

    // Whether a geometry lies on land: inside the area LNDAREs, or, for a
    // point, on a point or line LNDARE.
    private static bool OnLand(S58Cell cell, Geometry g)
    {
        if (LandCover(cell)?.Covers(g) == true) return true;
        if (g is not Point) return false;
        return cell.Document.FeatureRecords.Any(f => IsLand(f) && f.Primitive != S57GeometricPrimitive.Area
            && cell.ValidGeometry(f) is { } land && land.IsWithinDistance(g, 1));
    }

    private static IValidationRule<S57Document> OnLandRule(string checkId, Func<S57FeatureRecord, bool> select) => Rule(checkId, (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        return doc.FeatureRecords.Where(select)
            .Where(f => cell.ValidGeometry(f) is { } g && !OnLand(cell, g))
            .Select(f => rule.Finding(doc, $"{Describe(f)} isn't on land (a LNDARE).", FeatureId(f), At(doc, cell, f)));
    });

    // Whether a geometry lies inside the land, more than one unit from its edge somewhere.
    private static bool InsideLand(S58Cell cell, Geometry g)
        => LandCover(cell)?.Covers(g) == true
            && cell.Memo("land-interior", () => LandArea(cell) is { } land && land.Buffer(-1) is { IsEmpty: false } inner ? PreparedGeometryFactory.Prepare(inner) : null)?.Intersects(g) == true;

    // A feature's geometry, prepared once per cell.
    private static IPreparedGeometry Prepared(S58Cell cell, S57FeatureRecord f, Geometry g)
    {
        var cache = cell.Memo("prepared", () => new Dictionary<S57FeatureRecord, IPreparedGeometry>(ReferenceEqualityComparer.Instance));
        lock (cache)
        {
            if (!cache.TryGetValue(f, out var prepared)) cache[f] = prepared = PreparedGeometryFactory.Prepare(g);
            return prepared;
        }
    }

    // An area's interior: the area shrunk by one unit (the 1/COMF
    // tolerance) and prepared once per cell; null when nothing is left.
    private static IPreparedGeometry? Interior(S58Cell cell, S57FeatureRecord f, Geometry area)
    {
        var cache = cell.Memo("interiors", () => new Dictionary<S57FeatureRecord, IPreparedGeometry?>(ReferenceEqualityComparer.Instance));
        lock (cache)
        {
            if (!cache.TryGetValue(f, out var interior))
                cache[f] = interior = area.Buffer(-1) is { IsEmpty: false } inner ? PreparedGeometryFactory.Prepare(inner) : null;
            return interior;
        }
    }

    // Features whose interior meets the interior of an indexed area: a line
    // crossing or inside it, an area overlapping it, by more than one unit
    // (the 1/COMF tolerance).
    private static IEnumerable<(S57FeatureRecord Feature, S57FeatureRecord Other)> InteriorsMeet(
        S58Cell cell, IEnumerable<S57FeatureRecord> features, STRtree<(S57FeatureRecord Feature, Geometry Geometry)> areas)
    {
        foreach (var f in features)
        {
            if (cell.ValidGeometry(f) is not { } g) continue;
            var hit = areas.Query(g.EnvelopeInternal)
                .FirstOrDefault(a => !ReferenceEquals(a.Feature, f) && Interior(cell, a.Feature, a.Geometry)?.Intersects(g) == true);
            if (hit.Feature is not null) yield return (f, hit.Feature);
        }
    }

    // Features of one primitive with one of the WATLEV values whose interior
    // meets an area LNDARE or, with intertidal, a DEPARE that dries (DRVAL2 ≤ 0).
    private static IValidationRule<S57Document> DryAreaRule(
        string checkId, S57GeometricPrimitive primitive, int[] waterLevels, bool intertidal,
        Func<S57FeatureRecord, S57FeatureRecord, ValidationMessage> message) => Rule(checkId, (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var dry = Index(cell, doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area
            && (IsLand(f) || (intertidal && f.ObjectCode == S57ObjectCode.DEPARE && S58Cell.Number(f, "DRVAL2") <= 0))));
        var features = doc.FeatureRecords.Where(f => f.Primitive == primitive
            && S58Cell.Number(f, "WATLEV") is { } w && waterLevels.Contains((int)w));
        return InteriorsMeet(cell, features, dry)
            .Select(m => rule.Finding(doc, message(m.Feature, m.Other), FeatureId(m.Feature), At(doc, cell, m.Feature)));
    });

    // Loops in the graph of master → slave and collection → member links,
    // one per strongly connected component of two or more features.
    private static List<List<S57FeatureRecord>> RelationshipLoops(S57Document doc)
    {
        var byFoid = ByFoid(doc);
        var links = new Dictionary<S57FeatureRecord, List<S57FeatureRecord>>(ReferenceEqualityComparer.Instance);
        foreach (var f in doc.FeatureRecords)
        {
            foreach (var p in f.FeaturePointers)
            {
                if (!IsCollection(f) && p.Relationship != S57RelationshipIndicator.Slave) continue;
                if (!byFoid.TryGetValue(Foid(p.Name), out var to) || ReferenceEquals(to, f)) continue;
                if (!links.TryGetValue(f, out var list)) links[f] = list = [];
                list.Add(to);
            }
        }

        // Tarjan's algorithm, iterative.
        var order = new Dictionary<S57FeatureRecord, (int Index, int Low)>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<S57FeatureRecord>();
        var onStack = new HashSet<S57FeatureRecord>(ReferenceEqualityComparer.Instance);
        var loops = new List<List<S57FeatureRecord>>();
        var next = 0;
        foreach (var root in links.Keys)
        {
            if (order.ContainsKey(root)) continue;
            var work = new Stack<(S57FeatureRecord Node, int Child)>();
            work.Push((root, 0));
            order[root] = (next, next);
            next++;
            stack.Push(root);
            onStack.Add(root);
            while (work.Count > 0)
            {
                var (node, child) = work.Pop();
                var children = links.GetValueOrDefault(node) ?? [];
                if (child < children.Count)
                {
                    work.Push((node, child + 1));
                    var to = children[child];
                    if (!order.ContainsKey(to))
                    {
                        order[to] = (next, next);
                        next++;
                        stack.Push(to);
                        onStack.Add(to);
                        work.Push((to, 0));
                    }
                    else if (onStack.Contains(to))
                    {
                        order[node] = (order[node].Index, Math.Min(order[node].Low, order[to].Index));
                    }
                    continue;
                }
                if (work.Count > 0)
                {
                    var parent = work.Peek().Node;
                    order[parent] = (order[parent].Index, Math.Min(order[parent].Low, order[node].Low));
                }
                if (order[node].Low != order[node].Index) continue;
                var component = new List<S57FeatureRecord>();
                S57FeatureRecord member;
                do
                {
                    member = stack.Pop();
                    onStack.Remove(member);
                    component.Add(member);
                }
                while (!ReferenceEquals(member, node));
                if (component.Count > 1)
                {
                    component.Reverse();
                    loops.Add(component);
                }
            }
        }
        return loops;
    }

    private static bool SameValue(string? a, string b)
    {
        if (a is null) return false;
        if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
            return x == y;
        return string.Equals(a.Trim(), b.Trim(), StringComparison.Ordinal);
    }

    private static int? UpdateNumberOf(S57Document doc)
        => int.TryParse(doc.DataSetIdentification?.UpdateNumber?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

    // Check 555b: isolated nodes with SG3D, then isolated nodes with SG2D,
    // then connected nodes; meta features before geo features.
    private static IEnumerable<ValidationFinding> DataOrder(S57Document doc, CheckRule rule)
    {
        var findings = new List<ValidationFinding>();
        var rank = -1;
        S57VectorRecord? last = null;
        foreach (var v in doc.VectorRecords)
        {
            var r = v.RecordName.RecordNameCode switch
            {
                S58Cell.RcnmIsolatedNode => v.Soundings.Count > 0 ? 0 : 1,
                S58Cell.RcnmConnectedNode => 2,
                _ => -1,
            };
            if (r < 0) continue;
            if (r < rank && last is not null)
            {
                findings.Add(rule.Finding(doc, r == 0
                    ? (ValidationMessage)$"{VectorName(v.RecordName)} (a sounding) comes after {VectorName(last.RecordName)}; soundings come first, then isolated nodes, then connected nodes."
                    : $"{VectorName(v.RecordName)} comes after {VectorName(last.RecordName)}; soundings come first, then isolated nodes, then connected nodes."));
                break;
            }
            if (r > rank)
            {
                rank = r;
                last = v;
            }
        }

        S57FeatureRecord? geo = null;
        foreach (var f in doc.FeatureRecords)
        {
            if ((int)f.ObjectCode < 300) geo ??= f;
            else if (IsMeta(f) && geo is not null)
            {
                findings.Add(rule.Finding(doc, $"Meta feature {Describe(f)} comes after geo feature {Describe(geo)}; meta features come first.", FeatureId(f)));
                break;
            }
        }
        return findings;
    }

    // How far (metres) p lies from the rhumb line from a to b: the distance
    // in the Mercator plane, scaled to the ground at p's latitude.
    private static double RhumbOffset(GeoPosition a, GeoPosition b, GeoPosition p)
    {
        static Coordinate Mercator(GeoPosition g)
            => new(EarthRadius * g.Longitude * Math.PI / 180, EarthRadius * Math.Log(Math.Tan((Math.PI / 4) + (g.Latitude * Math.PI / 360))));
        var distance = DistanceComputer.PointToSegment(Mercator(p), Mercator(a), Mercator(b));
        return distance * Math.Cos(p.Latitude * Math.PI / 180);
    }

    // How far (metres) p lies from the great circle through a and b.
    private static double GreatCircleOffset(GeoPosition a, GeoPosition b, GeoPosition p)
    {
        static (double X, double Y, double Z) Unit(GeoPosition g)
        {
            var lat = g.Latitude * Math.PI / 180;
            var lon = g.Longitude * Math.PI / 180;
            return (Math.Cos(lat) * Math.Cos(lon), Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat));
        }
        var u = Unit(a);
        var v = Unit(b);
        var n = ((u.Y * v.Z) - (u.Z * v.Y), (u.Z * v.X) - (u.X * v.Z), (u.X * v.Y) - (u.Y * v.X));
        var length = Math.Sqrt((n.Item1 * n.Item1) + (n.Item2 * n.Item2) + (n.Item3 * n.Item3));
        if (length == 0) return 0;
        var w = Unit(p);
        var sine = ((n.Item1 * w.X) + (n.Item2 * w.Y) + (n.Item3 * w.Z)) / length;
        return EarthRadius * Math.Abs(Math.Asin(Math.Clamp(sine, -1, 1)));
    }

    // Mean Earth radius (metres), IUGG.
    private const double EarthRadius = 6_371_008.8;
}
