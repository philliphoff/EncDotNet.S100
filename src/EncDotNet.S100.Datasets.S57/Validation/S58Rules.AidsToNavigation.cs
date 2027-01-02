using EncDotNet.S100.Validation;
using EncDotNet.S57;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 §3.4 Error checks on S-57 UOC §12 (aids to navigation) and
// §15 (collections). The prohibited-attribute checks of §12 are in
// ProhibitedAttributeRules. 1729 (IALA systems) is in S58Rules.AidSystems.cs.
public static partial class S58Rules
{
    // ── Tables ──────────────────────────────────────────────────────────

    // Navigational aid structures that check 1721 names (BCNXXX, BOYXXX,
    // LITFLT, LITVES).
    private static readonly HashSet<S57ObjectCode> AidStructures =
    [
        S57ObjectCode.BCNCAR, S57ObjectCode.BCNISD, S57ObjectCode.BCNLAT, S57ObjectCode.BCNSAW, S57ObjectCode.BCNSPP,
        S57ObjectCode.BOYCAR, S57ObjectCode.BOYINB, S57ObjectCode.BOYISD, S57ObjectCode.BOYLAT, S57ObjectCode.BOYSAW,
        S57ObjectCode.BOYSPP, S57ObjectCode.LITFLT, S57ObjectCode.LITVES,
    ];

    private static readonly HashSet<S57ObjectCode> Buoys =
    [
        S57ObjectCode.BOYCAR, S57ObjectCode.BOYINB, S57ObjectCode.BOYISD, S57ObjectCode.BOYLAT, S57ObjectCode.BOYSAW,
        S57ObjectCode.BOYSPP,
    ];

    // Check 1762: the object classes that take CONRAD (a CONRAD row in the
    // check 2000 table).
    private static readonly HashSet<int> RadarConspicuousClasses =
        [.. S58Check2000.All.Where(r => r.Attribute == "CONRAD").Select(r => r.ObjectClassCode)];

    // ── Radar reflectors (UOC §12.1.1, §12.12) ──────────────────────────

    /// <summary>
    /// <c>S58-1721</c> (E, §3.4): no <c>RADRFL</c> is a master or slave of a
    /// beacon, buoy, light float or light vessel; the aid carries
    /// <c>CONRAD</c> 3 instead (S-57 UOC §12.1.1).
    /// </summary>
    public static IValidationRule<S57Document> ReflectorNotOnAid { get; } = Rule("1721", (doc, rule) =>
        MasterSlaves(doc)
            .Where(p => (p.Slave.ObjectCode == S57ObjectCode.RADRFL && AidStructures.Contains(p.Master.ObjectCode))
                || (p.Master.ObjectCode == S57ObjectCode.RADRFL && AidStructures.Contains(p.Slave.ObjectCode)))
            .Select(p => p.Slave.ObjectCode == S57ObjectCode.RADRFL ? (Reflector: p.Slave, Aid: p.Master) : (Reflector: p.Master, Aid: p.Slave))
            .Select(p => rule.Finding(doc, $"{Describe(p.Reflector)} is related to {Describe(p.Aid)}; give the aid CONRAD 3 instead.", FeatureId(p.Reflector))));

    /// <summary>
    /// <c>S58-1762</c> (E, §3.4): no <c>RADRFL</c> lies on a point or area of
    /// a class that takes <c>CONRAD</c>; that object carries <c>CONRAD</c> 3
    /// instead (S-57 UOC §12.12).
    /// </summary>
    public static IValidationRule<S57Document> ReflectorNotOnRadarObject { get; } = Rule("1762", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var candidates = Index(cell, doc.FeatureRecords.Where(f => RadarConspicuousClasses.Contains((int)f.ObjectCode)
            && f.Primitive is S57GeometricPrimitive.Point or S57GeometricPrimitive.Area));
        var findings = new List<ValidationFinding>();
        foreach (var reflector in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.RADRFL))
        {
            if (cell.ValidGeometry(reflector) is not { } g) continue;
            var on = candidates.Query(Expand(g.EnvelopeInternal))
                .FirstOrDefault(c => c.Feature.Primitive == S57GeometricPrimitive.Point ? c.Geometry.IsWithinDistance(g, 1) : c.Geometry.Intersects(g));
            if (on.Feature is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(reflector)} lies on {Describe(on.Feature)}; give that object CONRAD 3 instead.", FeatureId(reflector), At(doc, cell, reflector)));
        }
        return findings;
    });

    // ── Systems of marks (UOC §12.2–§12.4) ──────────────────────────────

    /// <summary>
    /// <c>S58-1728</c> (E, §3.4): <c>M_NSYS</c> objects with a known
    /// <c>ORIENT</c> don't overlap (S-57 UOC §12.2).
    /// </summary>
    public static IValidationRule<S57Document> SystemOrientationsDoNotOverlap { get; } = Rule("1728", (doc, rule) =>
        Overlapping(doc, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.M_NSYS && S58Cell.Attribute(f, "ORIENT") is not null), union: null)
            .Select(p => rule.Finding(doc, $"{Describe(p.A)} overlaps {Describe(p.B)}; both give ORIENT.", FeatureId(p.A), At(doc, S58Cell.For(doc), p.A))));

    /// <summary>
    /// <c>S58-1735a</c> (E, §3.4): a beacon or buoy doesn't repeat the
    /// <c>MARSYS</c> of the <c>M_NSYS</c> it lies in (S-57 UOC §12.3.1, §12.4.1).
    /// </summary>
    public static IValidationRule<S57Document> AidSystemNotRepeated { get; } =
        RepeatedMetaRule("1735a", f => AidStructures.Contains(f.ObjectCode) && f.ObjectCode is not (S57ObjectCode.LITFLT or S57ObjectCode.LITVES), S57ObjectCode.M_NSYS, "MARSYS");

    /// <summary>
    /// <c>S58-1735b</c> (E, §3.4): a <c>LIGHTS</c> doesn't repeat the
    /// <c>MARSYS</c> of the <c>M_NSYS</c> it lies in (S-57 UOC §12.1.2, §12.8.1).
    /// </summary>
    public static IValidationRule<S57Document> LightSystemNotRepeated { get; } =
        RepeatedMetaRule("1735b", f => f.ObjectCode == S57ObjectCode.LIGHTS, S57ObjectCode.M_NSYS, "MARSYS");

    // ── Lights (UOC §12.8) ──────────────────────────────────────────────

    /// <summary><c>S58-1750</c> (E, §3.4): a <c>LIGHTS</c> on a buoy (a slave of a <c>BOYXXX</c>) has no <c>HEIGHT</c> (S-57 UOC §12.8.1).</summary>
    public static IValidationRule<S57Document> BuoyLightWithoutHeight { get; } = Rule("1750", (doc, rule) =>
        MasterSlaves(doc).Where(p => Buoys.Contains(p.Master.ObjectCode) && p.Slave.ObjectCode == S57ObjectCode.LIGHTS && HasAttribute(p.Slave, "HEIGHT"))
            .Select(p => rule.Finding(doc, $"{Describe(p.Slave)} is on {Describe(p.Master)} and has HEIGHT.", FeatureId(p.Slave))));

    /// <summary>
    /// <c>S58-1751</c> (E, §3.4): a <c>LIGHTS</c> with <c>ORIENT</c> is
    /// directional or moiré (<c>CATLIT</c> 1 or 16) (S-57 UOC §12.8.1).
    /// </summary>
    public static IValidationRule<S57Document> LightOrientationNeedsDirection { get; } = Rule("1751", (doc, rule) =>
        Lights(doc).Where(f => HasAttribute(f, "ORIENT") && !Directional(f))
            .Select(f => rule.Finding(doc, S58Cell.Attribute(f, "CATLIT") is { } catlit
                ? (ValidationMessage)$"{Describe(f)} has ORIENT but isn't directional or moiré (CATLIT {catlit})."
                : $"{Describe(f)} has ORIENT but no CATLIT, so it isn't directional or moiré.", FeatureId(f))));

    /// <summary>
    /// <c>S58-1752</c> (E, §3.4): a fixed light (<c>LITCHR</c> 1) has no
    /// <c>SIGGRP</c>, <c>SIGPER</c> or <c>SIGSEQ</c> (S-57 UOC §12.8.1).
    /// </summary>
    public static IValidationRule<S57Document> FixedLightWithoutRhythm { get; } = Rule("1752", (doc, rule) =>
        Lights(doc).Where(f => S58Cell.Number(f, "LITCHR") == 1)
            .SelectMany(f => new[] { "SIGGRP", "SIGPER", "SIGSEQ" }.Where(a => HasAttribute(f, a))
                .Select(a => rule.Finding(doc, $"{Describe(f)} is a fixed light (LITCHR 1) and has {a}.", FeatureId(f)))));

    /// <summary>
    /// <c>S58-1754</c> (E, §3.4): a <c>LIGHTS</c> doesn't repeat the
    /// <c>VERDAT</c> of the <c>M_VDAT</c> it lies in (S-57 UOC §12.8.1).
    /// </summary>
    public static IValidationRule<S57Document> LightDatumNotRepeated { get; } =
        RepeatedMetaRule("1754", f => f.ObjectCode == S57ObjectCode.LIGHTS, S57ObjectCode.M_VDAT, "VERDAT");

    /// <summary><c>S58-1755</c> (E, §3.4): a <c>LIGHTS</c>'s <c>VERDAT</c> isn't the cell's DSPM <c>VDAT</c> (S-57 UOC §12.8.1).</summary>
    public static IValidationRule<S57Document> LightDatumNotCellDatum { get; } = Rule("1755", (doc, rule) =>
    {
        if (doc.DataSetParameters is not { } dspm) return [];
        return Lights(doc).Where(f => S58Cell.Number(f, "VERDAT") == dspm.VerticalDatum)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has VERDAT {dspm.VerticalDatum}, the cell's own DSPM VDAT.", FeatureId(f)));
    });

    /// <summary>
    /// <c>S58-1756</c> (E, §3.4): a leading light (<c>CATLIT</c> 4) that isn't
    /// directional or moiré has no <c>ORIENT</c> (S-57 UOC §12.8.6.4–§12.8.6.6).
    /// </summary>
    public static IValidationRule<S57Document> LeadingLightOrientation { get; } = Rule("1756", (doc, rule) =>
        Lights(doc).Where(f => Values(f, "CATLIT").Contains("4") && !Directional(f) && HasAttribute(f, "ORIENT"))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is a leading light without a direction (CATLIT 1 or 16) and has ORIENT.", FeatureId(f))));

    /// <summary>
    /// <c>S58-1757</c> (E, §3.4): a light disposed horizontally or vertically
    /// (<c>CATLIT</c> 19 or 20) has <c>MLTYLT</c> greater than 1 (S-57 UOC §12.8.7).
    /// </summary>
    public static IValidationRule<S57Document> DisposedLightMultiplicity { get; } = Rule("1757", (doc, rule) =>
        Lights(doc).Where(f => Values(f, "CATLIT").Any(v => v is "19" or "20") && !(S58Cell.Number(f, "MLTYLT") > 1))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is disposed horizontally or vertically (CATLIT 19 or 20) but has no MLTYLT above 1.", FeatureId(f))));

    /// <summary>
    /// <c>S58-1758</c> (E, §3.4): an emergency light (<c>CATLIT</c> 17) shares
    /// its position with another <c>LIGHTS</c>, the primary light (S-57 UOC §12.8.7).
    /// </summary>
    public static IValidationRule<S57Document> EmergencyLightHasPrimary { get; } = Rule("1758", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var lights = Lights(doc).ToList();
        return lights.Where(f => Values(f, "CATLIT").Contains("17") && cell.ValidGeometry(f) is { } g
                && !lights.Any(o => !ReferenceEquals(o, f) && cell.ValidGeometry(o) is { } og && og.EqualsTopologically(g)))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is an emergency light with no primary LIGHTS at its position.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary>
    /// <c>S58-1790a</c> (E, §3.4): a <c>LIGHTS</c> doesn't have both
    /// <c>ORIENT</c> and a sector limit (<c>SECTR1</c> or <c>SECTR2</c>)
    /// (S-57 UOC §12.8.6.5, §12.8.6.6).
    /// </summary>
    public static IValidationRule<S57Document> LightOrientOrSectors { get; } = Rule("1790a", (doc, rule) =>
        Lights(doc).Where(f => S58Cell.Attribute(f, "ORIENT") is not null && (S58Cell.Attribute(f, "SECTR1") is not null || S58Cell.Attribute(f, "SECTR2") is not null))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has both ORIENT and sector limits.", FeatureId(f))));

    /// <summary>
    /// <c>S58-1790b</c> (E, §3.4): a <c>LIGHTS</c> in a <c>C_AGGR</c> with a
    /// <c>RECTRC</c> or <c>NAVLNE</c> has no known <c>ORIENT</c>; the track
    /// gives the direction (S-57 UOC §12.8.6.5, §12.8.6.6).
    /// </summary>
    public static IValidationRule<S57Document> AggregatedLightWithoutOrient { get; } = Rule("1790b", (doc, rule) =>
    {
        var onTracks = OnAggregatedTracks(doc);
        return Lights(doc).Where(f => S58Cell.Attribute(f, "ORIENT") is not null && onTracks.Contains(f))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is aggregated with a track or navigation line and has ORIENT.", FeatureId(f)));
    });

    /// <summary>
    /// <c>S58-1790c</c> (E, §3.4): a <c>LIGHTS</c> whose structure (its
    /// master) is in a <c>C_AGGR</c> with a <c>RECTRC</c> or <c>NAVLNE</c>
    /// has no known <c>ORIENT</c> (S-57 UOC §12.8.6.5, §12.8.6.6).
    /// </summary>
    public static IValidationRule<S57Document> LightOnAggregatedStructureWithoutOrient { get; } = Rule("1790c", (doc, rule) =>
    {
        var onTracks = OnAggregatedTracks(doc);
        return MasterSlaves(doc)
            .Where(p => p.Slave.ObjectCode == S57ObjectCode.LIGHTS && S58Cell.Attribute(p.Slave, "ORIENT") is not null && onTracks.Contains(p.Master))
            .Select(p => rule.Finding(doc, $"{Describe(p.Slave)} has ORIENT, but its structure {Describe(p.Master)} is aggregated with a track or navigation line.", FeatureId(p.Slave)));
    });

    // ── Radio (UOC §12.9) and collections (UOC §15) ─────────────────────

    /// <summary>
    /// <c>S58-1759</c> (E, §3.4): an <c>RDOSTA</c> with <c>ORIENT</c> is a
    /// directional radiobeacon (<c>CATROS</c> 2) (S-57 UOC §12.9.1).
    /// </summary>
    public static IValidationRule<S57Document> RadioOrientationNeedsDirection { get; } = Rule("1759", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.RDOSTA && S58Cell.Attribute(f, "ORIENT") is not null && S58Cell.Number(f, "CATROS") != 2)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has ORIENT but isn't a directional radiobeacon (CATROS 2).", FeatureId(f))));

    /// <summary><c>S58-1777</c> (E, §3.4): every feature a collection object references is in the cell (S-57 UOC §15).</summary>
    public static IValidationRule<S57Document> CollectionMembersExist { get; } = Rule("1777", (doc, rule) =>
    {
        var byFoid = ByFoid(doc);
        return Collections(doc).SelectMany(c => c.FeaturePointers.Where(p => !byFoid.ContainsKey(Foid(p.Name)))
            .Select(p => rule.Finding(doc, $"{Describe(c)} references feature {p.Name}, which isn't in the cell.", FeatureId(c))));
    });

    /// <summary>The §3.4 Error rules on S-57 UOC §12 and §15 other than prohibited attributes, in check order.</summary>
    private static IValidationRule<S57Document>[] AidErrorRules =>
    [
        ReflectorNotOnAid,
        SystemOrientationsDoNotOverlap,
        AidSystemNotRepeated,
        LightSystemNotRepeated,
        BuoyLightWithoutHeight,
        LightOrientationNeedsDirection,
        FixedLightWithoutRhythm,
        LightDatumNotRepeated,
        LightDatumNotCellDatum,
        LeadingLightOrientation,
        DisposedLightMultiplicity,
        EmergencyLightHasPrimary,
        RadioOrientationNeedsDirection,
        ReflectorNotOnRadarObject,
        CollectionMembersExist,
        LightOrientOrSectors,
        AggregatedLightWithoutOrient,
        LightOnAggregatedStructureWithoutOrient,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    private static IEnumerable<S57FeatureRecord> Lights(S57Document doc) => doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.LIGHTS);

    private static bool Directional(S57FeatureRecord light) => Values(light, "CATLIT").Any(v => v is "1" or "16");

    // The features in a C_AGGR that also holds a RECTRC or NAVLNE.
    private static HashSet<S57FeatureRecord> OnAggregatedTracks(S57Document doc)
    {
        var byFoid = ByFoid(doc);
        var members = new HashSet<S57FeatureRecord>(ReferenceEqualityComparer.Instance);
        foreach (var aggregate in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.C_AGGR))
        {
            var parts = aggregate.FeaturePointers.Select(p => byFoid.GetValueOrDefault(Foid(p.Name))).OfType<S57FeatureRecord>().ToList();
            if (!parts.Any(p => p.ObjectCode is S57ObjectCode.RECTRC or S57ObjectCode.NAVLNE)) continue;
            foreach (var p in parts) members.Add(p);
        }
        return members;
    }

    // Features that repeat the value of an attribute of the meta object
    // they lie in (a point within one unit of it).
    private static IValidationRule<S57Document> RepeatedMetaRule(string checkId, Func<S57FeatureRecord, bool> select, S57ObjectCode meta, string attribute)
        => Rule(checkId, (doc, rule) =>
        {
            var cell = S58Cell.For(doc);
            var findings = new List<ValidationFinding>();
            foreach (var f in doc.FeatureRecords.Where(select))
            {
                if (S58Cell.Attribute(f, attribute) is not { } value || cell.ValidGeometry(f) is not { } g) continue;
                var covering = Covering(cell, meta, g).FirstOrDefault(m => SameValue(S58Cell.Attribute(m, attribute), value));
                if (covering is null) continue;
                findings.Add(rule.Finding(doc, $"{Describe(f)} has {attribute} {value}, which {Describe(covering)} already gives.", FeatureId(f), At(doc, cell, f)));
            }
            return findings;
        });
}
