using EncDotNet.S100.Validation;
using EncDotNet.S57;
using NetTopologySuite.Geometries;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 §3.4 Warning checks on S-57 UOC §2 to §5 (meta objects,
// natural and cultural features, depths), and 1500a and 1500b.
public static partial class S58Rules
{
    // ── Tables ──────────────────────────────────────────────────────────

    // Check 1563: the inland water areas.
    private static readonly S57ObjectCode[] InlandWaterAreas =
    [
        S57ObjectCode.RIVERS, S57ObjectCode.CANALS, S57ObjectCode.LAKARE, S57ObjectCode.DOCARE, S57ObjectCode.LOKBSN,
    ];

    // Check 1614: the hydrographic classes a TUNNEL may cover.
    private static readonly HashSet<S57ObjectCode> TunnelHydrography =
    [
        S57ObjectCode.DEPARE, S57ObjectCode.DEPCNT, S57ObjectCode.DRGARE, S57ObjectCode.LNDARE, S57ObjectCode.TUNNEL,
    ];

    // ── Land and water (1500a, 1500b, 1563, 1590, 1599a, 1599b, 1630, 1805, 1808)

    /// <summary><c>S58-1500a</c> (W, §3.4): a <c>CBLARE</c> doesn't lie in or overlap an area <c>LNDARE</c>.</summary>
    public static IValidationRule<S57Document> CableAreaOffLand { get; } =
        InteriorOverlapRule("1500a", f => f.ObjectCode == S57ObjectCode.CBLARE, f => IsLand(f), LiesInOrOverlaps);

    /// <summary><c>S58-1500b</c> (W, §3.4): a <c>SBDARE</c> doesn't lie in, cross or overlap an area <c>LNDARE</c>.</summary>
    public static IValidationRule<S57Document> SeabedOffLand { get; } =
        InteriorOverlapRule("1500b", f => f.ObjectCode == S57ObjectCode.SBDARE, f => IsLand(f), (f, area) => $"{Describe(f)} lies in, crosses or overlaps {Describe(area)}.");

    /// <summary>
    /// <c>S58-1563</c> (W, §3.4): a RIVERS, CANALS, LAKARE, DOCARE or LOKBSN
    /// that isn't navigable lies on an area LNDARE or UNSARE (S-57 UOC §4.1).
    /// </summary>
    /// <remarks>
    /// One that reaches a DEPARE or DRGARE is navigable and isn't checked.
    /// </remarks>
    public static IValidationRule<S57Document> InlandWaterOnLand { get; } = Rule("1563", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var depths = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode is S57ObjectCode.DEPARE or S57ObjectCode.DRGARE && f.Primitive == S57GeometricPrimitive.Area));
        return doc.FeatureRecords.Where(f => InlandWaterAreas.Contains(f.ObjectCode))
            .Where(f => cell.ValidGeometry(f) is { } g
                && !depths.Query(g.EnvelopeInternal).Any(d => Interior(cell, d.Feature, d.Geometry)?.Intersects(g) == true)
                && !CoveredBy(cell, g, [S57ObjectCode.LNDARE, S57ObjectCode.UNSARE]))
            .Select(f => rule.Finding(doc, $"{Describe(f)} isn't navigable but isn't covered by LNDARE or UNSARE.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary><c>S58-1590</c> (W, §3.4): a <c>LNDRGN</c> touches a <c>LNDARE</c> (S-57 UOC §4.7.1).</summary>
    public static IValidationRule<S57Document> LandRegionOnLand { get; } = Rule("1590", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var marks = Index(cell, doc.FeatureRecords.Where(f => IsLand(f) && f.Primitive != S57GeometricPrimitive.Area));
        return doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.LNDRGN)
            .Where(f => cell.ValidGeometry(f) is { } g && LandCover(cell)?.Intersects(g) != true
                && !marks.Query(Expand(g.EnvelopeInternal)).Any(l => l.Geometry.IsWithinDistance(g, 1)))
            .Select(f => rule.Finding(doc, $"{Describe(f)} doesn't touch a LNDARE.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary><c>S58-1599a</c> (W, §3.4): a <c>RAPIDS</c> or <c>WATFAL</c> lies on a <c>RIVERS</c> (S-57 UOC §4.7.7).</summary>
    public static IValidationRule<S57Document> RapidsOnRiver { get; } = Rule("1599a", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var rivers = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.RIVERS));
        return doc.FeatureRecords.Where(f => f.ObjectCode is S57ObjectCode.RAPIDS or S57ObjectCode.WATFAL)
            .Where(f => cell.ValidGeometry(f) is { } g && !rivers.Query(Expand(g.EnvelopeInternal))
                .Any(r => r.Feature.Primitive == S57GeometricPrimitive.Area ? Cover(cell, r.Feature, r.Geometry).Covers(g) : r.Geometry.Buffer(1).Covers(g)))
            .Select(f => rule.Finding(doc, $"{Describe(f)} isn't on a RIVERS.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary><c>S58-1599b</c> (W, §3.4): a <c>RAPIDS</c> or <c>WATFAL</c> lies on an area <c>LNDARE</c> or <c>UNSARE</c>.</summary>
    public static IValidationRule<S57Document> RapidsOnLand { get; } =
        CoveredByRule("1599b", f => f.ObjectCode is S57ObjectCode.RAPIDS or S57ObjectCode.WATFAL, [S57ObjectCode.LNDARE, S57ObjectCode.UNSARE]);

    /// <summary>
    /// <c>S58-1630</c> (W, §3.4): an area RIVERS, LOKBSN, DOCARE, LAKARE or
    /// CANALS doesn't lie in or overlap a <c>BUAARE</c> (S-57 UOC §4.8.14).
    /// </summary>
    public static IValidationRule<S57Document> InlandWaterOffBuiltUpArea { get; } = InteriorOverlapRule("1630",
        f => InlandWaterAreas.Contains(f.ObjectCode) && f.Primitive == S57GeometricPrimitive.Area,
        f => f.ObjectCode == S57ObjectCode.BUAARE, LiesInOrOverlaps);

    /// <summary>
    /// <c>S58-1805</c> (W, §3.4): an area <c>SMCFAC</c> doesn't lie in or
    /// overlap a DEPARE, DRGARE or UNSARE (S-57 UOC §4.6.5).
    /// </summary>
    public static IValidationRule<S57Document> SmallCraftFacilityOnLand { get; } = InteriorOverlapRule("1805",
        f => f.ObjectCode == S57ObjectCode.SMCFAC && f.Primitive == S57GeometricPrimitive.Area,
        f => f.ObjectCode is S57ObjectCode.DEPARE or S57ObjectCode.DRGARE or S57ObjectCode.UNSARE, LiesInOrOverlaps);

    /// <summary>
    /// <c>S58-1808</c> (W, §3.4): an area <c>LNDARE</c> doesn't lie in or
    /// overlap an <c>M_QUAL</c> whose <c>CATZOC</c> isn't 6 (U, not assessed)
    /// (S-57 UOC §2.2.3.1).
    /// </summary>
    public static IValidationRule<S57Document> LandUnderAssessedQuality { get; } = InteriorOverlapRule("1808",
        f => IsLand(f) && f.Primitive == S57GeometricPrimitive.Area,
        f => f.ObjectCode == S57ObjectCode.M_QUAL && S58Cell.Number(f, "CATZOC") != 6, LiesInOrOverlaps);

    // ── Areas repeating a SEAARE (1577, 1581, 1602, 1609) ───────────────

    /// <summary><c>S58-1577</c> (W, §3.4): a <c>DOCARE</c> doesn't have the geometry of a <c>SEAARE</c> (S-57 UOC §4.6.6.3).</summary>
    public static IValidationRule<S57Document> DockNotSeaArea { get; } = SameAsSeaAreaRule("1577", S57ObjectCode.DOCARE);

    /// <summary><c>S58-1581</c> (W, §3.4): a <c>LOKBSN</c> doesn't have the geometry of a <c>SEAARE</c> (S-57 UOC §4.6.6.5).</summary>
    public static IValidationRule<S57Document> LockBasinNotSeaArea { get; } = SameAsSeaAreaRule("1581", S57ObjectCode.LOKBSN);

    /// <summary><c>S58-1602</c> (W, §3.4): a <c>LAKARE</c> doesn't have the geometry of a <c>SEAARE</c> (S-57 UOC §4.7.8).</summary>
    public static IValidationRule<S57Document> LakeNotSeaArea { get; } = SameAsSeaAreaRule("1602", S57ObjectCode.LAKARE);

    /// <summary><c>S58-1609</c> (W, §3.4): a <c>CANALS</c> doesn't have the geometry of a <c>SEAARE</c> (S-57 UOC §4.8.1).</summary>
    public static IValidationRule<S57Document> CanalNotSeaArea { get; } = SameAsSeaAreaRule("1609", S57ObjectCode.CANALS);

    // ── Coastlines (1592, 1595, 1604, 1606, 1607a, 1607b) ───────────────

    /// <summary>
    /// <c>S58-1592</c> (W, §3.4): a <c>COALNE</c> along a marsh <c>LNDRGN</c>
    /// (<c>CATLND</c> 2) is marshy shore (<c>CATCOA</c> 8) and its shared
    /// edges are approximate (<c>QUAPOS</c> 4) (S-57 UOC §4.7.3).
    /// </summary>
    public static IValidationRule<S57Document> MarshCoastline { get; } = Rule("1592", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var findings = new List<ValidationFinding>();
        foreach (var (coast, edges) in CoastlinesAlong(cell, o => o.ObjectCode == S57ObjectCode.LNDRGN && Values(o, "CATLND").Contains("2")))
        {
            var catcoa = !Values(coast, "CATCOA").Contains("8");
            var quapos = edges.Any(e => VectorAttribute(cell, e, "QUAPOS") != "4");
            if (!catcoa && !quapos) continue;
            findings.Add(rule.Finding(doc, catcoa
                ? (ValidationMessage)$"{Describe(coast)} runs along a marsh LNDRGN (CATLND 2) but isn't marshy shore (CATCOA 8)."
                : $"{Describe(coast)} runs along a marsh LNDRGN (CATLND 2) on edges that aren't approximate (QUAPOS 4).", FeatureId(coast), At(doc, cell, coast)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1595</c> (W, §3.4): a cliff <c>SLOTOP</c> (<c>CATSLO</c> 6)
    /// doesn't run along a <c>COALNE</c>; the coastline is steep coast
    /// instead (S-57 UOC §4.7.5).
    /// </summary>
    public static IValidationRule<S57Document> CliffTopNotOnCoastline { get; } = Rule("1595", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        return doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SLOTOP && S58Cell.Number(f, "CATSLO") == 6
                && SharesEdge(f, users, o => o.ObjectCode == S57ObjectCode.COALNE))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is a cliff (CATSLO 6) along a COALNE.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary>
    /// <c>S58-1604</c> (W, §3.4): a <c>COALNE</c> along a salt pan
    /// <c>LNDRGN</c> (<c>CATLND</c> 15) is flat coast (<c>CATCOA</c> 2) (S-57 UOC §4.7.9).
    /// </summary>
    public static IValidationRule<S57Document> SaltPanCoastline { get; } = CoastlineCategoryRule("1604",
        o => o.ObjectCode == S57ObjectCode.LNDRGN && Values(o, "CATLND").Contains("15"), "2", f => $"{Describe(f)} runs along a salt pan LNDRGN (CATLND 15) but isn't flat coast (CATCOA 2).");

    /// <summary>
    /// <c>S58-1606</c> (W, §3.4): a <c>COALNE</c> along a glacier
    /// <c>ICEARE</c> (<c>CATICE</c> 5) is a glacier's seaward end
    /// (<c>CATCOA</c> 6) (S-57 UOC §4.7.10).
    /// </summary>
    public static IValidationRule<S57Document> GlacierCoastline { get; } = CoastlineCategoryRule("1606",
        o => o.ObjectCode == S57ObjectCode.ICEARE && S58Cell.Number(o, "CATICE") == 5, "6", f => $"{Describe(f)} runs along a glacier ICEARE (CATICE 5) but isn't a glacier's seaward end (CATCOA 6).");

    /// <summary>
    /// <c>S58-1607a</c> (W, §3.4): a <c>COALNE</c> along a mangrove
    /// <c>VEGATN</c> (<c>CATVEG</c> 7) is mangrove (<c>CATCOA</c> 7) (S-57 UOC §4.7.11).
    /// </summary>
    public static IValidationRule<S57Document> MangroveCoastline { get; } = CoastlineCategoryRule("1607a",
        o => o.ObjectCode == S57ObjectCode.VEGATN && Values(o, "CATVEG").Contains("7"), "7", f => $"{Describe(f)} runs along a mangrove VEGATN (CATVEG 7) but isn't mangrove (CATCOA 7).");

    /// <summary>
    /// <c>S58-1607b</c> (W, §3.4): the nodes and edges of a mangrove
    /// <c>VEGATN</c> (<c>CATVEG</c> 7) are approximate (<c>QUAPOS</c> 4).
    /// </summary>
    public static IValidationRule<S57Document> MangroveApproximate { get; } = Rule("1607b", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        return doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.VEGATN && Values(f, "CATVEG").Contains("7")
                && f.SpatialPointers.Any(p => VectorAttribute(cell, S58Cell.Key(p.Name), "QUAPOS") != "4"))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is mangrove (CATVEG 7) but its geometry isn't approximate (QUAPOS 4).", FeatureId(f), At(doc, cell, f)));
    });

    // ── Attributes and meta objects (1516, 1524, 1542, 1548, 1551b, 1589, 1765a, 1765b)

    /// <summary>
    /// <c>S58-1516</c> (W, §3.4): a Group 2 feature that is periodic or
    /// intermittent (<c>STATUS</c> 5) has <c>PERSTA</c> or <c>PEREND</c> (S-57 UOC §2.1.5.1).
    /// </summary>
    public static IValidationRule<S57Document> PeriodicHasPeriod { get; } = Rule("1516", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.Group == 2 && Values(f, "STATUS").Contains("5")
                && S58Cell.Attribute(f, "PERSTA") is null && S58Cell.Attribute(f, "PEREND") is null)
            .Select(f => rule.Finding(doc, $"{Describe(f)} is periodic or intermittent (STATUS 5) but has neither PERSTA nor PEREND.", FeatureId(f))));

    /// <summary>
    /// <c>S58-1524</c> (W, §3.4): an <c>M_QUAL</c> with <c>DRVAL1</c> lies
    /// on a <c>SWPARE</c> (S-57 UOC §2.2.3.1, §5.6).
    /// </summary>
    public static IValidationRule<S57Document> QualityDepthOnSweptArea { get; } = CoveredByRule("1524",
        f => f.ObjectCode == S57ObjectCode.M_QUAL && S58Cell.Attribute(f, "DRVAL1") is not null, [S57ObjectCode.SWPARE]);

    /// <summary>
    /// <c>S58-1542</c> (W, §3.4): a node or edge doesn't repeat the
    /// <c>POSACC</c> of an <c>M_ACCY</c> it lies in or crosses (S-57 UOC §2.2.4.1).
    /// </summary>
    public static IValidationRule<S57Document> VectorAccuracyNotRepeated { get; } = Rule("1542", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var accuracy = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.M_ACCY && S58Cell.Attribute(f, "POSACC") is not null));
        var findings = new List<ValidationFinding>();
        foreach (var (key, vector) in cell.Vectors)
        {
            if (VectorAttribute(cell, key, "POSACC") is not { } posacc || VectorGeometry(cell, key) is not { } g) continue;
            var hit = accuracy.Query(Expand(g.EnvelopeInternal))
                .FirstOrDefault(m => SameValue(S58Cell.Attribute(m.Feature, "POSACC"), posacc) && m.Geometry.Intersects(g));
            if (hit.Feature is null) continue;
            findings.Add(rule.Finding(doc, $"{VectorName(vector.RecordName)} has POSACC {posacc}, which {Describe(hit.Feature)} already gives.", point: Position(doc, g.Coordinate)));
        }
        return findings;
    });

    /// <summary><c>S58-1548</c> (W, §3.4): a feature with <c>SORIND</c> has <c>SORDAT</c> (S-57 UOC §2.2.5.2).</summary>
    public static IValidationRule<S57Document> SourceHasDate { get; } = PairRule("1548", "SORIND", "SORDAT", national: false);

    /// <summary>
    /// <c>S58-1551b</c> (W, §3.4): the <c>M_CSCL</c> objects don't cover
    /// exactly the data coverage (<c>M_COVR</c> <c>CATCOV</c> 1); the DSPM
    /// <c>CSCL</c> would do (S-57 UOC §2.2.6).
    /// </summary>
    public static IValidationRule<S57Document> ScaleMetaNotWholeCell { get; } = Rule("1551b", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var scales = Union(doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.M_CSCL && f.Primitive == S57GeometricPrimitive.Area).Select(cell.ValidGeometry));
        return scales is not null && Coverage(cell, 1) is { } coverage && SameArea(scales, coverage)
            ? [rule.Finding(doc, $"The M_CSCL objects cover exactly the data coverage (M_COVR CATCOV 1).")]
            : [];
    });

    /// <summary>
    /// <c>S58-1589</c> (W, §3.4): a feature being built or planned
    /// (<c>CONDTN</c> 1, 3 or 5) has <c>SORDAT</c> (S-57 UOC §4.6.10).
    /// </summary>
    public static IValidationRule<S57Document> UnderConstructionHasDate { get; } = Rule("1589", (doc, rule) =>
        doc.FeatureRecords.Where(f => UnderConstruction(f) && S58Cell.Attribute(f, "SORDAT") is null)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has CONDTN {S58Cell.Attribute(f, "CONDTN")} but no SORDAT.", FeatureId(f))));

    /// <summary>
    /// <c>S58-1765a</c> (W, §3.4): where a cell has both <c>M_QUAL</c> and
    /// <c>M_ACCY</c>, together they cover the data coverage (<c>M_COVR</c>
    /// <c>CATCOV</c> 1) (S-57 UOC §2.2.3.1).
    /// </summary>
    public static IValidationRule<S57Document> QualityAndAccuracyCoverData { get; } = Rule("1765a", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var meta = doc.FeatureRecords.Where(f => f.ObjectCode is S57ObjectCode.M_QUAL or S57ObjectCode.M_ACCY && f.Primitive == S57GeometricPrimitive.Area).ToList();
        if (!meta.Any(f => f.ObjectCode == S57ObjectCode.M_QUAL) || !meta.Any(f => f.ObjectCode == S57ObjectCode.M_ACCY)) return [];
        return Union(meta.Select(cell.ValidGeometry)) is { } combined && Coverage(cell, 1) is { } coverage && !SameArea(combined, coverage)
            ? [rule.Finding(doc, $"The M_QUAL and M_ACCY objects together don't cover exactly the data coverage (M_COVR CATCOV 1).")]
            : [];
    });

    /// <summary>
    /// <c>S58-1765b</c> (W, §3.4): an <c>M_QUAL</c> doesn't overlap an
    /// <c>M_ACCY</c> (S-57 UOC §2.2.4.1).
    /// </summary>
    public static IValidationRule<S57Document> QualityNotOverAccuracy { get; } = InteriorOverlapRule("1765b",
        f => f.ObjectCode == S57ObjectCode.M_QUAL && f.Primitive == S57GeometricPrimitive.Area,
        f => f.ObjectCode == S57ObjectCode.M_ACCY, (f, area) => $"{Describe(f)} overlaps {Describe(area)}.");

    // ── Tunnels and aerodromes (1614, 1625) ─────────────────────────────

    /// <summary>
    /// <c>S58-1614</c> (W, §3.4): a <c>TUNNEL</c> covers nothing but
    /// DEPARE, DEPCNT, DRGARE and LNDARE (S-57 UOC §4.8.3).
    /// </summary>
    public static IValidationRule<S57Document> TunnelCoversOnlyHydrography { get; } = Rule("1614", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var others = Index(cell, GeoFeatures(doc).Where(f => !TunnelHydrography.Contains(f.ObjectCode) && f.Group == 2));
        var findings = new List<ValidationFinding>();
        foreach (var tunnel in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.TUNNEL && f.Primitive != S57GeometricPrimitive.Point))
        {
            if (cell.ValidGeometry(tunnel) is not { } g) continue;
            var cover = tunnel.Primitive == S57GeometricPrimitive.Area ? Cover(cell, tunnel, g) : NetTopologySuite.Geometries.Prepared.PreparedGeometryFactory.Prepare(g.Buffer(1));
            var hit = others.Query(Expand(g.EnvelopeInternal)).FirstOrDefault(o => cover.Covers(o.Geometry));
            if (hit.Feature is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(tunnel)} covers {Describe(hit.Feature)}, which isn't hydrographic.", FeatureId(tunnel), At(doc, cell, tunnel)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1625</c> (W, §3.4): an <c>AIRARE</c> or <c>RUNWAY</c> isn't in a
    /// <c>C_AGGR</c>; it is associated with <c>C_ASSO</c> (S-57 UOC §4.8.12).
    /// </summary>
    public static IValidationRule<S57Document> AerodromeNotAggregated { get; } = Rule("1625", (doc, rule) =>
    {
        var byFoid = ByFoid(doc);
        return doc.FeatureRecords.Where(c => c.ObjectCode == S57ObjectCode.C_AGGR)
            .SelectMany(c => c.FeaturePointers
                .Select(p => byFoid.GetValueOrDefault(Foid(p.Name)))
                .OfType<S57FeatureRecord>()
                .Where(m => m.ObjectCode is S57ObjectCode.AIRARE or S57ObjectCode.RUNWAY)
                .Select(m => rule.Finding(doc, $"{Describe(m)} is in {Describe(c)}; use a C_ASSO.", FeatureId(m))));
    });

    // ── Depths (1644, 1646, 1767, 1770a–1770c, 1771, 1779) ──────────────

    /// <summary>
    /// <c>S58-1644</c> (W, §3.4): a <c>DEPARE</c> edge on the data limit isn't
    /// used by a line feature (S-57 UOC §5.4.2, Fig. 5).
    /// </summary>
    public static IValidationRule<S57Document> DataLimitDepthEdgesBare { get; } = Rule("1644", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        var limit = DataLimitEdges(doc);
        return doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.DEPARE && f.Primitive == S57GeometricPrimitive.Area)
            .SelectMany(f => FirstPointer(f, p => limit.Contains(S58Cell.Key(p.Name))
                    && users.TryGetValue(S58Cell.Key(p.Name), out var list) && list.Any(o => o.Primitive == S57GeometricPrimitive.Line && GeoFeature(o))) is { } edge
                ? [rule.Finding(doc, $"{Describe(f)} has edge {edge.Name.RecordId} on the data limit, and a line feature uses it.", FeatureId(f), At(doc, cell, f))]
                : Array.Empty<ValidationFinding>());
    });

    /// <summary><c>S58-1646</c> (W, §3.4): a <c>DRGARE</c>'s <c>DRVAL2</c> isn't its <c>DRVAL1</c> (S-57 UOC §5.5).</summary>
    public static IValidationRule<S57Document> DredgedRangeNotEmpty { get; } = Rule("1646", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.DRGARE
                && S58Cell.Number(f, "DRVAL2") is { } d2 && S58Cell.Number(f, "DRVAL1") is { } d1 && d1 == d2)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has DRVAL1 and DRVAL2 both {S58Cell.Attribute(f, "DRVAL1")}.", FeatureId(f))));

    /// <summary>
    /// <c>S58-1767</c> (W, §3.4): an edge of a covers-and-uncovers
    /// <c>SBDARE</c> (<c>WATLEV</c> 4) between a drying depth area
    /// (<c>DRVAL2</c> ≤ 0) and a deeper one (<c>DRVAL1</c> ≥ 0) or an
    /// <c>UNSARE</c> has a 0 m <c>DEPCNT</c>, unless a DAMCON, GATCON, SLCONS
    /// or LNDARE uses it (S-57 UOC §5.2).
    /// </summary>
    public static IValidationRule<S57Document> ZeroContourPresent { get; } = Rule("1767", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var findings = new List<ValidationFinding>();
        foreach (var (key, list) in EdgeUsers(cell))
        {
            if (!list.Any(o => o.ObjectCode == S57ObjectCode.SBDARE && o.Primitive == S57GeometricPrimitive.Area && S58Cell.Number(o, "WATLEV") == 4)) continue;
            if (!list.Any(o => IsDepthArea(o) && S58Cell.Number(o, "DRVAL2") <= 0)) continue;
            if (!list.Any(o => (IsDepthArea(o) && S58Cell.Number(o, "DRVAL1") >= 0) || o.ObjectCode == S57ObjectCode.UNSARE)) continue;
            if (list.Any(o => o.ObjectCode is S57ObjectCode.DAMCON or S57ObjectCode.GATCON or S57ObjectCode.SLCONS or S57ObjectCode.LNDARE)) continue;
            if (list.Any(o => o.ObjectCode == S57ObjectCode.DEPCNT && S58Cell.Number(o, "VALDCO") == 0)) continue;
            findings.Add(rule.Finding(doc, $"Edge {key.Item2} bounds a drying area but has no 0 m DEPCNT.",
                point: cell.Edges.TryGetValue(key, out var e) ? Position(doc, e.Coordinates[0]) : null));
        }
        return findings;

        static bool IsDepthArea(S57FeatureRecord o) => o.ObjectCode is S57ObjectCode.DEPARE or S57ObjectCode.DRGARE && o.Primitive == S57GeometricPrimitive.Area;
    });

    /// <summary>
    /// <c>S58-1770a</c> (W, §3.4): a <c>SOUNDG</c> deeper than the range of
    /// its depth area (<c>EXPSOU</c> 3) isn't shoaler than or at the
    /// <c>DRVAL2</c> of the <c>DEPARE</c> it lies in (S-57 UOC §5.3).
    /// </summary>
    public static IValidationRule<S57Document> DeepSoundingInDepthArea { get; } = DeepSoundingRule("1770a", S57ObjectCode.DEPARE,
        a => S58Cell.Number(a, "DRVAL2"), "DRVAL2");

    /// <summary>
    /// <c>S58-1770b</c> (W, §3.4): the same for a <c>DRGARE</c> with
    /// <c>DRVAL1</c> and <c>DRVAL2</c>.
    /// </summary>
    public static IValidationRule<S57Document> DeepSoundingInDredgedArea { get; } = DeepSoundingRule("1770b", S57ObjectCode.DRGARE,
        a => S58Cell.Number(a, "DRVAL1") is null ? null : S58Cell.Number(a, "DRVAL2"), "DRVAL2");

    /// <summary>
    /// <c>S58-1770c</c> (W, §3.4): a <c>SOUNDG</c> with <c>EXPSOU</c> 3 in a
    /// <c>DRGARE</c> with no <c>DRVAL2</c> is deeper than its <c>DRVAL1</c>.
    /// </summary>
    public static IValidationRule<S57Document> DeepSoundingInOpenDredgedArea { get; } = DeepSoundingRule("1770c", S57ObjectCode.DRGARE,
        a => S58Cell.Attribute(a, "DRVAL2") is null ? S58Cell.Number(a, "DRVAL1") : null, "DRVAL1");

    /// <summary>
    /// <c>S58-1771</c> (W, §3.4): a <c>DEPCNT</c> between two <c>DEPARE</c>
    /// has the smaller of their <c>DRVAL2</c> as its <c>VALDCO</c> (S-57 UOC §5.4.3).
    /// </summary>
    public static IValidationRule<S57Document> ContourValueBetweenAreas { get; } = Rule("1771", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var reported = new HashSet<S57FeatureRecord>(ReferenceEqualityComparer.Instance);
        var findings = new List<ValidationFinding>();
        foreach (var list in EdgeUsers(cell).Values)
        {
            var areas = list.Where(o => o.ObjectCode == S57ObjectCode.DEPARE && o.Primitive == S57GeometricPrimitive.Area).ToList();
            if (areas.Count != 2) continue;
            if (S58Cell.Number(areas[0], "DRVAL2") is not { } a || S58Cell.Number(areas[1], "DRVAL2") is not { } b) continue;
            foreach (var contour in list.Where(o => o.ObjectCode == S57ObjectCode.DEPCNT))
            {
                if (S58Cell.Number(contour, "VALDCO") is not { } valdco || Math.Abs(valdco - Math.Min(a, b)) < 1e-6 || !reported.Add(contour)) continue;
                findings.Add(rule.Finding(doc, $"{Describe(contour)} has VALDCO {valdco} between DEPAREs whose smaller DRVAL2 is {Math.Min(a, b)}.", FeatureId(contour), At(doc, cell, contour)));
            }
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1779</c> (W, §3.4): a <c>DEPARE</c> that isn't an isolated
    /// shallow area has a <c>DRVAL2</c> other than its <c>DRVAL1</c> (S-57 UOC §5.4).
    /// </summary>
    public static IValidationRule<S57Document> DepthRangeNotEmpty { get; } = Rule("1779", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        return doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.DEPARE
                && S58Cell.Number(f, "DRVAL1") is { } d1 && S58Cell.Number(f, "DRVAL2") is { } d2 && d1 == d2
                && !IsolatedShallowArea(cell, f))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has DRVAL1 and DRVAL2 both {S58Cell.Attribute(f, "DRVAL1")}.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary>The §3.4 Warning rules on S-57 UOC §2–§5, in check order.</summary>
    private static IValidationRule<S57Document>[] CatalogueWarningRules =>
    [
        CableAreaOffLand,
        SeabedOffLand,
        PeriodicHasPeriod,
        QualityDepthOnSweptArea,
        VectorAccuracyNotRepeated,
        SourceHasDate,
        ScaleMetaNotWholeCell,
        InlandWaterOnLand,
        DockNotSeaArea,
        LockBasinNotSeaArea,
        UnderConstructionHasDate,
        LandRegionOnLand,
        MarshCoastline,
        CliffTopNotOnCoastline,
        RapidsOnRiver,
        RapidsOnLand,
        LakeNotSeaArea,
        SaltPanCoastline,
        GlacierCoastline,
        MangroveCoastline,
        MangroveApproximate,
        CanalNotSeaArea,
        TunnelCoversOnlyHydrography,
        AerodromeNotAggregated,
        InlandWaterOffBuiltUpArea,
        DataLimitDepthEdgesBare,
        DredgedRangeNotEmpty,
        QualityAndAccuracyCoverData,
        QualityNotOverAccuracy,
        ZeroContourPresent,
        DeepSoundingInDepthArea,
        DeepSoundingInDredgedArea,
        DeepSoundingInOpenDredgedArea,
        ContourValueBetweenAreas,
        DepthRangeNotEmpty,
        SmallCraftFacilityOnLand,
        LandUnderAssessedQuality,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    // Selected features whose interior meets the interior of an area of the
    // other selection, by more than one unit (the 1/COMF tolerance).
    private static ValidationMessage LiesInOrOverlaps(S57FeatureRecord f, S57FeatureRecord area)
        => $"{Describe(f)} lies in or overlaps {Describe(area)}.";

    private static IValidationRule<S57Document> InteriorOverlapRule(
        string checkId, Func<S57FeatureRecord, bool> select, Func<S57FeatureRecord, bool> areas,
        Func<S57FeatureRecord, S57FeatureRecord, ValidationMessage> message) => Rule(checkId, (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var index = Index(cell, doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area && areas(f)));
        return InteriorsMeet(cell, doc.FeatureRecords.Where(select), index)
            .Select(m => rule.Finding(doc, message(m.Feature, m.Other), FeatureId(m.Feature), At(doc, cell, m.Feature)));
    });

    private static IValidationRule<S57Document> SameAsSeaAreaRule(string checkId, S57ObjectCode code) => Rule(checkId, (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var seas = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SEAARE && f.Primitive == S57GeometricPrimitive.Area));
        var findings = new List<ValidationFinding>();
        foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == code && f.Primitive == S57GeometricPrimitive.Area))
        {
            if (cell.ValidGeometry(f) is not { } g) continue;
            var sea = seas.Query(Expand(g.EnvelopeInternal)).FirstOrDefault(s => SameArea(s.Geometry, g));
            if (sea.Feature is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(f)} has the same geometry as {Describe(sea.Feature)}.", FeatureId(f), At(doc, cell, f)));
        }
        return findings;
    });

    // Two areas are the same within one unit (the 1/COMF tolerance). The
    // envelopes and areas are compared first, as the buffers are costly.
    private static bool SameArea(Geometry a, Geometry b)
    {
        var (ea, eb) = (a.EnvelopeInternal, b.EnvelopeInternal);
        if (Math.Abs(ea.MinX - eb.MinX) > 1 || Math.Abs(ea.MaxX - eb.MaxX) > 1 || Math.Abs(ea.MinY - eb.MinY) > 1 || Math.Abs(ea.MaxY - eb.MaxY) > 1) return false;
        if (Math.Abs(a.Area - b.Area) > Math.Max(a.Length, b.Length) + 1) return false;
        return a.Buffer(1).Covers(b) && b.Buffer(1).Covers(a);
    }

    // Coastlines that share an edge with a feature the test accepts, with the shared edges.
    private static IEnumerable<(S57FeatureRecord Coast, List<(int, int)> Edges)> CoastlinesAlong(S58Cell cell, Func<S57FeatureRecord, bool> other)
    {
        var users = EdgeUsers(cell);
        foreach (var coast in Coastlines(cell.Document))
        {
            var edges = coast.SpatialPointers.Select(p => S58Cell.Key(p.Name))
                .Where(k => users.TryGetValue(k, out var list) && list.Any(other)).ToList();
            if (edges.Count > 0) yield return (coast, edges);
        }
    }

    private static IValidationRule<S57Document> CoastlineCategoryRule(
        string checkId, Func<S57FeatureRecord, bool> other, string catcoa, Func<S57FeatureRecord, ValidationMessage> message) => Rule(checkId, (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        return CoastlinesAlong(cell, other).Where(c => !Values(c.Coast, "CATCOA").Contains(catcoa))
            .Select(c => rule.Finding(doc, message(c.Coast), FeatureId(c.Coast), At(doc, cell, c.Coast)));
    });

    // The trimmed value of an attribute (ATTV) on a vector record, or null.
    private static string? VectorAttribute(S58Cell cell, (int, int) key, string acronym)
    {
        if (!cell.Vectors.TryGetValue(key, out var vector) || S57ObjectCatalogue.Iho.GetAttribute(acronym) is not { } definition) return null;
        foreach (var attribute in vector.Attributes)
        {
            if (attribute.AttributeCode != definition.Code) continue;
            var value = attribute.Value?.Trim();
            return string.IsNullOrEmpty(value) ? null : value;
        }
        return null;
    }

    // A node as a point or an edge as a line, in cell units.
    private static Geometry? VectorGeometry(S58Cell cell, (int Rcnm, int Rcid) key)
    {
        if (cell.Nodes.TryGetValue(key, out var node)) return S58Cell.Factory.CreatePoint(node);
        return cell.Edges.TryGetValue(key, out var edge) && edge.Coordinates.Length >= 2 ? S58Cell.Factory.CreateLineString(edge.Coordinates) : null;
    }

    // SOUNDGs with EXPSOU 3 (deeper than the range of the surrounding depth
    // area), one finding per feature for its first sounding no deeper than
    // the limit of the area of the class it lies in.
    private static IValidationRule<S57Document> DeepSoundingRule(string checkId, S57ObjectCode areaClass, Func<S57FeatureRecord, double?> limit, string attribute)
        => Rule(checkId, (doc, rule) =>
        {
            var cell = S58Cell.For(doc);
            var somf = doc.SoundingMultiplicationFactor > 0 ? doc.SoundingMultiplicationFactor : 10;
            var findings = new List<ValidationFinding>();
            foreach (var f in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SOUNDG && S58Cell.Number(f, "EXPSOU") == 3))
            {
                foreach (var (point, depth) in Soundings(cell, f, somf))
                {
                    var area = MetaIndex(cell, areaClass).Query(point.EnvelopeInternal)
                        .FirstOrDefault(a => limit(a.Feature) is { } l && depth <= l && Interior(cell, a.Feature, a.Geometry)?.Intersects(point) == true);
                    if (area.Feature is null) continue;
                    findings.Add(rule.Finding(doc, $"{Describe(f)} is deeper than its area's range (EXPSOU 3), but its sounding of {depth} m isn't deeper than the {attribute} of {Describe(area.Feature)} ({limit(area.Feature)}).",
                        FeatureId(f), Position(doc, point.Coordinate)));
                    break;
                }
            }
            return findings;
        });
}
