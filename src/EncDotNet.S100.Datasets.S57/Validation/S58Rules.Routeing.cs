using System.Text.RegularExpressions;
using EncDotNet.S100.Validation;
using EncDotNet.S57;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 §3.4 Error checks on S-57 UOC §7–§11: seabed, moorings,
// tracks and routeing measures, cables, pipelines and offshore
// installations. The prohibited-attribute checks of these sections are in
// ProhibitedAttributeRules. Left for later: 1684 (measured distances), for
// which the cell has no encoding that marks the features of a measured
// distance.
public static partial class S58Rules
{
    // ── Seabed and moorings (UOC §7, §9) ────────────────────────────────

    /// <summary>
    /// <c>S58-1673a</c> (E, §3.4): an <c>SBDARE</c>'s <c>NATSUR</c> values are
    /// separated by commas or slashes, with no spaces or other characters (S-57 UOC §7.1).
    /// </summary>
    public static IValidationRule<S57Document> SeabedNatureSeparators { get; } = Rule("1673a", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SBDARE
                && f.Attributes.FirstOrDefault(a => a.AttributeCode == AttributeCode("NATSUR")).Value is { Length: > 0 } natsur
                && !NatureSeparators().IsMatch(natsur))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has NATSUR '{f.Attributes.First(a => a.AttributeCode == AttributeCode("NATSUR")).Value}'; separate the values with commas or slashes only.", FeatureId(f))));

    /// <summary>
    /// <c>S58-1677</c> (E, §3.4): a <c>MORFAC</c> with <c>BOYSHP</c> is a
    /// mooring buoy (<c>CATMOR</c> 7) (S-57 UOC §4.6.7.1, §9.2.4).
    /// </summary>
    public static IValidationRule<S57Document> MooringBuoyShape { get; } = Rule("1677", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.MORFAC && HasAttribute(f, "BOYSHP") && S58Cell.Number(f, "CATMOR") != 7)
            .Select(f => rule.Finding(doc, S58Cell.Attribute(f, "CATMOR") is { } catmor
                ? (ValidationMessage)$"{Describe(f)} has BOYSHP but isn't a mooring buoy (CATMOR {catmor})."
                : $"{Describe(f)} has BOYSHP but no CATMOR, so it isn't a mooring buoy.", FeatureId(f))));

    // ── Tracks (UOC §10.1) ──────────────────────────────────────────────

    /// <summary>
    /// <c>S58-1791a</c> (E, §3.4): a leading line bearing a recommended track
    /// (<c>NAVLNE</c>, <c>CATNAV</c> 3) shares geometry with a <c>RECTRC</c>
    /// based on fixed marks (<c>CATTRK</c> 1) (S-57 UOC §10.1.1). A line that
    /// reaches the data coverage boundary is skipped, since its track may be
    /// in the next cell.
    /// </summary>
    public static IValidationRule<S57Document> LeadingLineHasTrack { get; } = CoincidentLineRule("1791a",
        f => f.ObjectCode == S57ObjectCode.NAVLNE && S58Cell.Number(f, "CATNAV") == 3,
        f => f.ObjectCode == S57ObjectCode.RECTRC && S58Cell.Number(f, "CATTRK") == 1,
        f => $"{Describe(f)} is a leading line bearing a recommended track (CATNAV 3) but shares no geometry with a RECTRC based on fixed marks (CATTRK 1).");

    /// <summary>
    /// <c>S58-1791b</c> (E, §3.4): a <c>RECTRC</c> based on fixed marks
    /// (<c>CATTRK</c> 1) shares geometry with a leading line (<c>NAVLNE</c>,
    /// <c>CATNAV</c> 3) (S-57 UOC §10.1.1). As for 1791a, a track that
    /// reaches the data coverage boundary is skipped.
    /// </summary>
    public static IValidationRule<S57Document> TrackHasLeadingLine { get; } = CoincidentLineRule("1791b",
        f => f.ObjectCode == S57ObjectCode.RECTRC && S58Cell.Number(f, "CATTRK") == 1,
        f => f.ObjectCode == S57ObjectCode.NAVLNE && S58Cell.Number(f, "CATNAV") == 3,
        f => $"{Describe(f)} is based on fixed marks (CATTRK 1) but shares no geometry with a leading line (NAVLNE, CATNAV 3).");

    // ── Routeing measures (UOC §10.2) ───────────────────────────────────

    /// <summary>
    /// <c>S58-1685a</c> (E, §3.4): every edge of a <c>TSSBND</c> bounds a
    /// <c>TSSRON</c> or <c>TSSLPT</c> (S-57 UOC §10.2.1.2).
    /// </summary>
    public static IValidationRule<S57Document> SchemeBoundaryOnScheme { get; } = Rule("1685a", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.TSSBND))
        {
            if (FirstPointer(f, p => !EdgeNeighbours(users, p, f).Any(o => o.ObjectCode is S57ObjectCode.TSSRON or S57ObjectCode.TSSLPT)) is not { } edge) continue;
            findings.Add(rule.Finding(doc, $"{Describe(f)} has edge {edge.Name.RecordId}, which isn't the limit of a TSSRON or TSSLPT.", FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1685b</c> (E, §3.4): no <c>TSSBND</c> edge lies between a
    /// <c>TSEZNE</c> and a <c>TSSRON</c>, <c>TSSLPT</c> or <c>ISTZNE</c>
    /// (S-57 UOC §10.2.1.2).
    /// </summary>
    public static IValidationRule<S57Document> SchemeBoundaryNotOnSeparation { get; } = Rule("1685b", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.TSSBND))
        {
            if (FirstPointer(f, p => EdgeNeighbours(users, p, f).ToList() is var n
                    && n.Any(o => o.ObjectCode == S57ObjectCode.TSEZNE)
                    && n.Any(o => o.ObjectCode is S57ObjectCode.TSSRON or S57ObjectCode.TSSLPT or S57ObjectCode.ISTZNE)) is not { } edge) continue;
            findings.Add(rule.Finding(doc, $"{Describe(f)} has edge {edge.Name.RecordId} between a separation zone and a scheme part; a TSSBND is only the scheme's outer limit.", FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1686</c> (E, §3.4): a <c>TSELNE</c> separates two traffic lanes,
    /// two deep water routes, a lane and an inshore traffic zone, a lane and a
    /// deep water route, or a roundabout and an inshore traffic zone (S-57
    /// UOC §10.2.1.3).
    /// </summary>
    public static IValidationRule<S57Document> SeparationLineSeparates { get; } =
        SeparatesRule("1686", S57ObjectCode.TSELNE, allowSingleRoundabout: false);

    /// <summary>
    /// <c>S58-1687</c> (E, §3.4): a <c>TSEZNE</c> separates the parts of a
    /// scheme as a <c>TSELNE</c> does, or surrounds a single roundabout
    /// (<c>TSSRON</c>) (S-57 UOC §10.2.1.4).
    /// </summary>
    public static IValidationRule<S57Document> SeparationZoneSeparates { get; } =
        SeparatesRule("1687", S57ObjectCode.TSEZNE, allowSingleRoundabout: true);

    /// <summary>
    /// <c>S58-1688</c> (E, §3.4): a <c>TSSCRS</c> touches four or more
    /// <c>TSSLPT</c> or <c>TWRTPT</c> (S-57 UOC §10.2.1.5).
    /// </summary>
    public static IValidationRule<S57Document> CrossingMeetsFourLanes { get; } = Rule("1688", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var lanes = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode is S57ObjectCode.TSSLPT or S57ObjectCode.TWRTPT));
        var findings = new List<ValidationFinding>();
        foreach (var crossing in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.TSSCRS))
        {
            if (cell.ValidGeometry(crossing) is not { } g) continue;
            var count = lanes.Query(Expand(g.EnvelopeInternal)).Count(l => l.Geometry.IsWithinDistance(g, 1));
            if (count >= 4) continue;
            findings.Add(rule.Finding(doc, $"{Describe(crossing)} meets {count} traffic lanes; a crossing meets four or more.", FeatureId(crossing), At(doc, cell, crossing)));
        }
        return findings;
    });

    /// <summary><c>S58-1689</c> (E, §3.4): a <c>TSSCRS</c> doesn't overlap a <c>TSEZNE</c> (S-57 UOC §10.2.1.5).</summary>
    public static IValidationRule<S57Document> CrossingOffSeparationZone { get; } =
        ClassOverlapRule("1689", S57ObjectCode.TSSCRS, S57ObjectCode.TSEZNE);

    /// <summary><c>S58-1690</c> (E, §3.4): a <c>TSSRON</c> doesn't overlap a <c>TSEZNE</c> (S-57 UOC §10.2.1.6).</summary>
    public static IValidationRule<S57Document> RoundaboutOffSeparationZone { get; } =
        ClassOverlapRule("1690", S57ObjectCode.TSSRON, S57ObjectCode.TSEZNE);

    /// <summary>
    /// <c>S58-1692</c> (E, §3.4): a <c>DWRTPT</c> lies on <c>DEPARE</c> and
    /// <c>DRGARE</c> areas (S-57 UOC §10.2.2.1).
    /// </summary>
    public static IValidationRule<S57Document> DeepWaterRouteOnDepths { get; } = CoveredByRule("1692",
        f => f.ObjectCode == S57ObjectCode.DWRTPT,
        [S57ObjectCode.DEPARE, S57ObjectCode.DRGARE]);

    // ── Areas, cables and pipelines (UOC §11) ───────────────────────────

    /// <summary><c>S58-1700</c> (E, §3.4): a <c>TESARE</c> doesn't overlap an <c>EXEZNE</c> (S-57 UOC §11.2).</summary>
    public static IValidationRule<S57Document> TerritorialSeaOffEconomicZone { get; } =
        ClassOverlapRule("1700", S57ObjectCode.TESARE, S57ObjectCode.EXEZNE);

    /// <summary><c>S58-1703</c> (E, §3.4): a <c>CBLSUB</c> isn't a transmission line (<c>CATCBL</c> 3) (S-57 UOC §11.5.1).</summary>
    public static IValidationRule<S57Document> SubmarineCableCategory { get; } = CategoryRule("1703", S57ObjectCode.CBLSUB, "CATCBL", [3]);

    /// <summary>
    /// <c>S58-1704</c> (E, §3.4): a <c>CBLOHD</c> with <c>VERDAT</c> has a
    /// <c>VERCLR</c> or <c>VERCSA</c> (S-57 UOC §11.5.2).
    /// </summary>
    public static IValidationRule<S57Document> OverheadCableDatumWithClearance { get; } = Rule("1704", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.CBLOHD && HasAttribute(f, "VERDAT") && !HasAttribute(f, "VERCLR") && !HasAttribute(f, "VERCSA"))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has VERDAT but no VERCLR or VERCSA.", FeatureId(f))));

    /// <summary>
    /// <c>S58-1706</c> (E, §3.4): a cable or pipeline (<c>CBLOHD</c>,
    /// <c>CBLSUB</c>, <c>PIPSOL</c>, <c>PIPOHD</c>) has <c>CONDTN</c> 1 (under
    /// construction) or 5 (planned construction) if any (S-57 UOC §11.5.1,
    /// §11.5.2, §11.6.1, §11.6.3).
    /// </summary>
    public static IValidationRule<S57Document> CableCondition { get; } = Rule("1706", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode is S57ObjectCode.CBLOHD or S57ObjectCode.CBLSUB or S57ObjectCode.PIPSOL or S57ObjectCode.PIPOHD
                && S58Cell.Number(f, "CONDTN") is { } condition && condition is not (1 or 5))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has CONDTN {S58Cell.Attribute(f, "CONDTN")}; a cable or pipeline takes 1 (under construction) or 5 (planned).", FeatureId(f))));

    /// <summary>
    /// <c>S58-1707</c> (E, §3.4): a <c>CBLARE</c> isn't for transmission lines
    /// or mooring cables (<c>CATCBL</c> 3 or 6) (S-57 UOC §11.5.3).
    /// </summary>
    public static IValidationRule<S57Document> CableAreaCategory { get; } = CategoryRule("1707", S57ObjectCode.CBLARE, "CATCBL", [3, 6]);

    /// <summary>The §3.4 Error rules on S-57 UOC §7–§11 other than prohibited attributes, in check order.</summary>
    private static IValidationRule<S57Document>[] RouteingErrorRules =>
    [
        SeabedNatureSeparators,
        MooringBuoyShape,
        SchemeBoundaryOnScheme,
        SchemeBoundaryNotOnSeparation,
        SeparationLineSeparates,
        SeparationZoneSeparates,
        CrossingMeetsFourLanes,
        CrossingOffSeparationZone,
        RoundaboutOffSeparationZone,
        DeepWaterRouteOnDepths,
        TerritorialSeaOffEconomicZone,
        SubmarineCableCategory,
        OverheadCableDatumWithClearance,
        CableCondition,
        CableAreaCategory,
        LeadingLineHasTrack,
        TrackHasLeadingLine,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    [GeneratedRegex(@"^[0-9,/]+$")]
    private static partial Regex NatureSeparators();

    private static int AttributeCode(string acronym) => S57ObjectCatalogue.Iho.GetAttribute(acronym)?.Code ?? -1;

    // The other features that reference the edge a pointer names.
    private static IEnumerable<S57FeatureRecord> EdgeNeighbours(Dictionary<(int, int), List<S57FeatureRecord>> users, S57SpatialPointer p, S57FeatureRecord self)
        => users.TryGetValue(S58Cell.Key(p.Name), out var list) ? list.Where(o => !ReferenceEquals(o, self)) : [];

    // TSELNE and TSEZNE (1686, 1687): the routeing areas that share an edge
    // with the feature or touch it must be one of the pairs UOC §10.2
    // allows. A feature that reaches the data coverage boundary is skipped:
    // what it separates may be in the next cell.
    private static IValidationRule<S57Document> SeparatesRule(string checkId, S57ObjectCode code, bool allowSingleRoundabout)
        => Rule(checkId, (doc, rule) =>
        {
            var cell = S58Cell.For(doc);
            var users = EdgeUsers(cell);
            var findings = new List<ValidationFinding>();
            var parts = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode is S57ObjectCode.TSSLPT or S57ObjectCode.DWRTPT or S57ObjectCode.ISTZNE or S57ObjectCode.TSSRON));
            var limit = Coverage(cell, 1)?.Boundary;
            foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == code && f.Primitive != S57GeometricPrimitive.Point))
            {
                if (cell.ValidGeometry(f) is not { } g || (limit is not null && limit.IsWithinDistance(g, 1))) continue;
                var neighbours = f.SpatialPointers.SelectMany(p => EdgeNeighbours(users, p, f))
                    .Concat(parts.Query(Expand(g.EnvelopeInternal)).Where(p => !ReferenceEquals(p.Feature, f) && p.Geometry.IsWithinDistance(g, 1)).Select(p => p.Feature))
                    .Distinct().ToList();
                int Count(S57ObjectCode c) => neighbours.Count(n => n.ObjectCode == c);
                var lanes = Count(S57ObjectCode.TSSLPT);
                var routes = Count(S57ObjectCode.DWRTPT);
                var inshore = Count(S57ObjectCode.ISTZNE);
                var roundabouts = Count(S57ObjectCode.TSSRON);
                var separates = lanes >= 2 || routes >= 2 || (lanes >= 1 && inshore >= 1) || (lanes >= 1 && routes >= 1)
                    || (roundabouts >= 1 && inshore >= 1) || (allowSingleRoundabout && roundabouts == 1);
                if (separates) continue;
                findings.Add(rule.Finding(doc, $"{Describe(f)} doesn't separate parts of a routeing measure (it shares edges with {lanes} TSSLPT, {routes} DWRTPT, {inshore} ISTZNE and {roundabouts} TSSRON).", FeatureId(f), At(doc, cell, f)));
            }
            return findings;
        });

    // Pairs of areas of two classes whose interiors overlap by more than one unit.
    private static IValidationRule<S57Document> ClassOverlapRule(string checkId, S57ObjectCode code, S57ObjectCode other) => Rule(checkId, (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var others = MetaIndex(cell, other);
        return InteriorsMeet(cell, doc.FeatureRecords.Where(f => f.ObjectCode == code && f.Primitive == S57GeometricPrimitive.Area), others)
            .Select(m => rule.Finding(doc, $"{Describe(m.Feature)} overlaps {Describe(m.Other)}.", FeatureId(m.Feature), At(doc, cell, m.Feature)));
    });

    private static IValidationRule<S57Document> CategoryRule(string checkId, S57ObjectCode code, string attribute, int[] prohibited) => Rule(checkId, (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == code && S58Cell.Number(f, attribute) is { } v && prohibited.Contains((int)v))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has {attribute} {S58Cell.Attribute(f, attribute)}, which S-57 UOC doesn't allow on it.", FeatureId(f))));

    // Lines that share no edge, and no stretch longer than one unit, with a
    // line the other predicate selects. A line that reaches the data
    // coverage boundary is skipped: its partner may be in the next cell.
    private static IValidationRule<S57Document> CoincidentLineRule(
        string checkId, Func<S57FeatureRecord, bool> select, Func<S57FeatureRecord, bool> partner, Func<S57FeatureRecord, ValidationMessage> message) => Rule(checkId, (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        var partners = Index(cell, doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Line && partner(f)));
        var limit = Coverage(cell, 1)?.Boundary;
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Line && select(f)))
        {
            if (SharesEdge(f, users, partner)) continue;
            if (cell.ValidGeometry(f) is not { } g || (limit is not null && limit.IsWithinDistance(g, 1))) continue;
            if (partners.Query(Expand(g.EnvelopeInternal)).Any(p => g.Intersection(Cover(cell, p.Feature, p.Geometry).Geometry).Length > 1)) continue;
            findings.Add(rule.Finding(doc, message(f), FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });
}
