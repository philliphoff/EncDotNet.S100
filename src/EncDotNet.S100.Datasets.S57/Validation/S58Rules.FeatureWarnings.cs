using EncDotNet.S100.Validation;
using EncDotNet.S57;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 §3.4 Warning checks on S-57 UOC §6 to §12 (dangers, seabed,
// tracks, routeing, cables and pipes, aids to navigation) and those that
// cite logical consistency.
public static partial class S58Rules
{
    // ── Tables ──────────────────────────────────────────────────────────

    // A cell of an attribute-combination table: which states of the
    // attribute it accepts. A known value is compared as a number when the
    // cell names a range, else as a list whose every value must be allowed.
    private sealed record Allowed(bool Missing, string[]? Values = null, int? Sign = null, bool AnyValue = false)
    {
        public static readonly Allowed Absent = new(true);
        public static readonly Allowed Optional = new(true, AnyValue: true);
        public static readonly Allowed Known = new(false, AnyValue: true);

        public static Allowed Of(params string[] values) => new(false, values);

        public static Allowed OrAbsent(params string[] values) => new(true, values);

        public static Allowed Signed(int sign) => new(false, Sign: sign);

        public bool Accepts(S57FeatureRecord f, string acronym)
        {
            if (S58Cell.Attribute(f, acronym) is not { } text) return Missing;
            if (AnyValue) return true;
            if (Sign is { } sign) return S58Cell.Number(f, acronym) is { } n && Math.Sign(n) == sign;
            var values = Split(text);
            return Values is { } allowed && values.Count > 0 && values.All(allowed.Contains);
        }
    }

    // Checks 1657, 1663, 1669 and 1719: the attribute combinations a class
    // may carry (S-57 UOC §6.1.2, §6.2.1, §6.2.2, §11.9.2). "Unknown" and
    // "not present" in the S-58 tables are both read as no value. TECSOU and
    // SOUACC share a column.
    private static readonly string[] Quality = ["1", "3", "4", "6", "8", "9"];
    private static readonly string[] QualityOrMeasured = ["1", "3", "4", "6", "7", "8", "9"];

    private static readonly (string[] Attributes, Allowed[][] Rows) RockCombinations =
    (
        ["VALSOU", "QUASOU", "WATLEV", "TECSOU", "SOUACC"],
        [
            [Allowed.Absent, Allowed.OrAbsent("2"), Allowed.OrAbsent("3", "4", "5"), Allowed.Absent, Allowed.Absent],
            [Allowed.Signed(-1), Allowed.OrAbsent(Quality), Allowed.Of("4"), Allowed.Optional, Allowed.Optional],
            [Allowed.Signed(-1), Allowed.Of("7"), Allowed.Of("4"), Allowed.Absent, Allowed.Absent],
            [Allowed.Signed(0), Allowed.OrAbsent(Quality), Allowed.Of("5"), Allowed.Optional, Allowed.Optional],
            [Allowed.Signed(0), Allowed.Of("7"), Allowed.Of("5"), Allowed.Absent, Allowed.Absent],
            [Allowed.Signed(1), Allowed.OrAbsent(Quality), Allowed.Of("3"), Allowed.Optional, Allowed.Optional],
            [Allowed.Signed(1), Allowed.Of("7"), Allowed.Of("3"), Allowed.Absent, Allowed.Absent],
        ]
    );

    private static readonly (string[] Attributes, Allowed[][] Rows) WreckCombinations =
    (
        ["VALSOU", "WATLEV", "CATWRK", "QUASOU", "HEIGHT", "TECSOU", "SOUACC"],
        [
            [Allowed.Absent, Allowed.OrAbsent("3"), Allowed.OrAbsent("1", "2", "3"), Allowed.OrAbsent("2"), Allowed.Absent, Allowed.Absent, Allowed.Absent],
            [Allowed.Absent, Allowed.Of("4", "5"), Allowed.Optional, Allowed.OrAbsent("2"), Allowed.Absent, Allowed.Absent, Allowed.Absent],
            [Allowed.Absent, Allowed.Of("1", "2"), Allowed.OrAbsent("4", "5"), Allowed.Absent, Allowed.Optional, Allowed.Absent, Allowed.Absent],
            [Allowed.Signed(-1), Allowed.Of("4"), Allowed.Optional, Allowed.Of("7"), Allowed.Absent, Allowed.Absent, Allowed.Absent],
            [Allowed.Signed(-1), Allowed.Of("4"), Allowed.Optional, Allowed.OrAbsent(Quality), Allowed.Absent, Allowed.Optional, Allowed.Optional],
            [Allowed.Signed(0), Allowed.Of("5"), Allowed.OrAbsent("1", "2", "3"), Allowed.Of("7"), Allowed.Absent, Allowed.Absent, Allowed.Absent],
            [Allowed.Signed(0), Allowed.Of("5"), Allowed.Optional, Allowed.OrAbsent(Quality), Allowed.Absent, Allowed.Optional, Allowed.Optional],
            [Allowed.Signed(1), Allowed.Of("3"), Allowed.OrAbsent("1", "2", "3"), Allowed.Of("7"), Allowed.Absent, Allowed.Absent, Allowed.Absent],
            [Allowed.Signed(1), Allowed.Of("3"), Allowed.OrAbsent("1", "2", "3"), Allowed.OrAbsent(Quality), Allowed.Absent, Allowed.Optional, Allowed.Optional],
        ]
    );

    private static readonly (string[] Attributes, Allowed[][] Rows) ObstructionCombinations =
    (
        ["VALSOU", "WATLEV", "QUASOU", "HEIGHT", "TECSOU", "SOUACC"],
        [
            [Allowed.Absent, Allowed.Of("1", "2"), Allowed.Absent, Allowed.Optional, Allowed.Absent, Allowed.Absent],
            [Allowed.Absent, Allowed.OrAbsent("3", "4", "5"), Allowed.OrAbsent("2"), Allowed.Absent, Allowed.Absent, Allowed.Absent],
            [Allowed.Absent, Allowed.Of("7"), Allowed.Absent, Allowed.Absent, Allowed.Absent, Allowed.Absent],
            [Allowed.Signed(-1), Allowed.Of("4"), Allowed.OrAbsent(Quality), Allowed.Absent, Allowed.Optional, Allowed.Optional],
            [Allowed.Signed(-1), Allowed.Of("4"), Allowed.Of("7"), Allowed.Absent, Allowed.Absent, Allowed.Absent],
            [Allowed.Signed(0), Allowed.Of("5"), Allowed.OrAbsent(Quality), Allowed.Absent, Allowed.Optional, Allowed.Optional],
            [Allowed.Signed(1), Allowed.Of("3"), Allowed.OrAbsent(Quality), Allowed.Absent, Allowed.Optional, Allowed.Optional],
            [Allowed.Signed(1), Allowed.Of("3"), Allowed.Of("7"), Allowed.Absent, Allowed.Absent, Allowed.Absent],
        ]
    );

    private static readonly (string[] Attributes, Allowed[][] Rows) FarmCombinations =
    (
        ["WATLEV", "VALSOU", "QUASOU"],
        [
            [Allowed.Of("1", "2", "5", "7"), Allowed.Absent, Allowed.Absent],
            [Allowed.Of("4"), Allowed.Signed(-1), Allowed.OrAbsent(QualityOrMeasured)],
            [Allowed.Of("4"), Allowed.Absent, Allowed.OrAbsent("2")],
            [Allowed.Of("5"), Allowed.Signed(0), Allowed.OrAbsent(Quality)],
            [Allowed.Of("5"), Allowed.Absent, Allowed.OrAbsent("2")],
            [Allowed.Of("3"), Allowed.Signed(1), Allowed.OrAbsent(QualityOrMeasured)],
            [Allowed.OrAbsent("3"), Allowed.Absent, Allowed.OrAbsent("2")],
        ]
    );

    // Check 1780: the NATQUA each NATSUR may take (S-57 UOC §7.1 and
    // Appendix A); NATSUR values not listed aren't checked.
    private static readonly Dictionary<string, string[]> SeabedQualities = new()
    {
        ["1"] = ["5", "6", "7", "8", "9"],
        ["2"] = ["5", "6", "7"],
        ["3"] = ["5", "6", "7"],
        ["4"] = ["1", "2", "3", "6", "8", "9"],
        ["5"] = ["8", "9"],
        ["6"] = ["8", "9"],
        ["7"] = ["8", "9"],
        ["8"] = ["8", "9"],
        ["9"] = ["8", "9"],
        ["11"] = ["8"],
        ["14"] = ["4", "6"],
        ["17"] = ["4", "9"],
        ["18"] = ["8", "9"],
    };

    // Check 1776: the SIGGRP each LITCHR must have (S-57 UOC §12.8.3).
    private static readonly Dictionary<string, string> SignalGroups = new()
    {
        ["6"] = "(1)",
        ["7"] = "(1)",
        ["9"] = "()",
        ["10"] = "()",
        ["11"] = "()",
        ["28"] = "()",
    };

    // Checks 1722a–1725: navigational aid equipment (S-57 UOC §12.1.1).
    private static readonly HashSet<S57ObjectCode> AidEquipment =
    [
        S57ObjectCode.DAYMAR, S57ObjectCode.FOGSIG, S57ObjectCode.LIGHTS, S57ObjectCode.RADSTA, S57ObjectCode.RDOSTA,
        S57ObjectCode.RETRFL, S57ObjectCode.RTPBCN, S57ObjectCode.SISTAT, S57ObjectCode.SISTAW, S57ObjectCode.TOPMAR,
    ];

    // Check 1722b: what a daymark's structure can be (S-57 UOC §12.1.1).
    private static readonly HashSet<S57ObjectCode> DaymarkSupports =
    [
        S57ObjectCode.BCNCAR, S57ObjectCode.BCNISD, S57ObjectCode.BCNLAT, S57ObjectCode.BCNSAW, S57ObjectCode.BCNSPP,
        S57ObjectCode.BOYCAR, S57ObjectCode.BOYINB, S57ObjectCode.BOYISD, S57ObjectCode.BOYLAT, S57ObjectCode.BOYSAW,
        S57ObjectCode.BOYSPP, S57ObjectCode.LITFLT, S57ObjectCode.LITVES, S57ObjectCode.LNDMRK, S57ObjectCode.BUISGL,
        S57ObjectCode.SILTNK, S57ObjectCode.OFSPLF, S57ObjectCode.PILPNT, S57ObjectCode.MORFAC, S57ObjectCode.CRANES,
        S57ObjectCode.FORSTC, S57ObjectCode.BRIDGE, S57ObjectCode.PYLONS, S57ObjectCode.DAMCON, S57ObjectCode.SLCONS,
        S57ObjectCode.HULKES, S57ObjectCode.PONTON, S57ObjectCode.CONVYR,
    ];

    // Check 1807: floating aids.
    private static readonly HashSet<S57ObjectCode> FloatingAids =
    [
        S57ObjectCode.BOYCAR, S57ObjectCode.BOYINB, S57ObjectCode.BOYISD, S57ObjectCode.BOYLAT, S57ObjectCode.BOYSAW,
        S57ObjectCode.BOYSPP, S57ObjectCode.LITVES, S57ObjectCode.LITFLT,
    ];

    private static readonly string[] OpeningBridges = ["2", "3", "4", "5", "7"];

    private static readonly int[] MeanSeaLevels = [3, 19, 26];

    // ── Dangers (1657, 1663, 1668–1671, 1719, 1773, 1786) ───────────────

    /// <summary><c>S58-1657</c> (W, §3.4): an <c>UWTROC</c>'s VALSOU, QUASOU, WATLEV, TECSOU and SOUACC fit a row of the S-58 table (S-57 UOC §6.1.2).</summary>
    public static IValidationRule<S57Document> RockAttributes { get; } = CombinationRule("1657", S57ObjectCode.UWTROC, RockCombinations);

    /// <summary><c>S58-1663</c> (W, §3.4): a <c>WRECKS</c>'s VALSOU, WATLEV, CATWRK, QUASOU, HEIGHT, TECSOU and SOUACC fit a row of the S-58 table (S-57 UOC §6.2.1).</summary>
    public static IValidationRule<S57Document> WreckAttributes { get; } = CombinationRule("1663", S57ObjectCode.WRECKS, WreckCombinations);

    /// <summary><c>S58-1668</c> (W, §3.4): an <c>OBSTRN</c> with <c>PRODCT</c> is a wellhead or diffuser (<c>CATOBS</c> 2 or 3).</summary>
    public static IValidationRule<S57Document> ObstructionProduct { get; } = Rule("1668", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.OBSTRN && S58Cell.Attribute(f, "PRODCT") is not null && S58Cell.Number(f, "CATOBS") is not (2 or 3))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has PRODCT but isn't a wellhead or diffuser (CATOBS 2 or 3).", FeatureId(f))));

    /// <summary><c>S58-1669</c> (W, §3.4): an <c>OBSTRN</c>'s VALSOU, WATLEV, QUASOU, HEIGHT, TECSOU and SOUACC fit a row of the S-58 table (S-57 UOC §6.2.2).</summary>
    public static IValidationRule<S57Document> ObstructionAttributes { get; } = CombinationRule("1669", S57ObjectCode.OBSTRN, ObstructionCombinations);

    /// <summary>
    /// <c>S58-1670</c> (W, §3.4): an area WRECKS or OBSTRN has the EXPSOU,
    /// QUASOU, SOUACC, VALSOU and WATLEV of the shallowest point MARCUL,
    /// OBSTRN, UWTROC or WRECKS in it (S-57 UOC §6.3.2).
    /// </summary>
    public static IValidationRule<S57Document> AreaDangerMatchesShallowest { get; } = Rule("1670", (doc, rule) =>
    {
        string[] attributes = ["EXPSOU", "QUASOU", "SOUACC", "VALSOU", "WATLEV"];
        var cell = S58Cell.For(doc);
        var points = Index(cell, doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Point
            && f.ObjectCode is S57ObjectCode.MARCUL or S57ObjectCode.OBSTRN or S57ObjectCode.UWTROC or S57ObjectCode.WRECKS
            && S58Cell.Number(f, "VALSOU") is not null));
        var findings = new List<ValidationFinding>();
        foreach (var area in doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area && f.ObjectCode is S57ObjectCode.WRECKS or S57ObjectCode.OBSTRN))
        {
            if (cell.ValidGeometry(area) is not { } g) continue;
            var cover = Cover(cell, area, g);
            var shallowest = points.Query(g.EnvelopeInternal).Where(p => cover.Covers(p.Geometry))
                .OrderBy(p => S58Cell.Number(p.Feature, "VALSOU")).Select(p => p.Feature).FirstOrDefault();
            if (shallowest is null) continue;
            var different = attributes.FirstOrDefault(a => !SameText(S58Cell.Attribute(area, a), S58Cell.Attribute(shallowest, a)));
            if (different is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(area)} has a different {different} from {Describe(shallowest)}, the shallowest danger in it.", FeatureId(area), At(doc, cell, area)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1671</c> (W, §3.4): a line doesn't run along an area of its
    /// class with the same attributes, SORIND, SORDAT and SCAMIN aside.
    /// </summary>
    public static IValidationRule<S57Document> LineNotRepeatingArea { get; } = Rule("1671", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        return doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Line && GeoFeature(f))
            .Where(f => SharesEdge(f, users, o => o.ObjectCode == f.ObjectCode && o.Primitive == S57GeometricPrimitive.Area && CoreEncoding(o) == CoreEncoding(f)))
            .Select(f => rule.Finding(doc, $"{Describe(f)} runs along an area of its class with the same attributes.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary><c>S58-1719</c> (W, §3.4): a <c>MARCUL</c>'s WATLEV, VALSOU and QUASOU fit a row of the S-58 table (S-57 UOC §11.9.2).</summary>
    public static IValidationRule<S57Document> FarmAttributes { get; } = CombinationRule("1719", S57ObjectCode.MARCUL, FarmCombinations);

    /// <summary>
    /// <c>S58-1773</c> (W, §3.4): an <c>UWTROC</c> shoaler than the range of
    /// its depth area (<c>EXPSOU</c> 2) isn't deeper than that area's
    /// <c>DRVAL1</c> (S-57 UOC §6.1.2).
    /// </summary>
    public static IValidationRule<S57Document> ShoalRockAboveArea { get; } = ExpositionRule("1773", S57ObjectCode.UWTROC,
        [S57ObjectCode.DEPARE, S57ObjectCode.DRGARE], e => e == 2,
        (f, valsou, area) => S58Cell.Number(area, "DRVAL1") is not { } d1
            ? default
            : valsou > d1
                ? new(true, $"{Describe(f)} is shoaler than its area's range (EXPSOU 2) but deeper than the DRVAL1 of {Describe(area)}.")
                : DepthTest.Passed);

    /// <summary><c>S58-1786</c> (W, §3.4): an area that is always dry (<c>WATLEV</c> 2) lies on an area <c>LNDARE</c>.</summary>
    public static IValidationRule<S57Document> DryAreaOnLand { get; } = Rule("1786", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        return doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area && S58Cell.Number(f, "WATLEV") == 2)
            .Where(f => cell.ValidGeometry(f) is { } g && LandCover(cell)?.Covers(g) != true)
            .Select(f => rule.Finding(doc, $"{Describe(f)} is always dry (WATLEV 2) but isn't on a LNDARE.", FeatureId(f), At(doc, cell, f)));
    });

    // ── Seabed (1673b–1673e, 1674, 1780) ────────────────────────────────

    /// <summary><c>S58-1673b</c> (W, §3.4): an <c>SBDARE</c>'s <c>NATSUR</c> doesn't start or end with a comma or slash (S-57 UOC §7.1).</summary>
    public static IValidationRule<S57Document> SeabedNatureEnds { get; } = NatureRule("1673b", v => v[0] is ',' or '/' || v[^1] is ',' or '/', f => $"{Describe(f)} has NATSUR '{S58Cell.Attribute(f, "NATSUR")}', which starts or ends with a comma or slash.");

    /// <summary><c>S58-1673c</c> (W, §3.4): an <c>SBDARE</c>'s <c>NATSUR</c> has no <c>,,</c> or <c>//</c>.</summary>
    public static IValidationRule<S57Document> SeabedNatureDoubled { get; } = NatureRule("1673c", v => v.Contains(",,", StringComparison.Ordinal) || v.Contains("//", StringComparison.Ordinal), f => $"{Describe(f)} has NATSUR '{S58Cell.Attribute(f, "NATSUR")}', which has two separators in a row.");

    /// <summary>
    /// <c>S58-1673d</c> (W, §3.4): an <c>SBDARE</c> whose <c>NATSUR</c> has
    /// commas or slashes has as many in <c>NATQUA</c>.
    /// </summary>
    /// <remarks>
    /// <c>NATQUA</c> is optional, so an SBDARE without it isn't checked.
    /// </remarks>
    public static IValidationRule<S57Document> SeabedQualityAligned { get; } = Rule("1673d", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SBDARE && S58Cell.Attribute(f, "NATSUR") is { } natsur
                && S58Cell.Attribute(f, "NATQUA") is { } natqua && Separators(natsur) > 0 && Separators(natqua) != Separators(natsur))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has NATSUR '{S58Cell.Attribute(f, "NATSUR")}' and NATQUA '{S58Cell.Attribute(f, "NATQUA")}' with different numbers of separators.", FeatureId(f))));

    /// <summary><c>S58-1673e</c> (W, §3.4): an <c>SBDARE</c>'s <c>NATSUR</c> doesn't put rock (9) over another layer (<c>9/</c>).</summary>
    public static IValidationRule<S57Document> SeabedRockUnderneath { get; } = NatureRule("1673e",
        v => v.Split(',').Any(p => p.Trim().StartsWith("9/", StringComparison.Ordinal)),
        f => $"{Describe(f)} has NATSUR '{S58Cell.Attribute(f, "NATSUR")}', which puts rock (9) over another layer.");

    /// <summary>
    /// <c>S58-1674</c> (W, §3.4): an area <c>SBDARE</c> on DEPAREs that dry
    /// (<c>DRVAL1</c> below 0 or unknown) covers and uncovers (<c>WATLEV</c> 4) (S-57 UOC §7.1(g)).
    /// </summary>
    public static IValidationRule<S57Document> IntertidalSeabedCovers { get; } = Rule("1674", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var drying = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.DEPARE && f.Primitive == S57GeometricPrimitive.Area
            && S58Cell.Number(f, "DRVAL1") is null or < 0));
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SBDARE && f.Primitive == S57GeometricPrimitive.Area && S58Cell.Number(f, "WATLEV") != 4))
        {
            if (cell.ValidGeometry(f) is not { } g) continue;
            var candidates = drying.Query(Expand(g.EnvelopeInternal));
            if (candidates.Count == 0) continue;
            if (!candidates.Any(c => Cover(cell, c.Feature, c.Geometry).Covers(g))
                && !(Union(candidates.Select(c => c.Geometry)) is { } union && union.Buffer(1).Covers(g))) continue;
            findings.Add(rule.Finding(doc, $"{Describe(f)} lies on drying DEPAREs but doesn't cover and uncover (WATLEV 4).", FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1780</c> (W, §3.4): each <c>NATQUA</c> value is one the
    /// <c>NATSUR</c> value in the same place can take.
    /// </summary>
    public static IValidationRule<S57Document> SeabedQualityFitsNature { get; } = Rule("1780", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SBDARE
                && S58Cell.Attribute(f, "NATSUR") is { } natsur && S58Cell.Attribute(f, "NATQUA") is { } natqua
                && Pairs(natsur, natqua).Any(p => SeabedQualities.TryGetValue(p.Nature, out var allowed) && !allowed.Contains(p.Quality)))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has NATQUA '{S58Cell.Attribute(f, "NATQUA")}' that doesn't fit NATSUR '{S58Cell.Attribute(f, "NATSUR")}'.", FeatureId(f))));

    // ── Tracks and routeing (1682, 1693, 1788) ──────────────────────────

    /// <summary>
    /// <c>S58-1682</c> (W, §3.4): a <c>NAVLNE</c>, or a <c>RECTRC</c> other
    /// than one not based on fixed marks (<c>CATTRK</c> 2), is in a
    /// <c>C_AGGR</c> (S-57 UOC §10.1.2).
    /// </summary>
    public static IValidationRule<S57Document> TrackAggregated { get; } = Rule("1682", (doc, rule) =>
    {
        var aggregated = Members(doc, S57ObjectCode.C_AGGR);
        return doc.FeatureRecords.Where(f => (f.ObjectCode == S57ObjectCode.NAVLNE || (f.ObjectCode == S57ObjectCode.RECTRC && S58Cell.Number(f, "CATTRK") != 2))
                && !aggregated.ContainsKey(f))
            .Select(f => rule.Finding(doc, $"{Describe(f)} isn't in a C_AGGR.", FeatureId(f), At(doc, S58Cell.For(doc), f)));
    });

    /// <summary>
    /// <c>S58-1693</c> (W, §3.4): a <c>DWRTPT</c> or <c>DWRTCL</c> in a
    /// collection has no <c>OBJNAM</c>; the collection or a SEAARE names it
    /// (S-57 UOC §10.2.2.1).
    /// </summary>
    public static IValidationRule<S57Document> DeepWaterRoutePartsUnnamed { get; } = Rule("1693", (doc, rule) =>
    {
        var members = Members(doc, S57ObjectCode.C_AGGR, S57ObjectCode.C_ASSO);
        return doc.FeatureRecords.Where(f => f.ObjectCode is S57ObjectCode.DWRTPT or S57ObjectCode.DWRTCL
                && S58Cell.Attribute(f, "OBJNAM") is not null && members.ContainsKey(f))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has OBJNAM and is in a collection.", FeatureId(f)));
    });

    /// <summary>
    /// <c>S58-1788</c> (W, §3.4): a <c>NAVLNE</c> that shares an edge with a
    /// <c>RECTRC</c> is in a <c>C_AGGR</c> with it (S-57 UOC §10.1.2).
    /// </summary>
    public static IValidationRule<S57Document> NavigationLineAggregatedWithTrack { get; } = Rule("1788", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        var aggregates = Members(doc, S57ObjectCode.C_AGGR);
        var findings = new List<ValidationFinding>();
        foreach (var line in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.NAVLNE))
        {
            var mine = aggregates.GetValueOrDefault(line) ?? [];
            var track = line.SpatialPointers.SelectMany(p => users.GetValueOrDefault(S58Cell.Key(p.Name)) ?? [])
                .FirstOrDefault(o => o.ObjectCode == S57ObjectCode.RECTRC && !(aggregates.GetValueOrDefault(o) ?? []).Overlaps(mine));
            if (track is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(line)} shares an edge with {Describe(track)} but isn't in a C_AGGR with it.", FeatureId(line), At(doc, cell, line)));
        }
        return findings;
    });

    // ── Cables, pipes and bridges (1702, 1709, 1712, 1799, 1800) ────────

    /// <summary><c>S58-1702</c> (W, §3.4): a <c>CBLSUB</c> not in use (<c>STATUS</c> 4) has no <c>CATCBL</c> (S-57 UOC §11.5.1).</summary>
    public static IValidationRule<S57Document> DisusedCableCategory { get; } = DisusedRule("1702", S57ObjectCode.CBLSUB, ["CATCBL"]);

    /// <summary><c>S58-1709</c> (W, §3.4): a <c>PIPSOL</c> not in use (<c>STATUS</c> 4) has no <c>CATPIP</c> (S-57 UOC §11.6.1).</summary>
    public static IValidationRule<S57Document> DisusedPipeCategory { get; } = DisusedRule("1709", S57ObjectCode.PIPSOL, ["CATPIP"]);

    /// <summary><c>S58-1712</c> (W, §3.4): a <c>PIPOHD</c> not in use (<c>STATUS</c> 4) has no <c>CATPIP</c> or <c>PRODCT</c> (S-57 UOC §11.6.3).</summary>
    public static IValidationRule<S57Document> DisusedOverheadPipe { get; } = DisusedRule("1712", S57ObjectCode.PIPOHD, ["CATPIP", "PRODCT"]);

    /// <summary>
    /// <c>S58-1799</c> (W, §3.4): a <c>BRIDGE</c> with <c>VERCCL</c> or
    /// <c>VERCOP</c> is an opening bridge (<c>CATBRG</c> 2, 3, 4, 5 or 7).
    /// </summary>
    public static IValidationRule<S57Document> OpenClearanceOnOpeningBridge { get; } = Rule("1799", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.BRIDGE
                && (S58Cell.Attribute(f, "VERCCL") is not null || S58Cell.Attribute(f, "VERCOP") is not null)
                && !Values(f, "CATBRG").Any(OpeningBridges.Contains))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has VERCCL or VERCOP but isn't an opening bridge (CATBRG 2, 3, 4, 5 or 7).", FeatureId(f), At(doc, S58Cell.For(doc), f))));

    /// <summary><c>S58-1800</c> (W, §3.4): an opening <c>BRIDGE</c> (<c>CATBRG</c> 2, 3, 4, 5 or 7) has no <c>VERCLR</c>.</summary>
    public static IValidationRule<S57Document> FixedClearanceOnFixedBridge { get; } = Rule("1800", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.BRIDGE && S58Cell.Attribute(f, "VERCLR") is not null && Values(f, "CATBRG").Any(OpeningBridges.Contains))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is an opening bridge (CATBRG {S58Cell.Attribute(f, "CATBRG")}) with VERCLR.", FeatureId(f), At(doc, S58Cell.For(doc), f))));

    // ── Aids to navigation (1722a–1725, 1776–1778b, 1781, 1803, 1807) ───

    /// <summary>
    /// <c>S58-1722a</c> (W, §3.4): a navigational aid equipment feature is a
    /// slave of a structure or other equipment. A daymark that is itself a
    /// master is the structure (S-57 UOC §12.1.2).
    /// </summary>
    public static IValidationRule<S57Document> EquipmentIsSlave { get; } = Rule("1722a", (doc, rule) =>
    {
        var pairs = MasterSlaves(doc).ToList();
        var slaves = new HashSet<S57FeatureRecord>(pairs.Select(p => p.Slave), ReferenceEqualityComparer.Instance);
        var masters = new HashSet<S57FeatureRecord>(pairs.Select(p => p.Master), ReferenceEqualityComparer.Instance);
        return doc.FeatureRecords.Where(f => AidEquipment.Contains(f.ObjectCode) && !slaves.Contains(f)
                && !(f.ObjectCode == S57ObjectCode.DAYMAR && masters.Contains(f)))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is navigational aid equipment but isn't a slave of a structure or other equipment.", FeatureId(f), At(doc, S58Cell.For(doc), f)));
    });

    /// <summary>
    /// <c>S58-1722b</c> (W, §3.4): a <c>DAYMAR</c> at the same node as a
    /// structure is that structure's slave.
    /// </summary>
    public static IValidationRule<S57Document> DaymarkOnStructureIsSlave { get; } = Rule("1722b", (doc, rule) =>
    {
        var slaves = new HashSet<S57FeatureRecord>(MasterSlaves(doc).Select(p => p.Slave), ReferenceEqualityComparer.Instance);
        var structures = doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Point && DaymarkSupports.Contains(f.ObjectCode) && f.SpatialPointers.Count > 0)
            .GroupBy(f => S58Cell.Key(f.SpatialPointers[0].Name)).ToDictionary(g => g.Key, g => g.First());
        return doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.DAYMAR && f.Primitive == S57GeometricPrimitive.Point && f.SpatialPointers.Count > 0 && !slaves.Contains(f)
                && structures.ContainsKey(S58Cell.Key(f.SpatialPointers[0].Name)))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is at the node of {Describe(structures[S58Cell.Key(f.SpatialPointers[0].Name)])} but isn't its slave.", FeatureId(f), At(doc, S58Cell.For(doc), f)));
    });

    /// <summary><c>S58-1724</c> (W, §3.4): equipment doesn't repeat the <c>OBJNAM</c> of its structure (S-57 UOC §12.1.2).</summary>
    public static IValidationRule<S57Document> EquipmentNameNotRepeated { get; } = Rule("1724", (doc, rule) =>
        MasterSlaves(doc).Where(p => AidEquipment.Contains(p.Slave.ObjectCode) && !AidEquipment.Contains(p.Master.ObjectCode)
                && S58Cell.Attribute(p.Slave, "OBJNAM") is { } name && name == S58Cell.Attribute(p.Master, "OBJNAM"))
            .Select(p => rule.Finding(doc, $"{Describe(p.Slave)} repeats the OBJNAM of {Describe(p.Master)}.", FeatureId(p.Slave))));

    /// <summary>
    /// <c>S58-1725</c> (W, §3.4): where a master and its slaves are all
    /// equipment and include a DAYMAR or LIGHTS, the master is a DAYMAR or
    /// LIGHTS (S-57 UOC §12.1.2).
    /// </summary>
    public static IValidationRule<S57Document> EquipmentMasterIsLightOrDaymark { get; } = Rule("1725", (doc, rule) =>
        MasterSlaves(doc).GroupBy(p => p.Master)
            .Select(g => (Master: g.Key, Slaves: g.Select(p => p.Slave).ToList()))
            .Where(g => AidEquipment.Contains(g.Master.ObjectCode) && g.Slaves.All(s => AidEquipment.Contains(s.ObjectCode))
                && g.Master.ObjectCode is not (S57ObjectCode.DAYMAR or S57ObjectCode.LIGHTS)
                && g.Slaves.Any(s => s.ObjectCode is S57ObjectCode.DAYMAR or S57ObjectCode.LIGHTS))
            .Select(g => rule.Finding(doc, $"{Describe(g.Master)} is the master of equipment that includes a DAYMAR or LIGHTS; one of those is the master.", FeatureId(g.Master))));

    /// <summary>
    /// <c>S58-1776</c> (W, §3.4): a light's <c>SIGGRP</c> fits its
    /// <c>LITCHR</c>: <c>(1)</c> for 6 and 7, <c>()</c> for 9, 10, 11 and 28
    /// (S-57 UOC §12.8.3).
    /// </summary>
    public static IValidationRule<S57Document> SignalGroupFitsCharacter { get; } = Rule("1776", (doc, rule) =>
        Lights(doc).Where(f => S58Cell.Attribute(f, "LITCHR") is { } litchr && S58Cell.Attribute(f, "SIGGRP") is { } siggrp
                && SignalGroups.TryGetValue(litchr, out var expected) && siggrp != expected)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has LITCHR {S58Cell.Attribute(f, "LITCHR")} with SIGGRP {S58Cell.Attribute(f, "SIGGRP")}, not {SignalGroups[S58Cell.Attribute(f, "LITCHR") ?? ""]}.", FeatureId(f))));

    /// <summary>
    /// <c>S58-1778a</c> (W, §3.4): a directional or moiré light (<c>CATLIT</c>
    /// 1 or 16) has a sector of 10° or less (S-57 UOC §12.8.6.5).
    /// </summary>
    public static IValidationRule<S57Document> DirectionalSectorNarrow { get; } = Rule("1778a", (doc, rule) =>
        Lights(doc).Where(f => Values(f, "CATLIT").Any(v => v is "1" or "16")
                && S58Cell.Number(f, "SECTR1") is { } s1 && S58Cell.Number(f, "SECTR2") is { } s2 && (((s2 - s1) % 360) + 360) % 360 > 10)
            .Select(f => rule.Finding(doc, $"{Describe(f)} is directional or moiré (CATLIT {S58Cell.Attribute(f, "CATLIT")}) with a sector wider than 10°.", FeatureId(f), At(doc, S58Cell.For(doc), f))));

    /// <summary>
    /// <c>S58-1778b</c> (W, §3.4): a directional or moiré light has sector
    /// limits or <c>ORIENT</c>, unless it or its structure is in a C_AGGR with
    /// a RECTRC or NAVLNE (S-57 UOC §12.8.6.5, §12.8.6.6).
    /// </summary>
    public static IValidationRule<S57Document> DirectionalLightBearing { get; } = Rule("1778b", (doc, rule) =>
    {
        var onTracks = OnAggregatedTracks(doc);
        var masters = MasterSlaves(doc).ToLookup(p => p.Slave, p => p.Master, ReferenceEqualityComparer.Instance);
        return Lights(doc).Where(f => Values(f, "CATLIT").Any(v => v is "1" or "16")
                && S58Cell.Attribute(f, "SECTR1") is null && S58Cell.Attribute(f, "SECTR2") is null && S58Cell.Attribute(f, "ORIENT") is null
                && !onTracks.Contains(f) && !masters[f].Any(onTracks.Contains))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is directional or moiré but has no sector limits or ORIENT, and isn't aggregated with a track.", FeatureId(f), At(doc, S58Cell.For(doc), f)));
    });

    /// <summary>
    /// <c>S58-1781</c> (W, §3.4): a BUISGL or LNDMRK that is the master of a
    /// LIGHTS (other than an air obstruction, flood or strip light) has
    /// <c>FUNCTN</c> 33, light support (S-57 UOC §12.3.2).
    /// </summary>
    public static IValidationRule<S57Document> LightSupportFunction { get; } = Rule("1781", (doc, rule) =>
        MasterSlaves(doc).Where(p => p.Master.ObjectCode is S57ObjectCode.BUISGL or S57ObjectCode.LNDMRK && p.Slave.ObjectCode == S57ObjectCode.LIGHTS
                && !Values(p.Slave, "CATLIT").Any(v => v is "6" or "8" or "9") && !Values(p.Master, "FUNCTN").Contains("33"))
            .Select(p => p.Master).Distinct(ReferenceEqualityComparer.Instance).OfType<S57FeatureRecord>()
            .Select(f => rule.Finding(doc, $"{Describe(f)} carries a light but doesn't have FUNCTN 33 (light support).", FeatureId(f), At(doc, S58Cell.For(doc), f))));

    /// <summary><c>S58-1803</c> (W, §3.4): a master and its slaves don't have different <c>SCAMIN</c> values.</summary>
    public static IValidationRule<S57Document> MasterSlaveScaleMinimum { get; } = Rule("1803", (doc, rule) =>
        MasterSlaves(doc).Where(p => S58Cell.Number(p.Master, "SCAMIN") is { } a && S58Cell.Number(p.Slave, "SCAMIN") is { } b && a != b)
            .Select(p => rule.Finding(doc, $"{Describe(p.Slave)} has SCAMIN {S58Cell.Attribute(p.Slave, "SCAMIN")}, its master {Describe(p.Master)} {S58Cell.Attribute(p.Master, "SCAMIN")}.", FeatureId(p.Slave))));

    /// <summary>
    /// <c>S58-1807</c> (W, §3.4): a buoy, light float, light vessel or mooring
    /// buoy (<c>MORFAC</c> <c>CATMOR</c> 7) doesn't lie on a FLODOC, HULKES,
    /// LNDARE, PONTON or always-dry SLCONS (<c>WATLEV</c> 2).
    /// </summary>
    public static IValidationRule<S57Document> FloatingAidOffLand { get; } = Rule("1807", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var solid = Index(cell, doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area
            && (f.ObjectCode is S57ObjectCode.FLODOC or S57ObjectCode.HULKES or S57ObjectCode.LNDARE or S57ObjectCode.PONTON
                || (f.ObjectCode == S57ObjectCode.SLCONS && S58Cell.Number(f, "WATLEV") == 2))));
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => FloatingAids.Contains(f.ObjectCode) || (f.ObjectCode == S57ObjectCode.MORFAC && S58Cell.Number(f, "CATMOR") == 7)))
        {
            if (cell.ValidGeometry(f) is not { } g) continue;
            var hit = solid.Query(g.EnvelopeInternal).FirstOrDefault(s => Interior(cell, s.Feature, s.Geometry)?.Intersects(g) == true);
            if (hit.Feature is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(f)} floats but lies on {Describe(hit.Feature)}.", FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });

    // ── Spatial objects, outlines and datums (1784, 1806, 1809b) ────────

    /// <summary><c>S58-1784</c> (W, §3.4): a node or edge doesn't carry HORDAT, POSACC or QUAPOS with an empty value.</summary>
    public static IValidationRule<S57Document> VectorAttributesKnown { get; } = Rule("1784", (doc, rule) =>
    {
        var codes = new[] { "HORDAT", "POSACC", "QUAPOS" }.Select(AttributeCode).ToHashSet();
        return doc.VectorRecords.Where(v => v.Attributes.Any(a => codes.Contains(a.AttributeCode) && string.IsNullOrWhiteSpace(a.Value)))
            .Select(v => rule.Finding(doc, $"{VectorName(v.RecordName)} has {AttributeName(v.Attributes.First(a => codes.Contains(a.AttributeCode) && string.IsNullOrWhiteSpace(a.Value)).AttributeCode)} with no value."));
    });

    /// <summary><c>S58-1806</c> (W, §3.4): an area <c>CTNARE</c> doesn't share an edge with a <c>DEPCNT</c> (S-57 UOC §6.6).</summary>
    public static IValidationRule<S57Document> CautionAreaOffContours { get; } = Rule("1806", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        return doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.CTNARE && f.Primitive == S57GeometricPrimitive.Area
                && SharesEdge(f, users, o => o.ObjectCode == S57ObjectCode.DEPCNT))
            .Select(f => rule.Finding(doc, $"{Describe(f)} shares an edge with a DEPCNT.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary>
    /// <c>S58-1809b</c> (W, §3.4): where an intertidal <c>DEPARE</c>
    /// (<c>DRVAL2</c> ≤ 0) lies, the vertical and sounding datums aren't both
    /// mean sea level datums (3, 19 or 26).
    /// </summary>
    public static IValidationRule<S57Document> IntertidalNotOnMeanSeaLevel { get; } = Rule("1809b", (doc, rule) =>
    {
        if (doc.DataSetParameters is not { } dspm) return [];
        var cell = S58Cell.For(doc);
        var findings = new List<ValidationFinding>();
        foreach (var area in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.DEPARE && f.Primitive == S57GeometricPrimitive.Area && S58Cell.Number(f, "DRVAL2") <= 0))
        {
            if (cell.ValidGeometry(area) is not { } g) continue;
            var point = g.InteriorPoint;
            var vertical = DatumAt(cell, S57ObjectCode.M_VDAT, point) ?? dspm.VerticalDatum;
            var sounding = DatumAt(cell, S57ObjectCode.M_SDAT, point) ?? dspm.SoundingDatum;
            if (!MeanSeaLevels.Contains(vertical) || !MeanSeaLevels.Contains(sounding)) continue;
            findings.Add(rule.Finding(doc, $"{Describe(area)} dries, but its vertical datum ({vertical}) and sounding datum ({sounding}) are both mean sea level.", FeatureId(area), At(doc, cell, area)));
        }
        return findings;
    });

    /// <summary>The §3.4 Warning rules on S-57 UOC §6–§12 and logical consistency, in check order.</summary>
    private static IValidationRule<S57Document>[] FeatureWarningRules =>
    [
        RockAttributes,
        WreckAttributes,
        ObstructionProduct,
        ObstructionAttributes,
        AreaDangerMatchesShallowest,
        LineNotRepeatingArea,
        SeabedNatureEnds,
        SeabedNatureDoubled,
        SeabedQualityAligned,
        SeabedRockUnderneath,
        IntertidalSeabedCovers,
        TrackAggregated,
        DeepWaterRoutePartsUnnamed,
        DisusedCableCategory,
        DisusedPipeCategory,
        DisusedOverheadPipe,
        FarmAttributes,
        EquipmentIsSlave,
        DaymarkOnStructureIsSlave,
        EquipmentNameNotRepeated,
        EquipmentMasterIsLightOrDaymark,
        ShoalRockAboveArea,
        SignalGroupFitsCharacter,
        DirectionalSectorNarrow,
        DirectionalLightBearing,
        SeabedQualityFitsNature,
        LightSupportFunction,
        VectorAttributesKnown,
        DryAreaOnLand,
        NavigationLineAggregatedWithTrack,
        OpenClearanceOnOpeningBridge,
        FixedClearanceOnFixedBridge,
        MasterSlaveScaleMinimum,
        CautionAreaOffContours,
        FloatingAidOffLand,
        IntertidalNotOnMeanSeaLevel,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    private static IValidationRule<S57Document> CombinationRule(string checkId, S57ObjectCode code, (string[] Attributes, Allowed[][] Rows) table)
        => Rule(checkId, (doc, rule) =>
            doc.FeatureRecords.Where(f => f.ObjectCode == code
                    && !table.Rows.Any(row => row.Select((allowed, i) => allowed.Accepts(f, table.Attributes[i])).All(ok => ok)))
                .Select(f => rule.Finding(doc,
                    $"{Describe(f)} has a combination of {string.Join(", ", table.Attributes)} ({string.Join(", ", table.Attributes.Select(a => S58Cell.Attribute(f, a) ?? "-"))}) that S-58 doesn't list.",
                    FeatureId(f), At(doc, S58Cell.For(doc), f))));

    private static IValidationRule<S57Document> NatureRule(string checkId, Func<string, bool> fails, Func<S57FeatureRecord, ValidationMessage> message) => Rule(checkId, (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SBDARE && S58Cell.Attribute(f, "NATSUR") is { } v && fails(v))
            .Select(f => rule.Finding(doc, message(f), FeatureId(f))));

    private static int Separators(string value) => value.Count(c => c is ',' or '/');

    // NATSUR and NATQUA values in the same place, split on commas and slashes.
    private static IEnumerable<(string Nature, string Quality)> Pairs(string natsur, string natqua)
    {
        var natures = natsur.Split(',', '/');
        var qualities = natqua.Split(',', '/');
        for (var i = 0; i < Math.Min(natures.Length, qualities.Length); i++)
        {
            if (natures[i].Trim() is { Length: > 0 } n && qualities[i].Trim() is { Length: > 0 } q) yield return (n, q);
        }
    }

    private static IValidationRule<S57Document> DisusedRule(string checkId, S57ObjectCode code, string[] attributes) => Rule(checkId, (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == code && Values(f, "STATUS").Contains("4") && attributes.Any(a => S58Cell.Attribute(f, a) is not null))
            .Select(f => rule.Finding(doc, $"{Describe(f)} isn't in use (STATUS 4) but has {string.Join(", ", attributes.Where(a => S58Cell.Attribute(f, a) is not null))}.", FeatureId(f), At(doc, S58Cell.For(doc), f))));

    // Each feature in a collection of the classes, with the collections it is in.
    private static Dictionary<S57FeatureRecord, HashSet<S57FeatureRecord>> Members(S57Document doc, params S57ObjectCode[] classes)
    {
        var byFoid = ByFoid(doc);
        var members = new Dictionary<S57FeatureRecord, HashSet<S57FeatureRecord>>(ReferenceEqualityComparer.Instance);
        foreach (var collection in doc.FeatureRecords.Where(f => classes.Contains(f.ObjectCode)))
        {
            foreach (var pointer in collection.FeaturePointers)
            {
                if (!byFoid.TryGetValue(Foid(pointer.Name), out var member)) continue;
                if (!members.TryGetValue(member, out var set)) members[member] = set = new HashSet<S57FeatureRecord>(ReferenceEqualityComparer.Instance);
                set.Add(collection);
            }
        }
        return members;
    }

    // A feature's class and attributes without SORIND, SORDAT and SCAMIN.
    private static string CoreEncoding(S57FeatureRecord f)
    {
        var ignored = new[] { "SORIND", "SORDAT", "SCAMIN" }.Select(AttributeCode).ToHashSet();
        return $"{(int)f.ObjectCode}|{string.Join(";", f.Attributes.Concat(f.NationalAttributes).Where(a => !ignored.Contains(a.AttributeCode)).OrderBy(a => a.AttributeCode).Select(a => $"{a.AttributeCode}={a.Value?.Trim()}"))}";
    }

    private static bool SameText(string? a, string? b) => a == b || (a is not null && b is not null && SameValue(a, b));
}
