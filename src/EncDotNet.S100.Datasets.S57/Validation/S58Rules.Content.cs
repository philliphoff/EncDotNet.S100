using System.Globalization;
using System.Text.RegularExpressions;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 Critical checks of §3.2 (ENC Product Specification) and §3.4
// (Use of the Object Catalogue) that can be run on the parsed cell. 536 and
// 540b are in S58Rules.Updates.cs, 548a and 555a in
// S58Rules.CellStructure.cs; 547 needs the
// object catalogue's attribute sets per class; 1518a and 1518b need the S-62
// agency list.
public static partial class S58Rules
{
    // The tables come first: the rule properties below are built from them
    // in the order they appear.

    private static readonly string[] DateAttributes = ["DATSTA", "DATEND", "PERSTA", "PEREND"];

    // Skin of the earth: these classes when they are areas (S-57 ENC PS §3.10.1).
    private static readonly HashSet<S57ObjectCode> SkinOfTheEarthClasses =
    [
        S57ObjectCode.DEPARE, S57ObjectCode.DRGARE, S57ObjectCode.FLODOC, S57ObjectCode.HULKES,
        S57ObjectCode.LNDARE, S57ObjectCode.PONTON, S57ObjectCode.UNSARE,
    ];

    // Aid-to-navigation equipment (S-57 UOC §12.1.2); DAYMAR is left out by check 1775.
    private static readonly HashSet<S57ObjectCode> EquipmentClasses =
    [
        S57ObjectCode.FOGSIG, S57ObjectCode.LIGHTS, S57ObjectCode.RADSTA, S57ObjectCode.RDOSTA,
        S57ObjectCode.RETRFL, S57ObjectCode.RTPBCN, S57ObjectCode.TOPMAR,
    ];

    private static readonly HashSet<int> ProhibitedClassCodes =
    [
        .. new[] { "CANBNK", "LAKSHR", "RIVBNK", "SQUARE", "M_HDAT", "M_PROD", "M_UNIT", "C_STAC", "$AREAS", "$LINES", "$CSYMB", "$COMPS", "$TEXTS" }
            .Select(a => S57ObjectCatalogue.Iho.TryGetObjectClass(a, out var c) ? c.Code : -1)
            .Where(c => c >= 0),
    ];

    private static readonly HashSet<int> ProhibitedAttributeCodes =
    [
        .. new[] { "DUNITS", "HUNITS", "PUNITS", "RECDAT", "RECIND", "SCAMAX", "CATQUA" }
            .Select(a => S57ObjectCatalogue.Iho.TryGetAttribute(a, out var d) ? d.Code : -1)
            .Where(c => c >= 0),
    ];

    // Coded strings whose one value is a comma list by definition (S-57
    // Appendix A Ch. 2): SORIND (four parts) and RADWAL (wavelength-band pairs).
    private static readonly HashSet<int> ListCodedStrings =
    [
        .. new[] { "SORIND", "RADWAL" }
            .Select(a => S57ObjectCatalogue.Iho.TryGetAttribute(a, out var d) ? d.Code : -1)
            .Where(c => c >= 0),
    ];

    // Check 507's mandatory attributes that aren't list or enumerated
    // attributes, so the check 2000 table doesn't mark them (S-57 ENC PS
    // §3.5.2; Supplement No. 3 Ch. 4 §3.5.2.1). The rows are the non-enumerated
    // attributes the IHO report for check 507's test cell (AA400002) lists as
    // missing. Applies() holds the conditions (lights, bridges and overhead
    // clearances, soundings on dry objects).
    private static readonly (string ObjectClass, string[] Attributes)[] NonEnumeratedMandatory =
    [
        ("ARCSLN", ["NATION"]),
        ("ASLXIS", ["NATION"]),
        ("BERTHS", ["OBJNAM"]),
        ("BRIDGE", ["VERCLR", "VERCCL"]),
        ("CBLOHD", ["VERCSA"]),
        ("CONVYR", ["VERCLR"]),
        ("CONZNE", ["NATION"]),
        ("COSARE", ["NATION"]),
        ("CURENT", ["CURVEL", "ORIENT"]),
        ("CUSZNE", ["NATION"]),
        ("DEPARE", ["DRVAL1", "DRVAL2"]),
        ("DEPCNT", ["VALDCO"]),
        ("DRGARE", ["DRVAL1"]),
        ("DWRTCL", ["ORIENT"]),
        ("DWRTPT", ["DRVAL1", "ORIENT"]),
        ("EXEZNE", ["NATION"]),
        ("FSHZNE", ["NATION"]),
        ("GATCON", ["HORCLR"]),
        ("LIGHTS", ["ORIENT", "SECTR1", "SECTR2", "SIGGRP", "SIGPER"]),
        ("LNDELV", ["ELEVAT"]),
        ("LOCMAG", ["VALLMA"]),
        ("MAGVAR", ["RYRMGV", "VALACM", "VALMAG"]),
        ("MARCUL", ["VALSOU"]),
        ("M_CSCL", ["CSCALE"]),
        ("M_HOPA", ["SHIPAM"]),
        ("NAVLNE", ["ORIENT"]),
        ("NEWOBJ", ["CLSDEF", "CLSNAM"]),
        ("OBSTRN", ["VALSOU"]),
        ("PIPOHD", ["VERCLR"]),
        ("RADLNE", ["ORIENT"]),
        ("RCTLPT", ["ORIENT"]),
        ("RDOCAL", ["ORIENT"]),
        ("RECTRC", ["ORIENT"]),
        ("STSLNE", ["NATION"]),
        ("SWPARE", ["DRVAL1"]),
        ("TESARE", ["NATION"]),
        ("TSSLPT", ["ORIENT"]),
        ("TS_FEB", ["CURVEL", "ORIENT"]),
        ("TS_PAD", ["TS_TSP"]),
        ("TS_PNH", ["T_THDF"]),
        ("TS_PRH", ["T_VAHC"]),
        ("TS_TIS", ["TIMEND", "TIMSTA", "TS_TSV", "T_TINT"]),
        ("TWRTPT", ["ORIENT"]),
        ("T_HMON", ["T_VAHC"]),
        ("T_NHMN", ["T_THDF"]),
        ("T_TIMS", ["TIMEND", "TIMSTA", "T_HWLW"]),
        ("UWTROC", ["VALSOU"]),
    ];

    // Object classes that need one of several attributes, not all of them
    // (S-57 ENC PS §3.5.2). The check 2000 table marks each enumerated one on
    // its own. The groups are the ones the IHO report for check 507's test
    // cell (AA400002) lists as "A or B"; where there is one, the UOC clause
    // shows when one of them is left out.
    private static readonly Dictionary<string, string[]> MandatoryAlternatives = new()
    {
        ["CTNARE"] = ["INFORM", "TXTDSC"], // S-58 check 509
        ["LIGHTS"] = ["CATLIT", "LITCHR"], // UOC §12.8.1; see AppliesToLight
        ["LNDRGN"] = ["CATLND", "OBJNAM"], // UOC §4.7.1
        ["M_ACCY"] = ["HORACC", "POSACC", "SOUACC", "VERACC"],
        ["M_NSYS"] = ["MARSYS", "ORIENT"], // UOC §12.2
        ["PRCARE"] = ["INFORM", "TXTDSC"],
        ["RESARE"] = ["CATREA", "RESTRN"], // UOC §11.1; S-58 check 509
        ["SBDARE"] = ["NATSUR", "NATQUA"], // UOC §7.1
        ["SEAARE"] = ["CATSEA", "OBJNAM"], // UOC §8
        ["WRECKS"] = ["CATWRK", "VALSOU"], // UOC §6.2.1
    };

    // Every mandatory (object class, attribute) pair of check 507 by object
    // class code: the # and (#) rows of the check 2000 table, the
    // non-enumerated ones, and one attribute of each alternative group so
    // that its class is listed. Pairs the object catalogue doesn't know are
    // left out.
    private static readonly Dictionary<int, (string ObjectClass, string Attribute)[]> MandatoryByClass = S58Check2000.All
        .Where(r => r.Mandatory != S58MandatoryMarker.None)
        .Select(r => (Code: r.ObjectClassCode, r.ObjectClass, r.Attribute))
        .Concat(NonEnumeratedMandatory
            .SelectMany(r => r.Attributes.Select(a => (r.ObjectClass, Attribute: a)))
            .Where(r => S57ObjectCatalogue.Iho.TryGetAttribute(r.Attribute, out _))
            .Select(r => (Code: S57ObjectCatalogue.Iho.TryGetObjectClass(r.ObjectClass, out var c) ? c.Code : -1, r.ObjectClass, r.Attribute))
            .Where(r => r.Code >= 0))
        .Concat(MandatoryAlternatives
            .Select(r => (Code: S57ObjectCatalogue.Iho.TryGetObjectClass(r.Key, out var c) ? c.Code : -1, ObjectClass: r.Key, Attribute: r.Value[0]))
            .Where(r => r.Code >= 0))
        .GroupBy(r => r.Code)
        .ToDictionary(g => g.Key, g => g.Select(r => (r.ObjectClass, r.Attribute)).Distinct().ToArray());

    // CATBRG values for bridges that open: opening, swing, lifting, bascule
    // and draw bridges (S-57 Appendix A, Attribute CATBRG).
    private static readonly HashSet<string> OpeningBridgeCategories = ["2", "3", "4", "5", "7"];

    // S-57 Appendix B.1 Annex A §12.14.1.1: the virtual AtoN encodings.
    private const string VirtualAtonText = "TX('V-AIS',3,2,2,'15110',2,0,CHMGD,11)";

    private static readonly HashSet<(string?, string?, string?)> NewObjectCombinations =
    [
        ("A Virtual object which indicates navigable water lies northwards", "Virtual AtoN, North Cardinal", $"SY(BRTHNO01);SY(BCNCAR01);{VirtualAtonText}"),
        ("A Virtual object which indicates navigable water lies eastwards", "Virtual AtoN, East Cardinal", $"SY(BRTHNO01);SY(BCNCAR02);{VirtualAtonText}"),
        ("A Virtual object which indicates navigable water lies southwards", "Virtual AtoN, South Cardinal", $"SY(BRTHNO01);SY(BCNCAR03);{VirtualAtonText}"),
        ("A Virtual object which indicates navigable water lies westwards", "Virtual AtoN, West Cardinal", $"SY(BRTHNO01);SY(BCNCAR04);{VirtualAtonText}"),
        ("A Virtual object marking the port side of a channel", "Virtual AtoN, Port Lateral", $"SY(BRTHNO01);SY(BOYLAT24);{VirtualAtonText}"),
        ("A Virtual object marking the starboard side of a channel", "Virtual AtoN, Starboard Lateral", $"SY(BRTHNO01);SY(BOYLAT13);{VirtualAtonText}"),
        ("A Virtual object marking the port side of a channel", "Virtual AtoN, Port Lateral", $"SY(BRTHNO01);SY(BOYLAT23);{VirtualAtonText}"),
        ("A Virtual object marking the starboard side of a channel", "Virtual AtoN, Starboard Lateral", $"SY(BRTHNO01);SY(BOYLAT14);{VirtualAtonText}"),
        ("A Virtual object marking an isolated danger", "Virtual AtoN, Isolated Danger", $"SY(BRTHNO01);SY(BCNISD21);{VirtualAtonText}"),
        ("A Virtual object marking safe water", "Virtual AtoN, Safe Water", $"SY(BRTHNO01);SY(BOYSAW12);{VirtualAtonText}"),
        ("A Virtual object used to mark an area or feature referred to in nautical documents", "Virtual AtoN, Special Purpose", $"SY(BRTHNO01);SY(BOYSPP11);{VirtualAtonText}"),
        ("A Virtual object marking a wreck", "Virtual AtoN, Wreck Marking", $"SY(BRTHNO01);SY(BOYSPP11);{VirtualAtonText}"),
    ];

    // ── Coverage (S-57 ENC PS §2.2, §3.4) ───────────────────────────────

    /// <summary><c>S58-500</c> (C): a feature lies inside the M_COVR with CATCOV = 1 (S-57 ENC PS §2.2).</summary>
    public static IValidationRule<S57Document> FeaturesInsideCoverage { get; } = Rule("500", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        if (Coverage(cell, 1) is not { } coverage) return [];
        var prepared = PreparedGeometryFactory.Prepare(coverage.Buffer(1));
        return GeoFeatures(doc)
            .Where(f => cell.ValidGeometry(f) is { } g && !prepared.Covers(g))
            .Select(f => rule.Finding(doc, $"{Describe(f)} lies outside the data coverage (M_COVR with CATCOV = 1).", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary>
    /// <c>S58-544</c> (C): no feature overlaps, crosses or lies within an
    /// M_COVR with CATCOV = 2, no coverage available (S-57 ENC PS §2.2).
    /// </summary>
    public static IValidationRule<S57Document> NoFeaturesInNoCoverage { get; } = Rule("544", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        if (Coverage(cell, 2) is not { } empty) return [];
        var interior = PreparedGeometryFactory.Prepare(empty.Buffer(-1));
        if (interior.Geometry.IsEmpty) return [];
        return GeoFeatures(doc)
            .Where(f => cell.ValidGeometry(f) is { } g && interior.Intersects(g))
            .Select(f => rule.Finding(doc, $"{Describe(f)} lies in an area of no coverage (M_COVR with CATCOV = 2).", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary><c>S58-548b</c> (C): M_COVR objects don't overlap (S-57 ENC PS §3.4).</summary>
    public static IValidationRule<S57Document> CoverageDoesNotOverlap { get; } = Rule("548b", (doc, rule) =>
        Overlapping(doc, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.M_COVR && f.Primitive == S57GeometricPrimitive.Area), union: null)
            .Select(p => rule.Finding(doc, $"{Describe(p.A)} overlaps {Describe(p.B)}.", FeatureId(p.A), At(doc, S58Cell.For(doc), p.A))));

    // ── Skin of the earth (S-57 ENC PS §3.10) ───────────────────────────

    /// <summary><c>S58-518a</c> (C): a skin-of-the-earth area is Group 1 (S-57 ENC PS §3.10.1).</summary>
    public static IValidationRule<S57Document> SkinOfTheEarthGroup1 { get; } = Rule("518a", (doc, rule) =>
        doc.FeatureRecords.Where(f => IsSkinOfTheEarth(f) && f.Group != 1)
            .Select(f => rule.Finding(doc, $"{Describe(f)} is a skin-of-the-earth area with GRUP {f.Group}; it must be 1.", FeatureId(f))));

    /// <summary><c>S58-518b</c> (C): any other feature is Group 2 (S-57 ENC PS §3.10.2).</summary>
    public static IValidationRule<S57Document> OtherFeaturesGroup2 { get; } = Rule("518b", (doc, rule) =>
        doc.FeatureRecords.Where(f => !IsSkinOfTheEarth(f) && f.Group != 2)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has GRUP {f.Group}; only skin-of-the-earth areas are Group 1, and everything else is 2.", FeatureId(f))));

    /// <summary>
    /// <c>S58-519a</c> (C): the skin-of-the-earth areas cover exactly the
    /// M_COVR with CATCOV = 1 (S-57 ENC PS §3.10.1).
    /// </summary>
    public static IValidationRule<S57Document> SkinOfTheEarthMatchesCoverage { get; } = Rule("519a", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        if (Coverage(cell, 1) is not { } coverage) return [];
        if (SkinOfTheEarth(cell) is not { } skin)
            return [rule.Finding(doc, $"The cell has data coverage (M_COVR with CATCOV = 1) but no skin-of-the-earth areas.")];
        var findings = new List<ValidationFinding>();
        if (Remainder(coverage, skin) is { } gap)
            findings.Add(rule.Finding(doc, $"Part of the data coverage (M_COVR with CATCOV = 1) has no skin-of-the-earth area.", point: Position(doc, gap)));
        if (Remainder(skin, coverage) is { } spill)
            findings.Add(rule.Finding(doc, $"Skin-of-the-earth areas reach outside the data coverage (M_COVR with CATCOV = 1).", point: Position(doc, spill)));
        return findings;
    });

    /// <summary><c>S58-519b</c> (C): skin-of-the-earth areas don't overlap (S-57 ENC PS §3.10.1).</summary>
    public static IValidationRule<S57Document> SkinOfTheEarthDoesNotOverlap { get; } = Rule("519b", (doc, rule) =>
        Overlapping(doc, doc.FeatureRecords.Where(IsSkinOfTheEarth), SkinOfTheEarth(S58Cell.For(doc)))
            .Select(p => rule.Finding(doc, $"{Describe(p.A)} overlaps {Describe(p.B)}; skin-of-the-earth areas must not overlap.", FeatureId(p.A), At(doc, S58Cell.For(doc), p.A))));

    /// <summary>
    /// <c>S58-553</c> (C): a Group 1 feature has no known DATSTA, DATEND,
    /// PERSTA or PEREND (S-57 ENC PS §3.10.1).
    /// </summary>
    public static IValidationRule<S57Document> NoDatesOnGroup1 { get; } = Rule("553", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.Group == 1)
            .SelectMany(f => DateAttributes.Where(a => S58Cell.Attribute(f, a) is not null)
                .Select(a => rule.Finding(doc, $"{Describe(f)} is Group 1 and has {a}.", FeatureId(f)))));

    /// <summary>
    /// <c>S58-554</c> (C): an edge on the limit of the data coverage (used by
    /// one M_COVR with CATCOV = 1) is used by only one Group 1 feature (S-57
    /// ENC PS §3.10.1).
    /// </summary>
    public static IValidationRule<S57Document> CoverageEdgesUsedOnceBySkin { get; } = Rule("554", (doc, rule) =>
    {
        var coverageUse = new Dictionary<(int, int), int>();
        foreach (var f in doc.FeatureRecords.Where(f => IsCoverage(f, 1)))
        {
            foreach (var p in f.SpatialPointers) coverageUse[S58Cell.Key(p.Name)] = coverageUse.GetValueOrDefault(S58Cell.Key(p.Name)) + 1;
        }
        var skinUse = new Dictionary<(int, int), int>();
        foreach (var f in doc.FeatureRecords.Where(f => f.Group == 1))
        {
            foreach (var key in f.SpatialPointers.Select(p => S58Cell.Key(p.Name)).Distinct())
                skinUse[key] = skinUse.GetValueOrDefault(key) + 1;
        }
        return coverageUse.Where(e => e.Value == 1 && skinUse.GetValueOrDefault(e.Key) > 1)
            .OrderBy(e => e.Key)
            .Select(e => rule.Finding(doc, $"Edge {e.Key.Item2} is on the limit of the data coverage and is used by {skinUse[e.Key]} Group 1 features.",
                point: Position(doc, S58Cell.For(doc).Edges.TryGetValue(e.Key, out var edge) ? edge.Coordinates[edge.Coordinates.Length / 2] : null)));
    });

    // ── Objects and attributes (S-57 ENC PS §3.1–§3.5) ──────────────────

    /// <summary>
    /// <c>S58-504</c> (C): the cell has none of the object classes the ENC
    /// product specification prohibits (S-57 ENC PS §3.2).
    /// </summary>
    public static IValidationRule<S57Document> ProhibitedObjectClasses { get; } = Rule("504", (doc, rule) =>
        doc.FeatureRecords.Where(f => ProhibitedClassCodes.Contains((int)f.ObjectCode))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is an object class an ENC must not use.", FeatureId(f))));

    /// <summary>
    /// <c>S58-507</c> (C): a feature has the attributes S-57 ENC PS §3.5.2
    /// (Supplement No. 3 Ch. 4 §3.5.2.1) makes mandatory for its object class:
    /// the list and enumerated ones the check 2000 table marks <c>#</c> and
    /// <c>(#)</c>, and the others (such as DRVAL1 on DEPARE, VALSOU on OBSTRN
    /// or NATION on EXEZNE).
    /// </summary>
    /// <remarks>
    /// Some markers are conditional. CTNARE, LNDRGN, M_ACCY, M_NSYS, PRCARE,
    /// RESARE, SBDARE, SEAARE and WRECKS need one of several attributes. An
    /// air obstruction or fog detector light needs CATLIT, and any other light
    /// COLOUR and LITCHR (S-57 UOC §12.8.1), and SIGGRP and SIGPER unless it
    /// is fixed. A directional or moiré effect light needs ORIENT, and a light
    /// with one sector limit the other. CATBRG is only required on a BRIDGE
    /// over a DEPARE or DRGARE (S-57 UOC §4.8.10), and then VERCLR on a fixed
    /// bridge and VERCCL on one that opens; the clearances of CBLOHD, CONVYR
    /// and PIPOHD are only required over those areas too. VALSOU isn't
    /// required on an object that is partly submerged at high water or always
    /// dry (WATLEV 1 or 2). COLPAT is required when COLOUR has more than one
    /// value (S-57 UOC §2.4). An attribute encoded with no value is present.
    /// The non-enumerated attributes and the conditions match the IHO report
    /// for check 507's test cell (AA400002).
    /// </remarks>
    public static IValidationRule<S57Document> MandatoryAttributes { get; } = Rule("507", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        return doc.FeatureRecords.SelectMany(f => MissingMandatory(cell, f)
            .Select(missing => rule.AttributeFinding(doc, f, missing.Attribute, missing.Message)));
    });

    /// <summary>
    /// <c>S58-511</c> (C): no feature has DUNITS, HUNITS, PUNITS, RECDAT,
    /// RECIND, SCAMAX or CATQUA (S-57 ENC PS §3.5.3).
    /// </summary>
    public static IValidationRule<S57Document> ProhibitedAttributes { get; } = Rule("511", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => f.Attributes
            .Where(a => ProhibitedAttributeCodes.Contains(a.AttributeCode))
            .Select(a => rule.AttributeFinding(doc, f, AttributeName(a.AttributeCode), $"{Describe(f)} has {AttributeName(a.AttributeCode)}, which an ENC must not use."))));

    /// <summary>
    /// <c>S58-545</c> (C): every feature's object class is in the IHO object
    /// catalogue (S-57 ENC PS §3.2).
    /// </summary>
    public static IValidationRule<S57Document> KnownObjectClasses { get; } = Rule("545", (doc, rule) =>
        doc.FeatureRecords.Where(f => !S57ObjectCatalogue.Iho.TryGetObjectClass((int)f.ObjectCode, out _))
            .Select(f => rule.Finding(doc, $"Feature RCID {f.RecordName.RecordId} has object class code {(int)f.ObjectCode}, which isn't in the object catalogue.", FeatureId(f))));

    /// <summary>
    /// <c>S58-546</c> (C): every attribute code is in the IHO object catalogue
    /// (S-57 ENC PS §3.2).
    /// </summary>
    public static IValidationRule<S57Document> KnownAttributes { get; } = Rule("546", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => f.Attributes.Concat(f.NationalAttributes)
            .Where(a => !S57ObjectCatalogue.Iho.TryGetAttribute(a.AttributeCode, out _))
            .Select(a => rule.AttributeFinding(doc, f, AttributeName(a.AttributeCode), $"{Describe(f)} has attribute code {a.AttributeCode}, which isn't in the object catalogue."))));

    /// <summary><c>S58-551a</c> (C): no attribute value has a C0 control character (S-57 ENC PS §3.5.5; S-57 Part 3 Annex B).</summary>
    public static IValidationRule<S57Document> NoControlCharacters { get; } = Rule("551a", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => f.Attributes.Concat(f.NationalAttributes)
            .Where(a => a.Value is { } v && v.Any(c => c < 0x20))
            .Select(a => rule.Finding(doc, $"{Describe(f)} has a control character in {AttributeName(a.AttributeCode)}.", FeatureId(f)))));

    /// <summary>
    /// <c>S58-560a</c> (C): features that share a FOID have the same object
    /// class and attribute values (S-57 ENC PS §3.1).
    /// </summary>
    public static IValidationRule<S57Document> SharedFoidSameEncoding { get; } = Rule("560a", (doc, rule) =>
        SharedFoids(doc)
            .Where(g => g.Select(Encoding).Distinct().Count() > 1)
            .Select(g => rule.Finding(doc, $"{g.Count()} features share FOID {g.Key} but differ in object class or attribute values ({string.Join(", ", g.Select(Describe))}).", g.Key.ToString())));

    /// <summary>
    /// <c>S58-560b</c> (C): features that share a FOID aren't points and have
    /// the same geometric primitive (S-57 ENC PS §3.1).
    /// </summary>
    public static IValidationRule<S57Document> SharedFoidSamePrimitive { get; } = Rule("560b", (doc, rule) =>
        SharedFoids(doc)
            .Where(g => g.Any(f => f.Primitive == S57GeometricPrimitive.Point) || g.Select(f => f.Primitive).Distinct().Count() > 1)
            .Select(g => rule.Finding(doc, $"{g.Count()} features share FOID {g.Key}, and they are points or have different primitives (PRIM {string.Join(", ", g.Select(f => (int)f.Primitive))}).", g.Key.ToString())));

    /// <summary>
    /// <c>S58-566</c> (C): a NEWOBJ has one of the CLSDEF, CLSNAM and SYMINS
    /// combinations of S-57 Appendix B.1 Annex A §12.14.1.1.
    /// </summary>
    public static IValidationRule<S57Document> NewObjectEncoding { get; } = Rule("566", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.NEWOBJ)
            .Where(f => !NewObjectCombinations.Contains((Text(f, "CLSDEF"), Text(f, "CLSNAM"), Text(f, "SYMINS"))))
            .Select(f => rule.Finding(doc, $"{Describe(f)} doesn't have one of the CLSDEF, CLSNAM and SYMINS combinations for a virtual AtoN.", FeatureId(f), At(doc, S58Cell.For(doc), f))));

    // ── Data set (S-57 ENC PS §5, §6) ───────────────────────────────────

    /// <summary>
    /// <c>S58-531</c> (C): the file name is <c>CCPXXXXX.EEE</c>: a two-character
    /// producer code, a navigational purpose 1–6, five characters, and a
    /// three-digit extension (S-57 ENC PS §5.6.3).
    /// </summary>
    public static IValidationRule<S57Document> DataSetFileName { get; } = Rule("531", (doc, rule) =>
    {
        var name = doc.DataSetIdentification?.DataSetName?.Trim();
        if (string.IsNullOrEmpty(name)) return [];
        return FileNamePattern().IsMatch(name)
            ? []
            : [rule.Finding(doc, $"Data set name '{name}' isn't of the form CCPXXXXX.EEE.")];
    });

    /// <summary><c>S58-533</c> (C): an update (EXPP = R) has no DSID UADT (S-57 ENC PS §5.7).</summary>
    public static IValidationRule<S57Document> NoUpdateApplicationDateOnRevision { get; } = Rule("533", (doc, rule) =>
        doc.DataSetIdentification is { ExchangePurpose: (int)S57ExchangePurpose.Revision } dsid
            && !string.IsNullOrWhiteSpace(dsid.UpdateApplicationDate)
                ? [rule.Finding(doc, $"The update has DSID UADT {dsid.UpdateApplicationDate.Trim()}; only a base cell or new edition gives one.")]
                : []);

    /// <summary>
    /// <c>S58-534</c> (C): a cell cancellation (EDTN = 0) holds nothing but
    /// the DSID field (S-57 ENC PS §5.7).
    /// </summary>
    public static IValidationRule<S57Document> CancellationHoldsOnlyDsid { get; } = Rule("534", (doc, rule) =>
        doc.DataSetIdentification?.EditionNumber?.Trim() == "0"
            && (doc.DataSetParameters is not null || doc.FeatureRecords.Count > 0 || doc.VectorRecords.Count > 0)
                ? [rule.Finding(doc, $"The cell is cancelled (EDTN 0) but holds {doc.FeatureRecords.Count} feature and {doc.VectorRecords.Count} vector records.")]
                : []);

    /// <summary><c>S58-575</c> (C): DSSI DSTR is 2, chain-node (S-57 ENC PS §6.3.2.2, §6.4.2.2).</summary>
    public static IValidationRule<S57Document> ChainNodeStructure { get; } = Rule("575", (doc, rule) =>
        doc.DataSetIdentification is { } dsid && dsid.DataStructure != (int)S57DataStructure.ChainNode
            ? [rule.Finding(doc, $"DSSI DSTR is {dsid.DataStructure}; it must be 2 (chain-node).")]
            : []);

    /// <summary><c>S58-1792</c> (C): the cell doesn't cross the 180° meridian (S-57 UOC §2.1.8.2).</summary>
    public static IValidationRule<S57Document> DoesNotCrossAntimeridian { get; } = Rule("1792", (doc, rule) =>
    {
        var comf = doc.CoordinateMultiplicationFactor > 0 ? doc.CoordinateMultiplicationFactor : 10_000_000;
        var limit = 180.0 * comf;
        var cell = S58Cell.For(doc);
        var outside = cell.Nodes.Values.Concat(cell.Edges.Values.SelectMany(e => e.Coordinates)).FirstOrDefault(c => Math.Abs(c.X) > limit);
        var at = outside ?? cell.Edges.Values
            .SelectMany(e => e.Coordinates.Zip(e.Coordinates.Skip(1)))
            .Where(s => Math.Abs(s.First.X - s.Second.X) > limit)
            .Select(s => s.First)
            .FirstOrDefault();
        return at is null ? [] : [rule.Finding(doc, $"The cell crosses the 180° meridian.", point: Position(doc, at))];
    });

    // ── Attribute encoding (S-57 UOC §2.1, §2.2) ────────────────────────

    /// <summary>
    /// <c>S58-1515a</c> (C): DATSTA, DATEND, PERSTA and PEREND use the date
    /// formats of S-57 Appendix B.1 Annex A: CCYYMMDD, CCYYMM, CCYY, --MMDD or
    /// --MM (S-57 UOC §2.1.5).
    /// </summary>
    public static IValidationRule<S57Document> DateFormats { get; } = Rule("1515a", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => DateAttributes
            .Select(a => (Attribute: a, Value: S58Cell.Attribute(f, a)))
            .Where(a => a.Value is { } v && !IsDate(v))
            .Select(a => rule.Finding(doc, $"{Describe(f)} has {a.Attribute} '{a.Value}', which isn't an S-57 date.", FeatureId(f)))));

    /// <summary><c>S58-1554a</c> (C): a Group 1 feature has no SCAMIN (S-57 UOC §2.2.7).</summary>
    public static IValidationRule<S57Document> NoScaminOnGroup1 { get; } = Rule("1554a", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.Group == 1 && HasAttribute(f, "SCAMIN"))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is Group 1 and has SCAMIN.", FeatureId(f))));

    /// <summary><c>S58-1554b</c> (C): a meta object has no SCAMIN (S-57 UOC §2.2.7).</summary>
    public static IValidationRule<S57Document> NoScaminOnMeta { get; } = Rule("1554b", (doc, rule) =>
        doc.FeatureRecords.Where(f => IsMeta(f) && HasAttribute(f, "SCAMIN"))
            .Select(f => rule.Finding(doc, $"{Describe(f)} is a meta object and has SCAMIN.", FeatureId(f))));

    /// <summary>
    /// <c>S58-1679</c> (C): an enumerated, float, integer or coded-string
    /// attribute has one value (S-57 Appendix A Ch. 2 §2.1).
    /// </summary>
    /// <remarks>
    /// SORIND and RADWAL are coded strings whose one value is itself a comma
    /// list (S-57 Appendix A Ch. 2), so they aren't checked.
    /// </remarks>
    public static IValidationRule<S57Document> SingleValuedAttributes { get; } = Rule("1679", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => f.Attributes
            .Where(a => a.Value is { } v && v.Contains(',') && !ListCodedStrings.Contains(a.AttributeCode)
                && S57ObjectCatalogue.Iho.TryGetAttribute(a.AttributeCode, out var d)
                && d.Type is S57AttributeType.Enumerated or S57AttributeType.Float or S57AttributeType.Integer or S57AttributeType.CodedString)
            .Select(a => rule.Finding(doc, $"{Describe(f)} has more than one value in {AttributeName(a.AttributeCode)} ('{a.Value}').", FeatureId(f)))));

    // ── Geometry against other objects (S-57 UOC §4–§12) ────────────────

    /// <summary><c>S58-1617</c> (C): an area DAMCON lies on LNDARE areas (S-57 UOC §4.8.5).</summary>
    public static IValidationRule<S57Document> DamOnLand { get; } = Rule("1617", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var land = Index(cell, doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.LNDARE && f.Primitive == S57GeometricPrimitive.Area));
        return doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.DAMCON && f.Primitive == S57GeometricPrimitive.Area)
            .Where(f => cell.ValidGeometry(f) is { } g && Remainder(g, Union(land.Query(g.EnvelopeInternal).Select(l => l.Geometry))) is not null)
            .Select(f => rule.Finding(doc, $"{Describe(f)} isn't covered by LNDARE.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary>
    /// <c>S58-1651</c> (C): a SWPARE doesn't overlap, contain or lie within a
    /// LNDARE, UNSARE, FLODOC, HULKES or PONTON area (S-57 UOC §5.6).
    /// </summary>
    public static IValidationRule<S57Document> SweptAreaOnWater { get; } = Rule("1651", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var dry = Index(cell, doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area
            && f.ObjectCode is S57ObjectCode.LNDARE or S57ObjectCode.UNSARE or S57ObjectCode.FLODOC or S57ObjectCode.HULKES or S57ObjectCode.PONTON));
        return doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.SWPARE)
            .SelectMany(f => cell.ValidGeometry(f) is { } g
                ? dry.Query(g.EnvelopeInternal).Where(d => InteriorsOverlap(g, d.Geometry)).Take(1)
                    .Select(d => rule.Finding(doc, $"{Describe(f)} overlaps {Describe(d.Feature)}.", FeatureId(f), At(doc, cell, f)))
                : []);
    });

    /// <summary>
    /// <c>S58-1726</c> (C): M_NSYS objects with a known MARSYS cover the data
    /// coverage (M_COVR with CATCOV = 1) (S-57 UOC §12.2).
    /// </summary>
    public static IValidationRule<S57Document> NavigationalSystemCoversData { get; } = Rule("1726", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        if (Coverage(cell, 1) is not { } coverage) return [];
        return Remainder(coverage, Union(MarkedSystems(doc).Select(cell.ValidGeometry))) is { } gap
            ? [rule.Finding(doc, $"Part of the data coverage has no M_NSYS with MARSYS.", point: Position(doc, gap))]
            : [];
    });

    /// <summary><c>S58-1727</c> (C): M_NSYS objects with a known MARSYS don't overlap (S-57 UOC §12.2).</summary>
    public static IValidationRule<S57Document> NavigationalSystemsDoNotOverlap { get; } = Rule("1727", (doc, rule) =>
        Overlapping(doc, MarkedSystems(doc), union: null)
            .Select(p => rule.Finding(doc, $"{Describe(p.A)} overlaps {Describe(p.B)}.", FeatureId(p.A), At(doc, S58Cell.For(doc), p.A))));

    /// <summary>
    /// <c>S58-1723</c> (C): the point objects that make up one aid to
    /// navigation (a master and its slaves) reference the same spatial object
    /// (S-57 UOC §12.1.2).
    /// </summary>
    public static IValidationRule<S57Document> AidPartsShareNode { get; } = Rule("1723", (doc, rule) =>
        MasterSlaves(doc)
            .Where(p => p.Master.Primitive == S57GeometricPrimitive.Point && p.Slave.Primitive == S57GeometricPrimitive.Point)
            .Where(p => !NodeKeys(p.Master).SetEquals(NodeKeys(p.Slave)))
            .Select(p => rule.Finding(doc, $"{Describe(p.Slave)} is part of {Describe(p.Master)} but references a different node.", FeatureId(p.Slave), At(doc, S58Cell.For(doc), p.Slave))));

    /// <summary>
    /// <c>S58-1775</c> (C): aid-to-navigation equipment (other than DAYMAR)
    /// in DEPARE, DRGARE or UNSARE has a structure as master or lies on a
    /// supporting object (S-57 UOC §12.1.2, §12.8.8).
    /// </summary>
    public static IValidationRule<S57Document> EquipmentSupported { get; } = Rule("1775", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var slaves = MasterSlaves(doc).Select(p => p.Slave).ToHashSet(ReferenceEqualityComparer.Instance);
        var water = Index(cell, doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area
            && f.ObjectCode is S57ObjectCode.DEPARE or S57ObjectCode.DRGARE or S57ObjectCode.UNSARE));
        var supports = Index(cell, doc.FeatureRecords.Where(IsEquipmentSupport));
        return doc.FeatureRecords.Where(f => EquipmentClasses.Contains(f.ObjectCode) && !slaves.Contains(f))
            .Where(f => cell.ValidGeometry(f) is { } g
                && water.Query(g.EnvelopeInternal).Any(w => w.Geometry.Covers(g))
                && !supports.Query(Expand(g.EnvelopeInternal)).Any(s => s.Geometry.IsWithinDistance(g, 1)))
            .Select(f => rule.Finding(doc, $"{Describe(f)} stands in the water with no structure as master and no supporting object.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary>
    /// <c>S58-1804</c> (C): an OBSTRN, UWTROC or WRECKS point doesn't lie on
    /// the edge of a DEPARE, DRGARE or UNSARE (S-57 UOC §6.1).
    /// </summary>
    public static IValidationRule<S57Document> HazardsOffDepthAreaEdges { get; } = Rule("1804", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var edges = new STRtree<(S57FeatureRecord Area, LineString Line)>();
        foreach (var area in doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Area
            && f.ObjectCode is S57ObjectCode.DEPARE or S57ObjectCode.DRGARE or S57ObjectCode.UNSARE))
        {
            foreach (var e in cell.DirectedEdges(area))
            {
                var line = S58Cell.Factory.CreateLineString(e.Edge.Coordinates);
                edges.Insert(line.EnvelopeInternal, (area, line));
            }
        }
        return doc.FeatureRecords.Where(f => f.Primitive == S57GeometricPrimitive.Point
                && f.ObjectCode is S57ObjectCode.OBSTRN or S57ObjectCode.UWTROC or S57ObjectCode.WRECKS)
            .SelectMany(f => cell.ValidGeometry(f) is { } g
                ? edges.Query(Expand(g.EnvelopeInternal)).Where(e => e.Line.Distance(g) < 0.5).Take(1)
                    .Select(e => rule.Finding(doc, $"{Describe(f)} lies on the edge of {Describe(e.Area)}.", FeatureId(f), At(doc, cell, f)))
                : []);
    });

    // ── Orientation (S-57 UOC §10) ──────────────────────────────────────

    /// <summary>
    /// <c>S58-1681</c> (C): a one-way RECTRC (TRAFIC 1, 2 or 3) with a known
    /// ORIENT runs within 5° of it (S-57 UOC §10.1.1).
    /// </summary>
    public static IValidationRule<S57Document> OneWayRecommendedTrackOrientation { get; } =
        OrientationRule("1681", S57ObjectCode.RECTRC, OneWay, reciprocal: false);

    /// <summary>
    /// <c>S58-1694</c> (C): a one-way DWRTCL (TRAFIC 1, 2 or 3) with a known
    /// ORIENT runs within 5° of it (S-57 UOC §10.2.2.2).
    /// </summary>
    public static IValidationRule<S57Document> OneWayDeepWaterRouteOrientation { get; } =
        OrientationRule("1694", S57ObjectCode.DWRTCL, OneWay, reciprocal: false);

    /// <summary>
    /// <c>S58-1696</c> (C): a one-way RCRTCL (TRAFIC 1, 2 or 3) with a known
    /// ORIENT runs within 5° of it (S-57 UOC §10.2.4).
    /// </summary>
    public static IValidationRule<S57Document> OneWayRecommendedRouteOrientation { get; } =
        OrientationRule("1696", S57ObjectCode.RCRTCL, OneWay, reciprocal: false);

    /// <summary>
    /// <c>S58-1789a</c> (C): a two-way (TRAFIC 4) DWRTCL, RECTRC or RCRTCL
    /// with a known ORIENT runs within 5° of it or its reciprocal (S-57 UOC,
    /// logical consistency).
    /// </summary>
    public static IValidationRule<S57Document> TwoWayRouteOrientation { get; } = Rule("1789a", (doc, rule) =>
        Misoriented(doc, f => f.ObjectCode is S57ObjectCode.DWRTCL or S57ObjectCode.RECTRC or S57ObjectCode.RCRTCL
                && f.Primitive == S57GeometricPrimitive.Line && S58Cell.Number(f, "TRAFIC") == 4, reciprocal: true)
            .Select(m => OrientationFinding(doc, rule, m)));

    /// <summary>
    /// <c>S58-1789b</c> (C): a NAVLNE with a known ORIENT runs within 5° of it
    /// or its reciprocal (S-57 UOC, logical consistency).
    /// </summary>
    public static IValidationRule<S57Document> NavigationLineOrientation { get; } = Rule("1789b", (doc, rule) =>
        Misoriented(doc, f => f.ObjectCode == S57ObjectCode.NAVLNE && f.Primitive == S57GeometricPrimitive.Line, reciprocal: true)
            .Select(m => OrientationFinding(doc, rule, m)));

    /// <summary>
    /// <c>S58-1683</c> (C): in a C_AGGR with one NAVLNE and one RECTRC, the
    /// RECTRC ORIENT is within 3° of the NAVLNE ORIENT or its reciprocal
    /// (S-57 UOC §10.1.2).
    /// </summary>
    public static IValidationRule<S57Document> AggregatedTrackOrientation { get; } = Rule("1683", (doc, rule) =>
    {
        var byFoid = ByFoid(doc);
        return doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.C_AGGR).SelectMany(aggregate =>
        {
            var members = aggregate.FeaturePointers.Select(p => byFoid.GetValueOrDefault(Foid(p.Name))).OfType<S57FeatureRecord>().ToList();
            var lines = members.Where(m => m.ObjectCode == S57ObjectCode.NAVLNE).ToList();
            var tracks = members.Where(m => m.ObjectCode == S57ObjectCode.RECTRC).ToList();
            if (lines.Count != 1 || tracks.Count != 1) return [];
            if (S58Cell.Number(lines[0], "ORIENT") is not { } line || S58Cell.Number(tracks[0], "ORIENT") is not { } track) return [];
            var off = Math.Min(AngleBetween(line, track), AngleBetween(line + 180, track));
            return off > 3
                ? [rule.Finding(doc, $"{Describe(tracks[0])} has ORIENT {track:0.#}°, {off:0.#}° off the {line:0.#}° of {Describe(lines[0])} in {Describe(aggregate)}.", FeatureId(tracks[0]), At(doc, S58Cell.For(doc), tracks[0]))]
                : Array.Empty<ValidationFinding>();
        });
    });

    // ── Master and slave dates (S-57 UOC §2.1.5) ────────────────────────

    /// <summary><c>S58-1795a</c> (C): a slave's DATSTA and PERSTA aren't earlier than its master's (S-57 UOC §2.1.5).</summary>
    public static IValidationRule<S57Document> SlaveStartsNotBeforeMaster { get; } = Rule("1795a", (doc, rule) =>
        MasterSlaves(doc).SelectMany(p => new[] { "DATSTA", "PERSTA" }
            .Where(a => Comparable(S58Cell.Attribute(p.Slave, a), S58Cell.Attribute(p.Master, a)) < 0)
            .Select(a => rule.Finding(doc, $"{Describe(p.Slave)} has {a} {S58Cell.Attribute(p.Slave, a)}, before {S58Cell.Attribute(p.Master, a)} on its master {Describe(p.Master)}.", FeatureId(p.Slave)))));

    /// <summary><c>S58-1795b</c> (C): a slave's DATEND and PEREND aren't later than its master's (S-57 UOC §2.1.5).</summary>
    public static IValidationRule<S57Document> SlaveEndsNotAfterMaster { get; } = Rule("1795b", (doc, rule) =>
        MasterSlaves(doc).SelectMany(p => new[] { "DATEND", "PEREND" }
            .Where(a => Comparable(S58Cell.Attribute(p.Slave, a), S58Cell.Attribute(p.Master, a)) > 0)
            .Select(a => rule.Finding(doc, $"{Describe(p.Slave)} has {a} {S58Cell.Attribute(p.Slave, a)}, after {S58Cell.Attribute(p.Master, a)} on its master {Describe(p.Master)}.", FeatureId(p.Slave)))));

    /// <summary><c>S58-1795c</c> (C): a slave has DATSTA when its master does (S-57 UOC §2.1.5).</summary>
    public static IValidationRule<S57Document> SlaveHasMasterDatsta { get; } = SlaveDateRule("1795c", "DATSTA");

    /// <summary><c>S58-1795d</c> (C): a slave has PERSTA when its master does (S-57 UOC §2.1.5).</summary>
    public static IValidationRule<S57Document> SlaveHasMasterPersta { get; } = SlaveDateRule("1795d", "PERSTA");

    /// <summary><c>S58-1795e</c> (C): a slave has DATEND when its master does (S-57 UOC §2.1.5).</summary>
    public static IValidationRule<S57Document> SlaveHasMasterDatend { get; } = SlaveDateRule("1795e", "DATEND");

    /// <summary><c>S58-1795f</c> (C): a slave has PEREND when its master does (S-57 UOC §2.1.5).</summary>
    public static IValidationRule<S57Document> SlaveHasMasterPerend { get; } = SlaveDateRule("1795f", "PEREND");

    /// <summary>The §3.2 and §3.4 rules in this file, in check order.</summary>
    private static IValidationRule<S57Document>[] ContentRules =>
    [
        FeaturesInsideCoverage,
        ProhibitedObjectClasses,
        MandatoryAttributes,
        ProhibitedAttributes,
        SkinOfTheEarthGroup1,
        OtherFeaturesGroup2,
        SkinOfTheEarthMatchesCoverage,
        SkinOfTheEarthDoesNotOverlap,
        DataSetFileName,
        NoUpdateApplicationDateOnRevision,
        CancellationHoldsOnlyDsid,
        NoFeaturesInNoCoverage,
        KnownObjectClasses,
        KnownAttributes,
        CoverageDoesNotOverlap,
        NoControlCharacters,
        NoDatesOnGroup1,
        CoverageEdgesUsedOnceBySkin,
        SharedFoidSameEncoding,
        SharedFoidSamePrimitive,
        NewObjectEncoding,
        ChainNodeStructure,
        DateFormats,
        NoScaminOnGroup1,
        NoScaminOnMeta,
        DamOnLand,
        SweptAreaOnWater,
        SingleValuedAttributes,
        OneWayRecommendedTrackOrientation,
        AggregatedTrackOrientation,
        OneWayDeepWaterRouteOrientation,
        OneWayRecommendedRouteOrientation,
        AidPartsShareNode,
        NavigationalSystemCoversData,
        NavigationalSystemsDoNotOverlap,
        EquipmentSupported,
        TwoWayRouteOrientation,
        NavigationLineOrientation,
        DoesNotCrossAntimeridian,
        SlaveStartsNotBeforeMaster,
        SlaveEndsNotAfterMaster,
        SlaveHasMasterDatsta,
        SlaveHasMasterPersta,
        SlaveHasMasterDatend,
        SlaveHasMasterPerend,
        HazardsOffDepthAreaEdges,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    // S-57 ENC PS §5.6.3: CC (producer), P (navigational purpose 1–6), XXXXX, .EEE.
    [GeneratedRegex(@"^[A-Z0-9]{2}[1-6][A-Z0-9_]{5}\.\d{3}$")]
    private static partial Regex FileNamePattern();

    private static bool IsSkinOfTheEarth(S57FeatureRecord f)
        => f.Primitive == S57GeometricPrimitive.Area && SkinOfTheEarthClasses.Contains(f.ObjectCode);

    private static bool IsMeta(S57FeatureRecord f) => (int)f.ObjectCode is >= 300 and < 400;

    private static bool IsCoverage(S57FeatureRecord f, int catcov)
        => f.ObjectCode == S57ObjectCode.M_COVR && f.Primitive == S57GeometricPrimitive.Area && S58Cell.Number(f, "CATCOV") == catcov;

    // Features with a position: not meta objects or collections.
    private static IEnumerable<S57FeatureRecord> GeoFeatures(S57Document doc)
        => doc.FeatureRecords.Where(f => (int)f.ObjectCode < 300 && f.Primitive != S57GeometricPrimitive.None);

    private static IEnumerable<S57FeatureRecord> MarkedSystems(S57Document doc)
        => doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.M_NSYS && f.Primitive == S57GeometricPrimitive.Area
            && S58Cell.Attribute(f, "MARSYS") is not null);

    // What check 507 reports for a feature: the attribute, or null when one
    // of several would do, and the message.
    private static IEnumerable<(string? Attribute, ValidationMessage Message)> MissingMandatory(S58Cell cell, S57FeatureRecord f)
    {
        if (!MandatoryByClass.TryGetValue((int)f.ObjectCode, out var rows)) yield break;
        var objectClass = rows[0].ObjectClass;
        if (MandatoryAlternatives.TryGetValue(objectClass, out var group) && !group.Any(a => HasAttribute(f, a)))
            yield return (null, MissingAlternatives(Describe(f), objectClass, group));
        foreach (var (rowClass, attribute) in rows)
        {
            if (!HasAttribute(f, attribute) && Applies(rowClass, attribute, cell, f))
                yield return (attribute, MissingAttribute(Describe(f), rowClass, attribute));
        }
    }

    private static ValidationMessage MissingAlternatives(string feature, string objectClass, string[] group) => group.Length == 2
        ? (ValidationMessage)$"{feature} has neither {group[0]} nor {group[1]}; one of them is mandatory on {objectClass}."
        : $"{feature} has none of {string.Join(", ", group)}; one of them is mandatory on {objectClass}.";

    // Whether the attribute is mandatory by itself on this feature.
    private static bool Applies(string objectClass, string attribute, S58Cell cell, S57FeatureRecord f) => (objectClass, attribute) switch
    {
        // COLPAT describes how several colours are arranged (S-57 UOC §2.4).
        (_, "COLPAT") => S58Cell.Attribute(f, "COLOUR") is { } colour && colour.Contains(','),
        ("LIGHTS", _) => AppliesToLight(attribute, f),
        // S-57 UOC §4.8.10: the clearances that matter depend on whether the
        // bridge opens; a bridge with no CATBRG is reported for that.
        ("BRIDGE", "CATBRG") => CrossesDepthArea(cell, f),
        ("BRIDGE", "VERCLR") => Values(f, "CATBRG") is { Count: > 0 } c && !c.Any(OpeningBridgeCategories.Contains) && CrossesDepthArea(cell, f),
        ("BRIDGE", "VERCCL") => Values(f, "CATBRG").Any(OpeningBridgeCategories.Contains) && CrossesDepthArea(cell, f),
        // Like a bridge's, an overhead clearance only matters over navigable water.
        ("CBLOHD" or "CONVYR" or "PIPOHD", _) => CrossesDepthArea(cell, f),
        // A depth doesn't apply to an object that is partly submerged at high
        // water or always dry (WATLEV 1 and 2).
        (_, "VALSOU") => !Values(f, "WATLEV").Any(v => v is "1" or "2"),
        _ => !MandatoryAlternatives.TryGetValue(objectClass, out var group) || !group.Contains(attribute),
    };

    private static ValidationMessage MissingAttribute(string feature, string objectClass, string attribute) => (objectClass, attribute) switch
    {
        (_, "COLPAT") => $"{feature} has no {attribute}, which is mandatory on a {objectClass} with several colours.",
        ("LIGHTS", "ORIENT") => $"{feature} has no {attribute}, which is mandatory on a directional or moiré effect light (CATLIT 1 or 16).",
        ("LIGHTS", "SECTR1" or "SECTR2") => $"{feature} has no {attribute}, which is mandatory on a sector light.",
        ("LIGHTS", "SIGGRP" or "SIGPER") => $"{feature} has no {attribute}, which is mandatory on LIGHTS other than fixed (LITCHR 1), air obstruction and fog detector lights.",
        ("LIGHTS", _) => $"{feature} has no {attribute}, which is mandatory on LIGHTS other than air obstruction and fog detector lights.",
        ("BRIDGE", "VERCLR") => $"{feature} has no {attribute}, which is mandatory on a fixed BRIDGE over navigable water.",
        ("BRIDGE", "VERCCL") => $"{feature} has no {attribute}, which is mandatory on an opening BRIDGE over navigable water.",
        ("BRIDGE" or "CBLOHD" or "CONVYR" or "PIPOHD", _) => $"{feature} has no {attribute}, which is mandatory on a {objectClass} over navigable water.",
        (_, "VALSOU") => $"{feature} has no {attribute}, which is mandatory on a {objectClass} that isn't always dry.",
        _ => $"{feature} has no {attribute}, which is mandatory on {objectClass}.",
    };

    // S-57 UOC §12.8.1: air obstruction (CATLIT 6) and fog detector (7) lights
    // need CATLIT but not COLOUR, LITCHR or the signal; other lights need
    // COLOUR and LITCHR but not CATLIT. A light with neither CATLIT
    // nor LITCHR could be either, so MandatoryAlternatives covers it and
    // LITCHR isn't reported again. ORIENT is for directional and moiré effect
    // lights (CATLIT 1 and 16), SECTR1 and SECTR2 come together on a sector
    // light, and SIGGRP and SIGPER are for a light that isn't known to be
    // fixed (LITCHR 1); that matches the IHO report for check 507's test cell.
    private static bool AppliesToLight(string attribute, S57FeatureRecord f)
    {
        var obstructionOrFog = Values(f, "CATLIT").Any(v => v is "6" or "7");
        return attribute switch
        {
            "CATLIT" => false,
            "LITCHR" when !HasAttribute(f, "CATLIT") => false,
            "ORIENT" => Values(f, "CATLIT").Any(v => v is "1" or "16"),
            "SECTR1" => HasAttribute(f, "SECTR2"),
            "SECTR2" => HasAttribute(f, "SECTR1"),
            "SIGGRP" or "SIGPER" => !obstructionOrFog && S58Cell.Attribute(f, "LITCHR") != "1",
            _ => !obstructionOrFog,
        };
    }

    // S-57 UOC §4.8.10: a BRIDGE only has mandatory attributes over navigable
    // water, which has DEPARE or DRGARE under it. UNSARE is used for both
    // navigable and other water, so it doesn't decide.
    private static bool CrossesDepthArea(S58Cell cell, S57FeatureRecord f)
    {
        if (cell.ValidGeometry(f) is not { } g) return false;
        var depths = cell.Memo("depth-areas", () => Index(cell, cell.Document.FeatureRecords
            .Where(d => d.ObjectCode is S57ObjectCode.DEPARE or S57ObjectCode.DRGARE && d.Primitive == S57GeometricPrimitive.Area)));
        return depths.Query(g.EnvelopeInternal).Any(d => Interior(cell, d.Feature, d.Geometry)?.Intersects(g) == true);
    }

    private static bool HasAttribute(S57FeatureRecord f, string acronym)
        => S57ObjectCatalogue.Iho.GetAttribute(acronym) is { } d && f.Attributes.Any(a => a.AttributeCode == d.Code);

    private static string? Text(S57FeatureRecord f, string acronym)
    {
        var value = S58Cell.Attribute(f, acronym);
        return value is null ? null : Regex.Replace(value, @"\s+", " ");
    }

    private static bool IsEquipmentSupport(S57FeatureRecord f) => f.ObjectCode switch
    {
        S57ObjectCode.BRIDGE or S57ObjectCode.CBLOHD or S57ObjectCode.COALNE or S57ObjectCode.CONVYR
            or S57ObjectCode.LNDARE or S57ObjectCode.PIPOHD or S57ObjectCode.PONTON or S57ObjectCode.SLCONS => true,
        S57ObjectCode.DAMCON => S58Cell.Number(f, "CATDAM") == 3,
        _ => false,
    };

    // The union of the M_COVR areas with the given CATCOV, built once per cell.
    private static Geometry? Coverage(S58Cell cell, int catcov)
        => cell.Memo($"coverage:{catcov}", () => Union(cell.Document.FeatureRecords.Where(f => IsCoverage(f, catcov)).Select(cell.ValidGeometry)));

    private static Geometry? SkinOfTheEarth(S58Cell cell)
        => cell.Memo("skin", () => Union(cell.Document.FeatureRecords.Where(IsSkinOfTheEarth).Select(cell.ValidGeometry)));

    // A point inside the part of a that b doesn't cover, ignoring slivers
    // under one square coordinate unit (the 1/COMF tolerance); null when b
    // covers a.
    private static Coordinate? Remainder(Geometry a, Geometry? b)
    {
        var rest = b is null ? a : a.Difference(b);
        for (var i = 0; i < rest.NumGeometries; i++)
        {
            var part = rest.GetGeometryN(i);
            if (part.Area > 1) return part.InteriorPoint.Coordinate;
        }
        return null;
    }

    private static Geometry? Union(IEnumerable<Geometry?> geometries)
    {
        var parts = geometries.OfType<Geometry>().Where(g => !g.IsEmpty).ToList();
        if (parts.Count == 0) return null;
        return NetTopologySuite.Operation.Union.UnaryUnionOp.Union(parts);
    }

    private static STRtree<(S57FeatureRecord Feature, Geometry Geometry)> Index(S58Cell cell, IEnumerable<S57FeatureRecord> features)
    {
        var tree = new STRtree<(S57FeatureRecord, Geometry)>();
        foreach (var f in features)
        {
            if (cell.ValidGeometry(f) is { } g) tree.Insert(g.EnvelopeInternal, (f, g));
        }
        tree.Build();
        return tree;
    }

    private static Envelope Expand(Envelope envelope)
    {
        var copy = envelope.Copy();
        copy.ExpandBy(1);
        return copy;
    }

    // Two areas overlap when their interiors share an area; touching along
    // a shared edge doesn't count.
    private static bool InteriorsOverlap(Geometry a, Geometry b)
        => a.EnvelopeInternal.Intersects(b.EnvelopeInternal) && a.Relate(b, "2********");

    // Each pair of areas among the features whose interiors overlap, once.
    // When the areas' union is known and its area is their summed area, none
    // overlap and the pairwise test is skipped.
    private static IEnumerable<(S57FeatureRecord A, S57FeatureRecord B)> Overlapping(
        S57Document doc, IEnumerable<S57FeatureRecord> features, Geometry? union)
    {
        var cell = S58Cell.For(doc);
        var list = features.Where(f => f.Primitive == S57GeometricPrimitive.Area)
            .Select(f => (Feature: f, Geometry: cell.ValidGeometry(f)))
            .Where(x => x.Geometry is not null)
            .ToList();
        if (union is not null && list.Sum(x => x.Geometry!.Area) - union.Area <= list.Count) yield break;
        var tree = new STRtree<int>();
        for (var i = 0; i < list.Count; i++) tree.Insert(list[i].Geometry!.EnvelopeInternal, i);
        tree.Build();
        for (var i = 0; i < list.Count; i++)
        {
            foreach (var j in tree.Query(list[i].Geometry!.EnvelopeInternal))
            {
                if (j <= i) continue;
                if (InteriorsOverlap(list[i].Geometry!, list[j].Geometry!)) yield return (list[i].Feature, list[j].Feature);
            }
        }
    }

    private static GeoPosition? At(S57Document doc, S58Cell cell, S57FeatureRecord f)
        => cell.ValidGeometry(f) is { IsEmpty: false } g ? Position(doc, g is Polygon ? g.InteriorPoint.Coordinate : g.Coordinate) : null;

    // ── FOIDs and master–slave pairs ────────────────────────────────────

    private static (int, uint, int) Foid(S57LongName name) => (name.AgencyCode, name.FeatureId, name.FeatureSubdivision);

    private static Dictionary<(int, uint, int), S57FeatureRecord> ByFoid(S57Document doc)
    {
        var map = new Dictionary<(int, uint, int), S57FeatureRecord>();
        foreach (var f in doc.FeatureRecords)
        {
            if (f.LongName is { } name) map.TryAdd(Foid(name), f);
        }
        return map;
    }

    private static IEnumerable<IGrouping<S57LongName, S57FeatureRecord>> SharedFoids(S57Document doc)
        => doc.FeatureRecords.Where(f => f.LongName is not null)
            .GroupBy(f => f.LongName!.Value)
            .Where(g => g.Count() > 1);

    private static string Encoding(S57FeatureRecord f)
        => $"{(int)f.ObjectCode}|{string.Join(";", f.Attributes.Concat(f.NationalAttributes).OrderBy(a => a.AttributeCode).Select(a => $"{a.AttributeCode}={a.Value?.Trim()}"))}";

    // A master's FFPT points to each slave with RIND 2 (S-57 Part 3 §4.6, Appendix B.1 §2.3.1).
    private static IEnumerable<(S57FeatureRecord Master, S57FeatureRecord Slave)> MasterSlaves(S57Document doc)
    {
        var byFoid = ByFoid(doc);
        foreach (var master in doc.FeatureRecords)
        {
            foreach (var pointer in master.FeaturePointers)
            {
                if (pointer.Relationship != S57RelationshipIndicator.Slave) continue;
                if (byFoid.TryGetValue(Foid(pointer.Name), out var slave) && !ReferenceEquals(slave, master))
                    yield return (master, slave);
            }
        }
    }

    private static HashSet<(int, int)> NodeKeys(S57FeatureRecord f) => f.SpatialPointers.Select(p => S58Cell.Key(p.Name)).ToHashSet();

    private static IValidationRule<S57Document> SlaveDateRule(string checkId, string attribute) => Rule(checkId, (doc, rule) =>
        MasterSlaves(doc)
            .Where(p => S58Cell.Attribute(p.Master, attribute) is not null && S58Cell.Attribute(p.Slave, attribute) is null)
            .Select(p => rule.Finding(doc, $"{Describe(p.Slave)} has no {attribute}, though its master {Describe(p.Master)} has {S58Cell.Attribute(p.Master, attribute)}.", FeatureId(p.Slave))));

    // ── Dates ───────────────────────────────────────────────────────────

    // S-57 Appendix B.1 Annex A: CCYYMMDD, CCYYMM, CCYY, --MMDD or --MM.
    private static bool IsDate(string value)
    {
        var v = value.Trim();
        return v.Length switch
        {
            8 when v.StartsWith("--", StringComparison.Ordinal) => false,
            8 => DateOnly.TryParseExact(v, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            6 when v.StartsWith("--", StringComparison.Ordinal) => DateOnly.TryParseExact("2000" + v[2..], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            6 => DateOnly.TryParseExact(v + "01", "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            4 when v.StartsWith("--", StringComparison.Ordinal) => int.TryParse(v[2..], NumberStyles.None, CultureInfo.InvariantCulture, out var m) && m is >= 1 and <= 12,
            4 => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out _),
            _ => false,
        };
    }

    // Compares two dates of the same form (both full, or both --MMDD); null
    // when either is missing or they can't be compared.
    private static int? Comparable(string? a, string? b)
    {
        if (a is null || b is null || !IsDate(a) || !IsDate(b)) return null;
        var periodic = a.StartsWith("--", StringComparison.Ordinal);
        if (periodic != b.StartsWith("--", StringComparison.Ordinal) || a.Length != b.Length) return null;
        return string.CompareOrdinal(a, b) switch { < 0 => -1, > 0 => 1, _ => 0 };
    }

    // ── Orientation ─────────────────────────────────────────────────────

    private static bool OneWay(S57FeatureRecord f) => S58Cell.Number(f, "TRAFIC") is 1 or 2 or 3;

    private static IValidationRule<S57Document> OrientationRule(string checkId, S57ObjectCode code, Func<S57FeatureRecord, bool> traffic, bool reciprocal)
        => Rule(checkId, (doc, rule) =>
            Misoriented(doc, f => f.ObjectCode == code && f.Primitive == S57GeometricPrimitive.Line && traffic(f), reciprocal)
                .Select(m => OrientationFinding(doc, rule, m)));

    private static ValidationFinding OrientationFinding(S57Document doc, CheckRule rule, (S57FeatureRecord Feature, double Orient, double Bearing) m)
        => rule.Finding(doc, $"{Describe(m.Feature)} runs at {m.Bearing:0.#}°, more than 5° off its ORIENT of {m.Orient:0.#}°.", FeatureId(m.Feature), At(doc, S58Cell.For(doc), m.Feature));

    private static IEnumerable<(S57FeatureRecord Feature, double Orient, double Bearing)> Misoriented(
        S57Document doc, Func<S57FeatureRecord, bool> select, bool reciprocal)
    {
        var cell = S58Cell.For(doc);
        foreach (var f in doc.FeatureRecords.Where(select))
        {
            if (S58Cell.Number(f, "ORIENT") is not { } orient) continue;
            var sequences = cell.LineSequences(f);
            if (sequences.Count == 0 || sequences[0].Length == 0) continue;
            var start = Position(doc, sequences[0][0]);
            var end = Position(doc, sequences[^1][^1]);
            if (start is null || end is null || start == end) continue;
            var bearing = Bearing(start.Value, end.Value);
            var off = AngleBetween(orient, bearing);
            if (reciprocal) off = Math.Min(off, AngleBetween(orient + 180, bearing));
            if (off > 5) yield return (f, orient, bearing);
        }
    }

    // Initial great-circle bearing in degrees true.
    private static double Bearing(GeoPosition from, GeoPosition to)
    {
        var lat1 = from.Latitude * Math.PI / 180;
        var lat2 = to.Latitude * Math.PI / 180;
        var dLon = (to.Longitude - from.Longitude) * Math.PI / 180;
        var y = Math.Sin(dLon) * Math.Cos(lat2);
        var x = (Math.Cos(lat1) * Math.Sin(lat2)) - (Math.Sin(lat1) * Math.Cos(lat2) * Math.Cos(dLon));
        return ((Math.Atan2(y, x) * 180 / Math.PI) + 360) % 360;
    }

    private static double AngleBetween(double a, double b)
    {
        var d = Math.Abs(((a - b) % 360 + 360) % 360);
        return d > 180 ? 360 - d : d;
    }
}
