using EncDotNet.S100.Validation;
using EncDotNet.S57;
using NetTopologySuite.Geometries;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 §3.4 Error checks on S-57 UOC §4: the topography, coastline,
// ports, natural and cultural features. Most say which attributes an object
// class may not carry; the others check how the features fit the land and
// water areas around them.
public static partial class S58Rules
{
    // ── Tables ──────────────────────────────────────────────────────────

    // Attributes S-57 UOC §4–§12 don't allow on an object class (S-58 §3.4).
    private static readonly (string CheckId, string ObjectClass, string[] Attributes, string Clause)[] UocProhibitedAttributes =
    [
        ("1564", "CTRPNT", ["VERACC", "VERDAT"], "4.3"),
        ("1567", "COALNE", ["VERACC", "VERDAT"], "4.5.1"),
        ("1570", "SLCONS", ["VERACC", "VERDAT"], "4.5.2"),
        ("1571", "BERTHS", ["VERDAT"], "4.6.2"),
        ("1572", "DRYDOC", ["VERDAT"], "4.6.6.1"),
        ("1575", "FLODOC", ["VERACC", "VERDAT"], "4.6.6.2"),
        ("1582", "GRIDRN", ["HORACC", "VERACC"], "4.6.6.6"),
        ("1583", "MORFAC", ["VERACC", "VERDAT"], "4.6.7.1"),
        ("1585", "PILPNT", ["VERACC", "VERDAT"], "4.6.7.2"),
        ("1586", "PONTON", ["VERACC"], "4.6.7.3"),
        ("1587", "HULKES", ["HORACC", "VERACC"], "4.6.8"),
        ("1591", "LNDELV", ["VERACC", "VERDAT"], "4.7.2"),
        ("1593", "SLOGRD", ["NATCON", "NATQUA"], "4.7.4"),
        ("1594", "SLOTOP", ["NATCON", "NATQUA", "VERACC", "VERDAT"], "4.7.5"),
        ("1598", "RAPIDS", ["VERACC"], "4.7.7.1"),
        ("1600", "WATFAL", ["VERACC"], "4.7.7.2"),
        ("1601", "LAKARE", ["VERACC", "VERDAT"], "4.7.8"),
        ("1608", "VEGATN", ["VERACC", "VERDAT"], "4.7.11"),
        ("1610", "RAILWY", ["VERACC"], "4.8.2"),
        ("1611", "TUNNEL", ["BURDEP"], "4.8.3"),
        ("1616", "DAMCON", ["VERACC", "VERDAT"], "4.8.5"),
        ("1618", "DYKCON", ["VERACC", "VERDAT"], "4.8.7"),
        ("1626", "AIRARE", ["CONVIS"], "4.8.12"),
        ("1627", "RUNWAY", ["CONVIS"], "4.8.12"),
        ("1628", "PRDARE", ["VERACC", "VERDAT"], "4.8.13"),
        ("1629", "BUAARE", ["VERACC", "VERDAT"], "4.8.14"),
        ("1631", "BUISGL", ["VERACC", "VERDAT"], "4.8.15"),
        ("1632", "SILTNK", ["VERACC", "VERDAT"], "4.8.15"),
        ("1633", "LNDMRK", ["VERACC", "VERDAT"], "4.8.15"),
        ("1634", "FNCLNE", ["VERACC", "VERDAT"], "4.8.16"),
        ("1635", "FORSTC", ["VERACC", "VERDAT"], "4.8.17"),
        ("1636", "PYLONS", ["VERACC", "VERDAT"], "4.8.18"),
        ("1639", "DEPCNT", ["VERDAT"], "5.2"),
        ("1640", "SOUNDG", ["VERDAT"], "5.3"),
        ("1642", "DEPARE", ["VERDAT", "SOUACC"], "5.4.1"),
        ("1647", "DRGARE", ["VERDAT"], "5.5"),
        ("1650", "SWPARE", ["VERDAT"], "5.6"),
        ("1656", "UWTROC", ["VERDAT"], "6.1.2"),
        ("1658", "WRECKS", ["VERACC", "VERDAT", "VERLEN"], "6.2.1"),
        ("1664", "OBSTRN", ["VERACC", "VERDAT"], "6.2.2"),
        ("1675", "SNDWAV", ["VERACC"], "7.2.1"),
        ("1678", "RECTRC", ["DRVAL2", "VERDAT"], "10.1.1"),
        ("1691", "DWRTPT", ["DRVAL2", "VERDAT"], "10.2.2.1"),
        ("1695", "DWRTCL", ["DRVAL2", "VERDAT"], "10.2.2.2"),
        ("1697", "RCRTCL", ["DRVAL2", "VERDAT"], "10.2.4"),
        ("1698", "TWRTPT", ["DRVAL2", "VERDAT"], "10.2.6"),
        ("1699", "FAIRWY", ["VERDAT"], "10.4"),
        ("1701", "CBLSUB", ["VERDAT"], "11.5.1"),
        ("1708", "PIPSOL", ["VERACC", "VERDAT"], "11.6.1"),
        ("1713", "PIPARE", ["CONDTN"], "11.6.4"),
        ("1715", "OFSPLF", ["VERACC", "VERDAT"], "11.7.2"),
        ("1716", "OSPARE", ["VERACC"], "11.7.4"),
        ("1717", "FSHFAC", ["VERACC"], "11.9.1"),
        ("1718", "MARCUL", ["VERDAT"], "11.9.2"),
        ("1720", "ICEARE", ["VERACC", "VERDAT"], "11.13.1"),
        ("1730", "BCNCAR", ["VERACC", "VERDAT"], "12.3.1"),
        ("1731", "BCNISD", ["VERACC", "VERDAT"], "12.3.1"),
        ("1732", "BCNLAT", ["VERACC", "VERDAT"], "12.3.1"),
        ("1733", "BCNSAW", ["VERACC", "VERDAT"], "12.3.1"),
        ("1734", "BCNSPP", ["VERACC", "VERDAT"], "12.3.1"),
        ("1736", "DAYMAR", ["VERACC", "VERDAT"], "12.3.3"),
        ("1737", "BOYCAR", ["VERACC"], "12.4.1"),
        ("1738", "BOYINB", ["VERACC"], "12.4.1"),
        ("1739", "BOYISD", ["VERACC"], "12.4.1"),
        ("1740", "BOYLAT", ["VERACC"], "12.4.1"),
        ("1741", "BOYSPP", ["VERACC"], "12.4.1"),
        ("1742", "BOYSAW", ["VERACC"], "12.4.1"),
        ("1744", "LITVES", ["HORACC", "VERACC"], "12.4.2"),
        ("1745", "LITFLT", ["HORACC", "VERACC"], "12.4.2"),
        ("1746", "TOPMAR", ["VERACC", "VERDAT", "VERLEN", "HEIGHT", "MARSYS"], "12.6"),
        ("1747", "RETRFL", ["MARSYS", "VERACC", "VERDAT"], "12.7"),
        ("1749", "LIGHTS", ["VERACC"], "12.8.1"),
        ("1760", "RADSTA", ["VERACC", "VERDAT"], "12.11.3"),
        ("1761", "RADRFL", ["VERACC", "VERDAT"], "12.12"),
    ];

    // Check 1565 (a, b): what may bound a LNDARE.
    private static readonly HashSet<S57ObjectCode> LandBoundaryLines =
    [
        S57ObjectCode.COALNE, S57ObjectCode.SLCONS, S57ObjectCode.GATCON, S57ObjectCode.DAMCON,
    ];

    private static readonly HashSet<S57ObjectCode> LandBoundaryAreas =
    [
        S57ObjectCode.M_COVR, S57ObjectCode.GATCON, S57ObjectCode.DAMCON, S57ObjectCode.RIVERS, S57ObjectCode.TUNNEL,
        S57ObjectCode.DRYDOC, S57ObjectCode.CANALS, S57ObjectCode.LAKARE, S57ObjectCode.LOKBSN, S57ObjectCode.DOCARE,
        S57ObjectCode.LNDARE,
    ];

    // Check 1565 (c): structures that bound land when they dry.
    private static readonly HashSet<S57ObjectCode> DryingBoundaries =
    [
        S57ObjectCode.CAUSWY, S57ObjectCode.SLCONS, S57ObjectCode.MORFAC, S57ObjectCode.WRECKS, S57ObjectCode.OBSTRN,
        S57ObjectCode.PYLONS,
    ];

    // Check 1566: inland waters, and what bounds them on the water side.
    private static readonly HashSet<S57ObjectCode> InlandWaters =
    [
        S57ObjectCode.RIVERS, S57ObjectCode.CANALS, S57ObjectCode.LAKARE, S57ObjectCode.DOCARE, S57ObjectCode.DRYDOC,
        S57ObjectCode.LOKBSN,
    ];

    private static readonly HashSet<S57ObjectCode> WaterSides =
    [
        S57ObjectCode.DEPARE, S57ObjectCode.DRGARE, S57ObjectCode.UNSARE, S57ObjectCode.PONTON, S57ObjectCode.FLODOC,
        S57ObjectCode.HULKES,
    ];

    // ── Prohibited attributes ───────────────────────────────────────────

    /// <summary>
    /// The S-58 §3.4 checks on attributes an object class may not carry
    /// (S-57 UOC §4–§12): 1564, 1567, 1570–1572, 1575, 1582, 1583,
    /// 1585–1587, 1591, 1593, 1594, 1598, 1600, 1601, 1608, 1610, 1611, 1616,
    /// 1618, 1626–1629, 1631–1636, 1639, 1640, 1642, 1647, 1650, 1656, 1658,
    /// 1664, 1675, 1678, 1691, 1695, 1697–1699, 1701, 1708, 1713, 1715–1718,
    /// 1720, 1730–1734, 1736–1742, 1744–1747, 1749, 1760 and 1761. Each is an
    /// Error when the attribute is present, even empty.
    /// </summary>
    public static IReadOnlyList<IValidationRule<S57Document>> ProhibitedAttributeRules { get; } =
        [.. UocProhibitedAttributes.Select(r => ProhibitedAttributeRule(r.CheckId, r.ObjectClass, r.Attributes, r.Clause))];

    // ── Coastline and land (UOC §4.5) ───────────────────────────────────

    /// <summary>
    /// <c>S58-1565</c> (E, §3.4): every edge of an area <c>LNDARE</c> is shared
    /// with a coastline, shoreline construction, gate or dam line; with an
    /// <c>M_COVR</c>, inland water, dock, tunnel, gate, dam or other
    /// <c>LNDARE</c> area; or with a causeway, shoreline construction, mooring,
    /// wreck, obstruction or pylon that dries (<c>WATLEV</c> 1, 2 or 6) (S-57
    /// UOC §4.5).
    /// </summary>
    public static IValidationRule<S57Document> LandIsBounded { get; } = Rule("1565", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        var findings = new List<ValidationFinding>();
        foreach (var land in doc.FeatureRecords.Where(f => IsLand(f) && f.Primitive == S57GeometricPrimitive.Area))
        {
            var open = FirstPointer(land, p => !users.TryGetValue(S58Cell.Key(p.Name), out var list)
                || !list.Any(o => !ReferenceEquals(o, land) && BoundsLand(o)));
            if (open is not { } openEdge) continue;
            findings.Add(rule.Finding(doc, $"{Describe(land)} has edge {openEdge.Name.RecordId}, which no coastline, construction or water area shares.", FeatureId(land),
                cell.Edges.TryGetValue(S58Cell.Key(openEdge.Name), out var edge) ? Position(doc, edge.Coordinates[edge.Coordinates.Length / 2]) : null));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1566</c> (E, §3.4): a coastline or line shoreline construction
    /// that bounds a river, canal, lake, dock, dry dock or lock basin also
    /// bounds water (a <c>DEPARE</c>, <c>DRGARE</c>, <c>UNSARE</c>,
    /// <c>PONTON</c>, <c>FLODOC</c> or <c>HULKES</c>) there (S-57 UOC §4.5,
    /// §4.6.6.1, §4.6.6.3).
    /// </summary>
    public static IValidationRule<S57Document> ShorelineNotOnInlandWater { get; } = Rule("1566", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        var findings = new List<ValidationFinding>();
        foreach (var line in doc.FeatureRecords.Where(f => f.ObjectCode is S57ObjectCode.COALNE or S57ObjectCode.SLCONS && f.Primitive == S57GeometricPrimitive.Line))
        {
            var edge = FirstPointer(line, p => users.TryGetValue(S58Cell.Key(p.Name), out var list)
                && list.Any(o => InlandWaters.Contains(o.ObjectCode)) && !list.Any(o => WaterSides.Contains(o.ObjectCode)));
            if (edge is not { } shared) continue;
            findings.Add(rule.Finding(doc, $"{Describe(line)} bounds inland water on edge {shared.Name.RecordId} with no depth area or water-side object there.", FeatureId(line), At(doc, cell, line)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1568</c> (E, §3.4): an area <c>SLCONS</c> lies on <c>LNDARE</c>,
    /// <c>DEPARE</c> or <c>UNSARE</c> areas (S-57 UOC §4.5.2).
    /// </summary>
    public static IValidationRule<S57Document> ShorelineAreaOnGroup1 { get; } = CoveredByRule("1568",
        f => f.ObjectCode == S57ObjectCode.SLCONS && f.Primitive == S57GeometricPrimitive.Area,
        [S57ObjectCode.LNDARE, S57ObjectCode.DEPARE, S57ObjectCode.UNSARE]);

    /// <summary>
    /// <c>S58-1569</c> (E, §3.4): an area <c>SLCONS</c> that is under water,
    /// covers and uncovers or is awash (<c>WATLEV</c> 3, 4 or 5) lies on
    /// <c>DEPARE</c> or <c>UNSARE</c> areas (S-57 UOC §4.5.2).
    /// </summary>
    public static IValidationRule<S57Document> WetShorelineAreaInWater { get; } = CoveredByRule("1569",
        f => f.ObjectCode == S57ObjectCode.SLCONS && f.Primitive == S57GeometricPrimitive.Area && S58Cell.Number(f, "WATLEV") is 3 or 4 or 5,
        [S57ObjectCode.DEPARE, S57ObjectCode.UNSARE]);

    // ── Ports (UOC §4.6) ────────────────────────────────────────────────

    /// <summary><c>S58-1573</c> (E, §3.4): a <c>DRYDOC</c> lies on land (an area <c>LNDARE</c>) (S-57 UOC §4.6.6.1).</summary>
    public static IValidationRule<S57Document> DryDockOnLand { get; } = OnLandRule("1573", f => f.ObjectCode == S57ObjectCode.DRYDOC);

    /// <summary><c>S58-1578</c> (E, §3.4): a <c>GATCON</c> with a known <c>VERDAT</c> has <c>VERCLR</c> (S-57 UOC §4.6.6.4).</summary>
    public static IValidationRule<S57Document> GateDatumWithClearance { get; } = Rule("1578", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.GATCON && S58Cell.Attribute(f, "VERDAT") is not null && !HasAttribute(f, "VERCLR"))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has VERDAT but no VERCLR.", FeatureId(f))));

    /// <summary>
    /// <c>S58-1580</c> (E, §3.4): a <c>GATCON</c> lies on <c>DEPARE</c>,
    /// <c>DRGARE</c>, <c>UNSARE</c> or <c>LNDARE</c> areas (S-57 UOC §4.6.6.4).
    /// </summary>
    public static IValidationRule<S57Document> GateOnGroup1 { get; } = CoveredByRule("1580",
        f => f.ObjectCode == S57ObjectCode.GATCON,
        [S57ObjectCode.DEPARE, S57ObjectCode.DRGARE, S57ObjectCode.UNSARE, S57ObjectCode.LNDARE]);

    /// <summary>
    /// <c>S58-1584</c> (E, §3.4): an area <c>MORFAC</c> that dries
    /// (<c>WATLEV</c> 1, 2 or 6) lies on land (S-57 UOC §4.6.7.1).
    /// </summary>
    public static IValidationRule<S57Document> DryMooringOnLand { get; } = OnLandRule("1584",
        f => f.ObjectCode == S57ObjectCode.MORFAC && f.Primitive == S57GeometricPrimitive.Area && S58Cell.Number(f, "WATLEV") is 1 or 2 or 6);

    // ── Natural features (UOC §4.7) ─────────────────────────────────────

    /// <summary><c>S58-1597</c> (E, §3.4): a <c>RIVERS</c> doesn't have the same geometry as a <c>SEAARE</c> (S-57 UOC §4.7.6).</summary>
    public static IValidationRule<S57Document> RiverIsNotSeaArea { get; } = Rule("1597", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var seas = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SEAARE && f.Primitive == S57GeometricPrimitive.Area));
        var findings = new List<ValidationFinding>();
        foreach (var river in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.RIVERS && f.Primitive == S57GeometricPrimitive.Area))
        {
            if (cell.ValidGeometry(river) is not { } g) continue;
            var sea = seas.Query(g.EnvelopeInternal).FirstOrDefault(s => s.Geometry.EnvelopeInternal.Equals(g.EnvelopeInternal) && s.Geometry.EqualsTopologically(g));
            if (sea.Feature is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(river)} has the same geometry as {Describe(sea.Feature)}.", FeatureId(river), At(doc, cell, river)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1605</c> (E, §3.4): an <c>ICEARE</c> lies on <c>LNDARE</c>,
    /// <c>UNSARE</c> and <c>DEPARE</c> areas (S-57 UOC §4.7.10).
    /// </summary>
    public static IValidationRule<S57Document> IceOnGroup1 { get; } = CoveredByRule("1605",
        f => f.ObjectCode == S57ObjectCode.ICEARE,
        [S57ObjectCode.LNDARE, S57ObjectCode.UNSARE, S57ObjectCode.DEPARE]);

    // ── Cultural features (UOC §4.8) ────────────────────────────────────

    /// <summary>
    /// <c>S58-1613</c> (E, §3.4): a <c>TUNNEL</c> that covers a <c>CANALS</c>
    /// has no known <c>HORACC</c>, <c>HORCLR</c>, <c>VERACC</c> or
    /// <c>VERCLR</c> (S-57 UOC §4.8.3).
    /// </summary>
    public static IValidationRule<S57Document> CanalTunnelWithoutClearances { get; } = Rule("1613", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var canals = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.CANALS));
        var findings = new List<ValidationFinding>();
        foreach (var tunnel in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.TUNNEL && f.Primitive == S57GeometricPrimitive.Area))
        {
            var known = new[] { "HORACC", "HORCLR", "VERACC", "VERCLR" }.Where(a => S58Cell.Attribute(tunnel, a) is not null).ToList();
            if (known.Count == 0 || cell.ValidGeometry(tunnel) is not { } g) continue;
            var cover = Cover(cell, tunnel, g);
            var canal = canals.Query(g.EnvelopeInternal).FirstOrDefault(c => cover.Covers(c.Geometry));
            if (canal.Feature is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(tunnel)} covers {Describe(canal.Feature)} and has {string.Join(", ", known)}.", FeatureId(tunnel), At(doc, cell, tunnel)));
        }
        return findings;
    });

    /// <summary><c>S58-1619</c> (E, §3.4): an area <c>DYKCON</c> lies on land (an area <c>LNDARE</c>) (S-57 UOC §4.8.7).</summary>
    public static IValidationRule<S57Document> DykeOnLand { get; } =
        OnLandRule("1619", f => f.ObjectCode == S57ObjectCode.DYKCON && f.Primitive == S57GeometricPrimitive.Area);

    /// <summary>
    /// <c>S58-1620</c> (E, §3.4): where a <c>DYKCON</c> edge lies between land
    /// and water (a <c>LNDARE</c> and a <c>DEPARE</c>, <c>DRGARE</c> or
    /// <c>UNSARE</c> area), a line <c>SLCONS</c> without <c>CATSLC</c> shares
    /// it (S-57 UOC §4.8.7).
    /// </summary>
    public static IValidationRule<S57Document> DykeShoreline { get; } = Rule("1620", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var users = EdgeUsers(cell);
        var findings = new List<ValidationFinding>();
        foreach (var dyke in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.DYKCON))
        {
            var edge = FirstPointer(dyke, p => users.TryGetValue(S58Cell.Key(p.Name), out var list)
                && list.Any(IsLand)
                && list.Any(o => o.ObjectCode is S57ObjectCode.DEPARE or S57ObjectCode.DRGARE or S57ObjectCode.UNSARE && o.Primitive == S57GeometricPrimitive.Area)
                && !list.Any(o => o.ObjectCode == S57ObjectCode.SLCONS && o.Primitive == S57GeometricPrimitive.Line && !HasAttribute(o, "CATSLC")));
            if (edge is not { } shared) continue;
            findings.Add(rule.Finding(doc, $"{Describe(dyke)} meets the water on edge {shared.Name.RecordId}, which no line SLCONS without CATSLC shares.", FeatureId(dyke), At(doc, cell, dyke)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1623</c> (E, §3.4): the supports of a <c>BRIDGE</c> over a
    /// <c>DEPARE</c> or <c>DRGARE</c> are <c>PYLONS</c> with <c>CATPYL</c> 4
    /// (bridge pylon or tower) or 5 (bridge pier) (S-57 UOC §4.8.10).
    /// </summary>
    /// <remarks>
    /// A cell can't show whether a bridge has supports it doesn't encode, so
    /// the check looks at the <c>PYLONS</c> that touch the bridge and reports
    /// one with another <c>CATPYL</c>. Producers often leave piers out (on
    /// the NOAA ENC corpus most bridges over water have no <c>PYLONS</c>).
    /// </remarks>
    public static IValidationRule<S57Document> BridgeSupportsArePylons { get; } = Rule("1623", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var water = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode is S57ObjectCode.DEPARE or S57ObjectCode.DRGARE && f.Primitive == S57GeometricPrimitive.Area));
        var supports = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.PYLONS && S58Cell.Number(f, "CATPYL") is not (4 or 5)));
        var findings = new List<ValidationFinding>();
        foreach (var bridge in doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.BRIDGE && f.Primitive != S57GeometricPrimitive.Point))
        {
            if (cell.ValidGeometry(bridge) is not { } g) continue;
            if (!water.Query(g.EnvelopeInternal).Any(w => Interior(cell, w.Feature, w.Geometry)?.Intersects(g) == true)) continue;
            var support = supports.Query(Expand(g.EnvelopeInternal)).FirstOrDefault(s => s.Geometry.IsWithinDistance(g, 1));
            if (support.Feature is null) continue;
            findings.Add(rule.Finding(doc, $"{Describe(bridge)} crosses water and rests on {Describe(support.Feature)}, which isn't a bridge pylon or pier (CATPYL 4 or 5).", FeatureId(bridge), At(doc, cell, support.Feature)));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1637</c> (E, §3.4): an area <c>PYLONS</c> that dries
    /// (<c>WATLEV</c> 1, 2 or 6) lies on land (S-57 UOC §4.8.18).
    /// </summary>
    public static IValidationRule<S57Document> DryPylonOnLand { get; } = OnLandRule("1637",
        f => f.ObjectCode == S57ObjectCode.PYLONS && f.Primitive == S57GeometricPrimitive.Area && S58Cell.Number(f, "WATLEV") is 1 or 2 or 6);

    /// <summary>
    /// <c>S58-1797</c> (E, §3.4): no feature uses an encoding ECDIS doesn't
    /// display: a point BRIDGE, GRIDRN, PIPSOL, RAPIDS, ROADWY, RUNWAY, TUNNEL
    /// or WATFAL; a point DAMCON that isn't a dam (CATDAM ≠ 3); a point PRDARE
    /// without CATPRA; an area SLOGRD without CATSLO, or with CATSLO 1–5 or 7
    /// and not radar conspicuous (CONRAD ≠ 1) (S-57 UOC §4).
    /// </summary>
    public static IValidationRule<S57Document> EncodingsEcdisDisplays { get; } = Rule("1797", (doc, rule) =>
        doc.FeatureRecords.Where(NotDisplayed)
            .Select(f => rule.Finding(doc, f.Primitive switch
            {
                S57GeometricPrimitive.Point => $"{Describe(f)} is a point encoding that ECDIS doesn't display.",
                S57GeometricPrimitive.Line => $"{Describe(f)} is a line encoding that ECDIS doesn't display.",
                _ => $"{Describe(f)} is an area encoding that ECDIS doesn't display.",
            }, FeatureId(f), At(doc, S58Cell.For(doc), f))));

    /// <summary>The §3.4 Error rules on S-57 UOC §4, in check order.</summary>
    private static IValidationRule<S57Document>[] FeatureErrorRules =>
    [
        .. ProhibitedAttributeRules,
        LandIsBounded,
        ShorelineNotOnInlandWater,
        ShorelineAreaOnGroup1,
        WetShorelineAreaInWater,
        DryDockOnLand,
        GateDatumWithClearance,
        GateOnGroup1,
        DryMooringOnLand,
        RiverIsNotSeaArea,
        IceOnGroup1,
        CanalTunnelWithoutClearances,
        DykeOnLand,
        DykeShoreline,
        BridgeSupportsArePylons,
        DryPylonOnLand,
        EncodingsEcdisDisplays,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    private static IValidationRule<S57Document> ProhibitedAttributeRule(string checkId, string objectClass, string[] attributes, string clause)
    {
        var code = S57ObjectCatalogue.Iho.GetObjectClass(objectClass)?.Code;
        return Rule(checkId, (doc, rule) =>
            doc.FeatureRecords.Where(f => (int)f.ObjectCode == code)
                .SelectMany(f => attributes.Where(a => HasAttribute(f, a))
                    .Select(a => rule.AttributeFinding(doc, f, a, $"{Describe(f)} has {a}, which S-57 UOC §{clause} doesn't allow on {objectClass}."))));
    }

    private static S57SpatialPointer? FirstPointer(S57FeatureRecord f, Func<S57SpatialPointer, bool> match)
    {
        foreach (var p in f.SpatialPointers)
        {
            if (match(p)) return p;
        }
        return null;
    }

    private static bool BoundsLand(S57FeatureRecord f) => f.Primitive switch
    {
        S57GeometricPrimitive.Line when LandBoundaryLines.Contains(f.ObjectCode) => true,
        S57GeometricPrimitive.Area when LandBoundaryAreas.Contains(f.ObjectCode) => true,
        _ => DryingBoundaries.Contains(f.ObjectCode) && S58Cell.Number(f, "WATLEV") is 1 or 2 or 6,
    };

    // Whether the areas of the classes cover a geometry, allowing one unit
    // (the 1/COMF tolerance): one area alone, or the union of the areas
    // near it.
    private static bool CoveredBy(S58Cell cell, Geometry g, S57ObjectCode[] classes)
    {
        var index = cell.Memo($"class-index:{string.Join(",", classes.Select(c => (int)c))}", () =>
            Index(cell, cell.Document.FeatureRecords.Where(f => classes.Contains(f.ObjectCode) && f.Primitive == S57GeometricPrimitive.Area)));
        var candidates = index.Query(Expand(g.EnvelopeInternal));
        if (candidates.Count == 0) return false;
        if (candidates.Any(c => Cover(cell, c.Feature, c.Geometry).Covers(g))) return true;
        return Union(candidates.Select(c => c.Geometry)) is { } union && union.Buffer(1).Covers(g);
    }

    private static IValidationRule<S57Document> CoveredByRule(string checkId, Func<S57FeatureRecord, bool> select, S57ObjectCode[] classes)
        => Rule(checkId, (doc, rule) =>
        {
            var cell = S58Cell.For(doc);
            return doc.FeatureRecords.Where(select)
                .Where(f => cell.ValidGeometry(f) is { } g && !CoveredBy(cell, g, classes))
                .Select(f => rule.Finding(doc, classes.Length == 1
                    ? (ValidationMessage)$"{Describe(f)} isn't covered by {ClassName(classes[0])} areas."
                    : $"{Describe(f)} isn't covered by areas of these classes: {string.Join(", ", classes.Select(ClassName))}.", FeatureId(f), At(doc, cell, f)));
        });

    // Check 1797: the encodings S-57 UOC §4 says ECDIS doesn't display.
    private static bool NotDisplayed(S57FeatureRecord f) => (f.ObjectCode, f.Primitive) switch
    {
        (S57ObjectCode.BRIDGE or S57ObjectCode.GRIDRN or S57ObjectCode.PIPSOL or S57ObjectCode.RAPIDS or S57ObjectCode.ROADWY
            or S57ObjectCode.RUNWAY or S57ObjectCode.TUNNEL or S57ObjectCode.WATFAL, S57GeometricPrimitive.Point) => true,
        (S57ObjectCode.DAMCON, S57GeometricPrimitive.Point) => S58Cell.Number(f, "CATDAM") != 3,
        (S57ObjectCode.PRDARE, S57GeometricPrimitive.Point) => !HasAttribute(f, "CATPRA"),
        (S57ObjectCode.SLOGRD, S57GeometricPrimitive.Area) => S58Cell.Number(f, "CATSLO") is not { } catslo
            || (catslo is 1 or 2 or 3 or 4 or 5 or 7 && S58Cell.Number(f, "CONRAD") != 1),
        _ => false,
    };
}
