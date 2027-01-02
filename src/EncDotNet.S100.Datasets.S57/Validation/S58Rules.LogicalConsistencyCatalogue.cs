using EncDotNet.S100.Validation;
using EncDotNet.S57;
using NetTopologySuite.Geometries;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 §3.4 Error checks that cite logical consistency rather than
// a UOC clause: 1672, 1783a, 1783b, 1785, 1787, 1793, 1794, 1809a and 1810.
public static partial class S58Rules
{
    // ── Tables ──────────────────────────────────────────────────────────

    // Check 1810: what can stand at a light's position as its structure or
    // as other equipment of the same aid (S-57 Appendix B.1 §12.1.2).
    private static readonly HashSet<S57ObjectCode> AidParts =
    [
        S57ObjectCode.BCNCAR, S57ObjectCode.BCNISD, S57ObjectCode.BCNLAT, S57ObjectCode.BCNSAW, S57ObjectCode.BCNSPP,
        S57ObjectCode.BOYCAR, S57ObjectCode.BOYINB, S57ObjectCode.BOYISD, S57ObjectCode.BOYLAT, S57ObjectCode.BOYSAW,
        S57ObjectCode.BOYSPP, S57ObjectCode.LITFLT, S57ObjectCode.LITVES, S57ObjectCode.LNDMRK, S57ObjectCode.BUISGL,
        S57ObjectCode.SILTNK, S57ObjectCode.OFSPLF, S57ObjectCode.PILPNT, S57ObjectCode.MORFAC, S57ObjectCode.CRANES,
        S57ObjectCode.FORSTC, S57ObjectCode.BRIDGE, S57ObjectCode.PYLONS, S57ObjectCode.DAMCON, S57ObjectCode.SLCONS,
        S57ObjectCode.HULKES, S57ObjectCode.PONTON, S57ObjectCode.CONVYR, S57ObjectCode.DAYMAR, S57ObjectCode.FOGSIG,
        S57ObjectCode.RADSTA, S57ObjectCode.RDOSTA, S57ObjectCode.RETRFL, S57ObjectCode.RTPBCN, S57ObjectCode.SISTAT,
        S57ObjectCode.SISTAW, S57ObjectCode.TOPMAR, S57ObjectCode.RADRFL,
    ];

    // ── Checks ──────────────────────────────────────────────────────────

    /// <summary>
    /// <c>S58-1672</c> (E, §3.4): a point doesn't lie in an area of its own
    /// class with the same attributes; LNDARE, OBSTRN and WRECKS are exempt.
    /// </summary>
    public static IValidationRule<S57Document> PointNotRepeatingArea { get; } = Rule("1672", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var areas = Index(cell, doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area && GeoFeature(f)));
        var findings = new List<ValidationFinding>();
        foreach (var point in doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Point && GeoFeature(f)
            && f.ObjectCode is not (S57ObjectCode.LNDARE or S57ObjectCode.OBSTRN or S57ObjectCode.WRECKS)))
        {
            if (cell.ValidGeometry(point) is not { } g) continue;
            var encoding = Encoding(point);
            var area = areas.Query(Expand(g.EnvelopeInternal))
                .FirstOrDefault(a => a.Feature.ObjectCode == point.ObjectCode && Encoding(a.Feature) == encoding && a.Geometry.IsWithinDistance(g, 1));
            if (area.Feature is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(point)} lies in {Describe(area.Feature)}, of the same class with the same attributes.", FeatureId(point), At(doc, cell, point)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1783a</c> (E, §3.4): an area that covers and uncovers
    /// (<c>WATLEV</c> 4) doesn't overlap a <c>DEPARE</c> whose <c>DRVAL1</c>
    /// is 0 or deeper.
    /// </summary>
    public static IValidationRule<S57Document> CoversAndUncoversAboveDatum { get; } =
        WaterLevelOverDepthRule("1783a", 4, d1 => d1 >= 0, (f, area) =>
            $"{Describe(f)} covers and uncovers (WATLEV 4) but overlaps {Describe(area)} (DRVAL1 {S58Cell.Attribute(area, "DRVAL1")}).");

    /// <summary>
    /// <c>S58-1783b</c> (E, §3.4): an area that is awash (<c>WATLEV</c> 5)
    /// doesn't overlap a <c>DEPARE</c> whose <c>DRVAL1</c> is deeper than 0.
    /// </summary>
    public static IValidationRule<S57Document> AwashNotInDeepWater { get; } =
        WaterLevelOverDepthRule("1783b", 5, d1 => d1 > 0, (f, area) =>
            $"{Describe(f)} is awash (WATLEV 5) but overlaps {Describe(area)} (DRVAL1 {S58Cell.Attribute(area, "DRVAL1")}).");

    /// <summary>
    /// <c>S58-1785</c> (E, §3.4): only a windmill or windmotor (<c>CATLMK</c>
    /// 18 or 19) is wingless (<c>CONDTN</c> 4).
    /// </summary>
    public static IValidationRule<S57Document> WinglessOnlyWindmills { get; } = Rule("1785", (doc, rule) =>
        doc.FeatureRecords.Where(f => S58Cell.Number(f, "CONDTN") == 4 && !Values(f, "CATLMK").Any(v => v is "18" or "19"))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is wingless (CONDTN 4) but isn't a windmill or windmotor (CATLMK 18 or 19).", FeatureId(f))));

    /// <summary>
    /// <c>S58-1787</c> (E, §3.4): a <c>NAVLNE</c> and a <c>RECTRC</c> that
    /// share an edge have the same or reciprocal <c>ORIENT</c>.
    /// </summary>
    public static IValidationRule<S57Document> SharedTrackOrientation { get; } = Rule("1787", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        var findings = new List<ValidationFinding>();
        foreach (var line in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.NAVLNE && f.Primitive == S57GeometricPrimitive.Line))
        {
            if (S58Cell.Number(line, "ORIENT") is not { } orient) continue;
            var track = line.SpatialPointers.SelectMany(p => EdgeNeighbours(users, p, line))
                .FirstOrDefault(t => t.ObjectCode == S57ObjectCode.RECTRC && S58Cell.Number(t, "ORIENT") is { } o
                    && AngleBetween(o, orient) > 0.05 && AngleBetween(o, orient + 180) > 0.05);
            if (track is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(line)} has ORIENT {S58Cell.Attribute(line, "ORIENT")}, but {Describe(track)} on its edge has {S58Cell.Attribute(track, "ORIENT")}.", FeatureId(line), At(doc, cell, line)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1793</c> (E, §3.4): of the lights a master holds as slaves, when
    /// there are several, not all are restricted or obscured (<c>LITVIS</c> 6
    /// or 7): one is the primary light.
    /// </summary>
    public static IValidationRule<S57Document> MasterHasPrimaryLight { get; } = Rule("1793", (doc, rule) =>
        MasterSlaves(doc).Where(p => p.Slave.ObjectCode == S57ObjectCode.LIGHTS)
            .GroupBy(p => p.Master, ReferenceEqualityComparer.Instance)
            .Where(g => g.Count() > 1 && g.All(p => Values(p.Slave, "LITVIS").Any(v => v is "6" or "7")))
            .Select(g => (S57FeatureRecord)g.Key!)
            .Select(master => rule.Finding(doc, $"Every light of {Describe(master)} is restricted or obscured (LITVIS 6 or 7); none is the primary light.", FeatureId(master))));

    /// <summary>
    /// <c>S58-1794</c> (E, §3.4): a directional or moiré light (<c>CATLIT</c>
    /// 1 or 16) isn't on a buoy, light float, light vessel or mooring buoy
    /// (<c>MORFAC</c>, <c>CATMOR</c> 7).
    /// </summary>
    public static IValidationRule<S57Document> DirectionalLightOnFixedStructure { get; } = Rule("1794", (doc, rule) =>
        MasterSlaves(doc).Where(p => p.Slave.ObjectCode == S57ObjectCode.LIGHTS && Directional(p.Slave)
                && (Buoys.Contains(p.Master.ObjectCode) || p.Master.ObjectCode is S57ObjectCode.LITVES or S57ObjectCode.LITFLT
                    || (p.Master.ObjectCode == S57ObjectCode.MORFAC && S58Cell.Number(p.Master, "CATMOR") == 7)))
            .Select(p => rule.Finding(doc, $"{Describe(p.Slave)} is directional or moiré (CATLIT 1 or 16) but is on {Describe(p.Master)}, which moves.", FeatureId(p.Slave))));

    /// <summary>
    /// <c>S58-1809a</c> (E, §3.4): where an intertidal <c>DEPARE</c>
    /// (<c>DRVAL2</c> ≤ 0) lies, the vertical datum (its <c>M_VDAT</c>, else
    /// DSPM <c>VDAT</c>) isn't the sounding datum (its <c>M_SDAT</c>, else DSPM
    /// <c>SDAT</c>).
    /// </summary>
    public static IValidationRule<S57Document> IntertidalDatumsDiffer { get; } = Rule("1809a", (doc, rule) =>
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
            if (vertical != sounding) continue;
            findings.Add(rule.Finding(doc, $"{Describe(area)} dries (DRVAL2 ≤ 0) where the vertical and sounding datums are both {vertical}.", FeatureId(area), At(doc, cell, area)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1810</c> (E, §3.4): an all-round light on land with a nominal
    /// range of 10 NM or more (<c>VALNMR</c>), other than an aero or air
    /// obstruction light (<c>CATLIT</c> 5, 6) or a Morse light (<c>LITCHR</c>
    /// 12), has a structure or other aid equipment at its position, so ECDIS
    /// shows where it stands (S-57 Appendix B.1 §12.1.2).
    /// </summary>
    public static IValidationRule<S57Document> MajorLightHasStructure { get; } = Rule("1810", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var parts = Index(cell, doc.FeatureRecords.Where(f => AidParts.Contains(f.ObjectCode)));
        var slaves = MasterSlaves(doc).Select(p => p.Slave).ToHashSet(ReferenceEqualityComparer.Instance);
        var findings = new List<ValidationFinding>();
        foreach (var light in Lights(doc).Where(f => !Directional(f) && S58Cell.Attribute(f, "SECTR1") is null
            && !Values(f, "CATLIT").Any(v => v is "5" or "6") && S58Cell.Number(f, "LITCHR") != 12 && S58Cell.Number(f, "VALNMR") >= 10))
        {
            if (slaves.Contains(light) || cell.ValidGeometry(light) is not { } g || !OnLand(cell, g)) continue;
            if (parts.Query(Expand(g.EnvelopeInternal)).Any(p => p.Geometry.IsWithinDistance(g, 1))) continue;
            findings.Add(rule.Finding(doc, $"{Describe(light)} is a major light on land (VALNMR {S58Cell.Attribute(light, "VALNMR")}) with no structure at its position.", FeatureId(light), At(doc, cell, light)));
        }
        return findings;
    });

    /// <summary>The §3.4 Error rules that cite logical consistency, in check order.</summary>
    private static IValidationRule<S57Document>[] LogicalConsistencyCatalogueRules =>
    [
        PointNotRepeatingArea,
        CoversAndUncoversAboveDatum,
        AwashNotInDeepWater,
        WinglessOnlyWindmills,
        SharedTrackOrientation,
        MasterHasPrimaryLight,
        DirectionalLightOnFixedStructure,
        IntertidalDatumsDiffer,
        MajorLightHasStructure,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    private static IValidationRule<S57Document> WaterLevelOverDepthRule(string checkId, int waterLevel, Func<double, bool> deep, Func<S57FeatureRecord, S57FeatureRecord, ValidationMessage> message)
        => Rule(checkId, (doc, rule) =>
        {
            var cell = S58Cell.For(doc);
            var depths = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.DEPARE && f.Primitive == S57GeometricPrimitive.Area
                && S58Cell.Number(f, "DRVAL1") is { } d1 && deep(d1)));
            var areas = doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area && S58Cell.Number(f, "WATLEV") == waterLevel);
            return InteriorsMeet(cell, areas, depths)
                .Select(m => rule.Finding(doc, message(m.Feature, m.Other), FeatureId(m.Feature), At(doc, cell, m.Feature)));
        });

    // The VERDAT of the datum meta object of the class at a point, or null.
    private static int? DatumAt(S58Cell cell, S57ObjectCode meta, Point point)
        => Covering(cell, meta, point).Select(m => S58Cell.Number(m, "VERDAT")).OfType<double>().Select(v => (int?)(int)v).FirstOrDefault();
}
