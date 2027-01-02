using System.Globalization;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using NetTopologySuite.Geometries;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 §3.4 Error checks on S-57 UOC §5 (depths) and §6 (seabed,
// obstructions and pipelines): soundings against their depth areas, swept
// areas, and the EXPSOU of rocks, wrecks and obstructions against the depth
// range of the area around them. The prohibited-attribute checks of §5 and
// §6 are in ProhibitedAttributeRules.
public static partial class S58Rules
{
    // ── Soundings and depth areas (UOC §5.3) ────────────────────────────

    /// <summary>
    /// <c>S58-1641</c> (E, §3.4): no <c>UWTROC</c> has the horizontal position
    /// of a sounding (S-57 UOC §5.3).
    /// </summary>
    public static IValidationRule<S57Document> RockNotOnSounding { get; } = Rule("1641", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var soundings = doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SOUNDG)
            .SelectMany(f => SoundingPoints(cell, f))
            .Select(p => (p.X, p.Y))
            .ToHashSet();
        return doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.UWTROC && cell.ValidGeometry(f) is Point p && soundings.Contains((p.X, p.Y)))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has the position of a sounding.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary>
    /// <c>S58-1768a</c> (E, §3.4): no sounding inside a <c>DEPARE</c> has the
    /// area's <c>DRVAL1</c> as its depth, unless the area is an isolated
    /// shallow area: bounded by one <c>DEPCNT</c> whose <c>VALDCO</c> is at
    /// least its <c>DRVAL1</c> (S-57 UOC §5.3).
    /// </summary>
    public static IValidationRule<S57Document> SoundingNotOnAreaMinimum { get; } = Rule("1768a", (doc, rule) =>
        SoundingDepthFindings(doc, rule, [S57ObjectCode.DEPARE], (depth, area) =>
            S58Cell.Number(area, "DRVAL1") is { } d1 && Math.Abs(depth - d1) < 0.005 && !IsolatedShallowArea(S58Cell.For(doc), area),
            (f, depth, area) => $"{Describe(f)} has a sounding of {depth} m, equal to the DRVAL1 of {Describe(area)} ({S58Cell.Attribute(area, "DRVAL1")})."));

    /// <summary>
    /// <c>S58-1768b</c> (E, §3.4): no sounding inside a <c>DEPARE</c> or
    /// <c>DRGARE</c> is shallower than the area's <c>DRVAL1</c> (S-57 UOC §5.3).
    /// </summary>
    public static IValidationRule<S57Document> SoundingNotAboveArea { get; } = Rule("1768b", (doc, rule) =>
        SoundingDepthFindings(doc, rule, [S57ObjectCode.DEPARE, S57ObjectCode.DRGARE], (depth, area) =>
            S58Cell.Number(area, "DRVAL1") is { } d1 && depth < d1 - 0.005,
            (f, depth, area) => $"{Describe(f)} has a sounding of {depth} m, shallower than the DRVAL1 of {Describe(area)} ({S58Cell.Attribute(area, "DRVAL1")})."));

    // ── Dredged and swept areas (UOC §5.5, §5.6) ────────────────────────

    /// <summary>
    /// <c>S58-1649</c> (E, §3.4): a <c>DRGARE</c>'s <c>SOUACC</c> is better than
    /// the <c>SOUACC</c> of each <c>M_QUAL</c> it overlaps (S-57 UOC §5.5,
    /// §2.2.3.1).
    /// </summary>
    public static IValidationRule<S57Document> DredgedAccuracyBetterThanQuality { get; } = QualityDegradeRule("1649", S57ObjectCode.DRGARE);

    /// <summary>
    /// <c>S58-1652</c> (E, §3.4): a <c>SWPARE</c> with the geometry of an
    /// <c>M_QUAL</c> has the same <c>DRVAL1</c> when both give one (S-57 UOC §5.6).
    /// </summary>
    public static IValidationRule<S57Document> SweptAreaMatchesQualityDepth { get; } = Rule("1652", (doc, rule) =>
        SweptQualityPairs(doc)
            .Where(p => S58Cell.Number(p.Swept, "DRVAL1") is { } swept && S58Cell.Number(p.Quality, "DRVAL1") is { } quality && swept != quality)
            .Select(p => rule.Finding(doc, $"{Describe(p.Swept)} has the geometry of {Describe(p.Quality)} but DRVAL1 {S58Cell.Attribute(p.Swept, "DRVAL1")}, not {S58Cell.Attribute(p.Quality, "DRVAL1")}.", FeatureId(p.Swept))));

    /// <summary>
    /// <c>S58-1653</c> (E, §3.4): a <c>SWPARE</c>'s <c>SOUACC</c> isn't the
    /// <c>SOUACC</c> of the <c>M_QUAL</c> it lies in (S-57 UOC §5.6).
    /// </summary>
    public static IValidationRule<S57Document> SweptAccuracyNotRepeated { get; } = Rule("1653", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SWPARE))
        {
            if (S58Cell.Number(f, "SOUACC") is not { } accuracy || cell.ValidGeometry(f) is not { } g) continue;
            var quality = MetaIndex(cell, S57ObjectCode.M_QUAL).Query(g.EnvelopeInternal)
                .FirstOrDefault(q => S58Cell.Number(q.Feature, "SOUACC") == accuracy && Cover(cell, q.Feature, q.Geometry).Covers(g));
            if (quality.Feature is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(f)} repeats the SOUACC {S58Cell.Attribute(f, "SOUACC")} of {Describe(quality.Feature)}.", FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1654</c> (E, §3.4): a <c>SWPARE</c>'s <c>TECSOU</c> is a sweep:
    /// 6 (wire drag), 8 (vertical acoustic) or 13 (side-scan sonar) (S-57 UOC §5.6).
    /// </summary>
    public static IValidationRule<S57Document> SweptTechnique { get; } = Rule("1654", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SWPARE && Values(f, "TECSOU").Any(v => v is not ("6" or "8" or "13")))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has TECSOU {S58Cell.Attribute(f, "TECSOU")}; a swept area takes 6, 8 or 13.", FeatureId(f))));

    /// <summary>
    /// <c>S58-1655</c> (E, §3.4): an <c>M_QUAL</c> with the geometry of a
    /// <c>SWPARE</c> has no <c>POSACC</c> (S-57 UOC §5.6).
    /// </summary>
    public static IValidationRule<S57Document> SweptQualityWithoutPosition { get; } = Rule("1655", (doc, rule) =>
        SweptQualityPairs(doc)
            .Where(p => S58Cell.Attribute(p.Quality, "POSACC") is not null)
            .Select(p => p.Quality)
            .Distinct()
            .Select(q => rule.Finding(doc, $"{Describe(q)} has the geometry of a SWPARE and has POSACC.", FeatureId(q))));

    /// <summary><c>S58-1782</c> (E, §3.4): <c>SWPARE</c> objects don't overlap (S-57 UOC §5.6).</summary>
    public static IValidationRule<S57Document> SweptAreasDoNotOverlap { get; } = MetaOverlapRule("1782", S57ObjectCode.SWPARE);

    // ── EXPSOU of rocks, wrecks and obstructions (UOC §6) ───────────────

    /// <summary>
    /// <c>S58-1659a</c> (E, §3.4): a <c>WRECKS</c> whose depth is within the
    /// range of the area around it (<c>EXPSOU</c> 1 or none) has a
    /// <c>VALSOU</c> deeper than <c>DRVAL1</c> and no deeper than
    /// <c>DRVAL2</c> of the <c>DEPARE</c> it lies in (S-57 UOC §6.2.1).
    /// </summary>
    public static IValidationRule<S57Document> WreckWithinDepthArea { get; } = WithinRangeRule("1659a", S57ObjectCode.WRECKS, S57ObjectCode.DEPARE);

    /// <summary><c>S58-1659b</c> (E, §3.4): as 1659a, for a <c>DRGARE</c> whose <c>DRVAL2</c> is known and differs from <c>DRVAL1</c>.</summary>
    public static IValidationRule<S57Document> WreckWithinDredgedArea { get; } = WithinRangeRule("1659b", S57ObjectCode.WRECKS, S57ObjectCode.DRGARE);

    /// <summary>
    /// <c>S58-1660</c> (E, §3.4): a <c>WRECKS</c> shoaler than the area
    /// around it (<c>EXPSOU</c> 2) has a <c>VALSOU</c> no deeper than the
    /// <c>DRVAL1</c> of the <c>DEPARE</c> or <c>DRGARE</c> it lies in (S-57 UOC §6.2.1).
    /// </summary>
    public static IValidationRule<S57Document> WreckShoalerThanArea { get; } = ShoalerRule("1660", S57ObjectCode.WRECKS);

    /// <summary>
    /// <c>S58-1661a</c> (E, §3.4): a <c>WRECKS</c> deeper than the area around
    /// it (<c>EXPSOU</c> 3) has a <c>VALSOU</c> deeper than the <c>DRVAL2</c>
    /// of the <c>DEPARE</c> it lies in (S-57 UOC §6.2.1).
    /// </summary>
    public static IValidationRule<S57Document> WreckDeeperThanDepthArea { get; } = DeeperRule("1661a", S57ObjectCode.WRECKS, DeeperCase.DepthArea);

    /// <summary><c>S58-1661b</c> (E, §3.4): as 1661a, for a <c>DRGARE</c> with <c>DRVAL1</c> and <c>DRVAL2</c>.</summary>
    public static IValidationRule<S57Document> WreckDeeperThanDredgedRange { get; } = DeeperRule("1661b", S57ObjectCode.WRECKS, DeeperCase.DredgedRange);

    /// <summary><c>S58-1661c</c> (E, §3.4): as 1661a, deeper than the <c>DRVAL1</c> of a <c>DRGARE</c> without <c>DRVAL2</c>.</summary>
    public static IValidationRule<S57Document> WreckDeeperThanDredgedDepth { get; } = DeeperRule("1661c", S57ObjectCode.WRECKS, DeeperCase.DredgedDepth);

    /// <summary><c>S58-1665a</c> (E, §3.4): as 1659a, for an <c>OBSTRN</c> (S-57 UOC §6.2.2).</summary>
    public static IValidationRule<S57Document> ObstructionWithinDepthArea { get; } = WithinRangeRule("1665a", S57ObjectCode.OBSTRN, S57ObjectCode.DEPARE);

    /// <summary><c>S58-1665b</c> (E, §3.4): as 1659b, for an <c>OBSTRN</c> (S-57 UOC §6.2.2).</summary>
    public static IValidationRule<S57Document> ObstructionWithinDredgedArea { get; } = WithinRangeRule("1665b", S57ObjectCode.OBSTRN, S57ObjectCode.DRGARE);

    /// <summary><c>S58-1666</c> (E, §3.4): as 1660, for an <c>OBSTRN</c> (S-57 UOC §6.2.2).</summary>
    public static IValidationRule<S57Document> ObstructionShoalerThanArea { get; } = ShoalerRule("1666", S57ObjectCode.OBSTRN);

    /// <summary><c>S58-1667a</c> (E, §3.4): as 1661a, for an <c>OBSTRN</c> (S-57 UOC §6.2.2).</summary>
    public static IValidationRule<S57Document> ObstructionDeeperThanDepthArea { get; } = DeeperRule("1667a", S57ObjectCode.OBSTRN, DeeperCase.DepthArea);

    /// <summary><c>S58-1667b</c> (E, §3.4): as 1661b, for an <c>OBSTRN</c> (S-57 UOC §6.2.2).</summary>
    public static IValidationRule<S57Document> ObstructionDeeperThanDredgedRange { get; } = DeeperRule("1667b", S57ObjectCode.OBSTRN, DeeperCase.DredgedRange);

    /// <summary><c>S58-1667c</c> (E, §3.4): as 1661c, for an <c>OBSTRN</c> (S-57 UOC §6.2.2).</summary>
    public static IValidationRule<S57Document> ObstructionDeeperThanDredgedDepth { get; } = DeeperRule("1667c", S57ObjectCode.OBSTRN, DeeperCase.DredgedDepth);

    /// <summary><c>S58-1772a</c> (E, §3.4): as 1659a, for an <c>UWTROC</c> (S-57 UOC §6.1.2).</summary>
    public static IValidationRule<S57Document> RockWithinDepthArea { get; } = WithinRangeRule("1772a", S57ObjectCode.UWTROC, S57ObjectCode.DEPARE);

    /// <summary><c>S58-1772b</c> (E, §3.4): as 1659b, for an <c>UWTROC</c> (S-57 UOC §6.1.2).</summary>
    public static IValidationRule<S57Document> RockWithinDredgedArea { get; } = WithinRangeRule("1772b", S57ObjectCode.UWTROC, S57ObjectCode.DRGARE);

    /// <summary><c>S58-1774a</c> (E, §3.4): as 1661a, for an <c>UWTROC</c> (S-57 UOC §6.1.2).</summary>
    public static IValidationRule<S57Document> RockDeeperThanDepthArea { get; } = DeeperRule("1774a", S57ObjectCode.UWTROC, DeeperCase.DepthArea);

    /// <summary><c>S58-1774b</c> (E, §3.4): as 1661b, for an <c>UWTROC</c> (S-57 UOC §6.1.2).</summary>
    public static IValidationRule<S57Document> RockDeeperThanDredgedRange { get; } = DeeperRule("1774b", S57ObjectCode.UWTROC, DeeperCase.DredgedRange);

    /// <summary><c>S58-1774c</c> (E, §3.4): as 1661c, for an <c>UWTROC</c> (S-57 UOC §6.1.2).</summary>
    public static IValidationRule<S57Document> RockDeeperThanDredgedDepth { get; } = DeeperRule("1774c", S57ObjectCode.UWTROC, DeeperCase.DredgedDepth);

    /// <summary>The §3.4 Error rules on S-57 UOC §5 and §6 other than prohibited attributes, in check order.</summary>
    private static IValidationRule<S57Document>[] DepthErrorRules =>
    [
        RockNotOnSounding,
        DredgedAccuracyBetterThanQuality,
        SweptAreaMatchesQualityDepth,
        SweptAccuracyNotRepeated,
        SweptTechnique,
        SweptQualityWithoutPosition,
        WreckWithinDepthArea,
        WreckWithinDredgedArea,
        WreckShoalerThanArea,
        WreckDeeperThanDepthArea,
        WreckDeeperThanDredgedRange,
        WreckDeeperThanDredgedDepth,
        ObstructionWithinDepthArea,
        ObstructionWithinDredgedArea,
        ObstructionShoalerThanArea,
        ObstructionDeeperThanDepthArea,
        ObstructionDeeperThanDredgedRange,
        ObstructionDeeperThanDredgedDepth,
        SoundingNotOnAreaMinimum,
        SoundingNotAboveArea,
        RockWithinDepthArea,
        RockWithinDredgedArea,
        RockDeeperThanDepthArea,
        RockDeeperThanDredgedRange,
        RockDeeperThanDredgedDepth,
        SweptAreasDoNotOverlap,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    private enum DeeperCase
    {
        // VALSOU ≤ DRVAL2 of a DEPARE with a known DRVAL2.
        DepthArea,

        // VALSOU ≤ DRVAL2 of a DRGARE with known DRVAL1 and DRVAL2.
        DredgedRange,

        // VALSOU ≤ DRVAL1 of a DRGARE without DRVAL2.
        DredgedDepth,
    }

    // How a feature's depth compares with one area: default when the area
    // doesn't apply, and no failure when the feature passes.
    private readonly record struct DepthTest(bool Applies, ValidationMessage? Failure)
    {
        public static DepthTest Passed => new(true, null);
    }

    // EXPSOU 1 (or none): VALSOU must lie in (DRVAL1, DRVAL2] of the area.
    private static IValidationRule<S57Document> WithinRangeRule(string checkId, S57ObjectCode code, S57ObjectCode areaClass)
        => ExpositionRule(checkId, code, [areaClass], expsou => expsou is null or 1, (f, valsou, area) =>
        {
            if (S58Cell.Number(area, "DRVAL1") is not { } d1) return default;
            var d2 = S58Cell.Number(area, "DRVAL2");
            if (areaClass == S57ObjectCode.DRGARE && (d2 is null || d2 == d1)) return default;
            if (valsou > d1 && !(valsou > d2)) return DepthTest.Passed;
            var maximum = d2?.ToString(CultureInfo.InvariantCulture) ?? "-";
            return new(true, S58Cell.Number(f, "EXPSOU") is null
                ? (ValidationMessage)$"{Describe(f)} has no EXPSOU, which means it is within the range of the area around it, but its VALSOU {valsou} isn't in ({d1}, {maximum}] of {Describe(area)}."
                : $"{Describe(f)} is within the range of the area around it (EXPSOU 1) but its VALSOU {valsou} isn't in ({d1}, {maximum}] of {Describe(area)}.");
        });

    // EXPSOU 2: VALSOU must be no deeper than DRVAL1.
    private static IValidationRule<S57Document> ShoalerRule(string checkId, S57ObjectCode code)
        => ExpositionRule(checkId, code, [S57ObjectCode.DEPARE, S57ObjectCode.DRGARE], expsou => expsou == 2, (f, valsou, area) =>
            S58Cell.Number(area, "DRVAL1") is not { } d1
                ? default
                : valsou > d1
                    ? new(true, $"{Describe(f)} is shoaler than the area around it (EXPSOU 2) but its VALSOU {valsou} is deeper than the DRVAL1 {d1} of {Describe(area)}.")
                    : DepthTest.Passed);

    // EXPSOU 3: VALSOU must be deeper than the area's deepest value.
    private static IValidationRule<S57Document> DeeperRule(string checkId, S57ObjectCode code, DeeperCase which)
        => ExpositionRule(checkId, code, [which == DeeperCase.DepthArea ? S57ObjectCode.DEPARE : S57ObjectCode.DRGARE], expsou => expsou == 3, (f, valsou, area) =>
        {
            var d1 = S58Cell.Number(area, "DRVAL1");
            var d2 = S58Cell.Number(area, "DRVAL2");
            double? limit = which switch
            {
                DeeperCase.DepthArea => d2,
                DeeperCase.DredgedRange => d1 is not null ? d2 : null,
                _ => d1 is not null && !HasAttribute(area, "DRVAL2") ? d1 : null,
            };
            if (limit is not { } deepest) return default;
            return valsou <= deepest
                ? new(true, $"{Describe(f)} is deeper than the area around it (EXPSOU 3) but its VALSOU {valsou} isn't deeper than {deepest} in {Describe(area)}.")
                : DepthTest.Passed;
        });

    // Features of a class with a known VALSOU and a matching EXPSOU, tested
    // against each area of the classes they lie in or reach into. A
    // feature that reaches several areas (a point on their shared edge, or
    // a line or area across them) fails only when it fails in every one.
    private static IValidationRule<S57Document> ExpositionRule(
        string checkId, S57ObjectCode code, S57ObjectCode[] areaClasses, Func<int?, bool> exposition, Func<S57FeatureRecord, double, S57FeatureRecord, DepthTest> test)
        => Rule(checkId, (doc, rule) =>
        {
            var cell = S58Cell.For(doc);
            var findings = new List<ValidationFinding>();
            foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == code))
            {
                if (S58Cell.Number(f, "VALSOU") is not { } valsou) continue;
                var expsou = S58Cell.Number(f, "EXPSOU") is { } e ? (int)e : (int?)null;
                if (!exposition(expsou) || cell.ValidGeometry(f) is not { } g) continue;
                var results = areaClasses.SelectMany(c => Covering(cell, c, g)).Select(a => test(f, valsou, a)).Where(r => r.Applies).ToList();
                if (results.Count == 0 || results.Any(r => r.Failure is null)) continue;
                findings.Add(rule.Finding(doc, results[0].Failure!, FeatureId(f), At(doc, cell, f)));
            }
            return findings;
        });

    // Soundings (one finding per SOUNDG, for its first failing sounding)
    // that lie inside an area of the classes and fail the test.
    private static IEnumerable<ValidationFinding> SoundingDepthFindings(
        S57Document doc, CheckRule rule, S57ObjectCode[] areaClasses, Func<double, S57FeatureRecord, bool> fails,
        Func<S57FeatureRecord, double, S57FeatureRecord, ValidationMessage> message)
    {
        var cell = S58Cell.For(doc);
        var somf = doc.SoundingMultiplicationFactor > 0 ? doc.SoundingMultiplicationFactor : 10;
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SOUNDG))
        {
            foreach (var (point, depth) in Soundings(cell, f, somf))
            {
                var area = areaClasses.SelectMany(c => MetaIndex(cell, c).Query(point.EnvelopeInternal))
                    .FirstOrDefault(a => Interior(cell, a.Feature, a.Geometry)?.Intersects(point) == true && fails(depth, a.Feature));
                if (area.Feature is null) continue;
                findings.Add(rule.Finding(doc, message(f, depth, area.Feature), FeatureId(f), Position(doc, point.Coordinate)));
                break;
            }
        }
        return findings;
    }

    private static IEnumerable<(Point Point, double Depth)> Soundings(S58Cell cell, S57FeatureRecord f, double somf)
        => f.SpatialPointers
            .Select(p => cell.Vectors.GetValueOrDefault(S58Cell.Key(p.Name)))
            .OfType<S57VectorRecord>()
            .SelectMany(v => v.Soundings)
            .Select(s => (S58Cell.Factory.CreatePoint(new Coordinate(s.X, s.Y)), s.Depth / somf));

    // An isolated shallow area: a DEPARE whose every edge one DEPCNT shares,
    // with DRVAL1 no deeper than that contour's VALDCO (S-58 §3.1 footnote 1).
    private static bool IsolatedShallowArea(S58Cell cell, S57FeatureRecord area)
    {
        var users = EdgeUsers(cell);
        var contours = area.SpatialPointers
            .Select(p => users.GetValueOrDefault(S58Cell.Key(p.Name))?.Where(o => o.ObjectCode == S57ObjectCode.DEPCNT).ToHashSet(ReferenceEqualityComparer.Instance))
            .ToList();
        if (contours.Count == 0 || contours.Any(c => c is null || c.Count == 0)) return false;
        var common = contours.Skip(1).Aggregate(contours[0]!, (a, c) => { a.IntersectWith(c!); return a; });
        return common.OfType<S57FeatureRecord>().Any(c => S58Cell.Number(c, "VALDCO") is { } valdco && S58Cell.Number(area, "DRVAL1") <= valdco);
    }

    // Each SWPARE with an M_QUAL of the same geometry.
    private static IEnumerable<(S57FeatureRecord Swept, S57FeatureRecord Quality)> SweptQualityPairs(S57Document doc)
    {
        var cell = S58Cell.For(doc);
        var qualities = MetaIndex(cell, S57ObjectCode.M_QUAL);
        foreach (var swept in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SWPARE && f.Primitive == S57GeometricPrimitive.Area))
        {
            if (cell.ValidGeometry(swept) is not { } g) continue;
            foreach (var q in qualities.Query(g.EnvelopeInternal))
            {
                if (q.Geometry.EnvelopeInternal.Equals(g.EnvelopeInternal) && q.Geometry.EqualsTopologically(g)) yield return (swept, q.Feature);
            }
        }
    }
}
