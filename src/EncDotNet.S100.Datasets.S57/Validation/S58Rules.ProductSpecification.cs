using System.Globalization;
using System.Text.RegularExpressions;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using NetTopologySuite.Geometries.Prepared;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 Error checks of §3.2 (ENC Product Specification) that can be
// run on the parsed cell. 502 is in ExchangeSetRules and 513 and 555b are
// in S58Rules.LogicalConsistency.cs; 520f needs the ISO 8211 encoding itself.
public static partial class S58Rules
{
    // ── Tables ──────────────────────────────────────────────────────────

    // Check 509: the attributes that must be known when present, per object
    // class. AnyOf: one of the attributes is enough ("INFORM or TXTDSC").
    // S-58 also lists LIGHTS: CATLIT, but its footnote limits that to air
    // obstruction and fog detector lights, which only CATLIT itself tells
    // apart, so LIGHTS isn't checked.
    private static readonly (string ObjectClass, string[] Attributes, bool AnyOf)[] KnownWhenPresent =
    [
        ("ARCSLN", ["NATION"], false),
        ("ASLXIS", ["NATION"], false),
        ("CONZNE", ["NATION"], false),
        ("COSARE", ["NATION"], false),
        ("CTNARE", ["INFORM", "TXTDSC"], true),
        ("CUSZNE", ["NATION"], false),
        ("DEPARE", ["DRVAL1", "DRVAL2"], false),
        ("DEPCNT", ["VALDCO"], false),
        ("DRGARE", ["DRVAL1"], false),
        ("DWRTPT", ["ORIENT"], false),
        ("DWRTCL", ["ORIENT"], false),
        ("EXEZNE", ["NATION"], false),
        ("FSHZNE", ["NATION"], false),
        ("LNDELV", ["ELEVAT"], false),
        ("M_COVR", ["CATCOV"], false),
        ("M_CSCL", ["CSCALE"], false),
        ("M_NSYS", ["MARSYS", "ORIENT"], true),
        ("M_QUAL", ["CATZOC"], false),
        ("M_SDAT", ["VERDAT"], false),
        ("M_VDAT", ["VERDAT"], false),
        ("MAGVAR", ["VALMAG"], false),
        ("NEWOBJ", ["CLSDEF", "CLSNAM"], false),
        ("RCTLPT", ["ORIENT"], false),
        ("RESARE", ["CATREA", "RESTRN"], true),
        ("STSLNE", ["NATION"], false),
        ("SWPARE", ["DRVAL1"], false),
        ("TESARE", ["NATION"], false),
        ("TS_PAD", ["TS_TSP"], false),
    ];

    private static readonly Dictionary<int, (string[] Attributes, bool AnyOf)> KnownWhenPresentByClass = KnownWhenPresent
        .Where(r => S57ObjectCatalogue.Iho.TryGetObjectClass(r.ObjectClass, out _))
        .ToDictionary(r => S57ObjectCatalogue.Iho.GetObjectClass(r.ObjectClass)!.Code, r => (r.Attributes, r.AnyOf));

    // Check 508a: the object classes that take COLPAT.
    private static readonly HashSet<int> PatternClasses =
        [.. S58Check2000.All.Where(r => r.Attribute == "COLPAT").Select(r => r.ObjectClassCode)];

    // Check 567: list attributes whose values may repeat.
    private static readonly HashSet<string> RepeatableListAttributes = ["COLOUR", "NATQUA", "NATSUR"];

    // Objects whose presence in an UNSARE makes its depth quality matter (check 550).
    private static readonly HashSet<S57ObjectCode> BathymetricClasses =
    [
        S57ObjectCode.DEPCNT, S57ObjectCode.OBSTRN, S57ObjectCode.SOUNDG, S57ObjectCode.UWTROC, S57ObjectCode.WRECKS,
    ];

    // ── Coverage and quality (S-57 ENC PS §2.2, §3.4) ───────────────────

    /// <summary>
    /// <c>S58-501</c> (E): the M_COVR objects together cover a rectangle in
    /// latitude and longitude (S-57 ENC PS §2.2). Gaps under one square
    /// coordinate unit are ignored.
    /// </summary>
    public static IValidationRule<S57Document> CoverageIsRectangular { get; } = Rule("501", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var coverage = Union(doc.FeatureRecords
            .Where(f => f.ObjectCode == S57ObjectCode.M_COVR && f.Primitive == S57GeometricPrimitive.Area)
            .Select(cell.ValidGeometry));
        if (coverage is null) return [];
        var extent = S58Cell.Factory.ToGeometry(coverage.EnvelopeInternal);
        return Remainder(extent, coverage) is { } gap
            ? [rule.Finding(doc, $"The M_COVR objects don't cover a rectangle: part of their bounding box has no M_COVR.", point: Position(doc, gap))]
            : [];
    });

    /// <summary>
    /// <c>S58-549</c> (E): DEPARE and DRGARE objects are covered by M_QUAL
    /// objects (S-57 ENC PS §3.4; Appendix B.1 Annex A §2.2.3).
    /// </summary>
    public static IValidationRule<S57Document> DepthAreasHaveQuality { get; } = Rule("549", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        if (QualityCover(cell) is not { } quality) return [];
        return doc.FeatureRecords.Where(f => f.ObjectCode is S57ObjectCode.DEPARE or S57ObjectCode.DRGARE)
            .Where(f => cell.ValidGeometry(f) is { } g && !quality.Covers(g))
            .Select(f => rule.Finding(doc, $"{Describe(f)} isn't covered by M_QUAL.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary>
    /// <c>S58-550</c> (E): an UNSARE that holds depth contours, obstructions,
    /// soundings, rocks or wrecks is covered by M_QUAL objects (S-57 ENC PS
    /// §3.4; Appendix B.1 Annex A §2.2.3).
    /// </summary>
    public static IValidationRule<S57Document> UnsurveyedBathymetryHasQuality { get; } = Rule("550", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        if (QualityCover(cell) is not { } quality) return [];
        var bathymetry = Index(cell, doc.FeatureRecords.Where(f => BathymetricClasses.Contains(f.ObjectCode)));
        return doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.UNSARE && f.Primitive == S57GeometricPrimitive.Area)
            .Where(f => cell.ValidGeometry(f) is { } g
                && !quality.Covers(g)
                && bathymetry.Query(g.EnvelopeInternal).Any(b => g.Relate(b.Geometry, "T********")))
            .Select(f => rule.Finding(doc, $"{Describe(f)} holds bathymetric objects but isn't covered by M_QUAL.", FeatureId(f), At(doc, cell, f)));
    });

    /// <summary><c>S58-576</c> (E): M_QUAL objects don't overlap (S-57 ENC PS §3.4; Appendix B.1 Annex A §2.2.3.1).</summary>
    public static IValidationRule<S57Document> QualityDoesNotOverlap { get; } = Rule("576", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var quality = doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.M_QUAL && f.Primitive == S57GeometricPrimitive.Area).ToList();
        return Overlapping(doc, quality, Union(quality.Select(cell.ValidGeometry)))
            .Select(p => rule.Finding(doc, $"{Describe(p.A)} overlaps {Describe(p.B)}.", FeatureId(p.A), At(doc, cell, p.A)));
    });

    // ── Attribute values (S-57 ENC PS §3.5) ─────────────────────────────

    /// <summary>
    /// <c>S58-508a</c> (E): a feature other than LIGHTS with more than one
    /// COLOUR has COLPAT (S-57 ENC PS §3.5.2).
    /// </summary>
    /// <remarks>
    /// Only object classes that take COLPAT (those with a COLPAT row in the
    /// check 2000 table) are checked. SBDARE, for one, lists a colour for
    /// each NATSUR value and has no COLPAT.
    /// </remarks>
    public static IValidationRule<S57Document> SeveralColoursHavePattern { get; } = Rule("508a", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode != S57ObjectCode.LIGHTS && PatternClasses.Contains((int)f.ObjectCode) && Values(f, "COLOUR").Count > 1 && !HasAttribute(f, "COLPAT"))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has COLOUR {S58Cell.Attribute(f, "COLOUR")} but no COLPAT.", FeatureId(f))));

    /// <summary>
    /// <c>S58-508b</c> (E): a feature with a known COLPAT has more than one
    /// COLOUR (S-57 ENC PS §3.5.2). A missing COLOUR counts as none.
    /// </summary>
    public static IValidationRule<S57Document> PatternHasSeveralColours { get; } = Rule("508b", (doc, rule) =>
        doc.FeatureRecords.Where(f => S58Cell.Attribute(f, "COLPAT") is not null && Values(f, "COLOUR").Count <= 1)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has COLPAT {S58Cell.Attribute(f, "COLPAT")} but {Values(f, "COLOUR").Count} COLOUR value.", FeatureId(f))));

    /// <summary>
    /// <c>S58-509</c> (E): the attributes an object is meaningless without
    /// (DRVAL1 on DEPARE, VALDCO on DEPCNT, CATZOC on M_QUAL …) aren't
    /// encoded empty (S-57 ENC PS §3.5.2; Supplement No. 3 Ch. 4 §3.5.2.1).
    /// </summary>
    /// <remarks>
    /// Only attributes that are present with no value are reported; a missing
    /// one is check 507. Where S-58 names alternatives (CTNARE: INFORM or
    /// TXTDSC; M_NSYS: MARSYS or ORIENT; RESARE: CATREA or RESTRN), one known
    /// value is enough.
    /// </remarks>
    public static IValidationRule<S57Document> MeaningfulAttributesKnown { get; } = Rule("509", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f =>
        {
            if (!KnownWhenPresentByClass.TryGetValue((int)f.ObjectCode, out var row)) return [];
            if (row.AnyOf && row.Attributes.Any(a => S58Cell.Attribute(f, a) is not null)) return [];
            return row.Attributes.Where(a => HasAttribute(f, a) && S58Cell.Attribute(f, a) is null)
                .Select(a => rule.AttributeFinding(doc, f, a, $"{Describe(f)} has {a} with no value; the object needs it."));
        }));

    /// <summary>
    /// <c>S58-512</c> (E): float and integer values have no non-significant
    /// zeros: none before the first digit of the integer part, none after the
    /// last digit of the fraction (S-57 ENC PS §3.5.4).
    /// </summary>
    public static IValidationRule<S57Document> NoPaddedNumbers { get; } = Rule("512", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => f.Attributes
            .Where(a => a.Value is { } v && IsPadded(v.Trim())
                && S57ObjectCatalogue.Iho.TryGetAttribute(a.AttributeCode, out var d)
                && d.Type is S57AttributeType.Float or S57AttributeType.Integer)
            .Select(a => rule.Finding(doc, $"{Describe(f)} has {AttributeName(a.AttributeCode)} '{a.Value!.Trim()}', padded with zeros.", FeatureId(f)))));

    /// <summary>
    /// <c>S58-567</c> (E): a list attribute other than COLOUR, NATQUA and
    /// NATSUR doesn't repeat a value (logical consistency).
    /// </summary>
    public static IValidationRule<S57Document> NoRepeatedListValues { get; } = Rule("567", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => f.Attributes
            .Where(a => S57ObjectCatalogue.Iho.TryGetAttribute(a.AttributeCode, out var d)
                && d.Type == S57AttributeType.List && !RepeatableListAttributes.Contains(d.Acronym))
            .Where(a => Split(a.Value) is var values && values.Count != values.Distinct(StringComparer.Ordinal).Count())
            .Select(a => rule.Finding(doc, $"{Describe(f)} repeats a value in {AttributeName(a.AttributeCode)} ('{a.Value!.Trim()}').", FeatureId(f)))));

    /// <summary><c>S58-559a</c> (E): STATUS doesn't combine 1 (permanent) with 2, 5 or 7 (S-57 Appendix A code 149).</summary>
    public static IValidationRule<S57Document> PermanentStatusConflict { get; } = StatusRule("559a", 1, [2, 5, 7]);

    /// <summary><c>S58-559b</c> (E): STATUS doesn't combine 3 (recommended) with 4 or 11 (S-57 Appendix A code 149).</summary>
    public static IValidationRule<S57Document> RecommendedStatusConflict { get; } = StatusRule("559b", 3, [4, 11]);

    /// <summary><c>S58-559c</c> (E): STATUS doesn't combine 4 (not in use) with 5 or 9 (S-57 Appendix A code 149).</summary>
    public static IValidationRule<S57Document> NotInUseStatusConflict { get; } = StatusRule("559c", 4, [5, 9]);

    /// <summary><c>S58-559d</c> (E): STATUS doesn't combine 5 (periodic/intermittent) with 11 (S-57 Appendix A code 149).</summary>
    public static IValidationRule<S57Document> PeriodicStatusConflict { get; } = StatusRule("559d", 5, [11]);

    /// <summary><c>S58-559e</c> (E): STATUS doesn't combine 9 (mandatory) with 11 (S-57 Appendix A code 149).</summary>
    public static IValidationRule<S57Document> MandatoryStatusConflict { get; } = StatusRule("559e", 9, [11]);

    /// <summary><c>S58-559f</c> (E): STATUS doesn't combine 16 (watched) with 17 (S-57 Appendix A code 149).</summary>
    public static IValidationRule<S57Document> WatchedStatusConflict { get; } = StatusRule("559f", 16, [17]);

    /// <summary><c>S58-559g</c> (E): STATUS doesn't combine 8 (private) with 14 (S-57 Appendix A code 149).</summary>
    public static IValidationRule<S57Document> PrivateStatusConflict { get; } = StatusRule("559g", 8, [14]);

    /// <summary><c>S58-568</c> (E): PERSTA and PEREND aren't the same date (logical consistency).</summary>
    public static IValidationRule<S57Document> PeriodNotEmpty { get; } = Rule("568", (doc, rule) =>
        doc.FeatureRecords.Where(f => S58Cell.Attribute(f, "PERSTA") is { } start && start == S58Cell.Attribute(f, "PEREND"))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has PERSTA and PEREND both {S58Cell.Attribute(f, "PERSTA")}.", FeatureId(f))));

    /// <summary><c>S58-569</c> (E): a feature with a known PERSTA has a known PEREND (logical consistency).</summary>
    public static IValidationRule<S57Document> PeriodStartHasEnd { get; } = PairRule("569", "PERSTA", "PEREND", national: false);

    /// <summary><c>S58-570</c> (E): a feature with a known PEREND has a known PERSTA (logical consistency).</summary>
    public static IValidationRule<S57Document> PeriodEndHasStart { get; } = PairRule("570", "PEREND", "PERSTA", national: false);

    // ── Signals (S-57 Appendix A codes 141, 143, 159) ───────────────────

    /// <summary>
    /// <c>S58-541b</c> (E): a LIGHTS whose LITCHR isn't 1 (fixed) has a
    /// SIGGRP in brackets (S-57 Appendix A code 141).
    /// </summary>
    public static IValidationRule<S57Document> LightSignalGroupBracketed { get; } = Rule("541b", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode == S57ObjectCode.LIGHTS
                && S58Cell.Number(f, "LITCHR") is { } litchr && litchr != 1
                && S58Cell.Attribute(f, "SIGGRP") is { } group && !Bracketed(group))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has SIGGRP '{S58Cell.Attribute(f, "SIGGRP")}', which doesn't start and end with a bracket.", FeatureId(f))));

    /// <summary>
    /// <c>S58-542</c> (E): the SIGGRP of a FOGSIG or RTPBCN is in brackets
    /// (S-57 Appendix A code 141).
    /// </summary>
    public static IValidationRule<S57Document> SignalGroupBracketed { get; } = Rule("542", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.ObjectCode is S57ObjectCode.FOGSIG or S57ObjectCode.RTPBCN
                && S58Cell.Attribute(f, "SIGGRP") is { } group && !Bracketed(group))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has SIGGRP '{S58Cell.Attribute(f, "SIGGRP")}', which doesn't start and end with a bracket.", FeatureId(f))));

    /// <summary>
    /// <c>S58-557</c> (E): SIGSEQ is a sequence of durations, each in seconds
    /// with an optional decimal part, eclipses in brackets, joined by
    /// <c>+</c> and <c>,</c> (<c>02.0+(03.0)</c>) (S-57 Appendix A code 143).
    /// </summary>
    public static IValidationRule<S57Document> SignalSequenceFormat { get; } = Rule("557", (doc, rule) =>
        doc.FeatureRecords.Where(f => S58Cell.Attribute(f, "SIGSEQ") is { } sequence && !SignalSequencePattern().IsMatch(sequence))
            .Select(f => rule.Finding(doc, $"{Describe(f)} has SIGSEQ '{S58Cell.Attribute(f, "SIGSEQ")}', which isn't a sequence of light and eclipse durations.", FeatureId(f))));

    /// <summary>
    /// <c>S58-558</c> (E): SIGPER is the sum of the durations in SIGSEQ, to
    /// 0.05 s (S-57 Appendix A code 143).
    /// </summary>
    public static IValidationRule<S57Document> SignalPeriodMatchesSequence { get; } = Rule("558", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f =>
        {
            if (S58Cell.Attribute(f, "SIGSEQ") is not { } sequence || !SignalSequencePattern().IsMatch(sequence)) return [];
            if (S58Cell.Number(f, "SIGPER") is not { } period) return [];
            var sum = NumberPattern().Matches(sequence).Sum(m => double.Parse(m.Value, CultureInfo.InvariantCulture));
            return Math.Abs(sum - period) > 0.05
                ? [rule.Finding(doc, $"{Describe(f)} has SIGPER {period} s, but its SIGSEQ adds up to {sum:0.###} s.", FeatureId(f))]
                : Array.Empty<ValidationFinding>();
        }));

    /// <summary>
    /// <c>S58-543a</c> (E): TS_TSP has 29 comma-separated values (S-57
    /// Appendix A code 159).
    /// </summary>
    public static IValidationRule<S57Document> TidalStreamPanelFieldCount { get; } = Rule("543a", (doc, rule) =>
        TidalStreamPanels(doc).Where(p => p.Value.Count(c => c == ',') != 28)
            .Select(p => rule.Finding(doc, $"{Describe(p.Feature)} has TS_TSP with {p.Value.Count(c => c == ',')} commas; it must have 28.", FeatureId(p.Feature))));

    /// <summary>
    /// <c>S58-543c</c> (E): the second TS_TSP value, the reference station's
    /// name, is given and is a name (letters, spaces, and <c>-</c>, <c>'</c>,
    /// <c>.</c>) (S-57 Appendix A code 159).
    /// </summary>
    public static IValidationRule<S57Document> TidalStreamPanelStationName { get; } = Rule("543c", (doc, rule) =>
        TidalStreamPanels(doc).Where(p => p.Value.Split(',') is var parts && (parts.Length < 2 || !StationNamePattern().IsMatch(parts[1].Trim())))
            .Select(p => rule.Finding(doc, $"{Describe(p.Feature)} has TS_TSP with no reference station name, or one that isn't a name.", FeatureId(p.Feature))));

    /// <summary>
    /// <c>S58-543d</c> (E): the third TS_TSP value, the reference water level,
    /// is HW or LW (S-57 Appendix A code 159).
    /// </summary>
    public static IValidationRule<S57Document> TidalStreamPanelWaterLevel { get; } = Rule("543d", (doc, rule) =>
        TidalStreamPanels(doc).Where(p => p.Value.Split(',') is var parts && (parts.Length < 3 || parts[2].Trim() is not ("HW" or "LW")))
            .Select(p => rule.Finding(doc, $"{Describe(p.Feature)} has TS_TSP whose reference water level isn't HW or LW.", FeatureId(p.Feature))));

    // ── Relationships (S-57 ENC PS §3.9) ────────────────────────────────

    /// <summary>
    /// <c>S58-516a</c> (E): a point master and its slaves reference the same
    /// node (S-57 ENC PS §3.9; Appendix B.1 Annex A §12.1).
    /// </summary>
    public static IValidationRule<S57Document> PointMasterSharesNode { get; } = Rule("516a", (doc, rule) =>
        MasterSlaves(doc)
            .Where(p => p.Master.Primitive == S57GeometricPrimitive.Point
                && (p.Slave.Primitive != S57GeometricPrimitive.Point || !NodeKeys(p.Master).SetEquals(NodeKeys(p.Slave))))
            .Select(p => rule.Finding(doc, $"{Describe(p.Slave)} is a slave of point {Describe(p.Master)} but isn't on the same node.", FeatureId(p.Slave), At(doc, S58Cell.For(doc), p.Slave))));

    /// <summary>
    /// <c>S58-516b</c> (E): the slaves of a line master touch the line (S-57
    /// ENC PS §3.9; Appendix B.1 Annex A §12.1).
    /// </summary>
    public static IValidationRule<S57Document> LineMasterTouchesSlaves { get; } = Rule("516b", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        return MasterSlaves(doc)
            .Where(p => p.Master.Primitive == S57GeometricPrimitive.Line
                && cell.Geometry(p.Master) is { } master && cell.Geometry(p.Slave) is { } slave
                && master.Distance(slave) > 1)
            .Select(p => rule.Finding(doc, $"{Describe(p.Slave)} is a slave of line {Describe(p.Master)} but isn't on it.", FeatureId(p.Slave), At(doc, cell, p.Slave)));
    });

    /// <summary>
    /// <c>S58-516c</c> (E): the slaves of an area master lie inside it (S-57
    /// ENC PS §3.9; Appendix B.1 Annex A §12.1).
    /// </summary>
    public static IValidationRule<S57Document> AreaMasterCoversSlaves { get; } = Rule("516c", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        return MasterSlaves(doc)
            .Where(p => p.Master.Primitive == S57GeometricPrimitive.Area
                && cell.ValidGeometry(p.Master) is { } master && cell.ValidGeometry(p.Slave) is { } slave
                && !master.Buffer(1).Covers(slave))
            .Select(p => rule.Finding(doc, $"{Describe(p.Slave)} is a slave of area {Describe(p.Master)} but isn't inside it.", FeatureId(p.Slave), At(doc, cell, p.Slave)));
    });

    /// <summary>
    /// <c>S58-517a</c> (E): a collection object references at least two
    /// features (S-57 ENC PS §3.9; Part 3 §6.2).
    /// </summary>
    public static IValidationRule<S57Document> CollectionHasTwoMembers { get; } = Rule("517a", (doc, rule) =>
        Collections(doc).Where(f => f.FeaturePointers.Select(p => Foid(p.Name)).Distinct().Count() < 2)
            .Select(f => rule.Finding(doc, $"{Describe(f)} references {f.FeaturePointers.Select(p => Foid(p.Name)).Distinct().Count()} features; a collection needs at least two.", FeatureId(f))));

    /// <summary><c>S58-517b</c> (E): a collection object doesn't reference itself (S-57 ENC PS §3.9; Part 3 §6.2).</summary>
    public static IValidationRule<S57Document> CollectionNotSelfReferencing { get; } = Rule("517b", (doc, rule) =>
        Collections(doc).Where(f => f.LongName is { } own && f.FeaturePointers.Any(p => Foid(p.Name) == Foid(own)))
            .Select(f => rule.Finding(doc, $"{Describe(f)} references itself.", FeatureId(f))));

    /// <summary><c>S58-517c</c> (E): a collection object has no geometry, PRIM 255 (S-57 ENC PS §3.9; Part 3 §6.2).</summary>
    public static IValidationRule<S57Document> CollectionHasNoGeometry { get; } = Rule("517c", (doc, rule) =>
        Collections(doc).Where(f => f.Primitive != S57GeometricPrimitive.None)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has PRIM {(int)f.Primitive}; a collection has none (255).", FeatureId(f))));

    /// <summary>
    /// <c>S58-517e</c> (E): a collection object references its members as
    /// peers, RIND 3 (S-57 ENC PS §3.9; Part 3 §6.2).
    /// </summary>
    public static IValidationRule<S57Document> CollectionMembersArePeers { get; } = Rule("517e", (doc, rule) =>
        Collections(doc).Where(f => f.FeaturePointers.Any(p => p.Relationship != S57RelationshipIndicator.Peer))
            .Select(f => rule.Finding(doc, $"{Describe(f)} references a member with RIND other than 3 (peer).", FeatureId(f))));

    /// <summary><c>S58-517f</c> (E): a collection object references each member once (S-57 ENC PS §3.9; Part 3 §6.2).</summary>
    public static IValidationRule<S57Document> CollectionMembersUnique { get; } = Rule("517f", (doc, rule) =>
        Collections(doc).Where(f => f.FeaturePointers.Select(p => Foid(p.Name)).Distinct().Count() != f.FeaturePointers.Count)
            .Select(f => rule.Finding(doc, $"{Describe(f)} references the same feature more than once.", FeatureId(f))));

    // ── Text and lexical levels (S-57 ENC PS §3.5.5, §3.11) ─────────────

    /// <summary><c>S58-520a</c> (E): DSSI AALL is 0 or 1 (S-57 ENC PS §3.11, §6.3.2.2).</summary>
    public static IValidationRule<S57Document> AttfLexicalLevelAllowed { get; } = Rule("520a", (doc, rule) =>
        doc.DataSetIdentification is { } dsid && dsid.AttfLexicalLevel is not (0 or 1)
            ? [rule.Finding(doc, $"DSSI AALL is {dsid.AttfLexicalLevel}; it must be 0 or 1.")]
            : []);

    /// <summary><c>S58-520b</c> (E): DSSI NALL is 0, 1 or 2 (S-57 ENC PS §3.11, §6.3.2.2).</summary>
    public static IValidationRule<S57Document> NatfLexicalLevelAllowed { get; } = Rule("520b", (doc, rule) =>
        doc.DataSetIdentification is { } dsid && dsid.NatfLexicalLevel is not (0 or 1 or 2)
            ? [rule.Finding(doc, $"DSSI NALL is {dsid.NatfLexicalLevel}; it must be 0, 1 or 2.")]
            : []);

    /// <summary>
    /// <c>S58-520d</c> (E): lexical level 2 (characters beyond ISO 8859-1) is
    /// only used in NATF (S-57 ENC PS §3.11, §3.5.5).
    /// </summary>
    public static IValidationRule<S57Document> Level2OnlyInNatf { get; } = Rule("520d", (doc, rule) =>
        doc.FeatureRecords.SelectMany(f => f.Attributes
            .Where(a => LexicalLevel(a.Value) == 2)
            .Select(a => rule.Finding(doc, $"{Describe(f)} has characters of lexical level 2 in {AttributeName(a.AttributeCode)}, which is an ATTF attribute.", FeatureId(f)))));

    /// <summary>
    /// <c>S58-520e</c> (E): ATTF and NATF text stays within the lexical level
    /// DSSI AALL and NALL give: 0 is ASCII, 1 ISO 8859-1, 2 UCS-2 (S-57 ENC PS
    /// §3.11, §3.5.5).
    /// </summary>
    public static IValidationRule<S57Document> TextWithinLexicalLevel { get; } = Rule("520e", (doc, rule) =>
    {
        if (doc.DataSetIdentification is not { } dsid) return [];
        return doc.FeatureRecords.SelectMany(f =>
            f.Attributes.Where(a => LexicalLevel(a.Value) > dsid.AttfLexicalLevel).Select(a => (Attribute: a, Field: "ATTF", Level: dsid.AttfLexicalLevel))
                .Concat(f.NationalAttributes.Where(a => LexicalLevel(a.Value) > dsid.NatfLexicalLevel).Select(a => (Attribute: a, Field: "NATF", Level: dsid.NatfLexicalLevel)))
                .Select(x => rule.Finding(doc, $"{Describe(f)} has {AttributeName(x.Attribute.AttributeCode)} with characters above the {x.Field} lexical level {x.Level}.", FeatureId(f))));
    });

    /// <summary>
    /// <c>S58-551b</c> (E): the delete character (0x7F) is only used by an
    /// update's modify instruction (RUIN 3) (S-57 ENC PS §3.5.5).
    /// </summary>
    public static IValidationRule<S57Document> DeleteCharacterOnlyInUpdates { get; } = Rule("551b", (doc, rule) =>
        doc.FeatureRecords.Where(f => f.UpdateInstruction != S57UpdateInstruction.Modify)
            .SelectMany(f => f.Attributes.Concat(f.NationalAttributes)
                .Where(a => a.Value is { } v && v.Contains('\u007f'))
                .Select(a => rule.Finding(doc, $"{Describe(f)} has the delete character in {AttributeName(a.AttributeCode)} outside an update.", FeatureId(f)))));

    /// <summary><c>S58-522</c> (E): a feature with a known NOBJNM has a known OBJNAM (S-57 ENC PS §3.11.1).</summary>
    public static IValidationRule<S57Document> NationalNameHasName { get; } = PairRule("522", "NOBJNM", "OBJNAM", national: true);

    /// <summary><c>S58-572</c> (E): a feature with a known NINFOM has a known INFORM (S-57 ENC PS §3.11.1).</summary>
    public static IValidationRule<S57Document> NationalInformationHasInformation { get; } = PairRule("572", "NINFOM", "INFORM", national: true);

    /// <summary><c>S58-573</c> (E): a feature with a known NPLDST has a known PILDST (S-57 ENC PS §3.11.1).</summary>
    public static IValidationRule<S57Document> NationalPilotDistrictHasDistrict { get; } = PairRule("573", "NPLDST", "PILDST", national: true);

    /// <summary><c>S58-574</c> (E): a feature with a known NTXTDS has a known TXTDSC (S-57 ENC PS §3.11.1).</summary>
    public static IValidationRule<S57Document> NationalTextFileHasTextFile { get; } = PairRule("574", "NTXTDS", "TXTDSC", national: true);

    /// <summary>The §3.2 Error rules in this file, in check order.</summary>
    private static IValidationRule<S57Document>[] ProductSpecificationErrorRules =>
    [
        CoverageIsRectangular,
        SeveralColoursHavePattern,
        PatternHasSeveralColours,
        MeaningfulAttributesKnown,
        NoPaddedNumbers,
        PointMasterSharesNode,
        LineMasterTouchesSlaves,
        AreaMasterCoversSlaves,
        CollectionHasTwoMembers,
        CollectionNotSelfReferencing,
        CollectionHasNoGeometry,
        CollectionMembersArePeers,
        CollectionMembersUnique,
        AttfLexicalLevelAllowed,
        NatfLexicalLevelAllowed,
        Level2OnlyInNatf,
        TextWithinLexicalLevel,
        NationalNameHasName,
        LightSignalGroupBracketed,
        SignalGroupBracketed,
        TidalStreamPanelFieldCount,
        TidalStreamPanelStationName,
        TidalStreamPanelWaterLevel,
        DepthAreasHaveQuality,
        UnsurveyedBathymetryHasQuality,
        DeleteCharacterOnlyInUpdates,
        SignalSequenceFormat,
        SignalPeriodMatchesSequence,
        PermanentStatusConflict,
        RecommendedStatusConflict,
        NotInUseStatusConflict,
        PeriodicStatusConflict,
        MandatoryStatusConflict,
        WatchedStatusConflict,
        PrivateStatusConflict,
        NoRepeatedListValues,
        PeriodNotEmpty,
        PeriodStartHasEnd,
        PeriodEndHasStart,
        NationalInformationHasInformation,
        NationalPilotDistrictHasDistrict,
        NationalTextFileHasTextFile,
        QualityDoesNotOverlap,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    // A list or enumerated value: "1,3" → ["1", "3"]; empty → [].
    private static List<string> Split(string? value)
        => value is null ? [] : [.. value.Split(',').Select(v => v.Trim()).Where(v => v.Length > 0)];

    private static List<string> Values(S57FeatureRecord f, string acronym) => Split(S58Cell.Attribute(f, acronym));

    // The trimmed value of an ATTF (national: NATF) attribute, or null when
    // it is missing or empty.
    private static string? Known(S57FeatureRecord f, string acronym, bool national)
    {
        if (!national) return S58Cell.Attribute(f, acronym);
        if (S57ObjectCatalogue.Iho.GetAttribute(acronym) is not { } definition) return null;
        foreach (var attribute in f.NationalAttributes)
        {
            if (attribute.AttributeCode != definition.Code) continue;
            var value = attribute.Value?.Trim();
            return string.IsNullOrEmpty(value) ? null : value;
        }
        return null;
    }

    private static IValidationRule<S57Document> PairRule(string checkId, string given, string required, bool national) => Rule(checkId, (doc, rule) =>
        doc.FeatureRecords.Where(f => Known(f, given, national) is not null && S58Cell.Attribute(f, required) is null)
            .Select(f => rule.Finding(doc, $"{Describe(f)} has {given} but no {required}.", FeatureId(f))));

    private static IValidationRule<S57Document> StatusRule(string checkId, int value, int[] conflicts) => Rule(checkId, (doc, rule) =>
        doc.FeatureRecords.Where(f => Values(f, "STATUS") is var status
                && status.Contains(value.ToString(CultureInfo.InvariantCulture))
                && conflicts.Any(c => status.Contains(c.ToString(CultureInfo.InvariantCulture))))
            .Select(f => rule.Finding(doc, conflicts.Length == 1
                ? (ValidationMessage)$"{Describe(f)} has STATUS {S58Cell.Attribute(f, "STATUS")}, which combines {value} with {conflicts[0]}."
                : $"{Describe(f)} has STATUS {S58Cell.Attribute(f, "STATUS")}, which combines {value} with one of {string.Join(", ", conflicts)}.", FeatureId(f))));

    // A number with a leading zero before the first digit of its integer
    // part ("02.5", "007") or a trailing zero after the last digit of its
    // fraction ("2.50", "2.0").
    private static bool IsPadded(string value)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return false;
        var digits = value.TrimStart('+', '-');
        var point = digits.IndexOf('.');
        var integer = point < 0 ? digits : digits[..point];
        if (integer.Length > 1 && integer[0] == '0') return true;
        return point >= 0 && digits.EndsWith('0');
    }

    private static bool Bracketed(string value) => value.StartsWith('(') && value.EndsWith(')');

    private static IEnumerable<(S57FeatureRecord Feature, string Value)> TidalStreamPanels(S57Document doc)
        => doc.FeatureRecords.Select(f => (Feature: f, Value: S58Cell.Attribute(f, "TS_TSP")))
            .Where(p => p.Value is not null)
            .Select(p => (p.Feature, p.Value!));

    // Collection objects: C_AGGR, C_ASSO, C_STAC (S-57 Appendix A, Ch. 1 class codes 400+).
    private static IEnumerable<S57FeatureRecord> Collections(S57Document doc)
        => doc.FeatureRecords.Where(f => (int)f.ObjectCode is >= 400 and < 500);

    // The union of the M_QUAL areas, grown by one unit (the 1/COMF
    // tolerance) and prepared; null when the cell has none (check 505).
    private static IPreparedGeometry? QualityCover(S58Cell cell)
        => cell.Memo("quality-cover", () =>
            Union(cell.Document.FeatureRecords
                    .Where(f => f.ObjectCode == S57ObjectCode.M_QUAL && f.Primitive == S57GeometricPrimitive.Area)
                    .Select(cell.ValidGeometry)) is { } union
                ? PreparedGeometryFactory.Prepare(union.Buffer(1))
                : null);

    // S-57 Part 3 Annex B: 0 is ASCII (to 0x7F), 1 is ISO 8859-1 (to 0xFF),
    // 2 is UCS-2.
    private static int LexicalLevel(string? value)
    {
        if (value is null) return 0;
        var max = 0;
        foreach (var c in value)
        {
            if (c > 0xFF) return 2;
            if (c > 0x7F) max = 1;
        }
        return max;
    }

    // S-57 Appendix A code 143: durations in seconds, eclipses in brackets,
    // joined by '+' within a group and ',' between groups.
    [GeneratedRegex(@"^(\d+(\.\d+)?|\(\d+(\.\d+)?\))([+,](\d+(\.\d+)?|\(\d+(\.\d+)?\)))*$")]
    private static partial Regex SignalSequencePattern();

    [GeneratedRegex(@"\d+(\.\d+)?")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"^\p{L}[\p{L} .'\-]*$")]
    private static partial Regex StationNamePattern();
}
