using System.Text.RegularExpressions;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 §3.4 Error checks on S-57 UOC §2 and §3: datums, dates and
// times, data quality, accuracy, compilation scale, tides and tidal streams,
// and text attributes. The rest of the §3.4 Errors (UOC §4–§15) come in
// later batches of #1826.
public static partial class S58Rules
{
    // ── Tables ──────────────────────────────────────────────────────────

    // Attributes that give a vertical distance (S-57 UOC §2.1.2).
    private static readonly string[] VerticalDistances = ["ELEVAT", "HEIGHT", "VERCCL", "VERCLR", "VERCOP", "VERCSA"];

    // Attributes that give a depth (S-57 UOC §2.1.3, check 1512b).
    private static readonly string[] DepthAttributes = ["VALSOU", "VALDCO", "WATLEV", "EXPSOU", "DRVAL1", "DRVAL2"];

    // Vertical clearances VERACC qualifies (S-57 UOC §2.2.4.3).
    private static readonly string[] VerticalClearances = ["VERCLR", "VERCOP", "VERCSA", "VERCCL"];

    // The accuracy each CATZOC value stands for (S-57 UOC §2.2.3.1, from
    // IHO S-4 B-290): position (m) and depth (m, plus a fraction of the
    // depth). D (5) and U (6) give no accuracy.
    private static readonly Dictionary<int, (double Position, double Depth, double PerDepth)> ZoneAccuracy = new()
    {
        [1] = (5, 0.5, 0.01),
        [2] = (20, 1.0, 0.02),
        [3] = (50, 1.0, 0.02),
        [4] = (500, 2.0, 0.05),
    };

    // ── Datums (UOC §2.1) ───────────────────────────────────────────────

    /// <summary><c>S58-1502</c> (E, §3.4): no spatial record carries <c>HORDAT</c> (S-57 UOC §2.1.1).</summary>
    public static IValidationRule<S57Document> NoHorizontalDatumOnSpatials { get; } = Rule("1502", (doc, rule) =>
    {
        if (S57ObjectCatalogue.Iho.GetAttribute("HORDAT") is not { } hordat) return [];
        return doc.VectorRecords.Where(v => v.Attributes.Any(a => a.AttributeCode == hordat.Code))
            .Select(v => rule.Finding(doc, $"{VectorName(v.RecordName)} has HORDAT; the horizontal datum is WGS 84 for the whole cell.", point: NodePosition(doc, v)));
    });

    /// <summary>
    /// <c>S58-1503</c> (E, §3.4): a feature other than <c>M_VDAT</c> and
    /// <c>M_SDAT</c> with a known <c>VERDAT</c> has a vertical distance
    /// (<c>ELEVAT</c>, <c>HEIGHT</c>, <c>VERCCL</c>, <c>VERCLR</c>,
    /// <c>VERCOP</c> or <c>VERCSA</c>) (S-57 UOC §2.1.2).
    /// </summary>
    public static IValidationRule<S57Document> VerticalDatumWithDistance { get; } = Rule("1503", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode is not (S57ObjectCode.M_VDAT or S57ObjectCode.M_SDAT)
                && S58Cell.Attribute(f, "VERDAT") is not null
                && VerticalDistances.All(a => S58Cell.Attribute(f, a) is null))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has VERDAT but no vertical distance for it to refer to.", FeatureId(f))));

    /// <summary><c>S58-1505</c> (E, §3.4): an <c>M_VDAT</c>'s <c>VERDAT</c> isn't the cell's DSPM <c>VDAT</c> (S-57 UOC §2.1.2).</summary>
    public static IValidationRule<S57Document> VerticalDatumMetaDiffers { get; } =
        MetaDatumRule("1505", S57ObjectCode.M_VDAT, p => p.VerticalDatum, "VDAT");

    /// <summary>
    /// <c>S58-1506</c> (E, §3.4): a feature with a vertical distance lies
    /// wholly inside or wholly outside each <c>M_VDAT</c> (S-57 UOC §2.1.2).
    /// </summary>
    public static IValidationRule<S57Document> VerticalDistanceNotSplitByDatum { get; } =
        StraddleRule("1506", S57ObjectCode.M_VDAT, VerticalDistances,
            (f, area) => $"{Describe(f)} has a vertical distance and lies partly inside {Describe(area)}; split it at the boundary.");

    /// <summary><c>S58-1507</c> (E, §3.4): <c>M_VDAT</c> objects don't overlap (S-57 UOC §2.1.2).</summary>
    public static IValidationRule<S57Document> VerticalDatumsDoNotOverlap { get; } = MetaOverlapRule("1507", S57ObjectCode.M_VDAT);

    /// <summary><c>S58-1508</c> (E, §3.4): <c>M_SDAT</c> objects don't overlap (S-57 UOC §2.1.3).</summary>
    public static IValidationRule<S57Document> SoundingDatumsDoNotOverlap { get; } = MetaOverlapRule("1508", S57ObjectCode.M_SDAT);

    /// <summary><c>S58-1511</c> (E, §3.4): an <c>M_SDAT</c>'s <c>VERDAT</c> isn't the cell's DSPM <c>SDAT</c> (S-57 UOC §2.1.3).</summary>
    public static IValidationRule<S57Document> SoundingDatumMetaDiffers { get; } =
        MetaDatumRule("1511", S57ObjectCode.M_SDAT, p => p.SoundingDatum, "SDAT");

    /// <summary>
    /// <c>S58-1512a</c> (E, §3.4): a <c>SOUNDG</c> doesn't have soundings
    /// both inside and outside an <c>M_SDAT</c> (S-57 UOC §2.1.3).
    /// </summary>
    public static IValidationRule<S57Document> SoundingsOnOneDatum { get; } = Rule("1512a", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var datums = MetaIndex(cell, S57ObjectCode.M_SDAT);
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SOUNDG))
        {
            var points = SoundingPoints(cell, f);
            if (points.Count == 0) continue;
            var g = S58Cell.Factory.CreateMultiPoint([.. points]);
            var split = datums.Query(g.EnvelopeInternal).FirstOrDefault(d =>
                points.Any(p => Interior(cell, d.Feature, d.Geometry)?.Intersects(p) == true)
                && points.Any(p => !Cover(cell, d.Feature, d.Geometry).Covers(p)));
            if (split.Feature is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(f)} has soundings inside and outside {Describe(split.Feature)}.", FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1512b</c> (E, §3.4): a feature with a depth (<c>VALSOU</c>,
    /// <c>VALDCO</c>, <c>WATLEV</c>, <c>EXPSOU</c>, <c>DRVAL1</c> or
    /// <c>DRVAL2</c>) lies wholly inside or wholly outside each <c>M_SDAT</c>
    /// (S-57 UOC §2.1.3).
    /// </summary>
    public static IValidationRule<S57Document> DepthNotSplitByDatum { get; } =
        StraddleRule("1512b", S57ObjectCode.M_SDAT, DepthAttributes,
            (f, area) => $"{Describe(f)} has a depth and lies partly inside {Describe(area)}; split it at the boundary.");

    /// <summary>
    /// <c>S58-1512c</c> (E, §3.4): no sounding of a <c>SOUNDG</c> lies on the
    /// boundary of an <c>M_SDAT</c> (within one unit, 1/COMF) (S-57 UOC §2.1.3).
    /// </summary>
    public static IValidationRule<S57Document> SoundingsOffDatumBoundary { get; } = Rule("1512c", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var datums = MetaIndex(cell, S57ObjectCode.M_SDAT);
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SOUNDG))
        {
            foreach (var p in SoundingPoints(cell, f))
            {
                var on = datums.Query(Expand(p.EnvelopeInternal)).FirstOrDefault(d => d.Geometry.Boundary.IsWithinDistance(p, 1));
                if (on.Feature is null) continue;
                findings.Add(rule.Finding(doc, $"{Describe(f)} has a sounding on the boundary of {Describe(on.Feature)}.", FeatureId(f), Position(doc, p.Coordinate)));
                break;
            }
        }
        return findings;
    });

    // ── Dates and times (UOC §2.1.5, §2.1.6) ────────────────────────────

    /// <summary>
    /// <c>S58-1515b</c> (E, §3.4): <c>SORDAT</c>, <c>SUREND</c> and
    /// <c>SURSTA</c> are S-57 dates (S-57 UOC §2.1.5, Appendix B.1 Annex A).
    /// </summary>
    public static IValidationRule<S57Document> SourceDateFormats { get; } = Rule("1515b", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => new[] { "SORDAT", "SUREND", "SURSTA" }
            .Select(a => (Attribute: a, Value: S58Cell.Attribute(f, a)))
            .Where(a => a.Value is { } v && !IsDate(v))
            .Select(a => rule.Finding(doc, $"{Describe(f)} has {a.Attribute} '{a.Value}', which isn't an S-57 date.", FeatureId(f)))));

    /// <summary>
    /// <c>S58-1517</c> (E, §3.4): <c>TIMSTA</c> and <c>TIMEND</c> are times
    /// <c>hhmmss</c>, optionally followed by <c>Z</c> or a UTC offset
    /// <c>±hhmm</c> (S-57 UOC §2.1.6, Appendix A Ch. 2).
    /// </summary>
    public static IValidationRule<S57Document> TimeFormats { get; } = Rule("1517", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => new[] { "TIMSTA", "TIMEND" }
            .Select(a => (Attribute: a, Value: S58Cell.Attribute(f, a)))
            .Where(a => a.Value is { } v && !TimePattern().IsMatch(v))
            .Select(a => rule.Finding(doc, $"{Describe(f)} has {a.Attribute} '{a.Value}', which isn't an S-57 time (hhmmss).", FeatureId(f)))));

    /// <summary>
    /// <c>S58-1764</c> (E, §3.4): a permanent feature (<c>STATUS</c> 1) has no
    /// <c>PERSTA</c> or <c>PEREND</c> (S-57 UOC §2.1.5.1).
    /// </summary>
    public static IValidationRule<S57Document> PermanentWithoutPeriod { get; } = Rule("1764", (doc, rule) =>
        doc.FeatureRecords.Where(f => Values(f, "STATUS").Contains("1") && (HasAttribute(f, "PERSTA") || HasAttribute(f, "PEREND")))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is permanent (STATUS 1) but has a periodic date (PERSTA or PEREND).", FeatureId(f))));

    // ── Quality of data (UOC §2.2.3) ────────────────────────────────────

    /// <summary><c>S58-1525</c> (E, §3.4): an <c>M_QUAL</c> doesn't have both <c>POSACC</c> and <c>DRVAL1</c> (S-57 UOC §2.2.3.1).</summary>
    public static IValidationRule<S57Document> QualityWithoutSweptAccuracy { get; } = Rule("1525", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.M_QUAL && S58Cell.Attribute(f, "POSACC") is not null && S58Cell.Attribute(f, "DRVAL1") is not null)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has both POSACC and DRVAL1.", FeatureId(f))));

    /// <summary>
    /// <c>S58-1529</c> (E, §3.4): a feature doesn't repeat the <c>TECSOU</c>
    /// of the <c>M_QUAL</c> it lies in (S-57 UOC §2.2.3.1, §2.2.3.5).
    /// </summary>
    public static IValidationRule<S57Document> SurveyTechniqueNotRepeated { get; } = Rule("1529", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var findings = new List<ValidationFinding>();
        foreach (var f in GeoFeatures(doc))
        {
            if (Values(f, "TECSOU") is not { Count: > 0 } techniques || cell.ValidGeometry(f) is not { } g) continue;
            var quality = Covering(cell, S57ObjectCode.M_QUAL, g).FirstOrDefault(q => Values(q, "TECSOU").ToHashSet().SetEquals(techniques));
            if (quality is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(f)} repeats the TECSOU {S58Cell.Attribute(f, "TECSOU")} of {Describe(quality)}.", FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1530</c> (E, §3.4): a feature's <c>SOUACC</c> isn't the
    /// <c>SOUACC</c> of the <c>M_QUAL</c> it lies in, nor the depth accuracy
    /// that <c>M_QUAL</c>'s <c>CATZOC</c> stands for at the feature's
    /// <c>VALSOU</c> (S-57 UOC §2.2.3.1, §2.2.3.4).
    /// </summary>
    public static IValidationRule<S57Document> SoundingAccuracyNotRepeated { get; } = Rule("1530", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var findings = new List<ValidationFinding>();
        foreach (var f in GeoFeatures(doc))
        {
            if (S58Cell.Number(f, "SOUACC") is not { } accuracy || cell.ValidGeometry(f) is not { } g) continue;
            var depth = S58Cell.Number(f, "VALSOU") ?? 0;
            var quality = Covering(cell, S57ObjectCode.M_QUAL, g).FirstOrDefault(q =>
                S58Cell.Number(q, "SOUACC") == accuracy
                || (ZoneDepthAccuracy(q, depth) is { } zone && Math.Abs(zone - accuracy) < 0.05));
            if (quality is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(f)} has SOUACC {S58Cell.Attribute(f, "SOUACC")}, which {Describe(quality)} already gives.", FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1531</c> (E, §3.4): an <c>M_QUAL</c>'s <c>POSACC</c> and
    /// <c>SOUACC</c> are better than the accuracy its <c>CATZOC</c> stands
    /// for (S-57 UOC §2.2.3.1). <c>SOUACC</c> is compared with the zone's
    /// fixed depth term; <c>TECSOU</c> has no accuracy to compare and isn't
    /// checked.
    /// </summary>
    public static IValidationRule<S57Document> QualityAccuracyBetterThanZone { get; } = Rule("1531", (doc, rule) =>
    {
        var findings = new List<ValidationFinding>();
        foreach (var q in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.M_QUAL))
        {
            if (S58Cell.Number(q, "CATZOC") is not { } zoc || !ZoneAccuracy.TryGetValue((int)zoc, out var zone)) continue;
            if (S58Cell.Number(q, "POSACC") is { } position && position >= zone.Position)
                findings.Add(rule.Finding(doc, $"{Describe(q)} has POSACC {S58Cell.Attribute(q, "POSACC")}, no better than its CATZOC {zoc} (±{zone.Position} m).", FeatureId(q)));
            if (S58Cell.Number(q, "SOUACC") is { } sounding && sounding >= zone.Depth)
                findings.Add(rule.Finding(doc, $"{Describe(q)} has SOUACC {S58Cell.Attribute(q, "SOUACC")}, no better than its CATZOC {zoc} (±{zone.Depth} m).", FeatureId(q)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1532</c> (E, §3.4): an <c>M_QUAL</c>'s <c>SURSTA</c> is the
    /// oldest <c>SURSTA</c> of the <c>M_SREL</c> objects it covers (S-57 UOC
    /// §2.2.3.1).
    /// </summary>
    public static IValidationRule<S57Document> QualityStartsWithOldestSurvey { get; } = Rule("1532", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var surveys = MetaIndex(cell, S57ObjectCode.M_SREL);
        var findings = new List<ValidationFinding>();
        foreach (var q in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.M_QUAL && f.Primitive == S57GeometricPrimitive.Area))
        {
            if (S58Cell.Attribute(q, "SURSTA") is not { } start || cell.ValidGeometry(q) is not { } g) continue;
            var cover = Cover(cell, q, g);
            var oldest = surveys.Query(g.EnvelopeInternal)
                .Where(s => cover.Covers(s.Geometry))
                .Select(s => S58Cell.Attribute(s.Feature, "SURSTA"))
                .OfType<string>()
                .Where(IsDate)
                .Order(StringComparer.Ordinal)
                .FirstOrDefault();
            if (oldest is null || Comparable(start, oldest) is null or 0) continue;
            findings.Add(rule.Finding(doc, $"{Describe(q)} has SURSTA {start}; the oldest survey it covers started {oldest}.", FeatureId(q)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1533</c> (E, §3.4): a <c>DRGARE</c>'s <c>SOUACC</c> is better
    /// than the depth accuracy of the <c>CATZOC</c> of each <c>M_QUAL</c> it
    /// lies in or overlaps, at its <c>DRVAL1</c> (S-57 UOC §2.2.3.1).
    /// </summary>
    public static IValidationRule<S57Document> DredgedAccuracyBetterThanZone { get; } =
        ZoneDegradeRule("1533", S57ObjectCode.DRGARE, "DRVAL1");

    /// <summary><c>S58-1534</c> (E, §3.4): an <c>UWTROC</c>'s <c>SOUACC</c> is better than its <c>M_QUAL</c>'s <c>CATZOC</c> (S-57 UOC §2.2.3.1).</summary>
    public static IValidationRule<S57Document> RockAccuracyBetterThanZone { get; } =
        ZoneDegradeRule("1534", S57ObjectCode.UWTROC, "VALSOU");

    /// <summary><c>S58-1535</c> (E, §3.4): an <c>UWTROC</c>'s <c>SOUACC</c> is better than its <c>M_QUAL</c>'s <c>SOUACC</c> (S-57 UOC §2.2.3.1).</summary>
    public static IValidationRule<S57Document> RockAccuracyBetterThanQuality { get; } =
        QualityDegradeRule("1535", S57ObjectCode.UWTROC);

    /// <summary><c>S58-1536</c> (E, §3.4): a <c>WRECKS</c>'s <c>SOUACC</c> is better than its <c>M_QUAL</c>'s <c>CATZOC</c> (S-57 UOC §2.2.3.1).</summary>
    public static IValidationRule<S57Document> WreckAccuracyBetterThanZone { get; } =
        ZoneDegradeRule("1536", S57ObjectCode.WRECKS, "VALSOU");

    /// <summary><c>S58-1537</c> (E, §3.4): a <c>WRECKS</c>'s <c>SOUACC</c> is better than its <c>M_QUAL</c>'s <c>SOUACC</c> (S-57 UOC §2.2.3.1).</summary>
    public static IValidationRule<S57Document> WreckAccuracyBetterThanQuality { get; } =
        QualityDegradeRule("1537", S57ObjectCode.WRECKS);

    /// <summary><c>S58-1538</c> (E, §3.4): an <c>OBSTRN</c>'s <c>SOUACC</c> is better than its <c>M_QUAL</c>'s <c>CATZOC</c> (S-57 UOC §2.2.3.1).</summary>
    public static IValidationRule<S57Document> ObstructionAccuracyBetterThanZone { get; } =
        ZoneDegradeRule("1538", S57ObjectCode.OBSTRN, "VALSOU");

    /// <summary><c>S58-1539</c> (E, §3.4): an <c>OBSTRN</c>'s <c>SOUACC</c> is better than its <c>M_QUAL</c>'s <c>SOUACC</c> (S-57 UOC §2.2.3.1).</summary>
    public static IValidationRule<S57Document> ObstructionAccuracyBetterThanQuality { get; } =
        QualityDegradeRule("1539", S57ObjectCode.OBSTRN);

    /// <summary>
    /// <c>S58-1541</c> (E, §3.4): a <c>SOUNDG</c> doesn't repeat the
    /// <c>QUASOU</c> of the <c>M_SREL</c> its soundings lie in (S-57 UOC §2.2.3.3).
    /// </summary>
    public static IValidationRule<S57Document> SoundingQualityNotRepeated { get; } = Rule("1541", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SOUNDG))
        {
            if (Values(f, "QUASOU") is not { Count: > 0 } quality) continue;
            var survey = SoundingPoints(cell, f).SelectMany(p => Covering(cell, S57ObjectCode.M_SREL, p))
                .FirstOrDefault(s => Values(s, "QUASOU").ToHashSet().SetEquals(quality));
            if (survey is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(f)} repeats the QUASOU {S58Cell.Attribute(f, "QUASOU")} of {Describe(survey)}.", FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });

    // ── Accuracy (UOC §2.2.4) ───────────────────────────────────────────

    /// <summary><c>S58-1544</c> (E, §3.4): an <c>M_ACCY</c> has no <c>HORACC</c>, <c>SOUACC</c> or <c>VERACC</c> (S-57 UOC §2.2.4.1).</summary>
    public static IValidationRule<S57Document> AccuracyMetaAttributes { get; } = Rule("1544", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.M_ACCY)
            .SelectMany(f => new[] { "HORACC", "SOUACC", "VERACC" }.Where(a => HasAttribute(f, a))
                .Select(a => rule.Finding(doc, $"{Describe(f)} has {a}; an M_ACCY gives only POSACC.", FeatureId(f)))));

    /// <summary><c>S58-1545</c> (E, §3.4): a feature with <c>HORACC</c> has a <c>HORCLR</c> (S-57 UOC §2.2.4.2).</summary>
    public static IValidationRule<S57Document> HorizontalAccuracyWithClearance { get; } = Rule("1545", (doc, rule) =>
        doc.FeatureRecords.Where(f => S58Cell.Attribute(f, "HORACC") is not null && S58Cell.Attribute(f, "HORCLR") is null)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has HORACC but no HORCLR.", FeatureId(f))));

    /// <summary>
    /// <c>S58-1546</c> (E, §3.4): a feature with <c>VERACC</c> has a vertical
    /// clearance (<c>VERCLR</c>, <c>VERCOP</c>, <c>VERCSA</c> or <c>VERCCL</c>)
    /// (S-57 UOC §2.2.4.3).
    /// </summary>
    public static IValidationRule<S57Document> VerticalAccuracyWithClearance { get; } = Rule("1546", (doc, rule) =>
        doc.FeatureRecords.Where(f => S58Cell.Attribute(f, "VERACC") is not null && VerticalClearances.All(a => S58Cell.Attribute(f, a) is null))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has VERACC but no vertical clearance.", FeatureId(f))));

    // ── Compilation scale (UOC §2.2.6) ──────────────────────────────────

    /// <summary><c>S58-1550</c> (E, §3.4): an <c>M_CSCL</c>'s <c>CSCALE</c> isn't the cell's DSPM <c>CSCL</c> (S-57 UOC §2.2.6).</summary>
    public static IValidationRule<S57Document> ScaleMetaDiffers { get; } = Rule("1550", (doc, rule) =>
    {
        if (doc.DataSetParameters is not { CompilationScale: > 0 } dspm) return [];
        return doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.M_CSCL && S58Cell.Number(f, "CSCALE") == dspm.CompilationScale)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has CSCALE {dspm.CompilationScale}, the cell's own compilation scale (DSPM CSCL).", FeatureId(f)));
    });

    /// <summary><c>S58-1551a</c> (E, §3.4): <c>M_CSCL</c> objects don't overlap (S-57 UOC §2.2.6).</summary>
    public static IValidationRule<S57Document> ScaleMetasDoNotOverlap { get; } = MetaOverlapRule("1551a", S57ObjectCode.M_CSCL);

    /// <summary>
    /// <c>S58-1553</c> (E, §3.4): a feature's <c>SCAMIN</c> is a smaller scale
    /// (larger denominator) than the compilation scale where it lies: the
    /// <c>CSCALE</c> of the <c>M_CSCL</c> it lies in, or DSPM <c>CSCL</c>
    /// (S-57 UOC §2.2.6, §2.2.7).
    /// </summary>
    public static IValidationRule<S57Document> ScaminBelowCompilationScale { get; } = Rule("1553", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var cellScale = doc.DataSetParameters?.CompilationScale ?? 0;
        var findings = new List<ValidationFinding>();
        foreach (var f in GeoFeatures(doc))
        {
            if (S58Cell.Number(f, "SCAMIN") is not { } scamin || cell.ValidGeometry(f) is not { } g) continue;
            var scale = Covering(cell, S57ObjectCode.M_CSCL, g).Select(m => S58Cell.Number(m, "CSCALE")).OfType<double>().DefaultIfEmpty(cellScale).Max();
            if (scale <= 0 || scamin > scale) continue;
            findings.Add(rule.Finding(doc, $"{Describe(f)} has SCAMIN {scamin}, not smaller than the compilation scale 1:{scale} where it lies.", FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });

    // ── Tides and tidal streams (UOC §3) ────────────────────────────────

    /// <summary><c>S58-1557</c> (E, §3.4): a <c>T_HMON</c>'s <c>T_MTOD</c> is 1 or 2 (harmonic) (S-57 UOC §3.2.2).</summary>
    public static IValidationRule<S57Document> HarmonicTideMethod { get; } = PredictionMethodRule("1557", S57ObjectCode.T_HMON, [1, 2]);

    /// <summary><c>S58-1558</c> (E, §3.4): a <c>T_NHMN</c>'s <c>T_MTOD</c> is 3 (non-harmonic) (S-57 UOC §3.2.3).</summary>
    public static IValidationRule<S57Document> NonHarmonicTideMethod { get; } = PredictionMethodRule("1558", S57ObjectCode.T_NHMN, [3]);

    /// <summary>
    /// <c>S58-1559</c> (E, §3.4): a <c>T_NHMN</c> is in a <c>C_ASSO</c> with a
    /// <c>T_TIMS</c> or <c>T_HMON</c> (S-57 UOC §3.2.3).
    /// </summary>
    public static IValidationRule<S57Document> NonHarmonicTideAssociated { get; } =
        PredictionAssociationRule("1559", S57ObjectCode.T_NHMN, S57ObjectCode.T_TIMS, S57ObjectCode.T_HMON);

    /// <summary><c>S58-1560</c> (E, §3.4): a <c>TS_PRH</c>'s <c>T_MTOD</c> is 1 or 2 (harmonic) (S-57 UOC §3.3.3).</summary>
    public static IValidationRule<S57Document> HarmonicStreamMethod { get; } = PredictionMethodRule("1560", S57ObjectCode.TS_PRH, [1, 2]);

    /// <summary><c>S58-1561</c> (E, §3.4): a <c>TS_PNH</c>'s <c>T_MTOD</c> is 3 (non-harmonic) (S-57 UOC §3.3.4).</summary>
    public static IValidationRule<S57Document> NonHarmonicStreamMethod { get; } = PredictionMethodRule("1561", S57ObjectCode.TS_PNH, [3]);

    /// <summary>
    /// <c>S58-1562</c> (E, §3.4): a <c>TS_PNH</c> is in a <c>C_ASSO</c> with a
    /// <c>TS_TIS</c> or <c>TS_PRH</c> (S-57 UOC §3.3.4).
    /// </summary>
    public static IValidationRule<S57Document> NonHarmonicStreamAssociated { get; } =
        PredictionAssociationRule("1562", S57ObjectCode.TS_PNH, S57ObjectCode.TS_TIS, S57ObjectCode.TS_PRH);

    // ── Text (UOC §2.3) ─────────────────────────────────────────────────

    /// <summary>
    /// <c>S58-1766</c> (E, §3.4): <c>PICREP</c>, <c>TXTDSC</c> and
    /// <c>NTXTDS</c> each name one file (S-57 UOC §2.3, §4.8.20).
    /// </summary>
    public static IValidationRule<S57Document> OneFilePerReference { get; } = Rule("1766", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => new[] { ("PICREP", false), ("TXTDSC", false), ("NTXTDS", true) }
            .Select(a => (Attribute: a.Item1, Value: Known(f, a.Item1, a.Item2)))
            .Where(a => a.Value is { } v && FileNamePatternInText().Count(v) > 1)
            .Select(a => rule.Finding(doc, $"{Describe(f)} names more than one file in {a.Attribute} ('{a.Value}').", FeatureId(f)))));

    /// <summary><c>S58-1798</c> (E, §3.4): <c>INFORM</c> and <c>NINFOM</c> are at most 300 characters (S-57 UOC §2.3).</summary>
    public static IValidationRule<S57Document> InformationLength { get; } = Rule("1798", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => new[] { ("INFORM", false), ("NINFOM", true) }
            .Select(a => (Attribute: a.Item1, Value: Known(f, a.Item1, a.Item2)))
            .Where(a => a.Value is { Length: > 300 })
            .Select(a => rule.Finding(doc, $"{Describe(f)} has {a.Attribute} of {a.Value!.Length} characters; the limit is 300 (use TXTDSC for more).", FeatureId(f)))));

    /// <summary>The §3.4 Error rules on S-57 UOC §2 and §3, in check order.</summary>
    private static IValidationRule<S57Document>[] ObjectCatalogueErrorRules =>
    [
        NoHorizontalDatumOnSpatials,
        VerticalDatumWithDistance,
        VerticalDatumMetaDiffers,
        VerticalDistanceNotSplitByDatum,
        VerticalDatumsDoNotOverlap,
        SoundingDatumsDoNotOverlap,
        SoundingDatumMetaDiffers,
        SoundingsOnOneDatum,
        DepthNotSplitByDatum,
        SoundingsOffDatumBoundary,
        SourceDateFormats,
        TimeFormats,
        QualityWithoutSweptAccuracy,
        SurveyTechniqueNotRepeated,
        SoundingAccuracyNotRepeated,
        QualityAccuracyBetterThanZone,
        QualityStartsWithOldestSurvey,
        DredgedAccuracyBetterThanZone,
        RockAccuracyBetterThanZone,
        RockAccuracyBetterThanQuality,
        WreckAccuracyBetterThanZone,
        WreckAccuracyBetterThanQuality,
        ObstructionAccuracyBetterThanZone,
        ObstructionAccuracyBetterThanQuality,
        SoundingQualityNotRepeated,
        AccuracyMetaAttributes,
        HorizontalAccuracyWithClearance,
        VerticalAccuracyWithClearance,
        ScaleMetaDiffers,
        ScaleMetasDoNotOverlap,
        ScaminBelowCompilationScale,
        HarmonicTideMethod,
        NonHarmonicTideMethod,
        NonHarmonicTideAssociated,
        HarmonicStreamMethod,
        NonHarmonicStreamMethod,
        NonHarmonicStreamAssociated,
        PermanentWithoutPeriod,
        OneFilePerReference,
        InformationLength,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    // S-57 Appendix A Ch. 2: hhmmss, with Z for UTC or a ±hhmm offset.
    [GeneratedRegex(@"^([01]\d|2[0-3])[0-5]\d[0-5]\d(Z|[+-]([01]\d|2[0-3])[0-5]\d)?$")]
    private static partial Regex TimePattern();

    [GeneratedRegex(@"[^\s,;]+\.[A-Za-z0-9]{3}\b")]
    private static partial Regex FileNamePatternInText();

    // The area meta objects of one class, indexed once per cell.
    private static STRtree<(S57FeatureRecord Feature, Geometry Geometry)> MetaIndex(S58Cell cell, S57ObjectCode code)
        => cell.Memo($"meta-index:{(int)code}", () => Index(cell, cell.Document.FeatureRecords.Where(f => f.ObjectCode == code && f.Primitive == S57GeometricPrimitive.Area)));

    // An area grown by one unit (the 1/COMF tolerance), prepared once per cell.
    private static IPreparedGeometry Cover(S58Cell cell, S57FeatureRecord f, Geometry area)
    {
        var cache = cell.Memo("covers", () => new Dictionary<S57FeatureRecord, IPreparedGeometry>(ReferenceEqualityComparer.Instance));
        lock (cache)
        {
            if (!cache.TryGetValue(f, out var cover)) cache[f] = cover = PreparedGeometryFactory.Prepare(area.Buffer(1));
            return cover;
        }
    }

    // The meta areas of one class that a geometry lies in (a point within
    // one unit) or, for a line or area, whose interior it reaches into.
    private static IEnumerable<S57FeatureRecord> Covering(S58Cell cell, S57ObjectCode code, Geometry g)
        => MetaIndex(cell, code).Query(Expand(g.EnvelopeInternal))
            .Where(m => g is Point or MultiPoint
                ? Cover(cell, m.Feature, m.Geometry).Covers(g)
                : Interior(cell, m.Feature, m.Geometry)?.Intersects(g) == true)
            .Select(m => m.Feature);

    // Every sounding (SG3D entry) of a SOUNDG, as points in cell units.
    private static IReadOnlyList<Point> SoundingPoints(S58Cell cell, S57FeatureRecord f)
        => [.. f.SpatialPointers
            .Select(p => cell.Vectors.GetValueOrDefault(S58Cell.Key(p.Name)))
            .OfType<S57VectorRecord>()
            .SelectMany(v => v.Soundings)
            .Select(s => S58Cell.Factory.CreatePoint(new Coordinate(s.X, s.Y)))];

    // The depth accuracy (m) a quality area's CATZOC stands for at a depth;
    // null for D, U or no CATZOC.
    private static double? ZoneDepthAccuracy(S57FeatureRecord quality, double depth)
        => S58Cell.Number(quality, "CATZOC") is { } zoc && ZoneAccuracy.TryGetValue((int)zoc, out var zone)
            ? zone.Depth + (zone.PerDepth * Math.Max(depth, 0))
            : null;

    private static IValidationRule<S57Document> MetaDatumRule(string checkId, S57ObjectCode meta, Func<S57DataSetParameters, int> datum, string subfield)
        => Rule(checkId, (doc, rule) =>
        {
            if (doc.DataSetParameters is not { } dspm) return [];
            var value = datum(dspm);
            return doc.FeatureRecords.Where(f => f.ObjectCode == meta && S58Cell.Number(f, "VERDAT") == value)
                .Select(f => rule.Finding(doc, $"{Describe(f)} has VERDAT {value}, the cell's own DSPM {subfield}.", FeatureId(f)));
        });

    private static IValidationRule<S57Document> MetaOverlapRule(string checkId, S57ObjectCode meta) => Rule(checkId, (doc, rule) =>
        Overlapping(doc, doc.FeatureRecords.Where(f => f.ObjectCode == meta), union: null)
            .Select(p => rule.Finding(doc, $"{Describe(p.A)} overlaps {Describe(p.B)}.", FeatureId(p.A), At(doc, S58Cell.For(doc), p.A))));

    // Lines and areas with one of the attributes that reach into a meta
    // area of the class without lying inside it.
    private static IValidationRule<S57Document> StraddleRule(string checkId, S57ObjectCode meta, string[] attributes, Func<S57FeatureRecord, S57FeatureRecord, ValidationMessage> message)
        => Rule(checkId, (doc, rule) =>
        {
            var cell = S58Cell.For(doc);
            var metas = MetaIndex(cell, meta);
            var findings = new List<ValidationFinding>();
            foreach (var f in GeoFeatures(doc).Where(f => f.Primitive != S57GeometricPrimitive.Point && attributes.Any(a => S58Cell.Attribute(f, a) is not null)))
            {
                if (cell.ValidGeometry(f) is not { } g) continue;
                var split = metas.Query(g.EnvelopeInternal).FirstOrDefault(m =>
                    Interior(cell, m.Feature, m.Geometry)?.Intersects(g) == true && !Cover(cell, m.Feature, m.Geometry).Covers(g));
                if (split.Feature is null) continue;
                findings.Add(rule.Finding(doc, message(f, split.Feature), FeatureId(f), At(doc, cell, f)));
            }
            return findings;
        });

    // Features of a class whose SOUACC is no better than the depth accuracy
    // of the CATZOC of an M_QUAL they lie in or reach into.
    private static IValidationRule<S57Document> ZoneDegradeRule(string checkId, S57ObjectCode code, string depthAttribute)
        => Rule(checkId, (doc, rule) =>
        {
            var cell = S58Cell.For(doc);
            var findings = new List<ValidationFinding>();
            foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == code))
            {
                if (S58Cell.Number(f, "SOUACC") is not { } accuracy || cell.ValidGeometry(f) is not { } g) continue;
                var depth = S58Cell.Number(f, depthAttribute) ?? 0;
                var quality = Covering(cell, S57ObjectCode.M_QUAL, g).FirstOrDefault(q => ZoneDepthAccuracy(q, depth) is { } zone && accuracy >= zone - 0.005);
                if (quality is null) continue;
                findings.Add(rule.Finding(doc, $"{Describe(f)} has SOUACC {accuracy}, no better than the CATZOC of {Describe(quality)} (±{ZoneDepthAccuracy(quality, depth):0.##} m).", FeatureId(f), At(doc, cell, f)));
            }
            return findings;
        });

    // Features of a class whose SOUACC is no better than the SOUACC of an
    // M_QUAL they lie in or reach into.
    private static IValidationRule<S57Document> QualityDegradeRule(string checkId, S57ObjectCode code)
        => Rule(checkId, (doc, rule) =>
        {
            var cell = S58Cell.For(doc);
            var findings = new List<ValidationFinding>();
            foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == code))
            {
                if (S58Cell.Number(f, "SOUACC") is not { } accuracy || cell.ValidGeometry(f) is not { } g) continue;
                var quality = Covering(cell, S57ObjectCode.M_QUAL, g).FirstOrDefault(q => S58Cell.Number(q, "SOUACC") is { } area && accuracy >= area);
                if (quality is null) continue;
                findings.Add(rule.Finding(doc, $"{Describe(f)} has SOUACC {S58Cell.Attribute(f, "SOUACC")}, no better than the SOUACC {S58Cell.Attribute(quality, "SOUACC")} of {Describe(quality)}.", FeatureId(f), At(doc, cell, f)));
            }
            return findings;
        });

    private static IValidationRule<S57Document> PredictionMethodRule(string checkId, S57ObjectCode code, int[] methods) => Rule(checkId, (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == code && S58Cell.Number(f, "T_MTOD") is { } m && !methods.Contains((int)m))
            .Select(f => rule.Finding(doc, methods.Length == 1
                ? (ValidationMessage)$"{Describe(f)} has T_MTOD {S58Cell.Attribute(f, "T_MTOD")}; it must be {methods[0]}."
                : $"{Describe(f)} has T_MTOD {S58Cell.Attribute(f, "T_MTOD")}; it must be one of {string.Join(", ", methods)}.", FeatureId(f))));

    private static IValidationRule<S57Document> PredictionAssociationRule(string checkId, S57ObjectCode code, S57ObjectCode partner, S57ObjectCode otherPartner)
        => Rule(checkId, (doc, rule) =>
        {
            var byFoid = ByFoid(doc);
            var associated = new HashSet<S57FeatureRecord>(ReferenceEqualityComparer.Instance);
            foreach (var association in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.C_ASSO))
            {
                var members = association.FeaturePointers.Select(p => byFoid.GetValueOrDefault(Foid(p.Name))).OfType<S57FeatureRecord>().ToList();
                if (!members.Any(m => m.ObjectCode == partner || m.ObjectCode == otherPartner)) continue;
                foreach (var m in members) associated.Add(m);
            }
            return doc.FeatureRecords.Where(f => f.ObjectCode == code && !associated.Contains(f))
                .Select(f => rule.Finding(doc, $"{Describe(f)} isn't in a C_ASSO with a {ClassName(partner)} or {ClassName(otherPartner)}.", FeatureId(f)));
        });
}
