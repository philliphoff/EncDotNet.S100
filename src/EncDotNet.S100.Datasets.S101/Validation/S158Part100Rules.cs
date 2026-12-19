using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Validation;
using NetTopologySuite.Algorithm;
using NetTopologySuite.Geometries;

namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>
/// The generic IHO S-158:100 Ed 1.0.0 checks for an ISO 8211 dataset
/// (S-100 Part 10a) read into an <see cref="S101Document"/>: the data checks
/// of Parts 5 and 5a (feature catalogue), Part 7 (spatial schema) and
/// Part 10a (ISO 8211 encoding). They aren't specific to S-101, so any
/// product read into the same model (S-101, S-401) can run them.
/// </summary>
/// <remarks>
/// <para>
/// Each rule implements one check. Its id is <c>S158-100-</c> plus the check
/// id (<c>S158-100-100_0024</c>), its severity is the check's class (Critical
/// Error → <see cref="ValidationSeverity.Critical"/>, Error, Warning) and its
/// <see cref="IValidationRule{TModel}.SourceCheck"/> cites the check and the
/// S-100 clause. The finding messages are our own; the IHO text isn't
/// reproduced. See <c>docs/design/enc-validation-checks.md</c> §4.4.
/// </para>
/// <para>
/// S-158:101 Ed 1.1.0 §5 applies the Part 4a, 5, 5a, 7, 10a, 11 and 17 data
/// checks to S-101, except those on arcs and splines. This class implements
/// the Critical ones that can run on the parsed dataset; Part 17 (exchange
/// sets) is #1827. <see cref="CoveredBy"/> lists checks another rule here
/// already reports, and <see cref="NotImplemented"/> the rest, with why.
/// </para>
/// <para>
/// An update instruction of <see cref="S101UpdateInstruction.None"/> means a
/// record built in memory, such as a translator's output, that records no
/// instruction; the checks on update instructions skip it.
/// </para>
/// </remarks>
public static class S158Part100Rules
{
    /// <summary>The check catalogue these rules implement.</summary>
    public const string Standard = "S-158:100";

    /// <summary>The S-158:100 edition these rules implement.</summary>
    public const string Edition = S158Part100Checks.Edition;

    private const byte RcnmFeature = 100;
    private const byte RcnmPoint = 110;
    private const byte RcnmMultiPoint = 115;
    private const byte RcnmCurve = 120;
    private const byte RcnmCompositeCurve = 125;
    private const byte RcnmSurface = 130;
    private const byte RcnmInformation = 150;

    // ── Part 5 and 5a: the feature catalogue ────────────────────────────

    /// <summary>
    /// <c>S158-100-100_0001</c> (Critical; S-100 Part 5 §5-4.2.7): every
    /// feature type, information type and attribute the dataset's records use
    /// is defined in the feature catalogue. Needs the catalogue decoder.
    /// </summary>
    public static IValidationRule<S101DatasetView> ElementsInCatalogue { get; } = Check(
        "100_0001", "Feature types, information types and attributes are defined in the feature catalogue",
        (view, rule) =>
        {
            if (view.Decoder is not { } decoder) return [];
            var fc = Catalogue.For(decoder);
            var findings = new List<ValidationFinding>();
            foreach (var f in view.Features)
            {
                if (f.FeatureTypeAcronym is { } type && !fc.FeatureTypes.ContainsKey(type))
                    findings.Add(rule.Finding(view, f, $"Feature type '{type}' of {Describe(f)} isn't in the feature catalogue."));
                foreach (var code in f.Attributes.Select(a => a.Acronym).OfType<string>().Distinct().Where(a => !fc.Attributes.Contains(a)))
                    findings.Add(rule.AttributeFinding(view, f, code, $"{Describe(f)} has attribute '{code}', which isn't in the feature catalogue."));
            }
            foreach (var info in view.Raw.InformationTypes.Values)
            {
                if (view.Raw.InformationTypeCatalogue.TryGetValue(info.InformationTypeCode, out var type) && !fc.InformationTypes.ContainsKey(type))
                    findings.Add(rule.RecordFinding(view, $"info:{info.RecordId}", $"Information type '{type}' of record {info.RecordId} isn't in the feature catalogue."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0003</c> (Critical; S-100 Part 5a App. 5-A): a feature's
    /// geometric primitive (or its lack of geometry) is one the feature
    /// catalogue permits for its type. Needs the catalogue decoder.
    /// </summary>
    public static IValidationRule<S101DatasetView> PermittedPrimitive { get; } = Check(
        "100_0003", "A feature's geometric primitive is permitted by the feature catalogue",
        (view, rule) =>
        {
            if (view.Decoder is not { } decoder) return [];
            var fc = Catalogue.For(decoder);
            var findings = new List<ValidationFinding>();
            foreach (var f in view.Features)
            {
                if (f.FeatureTypeAcronym is not { } type || !fc.FeatureTypes.TryGetValue(type, out var ft) || ft.PermittedPrimitives.Count == 0) continue;
                foreach (var primitive in f.SpatialAssociations.Select(sa => PrimitiveName(sa.RecordName)).DefaultIfEmpty("noGeometry").Distinct())
                {
                    if (primitive is not null && !ft.PermittedPrimitives.Contains(primitive, StringComparer.OrdinalIgnoreCase))
                        findings.Add(rule.Finding(view, f, $"{Describe(f)} has geometry '{primitive}'; the feature catalogue permits {string.Join(", ", ft.PermittedPrimitives)}."));
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0004</c> (Critical; S-100 Part 5 §5-4.2.7, Part 5a
    /// App. 5-A): every attribute is bound where it sits, and isn't repeated
    /// beyond the binding's upper multiplicity. A top-level attribute
    /// (<c>PAIX</c> 0) must be bound to the feature or information type,
    /// following its super-type chain; a sub-attribute to the complex
    /// attribute its <c>PAIX</c> points at. Needs the catalogue decoder. Part of
    /// the former <c>S101-R-1.2</c>; the lower multiplicity (missing mandatory
    /// attributes) isn't checked here.
    /// </summary>
    public static IValidationRule<S101DatasetView> AttributeBindings { get; } = Check(
        "100_0004", "Attributes are bound where they sit and don't exceed their multiplicity",
        (view, rule) =>
        {
            if (view.Decoder is not { } decoder) return [];
            var fc = Catalogue.For(decoder);
            var findings = new List<ValidationFinding>();
            foreach (var f in view.Features)
            {
                if (f.FeatureTypeAcronym is not { } type || fc.Bindings(type) is not { } bindings) continue;
                for (int i = 0; i < f.Attributes.Count; i++)
                {
                    var a = f.Attributes[i];
                    if (a.Acronym is null) continue;
                    if (a.ParentIndex == 0)
                    {
                        if (!bindings.ContainsKey(a.Acronym))
                            findings.Add(rule.AttributeFinding(view, f, a.Acronym, $"{Describe(f)} has attribute '{a.Acronym}', which the feature catalogue doesn't bind to {type}."));
                        continue;
                    }
                    if (a.ParentIndex > f.Attributes.Count || a.ParentIndex == i + 1) continue; // 100_0073
                    var parent = f.Attributes[a.ParentIndex - 1].Acronym;
                    if (parent is null) continue; // 100_0070
                    if (!fc.SubAttributes.TryGetValue(parent, out var subs))
                        findings.Add(rule.AttributeFinding(view, f, a.Acronym, $"{Describe(f)} has '{a.Acronym}' whose parent index {a.ParentIndex} points at '{parent}', which isn't a complex attribute."));
                    else if (!subs.Contains(a.Acronym))
                        findings.Add(rule.AttributeFinding(view, f, a.Acronym, $"{Describe(f)} has '{a.Acronym}' inside '{parent}', which doesn't bind it."));
                }
                foreach (var group in f.Attributes.Where(a => a.ParentIndex == 0 && a.Acronym is not null).GroupBy(a => a.Acronym!, StringComparer.OrdinalIgnoreCase))
                {
                    if (bindings.TryGetValue(group.Key, out var m) && !m.IsInfinite && m.Upper is { } upper && group.Count() > upper)
                        findings.Add(rule.AttributeFinding(view, f, group.Key, $"{Describe(f)} has {group.Count()} '{group.Key}' attributes; the feature catalogue allows at most {upper}."));
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0005</c> (Critical; S-100 Part 5 §5-4.2.3.3, Part 5a
    /// App. 5-A): an enumerated attribute's value is one the feature catalogue
    /// lists. An unknown (empty) value is allowed. Needs the catalogue decoder.
    /// Was <c>S101-R-4.1</c> (Warning).
    /// </summary>
    public static IValidationRule<S101DatasetView> ListedValues { get; } = Check(
        "100_0005", "Enumerated attribute values are listed in the feature catalogue",
        (view, rule) =>
        {
            if (view.Decoder is not { } decoder) return [];
            var findings = new List<ValidationFinding>();
            foreach (var f in view.Features)
            {
                foreach (var a in f.Attributes)
                {
                    if (a.Acronym is null || string.IsNullOrEmpty(a.Value) || !decoder.IsEnumeratedAttribute(a.Acronym)) continue;
                    if (decoder.ResolveListedValue(a.Acronym, a.Value) is not null) continue;
                    findings.Add(rule.AttributeFinding(view, f, a.Acronym, $"{Describe(f)} has {a.Acronym} = '{a.Value}', which isn't a listed value."));
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0006</c> (Critical; S-100 Part 5a App. 5-A): an
    /// attribute's value has the format of its value type: a whole number for
    /// <c>integer</c> and <c>enumeration</c>, a number for <c>real</c>, 0 or 1
    /// for <c>boolean</c>, and <c>hhmmss</c> (optionally with <c>Z</c> or an
    /// offset) for <c>time</c>. An unknown (empty) value is allowed. Needs the
    /// catalogue decoder.
    /// </summary>
    public static IValidationRule<S101DatasetView> ValueFormats { get; } = Check(
        "100_0006", "Attribute values have the format of their value type",
        (view, rule) =>
        {
            if (view.Decoder is not { } decoder) return [];
            var findings = new List<ValidationFinding>();
            foreach (var f in view.Features)
            {
                foreach (var a in f.Attributes)
                {
                    if (a.Acronym is null || string.IsNullOrEmpty(a.Value) || decoder.ResolveSimpleAttribute(a.Acronym) is not { } attribute) continue;
                    if (!HasFormat(attribute.ValueType, a.Value))
                        findings.Add(rule.AttributeFinding(view, f, a.Acronym, $"{Describe(f)} has {a.Acronym} = '{a.Value}', which isn't a valid {attribute.ValueType}."));
                }
            }
            return findings;
        });

    /// <summary><c>S158-100-100_0007</c> (Critical; S-100 Part 5a): a feature association doesn't point at the feature that holds it.</summary>
    public static IValidationRule<S101DatasetView> NoSelfAssociation { get; } = Check(
        "100_0007", "A feature association doesn't point at its own feature",
        (view, rule) => view.Features
            .Where(f => f.FeatureAssociations.Any(a => a.RecordId == f.Raw.RecordId))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has a feature association to itself.")));

    /// <summary>
    /// <c>S158-100-100_0008</c> (Critical; S-100 Part 5a): a feature doesn't
    /// repeat a feature association to the same feature with the same
    /// association and role.
    /// </summary>
    public static IValidationRule<S101DatasetView> NoRepeatedAssociation { get; } = Check(
        "100_0008", "A feature association isn't repeated",
        (view, rule) => view.Features
            .Where(f => f.FeatureAssociations.GroupBy(a => (a.NumericCode, a.RecordId, a.RoleCode)).Any(g => g.Count() > 1))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} repeats a feature association to the same feature with the same association and role.")));

    /// <summary>
    /// <c>S158-100-100_0010</c> (Critical; S-100 Part 5a): every reference
    /// resolves: spatial (<c>SPAS</c>), feature (<c>FASC</c>) and information
    /// (<c>INAS</c>) associations, curve points (<c>PTAS</c>), composite curve
    /// components (<c>CUCO</c>) and surface rings (<c>RIAS</c>). Was
    /// <c>S101-R-3.1</c> (Error) and <c>S101-R-5.2</c> (Warning).
    /// </summary>
    public static IValidationRule<S101DatasetView> ReferencesResolve { get; } = Check(
        "100_0010", "Every association and spatial reference resolves",
        (view, rule) =>
        {
            var doc = view.Raw;
            var featureIds = view.Features.Select(f => f.Raw.RecordId).ToHashSet();
            var findings = new List<ValidationFinding>();
            foreach (var f in view.Features)
            {
                foreach (var sa in f.SpatialAssociations.Where(sa => !view.TryGetSpatial(sa, out _)))
                    findings.Add(rule.Finding(view, f, $"{Describe(f)} references spatial record (RCNM {sa.RecordName}, RCID {sa.RecordId}), which isn't in the dataset."));
                foreach (var a in f.FeatureAssociations.Where(a => !featureIds.Contains(a.RecordId)))
                    findings.Add(rule.Finding(view, f, $"{Describe(f)} has a feature association to feature record {a.RecordId}, which isn't in the dataset."));
                foreach (var a in f.InformationAssociations.Where(a => !doc.InformationTypes.ContainsKey(a.RecordId)))
                    findings.Add(rule.Finding(view, f, $"{Describe(f)} has an information association to record {a.RecordId}, which isn't in the dataset."));
            }
            foreach (var c in doc.CurveSegments.Values)
            {
                foreach (var pa in c.PointAssociations.Where(pa => !doc.Points.ContainsKey(pa.RecordId)))
                    findings.Add(rule.SpatialFinding(view, RcnmCurve, c.RecordId, $"Curve {c.RecordId} references point {pa.RecordId}, which isn't in the dataset."));
            }
            foreach (var cc in doc.CompositeCurves.Values)
            {
                foreach (var u in cc.CurveComponents.Where(u => !Exists(doc, u.RecordName, u.RecordId)))
                    findings.Add(rule.RecordFinding(view, $"composite:{cc.RecordId}", $"Composite curve {cc.RecordId} references (RCNM {u.RecordName}, RCID {u.RecordId}), which isn't in the dataset."));
            }
            foreach (var s in doc.Surfaces.Values)
            {
                foreach (var r in s.RingAssociations.Where(r => !Exists(doc, r.RecordName, r.RecordId)))
                    findings.Add(rule.RecordFinding(view, $"surf:{s.RecordId}", $"Surface {s.RecordId} references (RCNM {r.RecordName}, RCID {r.RecordId}), which isn't in the dataset."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0012</c> (Critical; S-100 Part 5 §5-4.2.7, Part 5a
    /// App. 5-A): every feature and information association a feature holds
    /// is one the feature catalogue binds to its type, with that role and
    /// target type (following super-type chains). The multiplicity isn't
    /// checked. Needs the catalogue decoder.
    /// </summary>
    public static IValidationRule<S101DatasetView> AssociationBindings { get; } = Check(
        "100_0012", "Feature and information associations are bound in the feature catalogue",
        (view, rule) =>
        {
            if (view.Decoder is not { } decoder) return [];
            var fc = Catalogue.For(decoder);
            var doc = view.Raw;
            var byId = S101ValidationIndex.For(view).FeaturesByRecordId;
            var findings = new List<ValidationFinding>();
            foreach (var f in view.Features)
            {
                if (f.FeatureTypeAcronym is not { } type || !fc.FeatureTypes.ContainsKey(type)) continue;
                foreach (var a in f.FeatureAssociations)
                {
                    if (!doc.FeatureAssociationCatalogue.TryGetValue(a.NumericCode, out var association)
                        || !doc.RoleCatalogue.TryGetValue(a.RoleCode, out var role)
                        || !byId.TryGetValue(a.RecordId, out var target) || target.FeatureTypeAcronym is not { } targetType)
                        continue;
                    if (!fc.BindsFeature(type, association, role, targetType))
                        findings.Add(rule.Finding(view, f, $"{Describe(f)} has association {association} ({role}) to {targetType}, which the feature catalogue doesn't bind to {type}."));
                }
                foreach (var a in f.InformationAssociations)
                {
                    if (!doc.InformationAssociationCatalogue.TryGetValue(a.NumericCode, out var association)
                        || !doc.RoleCatalogue.TryGetValue(a.RoleCode, out var role)
                        || !doc.InformationTypes.TryGetValue(a.RecordId, out var info)
                        || !doc.InformationTypeCatalogue.TryGetValue(info.InformationTypeCode, out var infoType))
                        continue;
                    if (!fc.BindsInformation(type, association, role, infoType))
                        findings.Add(rule.Finding(view, f, $"{Describe(f)} has association {association} ({role}) to {infoType}, which the feature catalogue doesn't bind to {type}."));
                }
            }
            return findings;
        });

    // ── Part 7: spatial schema ──────────────────────────────────────────

    /// <summary><c>S158-100-100_0019</c> (Critical; S-100 Part 7 §7-4.2.6.1): a curve has at least one segment of two or more points.</summary>
    public static IValidationRule<S101DatasetView> CurveHasSegment { get; } = Check(
        "100_0019", "A curve has a segment",
        (view, rule) => view.Raw.CurveSegments.Values
            .Where(c => Path(view.Raw, c).Count < 2)
            .Select(c => rule.SpatialFinding(view, RcnmCurve, c.RecordId, $"Curve {c.RecordId} has fewer than two points.")));

    /// <summary><c>S158-100-100_0021</c> (Critical; S-100 Part 7 §7-4.2.12.1): a surface ring doesn't intersect itself.</summary>
    public static IValidationRule<S101DatasetView> RingsDoNotSelfIntersect { get; } = Check(
        "100_0021", "A ring doesn't intersect itself",
        (view, rule) => Surfaces(view)
            .Where(s => s.Rings.Any(r => !r.IsSimple))
            .Select(s => rule.SpatialFinding(view, RcnmSurface, s.Id, $"Surface {s.Id} has a ring that intersects itself.")));

    /// <summary>
    /// <c>S158-100-100_0024</c> (Critical; S-100 Part 7 §7-4.2.14.1): every
    /// surface ring is closed and has at least three distinct vertices. Each
    /// ring is walked in its encoded orientation. Was <c>S101-R-3.2</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> RingsClosed { get; } = Check(
        "100_0024", "Surface rings are closed",
        (view, rule) =>
        {
            var cmf = S101SpatialGeometry.EffectiveCmf(view.Raw.StructureInfo);
            var findings = new List<ValidationFinding>();
            foreach (var surface in view.Raw.Surfaces.Values)
            {
                foreach (var (pts, _) in S101SpatialGeometry.ResolveRings(view.Raw, surface))
                {
                    if (pts is null) continue; // 100_0010
                    var distinct = pts.Distinct().Count();
                    string? message = distinct < 3
                        ? $"Surface {surface.RecordId} has a ring with only {distinct} distinct vertices; a ring needs at least three."
                        : pts[0] != pts[^1]
                            ? $"Surface {surface.RecordId} has a ring that isn't closed: it starts at ({pts[0].Y}, {pts[0].X}) and ends at ({pts[^1].Y}, {pts[^1].X})."
                            : null;
                    if (message is null) continue;
                    findings.Add(new ValidationFinding
                    {
                        RuleId = rule.RuleId,
                        Severity = rule.Severity,
                        Message = message,
                        Point = pts.Count > 0 ? S101SpatialGeometry.ToGeoPosition(pts[^1], cmf) : null,
                        BoundingBox = S101SpatialGeometry.Envelope(pts, cmf),
                        DatasetId = view.Raw.Identification.DatasetName,
                        RelatedFeatureId = $"surf:{surface.RecordId}",
                    });
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0030</c> (Critical; S-100 Part 7 §7-4.2): every spatial
    /// record is used: by a feature, or by a composite curve, surface or curve
    /// that a feature uses.
    /// </summary>
    public static IValidationRule<S101DatasetView> SpatialRecordsUsed { get; } = Check(
        "100_0030", "Every spatial record is used by a feature",
        (view, rule) =>
        {
            var doc = view.Raw;
            var used = new HashSet<(byte, uint)>();
            var pending = new Stack<(byte, uint)>(view.Features.SelectMany(f => f.SpatialAssociations).Select(sa => (sa.RecordName, sa.RecordId)));
            while (pending.TryPop(out var key))
            {
                if (!used.Add(key)) continue;
                var (rcnm, rcid) = key;
                if (rcnm == RcnmCurve && doc.CurveSegments.TryGetValue(rcid, out var c))
                    foreach (var pa in c.PointAssociations) pending.Push((pa.RecordName, pa.RecordId));
                else if (rcnm == RcnmCompositeCurve && doc.CompositeCurves.TryGetValue(rcid, out var cc))
                    foreach (var u in cc.CurveComponents) pending.Push((u.RecordName, u.RecordId));
                else if (rcnm == RcnmSurface && doc.Surfaces.TryGetValue(rcid, out var s))
                    foreach (var r in s.RingAssociations) pending.Push((r.RecordName, r.RecordId));
            }
            var all = doc.Points.Keys.Select(k => (RcnmPoint, k))
                .Concat(doc.MultiPoints.Keys.Select(k => (RcnmMultiPoint, k)))
                .Concat(doc.CurveSegments.Keys.Select(k => (RcnmCurve, k)))
                .Concat(doc.CompositeCurves.Keys.Select(k => (RcnmCompositeCurve, k)))
                .Concat(doc.Surfaces.Keys.Select(k => (RcnmSurface, k)));
            return all.Where(k => !used.Contains(k)).Order()
                .Select(k => rule.SpatialFinding(view, k.Item1, k.Item2, $"Spatial record (RCNM {k.Item1}, RCID {k.Item2}) isn't used by any feature."));
        });

    /// <summary><c>S158-100-100_0031</c> (Critical; S-100 Part 7): a feature with curve geometry references only curves.</summary>
    public static IValidationRule<S101DatasetView> CurveFeaturesOnlyCurves { get; } = Check(
        "100_0031", "A curve feature references only curves",
        (view, rule) => MixedPrimitive(view, rule, S101Primitive.Curve, "curve"));

    /// <summary>
    /// <c>S158-100-100_0032</c> (Critical; S-100 Part 7): a spatial association
    /// references a point, multi-point, curve, composite curve or surface
    /// (RCNM 110, 115, 120, 125 or 130).
    /// </summary>
    public static IValidationRule<S101DatasetView> SpatialRecordNames { get; } = Check(
        "100_0032", "Spatial associations reference geometry records",
        (view, rule) => view.Features
            .Where(f => f.SpatialAssociations.Any(sa => S101ValidationIndex.PrimitiveOf(sa.RecordName) == S101Primitive.None))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has a spatial association to a record that isn't geometry (RCNM {f.SpatialAssociations.First(sa => S101ValidationIndex.PrimitiveOf(sa.RecordName) == S101Primitive.None).RecordName}).")));

    /// <summary><c>S158-100-100_0033</c> (Critical; S-100 Part 7): a feature with surface geometry references only surfaces.</summary>
    public static IValidationRule<S101DatasetView> SurfaceFeaturesOnlySurfaces { get; } = Check(
        "100_0033", "A surface feature references only surfaces",
        (view, rule) => MixedPrimitive(view, rule, S101Primitive.Surface, "surface"));

    /// <summary>
    /// <c>S158-100-100_0034</c> (Critical; S-100 Part 7 §7-4.3.2, §7-4.3.4):
    /// a surface's exterior ring shares at most one point with each interior ring.
    /// </summary>
    public static IValidationRule<S101DatasetView> ExteriorTouchesInteriorOnce { get; } = Check(
        "100_0034", "An exterior ring shares at most one point with an interior ring",
        (view, rule) => Surfaces(view)
            .Where(s => s.Exterior is { } e && s.Interiors.Any(i => SharesMoreThanOnePoint(e, i)))
            .Select(s => rule.SpatialFinding(view, RcnmSurface, s.Id, $"Surface {s.Id} has an interior ring that shares more than one point with its exterior ring.")));

    /// <summary>
    /// <c>S158-100-100_0036</c> (Critical; S-100 Part 7 §7-4.3.4): the exterior
    /// ring of a surface feature's surface runs clockwise (surface on the right).
    /// </summary>
    public static IValidationRule<S101DatasetView> ExteriorClockwise { get; } = Check(
        "100_0036", "Exterior rings run clockwise",
        (view, rule) => Surfaces(view)
            .Where(s => s.Exterior is { } e && Orientation.IsCCW(e.CoordinateSequence))
            .Select(s => rule.SpatialFinding(view, RcnmSurface, s.Id, $"Surface {s.Id} has an exterior ring that runs anticlockwise; it must run clockwise.")));

    /// <summary>
    /// <c>S158-100-100_0037</c> (Critical; S-100 Part 7 §7-4.3.4): the interior
    /// rings of a surface feature's surface run anticlockwise (surface on the right).
    /// </summary>
    public static IValidationRule<S101DatasetView> InteriorAnticlockwise { get; } = Check(
        "100_0037", "Interior rings run anticlockwise",
        (view, rule) => Surfaces(view)
            .Where(s => s.Interiors.Any(i => !Orientation.IsCCW(i.CoordinateSequence)))
            .Select(s => rule.SpatialFinding(view, RcnmSurface, s.Id, $"Surface {s.Id} has an interior ring that runs clockwise; it must run anticlockwise.")));

    /// <summary><c>S158-100-100_0040</c> (Critical; S-100 Part 7 §7-4.3.4): a surface's exterior ring isn't inside one of its interior rings.</summary>
    public static IValidationRule<S101DatasetView> ExteriorNotInsideInterior { get; } = Check(
        "100_0040", "An exterior ring isn't inside an interior ring",
        (view, rule) => Surfaces(view)
            .Where(s => s.Exterior is { } e && s.Interiors.Any(i => Area(i).Covers(Area(e))))
            .Select(s => rule.SpatialFinding(view, RcnmSurface, s.Id, $"Surface {s.Id} has its exterior ring inside one of its interior rings.")));

    /// <summary>
    /// <c>S158-100-100_0042</c> (Critical; S-100 Part 7 §7-4.3.2): a curve or
    /// composite curve doesn't intersect itself. A closed curve may meet
    /// itself at its end.
    /// </summary>
    public static IValidationRule<S101DatasetView> CurvesDoNotSelfIntersect { get; } = Check(
        "100_0042", "Curves don't intersect themselves",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var c in view.Raw.CurveSegments.Values.OrderBy(c => c.RecordId))
            {
                if (Line(Path(view.Raw, c)) is { IsSimple: false })
                    findings.Add(rule.SpatialFinding(view, RcnmCurve, c.RecordId, $"Curve {c.RecordId} intersects itself."));
            }
            foreach (var cc in view.Raw.CompositeCurves.Values.OrderBy(c => c.RecordId))
            {
                var path = new List<(int Y, int X)>();
                if (S101SpatialGeometry.AppendCurvePath(view.Raw, RcnmCompositeCurve, cc.RecordId, reverse: false, path) && Line(path) is { IsSimple: false })
                    findings.Add(rule.SpatialFinding(view, RcnmCompositeCurve, cc.RecordId, $"Composite curve {cc.RecordId} intersects itself."));
            }
            return findings;
        });

    /// <summary><c>S158-100-100_0044</c> (Critical; S-100 Part 7): a curve has point associations (<c>PTAS</c>).</summary>
    public static IValidationRule<S101DatasetView> CurveHasPointAssociations { get; } = Check(
        "100_0044", "A curve has its begin and end points (PTAS)",
        (view, rule) => view.Raw.CurveSegments.Values
            .Where(c => c.PointAssociations.Count == 0 && c.UpdateInstruction != S101UpdateInstruction.Delete)
            .OrderBy(c => c.RecordId)
            .Select(c => rule.SpatialFinding(view, RcnmCurve, c.RecordId, $"Curve {c.RecordId} has no PTAS field.")));

    /// <summary>
    /// <c>S158-100-100_0045</c> (Critical; S-100 Part 7 §7-4.3.2): a curve
    /// segment's coordinates (<c>C2IL</c>) don't repeat a vertex
    /// consecutively.
    /// </summary>
    public static IValidationRule<S101DatasetView> NoRepeatedVertices { get; } = Check(
        "100_0045", "A curve segment doesn't repeat a vertex",
        (view, rule) => view.Raw.CurveSegments.Values
            .Where(c => c.IntermediateCoordinates.Zip(c.IntermediateCoordinates.Skip(1)).Any(p => p.First == p.Second))
            .OrderBy(c => c.RecordId)
            .Select(c => rule.SpatialFinding(view, RcnmCurve, c.RecordId, $"Curve {c.RecordId} repeats a vertex.")));

    /// <summary>
    /// <c>S158-100-100_0046</c> (Critical; S-100 Part 7 §7-4.3.2): a closed
    /// curve has at least three distinct vertices.
    /// </summary>
    public static IValidationRule<S101DatasetView> ClosedCurveVertices { get; } = Check(
        "100_0046", "A closed curve has at least three distinct vertices",
        (view, rule) => view.Raw.CurveSegments.Values
            .Select(c => (Curve: c, Path: Path(view.Raw, c)))
            .Where(p => p.Path.Count >= 2 && p.Path[0] == p.Path[^1] && p.Path.Distinct().Count() < 3)
            .OrderBy(p => p.Curve.RecordId)
            .Select(p => rule.SpatialFinding(view, RcnmCurve, p.Curve.RecordId, $"Closed curve {p.Curve.RecordId} has fewer than three distinct vertices.")));

    /// <summary>
    /// <c>S158-100-100_0059</c> (Critical; S-100 Part 7 §7-4.3.2): a curve or
    /// surface feature doesn't use the same curve more than once.
    /// </summary>
    public static IValidationRule<S101DatasetView> CurveUsedOncePerFeature { get; } = Check(
        "100_0059", "A feature uses each curve once",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            return view.Features
                .Where(f => S101ValidationIndex.PrimitiveOf(f) is S101Primitive.Curve or S101Primitive.Surface)
                .Select(f => (Feature: f, Repeated: index.Segments(f).GroupBy(s => s.Curve).FirstOrDefault(g => g.Count() > 1)?.Key))
                .Where(r => r.Repeated is not null)
                .Select(r => rule.Finding(view, r.Feature, $"{Describe(r.Feature)} uses curve {r.Repeated} more than once."));
        });

    // ── Part 10a: ISO 8211 encoding ─────────────────────────────────────

    /// <summary>
    /// <c>S158-100-100_0055</c> (Critical; S-100 Part 10a): an inserted or
    /// modified feature or information record has more than its identifier
    /// fields.
    /// </summary>
    public static IValidationRule<S101DatasetView> RecordsNotEmpty { get; } = Check(
        "100_0055", "Feature and information records have content",
        (view, rule) =>
        {
            var findings = view.Features
                .Where(f => f.Raw.UpdateInstruction != S101UpdateInstruction.Delete
                    && f.Attributes.Count == 0 && f.SpatialAssociations.Count == 0 && f.FeatureAssociations.Count == 0 && f.InformationAssociations.Count == 0)
                .Select(f => rule.Finding(view, f, $"{Describe(f)} has no attributes, geometry or associations."))
                .ToList();
            findings.AddRange(view.Raw.InformationTypes.Values
                .Where(i => i.UpdateInstruction != S101UpdateInstruction.Delete && i.Attributes.Count == 0)
                .Select(i => rule.RecordFinding(view, $"info:{i.RecordId}", $"Information record {i.RecordId} has no attributes.")));
            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0056</c> (Critical; S-100 Part 10a §10a-7.3.1): features
    /// that share a feature object identifier have the same type and attributes.
    /// </summary>
    public static IValidationRule<S101DatasetView> SharedFoidSameContent { get; } = Check(
        "100_0056", "Features sharing a FOID have the same type and attributes",
        (view, rule) => SharedFoids(view)
            .SelectMany(g => g.Skip(1)
                .Where(f => f.Raw.FeatureTypeCode != g.First().Raw.FeatureTypeCode || !SameAttributes(f, g.First()))
                .Select(f => rule.Finding(view, f, $"{Describe(f)} shares its FOID with feature RCID {g.First().Raw.RecordId} but has a different type or attributes."))));

    /// <summary>
    /// <c>S158-100-100_0057</c> (Critical; S-100 Part 10a §10a-7.3.1): features
    /// that share a feature object identifier aren't points and have the same
    /// geometric primitive.
    /// </summary>
    public static IValidationRule<S101DatasetView> SharedFoidSamePrimitive { get; } = Check(
        "100_0057", "Features sharing a FOID have the same primitive, and it isn't a point",
        (view, rule) => SharedFoids(view)
            .Where(g => g.Select(S101ValidationIndex.PrimitiveOf).Distinct().Count() > 1 || g.Any(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Point))
            .Select(g => rule.Finding(view, g.Last(), $"{Describe(g.Last())} shares its FOID with {g.Count() - 1} other features that are points or of a different primitive.")));

    /// <summary>
    /// <c>S158-100-100_0058</c> (Critical; S-100 Part 10a §10a-7.2.4.1): a
    /// curve's point associations name both its begin point (<c>TOPI</c> 1 or
    /// 3) and its end point (2 or 3).
    /// </summary>
    public static IValidationRule<S101DatasetView> CurveBeginAndEnd { get; } = Check(
        "100_0058", "A curve's PTAS names its begin and end points",
        (view, rule) => view.Raw.CurveSegments.Values
            .Where(c => c.PointAssociations.Count > 0
                && (!c.PointAssociations.Any(p => p.Topology is 1 or 3) || !c.PointAssociations.Any(p => p.Topology is 2 or 3)))
            .OrderBy(c => c.RecordId)
            .Select(c => rule.SpatialFinding(view, RcnmCurve, c.RecordId, $"Curve {c.RecordId} doesn't reference both a begin and an end point.")));

    /// <summary>
    /// <c>S158-100-100_0061</c> (Critical; S-100 Part 10a §10a-7): in a base
    /// dataset, an inserted record has record version (<c>RVER</c>) 1.
    /// </summary>
    public static IValidationRule<S101DatasetView> InsertedRecordVersionOne { get; } = Check(
        "100_0061", "Inserted records have version 1",
        (view, rule) => view.Raw.Identification.IsUpdate
            ? []
            : Records(view.Raw)
                .Where(r => r.Instruction == S101UpdateInstruction.Insert && r.Version != 1)
                .Select(r => rule.RecordFinding(view, r.RelatedId, $"Record (RCNM {r.Rcnm}, RCID {r.Rcid}) is inserted with RVER {r.Version}; it must be 1.")));

    /// <summary>
    /// <c>S158-100-100_0066</c> (Critical; S-100 Part 10a §10a-5–§10a-7):
    /// coordinates are within their permissible range: latitude within ±90°
    /// and longitude within ±180° once the multiplication factors are applied.
    /// Was <c>S101-R-5.1</c> (Warning). Other subfield ranges aren't checked.
    /// </summary>
    public static IValidationRule<S101DatasetView> CoordinatesInRange { get; } = Check(
        "100_0066", "Coordinates are within the WGS 84 range",
        (view, rule) =>
        {
            var doc = view.Raw;
            var (cmfX, cmfY) = S101SpatialGeometry.EffectiveCmf(doc.StructureInfo);
            var findings = new List<ValidationFinding>();
            void Test(byte rcnm, uint rcid, int y, int x)
            {
                double lat = (double)y / cmfY, lon = (double)x / cmfX;
                if (lat is >= -90 and <= 90 && lon is >= -180 and <= 180) return;
                findings.Add(rule.SpatialFinding(view, rcnm, rcid, $"Record (RCNM {rcnm}, RCID {rcid}) has a coordinate (lat {lat.ToString(CultureInfo.InvariantCulture)}, lon {lon.ToString(CultureInfo.InvariantCulture)}) outside the WGS 84 range.")
                    with
                { Point = new GeoPosition(lat, lon), BoundingBox = null });
            }
            foreach (var p in doc.Points.Values) Test(RcnmPoint, p.RecordId, p.Y, p.X);
            foreach (var mp in doc.MultiPoints.Values)
                foreach (var pt in mp.Points) Test(RcnmMultiPoint, mp.RecordId, pt.Y, pt.X);
            foreach (var c in doc.CurveSegments.Values)
                foreach (var ic in c.IntermediateCoordinates) Test(RcnmCurve, c.RecordId, ic.Y, ic.X);
            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0070</c> (Critical; S-100 Part 10a §10a-5.1.5): every
    /// attribute code (<c>ATTR</c> <c>NATC</c>) is declared in the dataset's
    /// attribute codes (<c>ATCS</c>). Part of the former <c>S101-R-1.2</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> AttributeCodesDeclared { get; } = Check(
        "100_0070", "Attribute codes are declared in ATCS",
        (view, rule) =>
        {
            var findings = view.Features
                .SelectMany(f => f.Attributes.Where(a => a.Acronym is null).Select(a => a.NumericCode).Distinct()
                    .Select(code => rule.Finding(view, f, $"{Describe(f)} has attribute code {code}, which ATCS doesn't declare.")))
                .ToList();
            foreach (var info in view.Raw.InformationTypes.Values)
            {
                foreach (var code in info.Attributes.Select(a => a.NumericCode).Distinct().Where(c => !view.Raw.AttributeTypeCatalogue.ContainsKey(c)))
                    findings.Add(rule.RecordFinding(view, $"info:{info.RecordId}", $"Information record {info.RecordId} has attribute code {code}, which ATCS doesn't declare."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0071</c> (Critical; S-100 Part 10a §10a-5.1.1–§10a-5.1.5):
    /// in an inserted record, the attribute indices (<c>ATIX</c>) of each
    /// attribute code under each parent run 1, 2, 3 ….
    /// </summary>
    public static IValidationRule<S101DatasetView> AttributeIndicesSequence { get; } = Check(
        "100_0071", "Attribute indices run from 1",
        (view, rule) =>
        {
            var findings = view.Features
                .Where(f => f.Raw.UpdateInstruction == S101UpdateInstruction.Insert && !IndicesInSequence(f.Raw.Attributes))
                .Select(f => rule.Finding(view, f, $"{Describe(f)} has attribute indices (ATIX) that don't run 1, 2, 3 … for each attribute."))
                .ToList();
            findings.AddRange(view.Raw.InformationTypes.Values
                .Where(i => i.UpdateInstruction == S101UpdateInstruction.Insert && !IndicesInSequence(i.Attributes))
                .Select(i => rule.RecordFinding(view, $"info:{i.RecordId}", $"Information record {i.RecordId} has attribute indices (ATIX) that don't run 1, 2, 3 … for each attribute.")));
            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0073</c> (Critical; S-100 Part 10a §10a-5.1.1–§10a-5.1.5):
    /// a parent index (<c>ATTR</c> <c>PAIX</c>) other than 0 points at another
    /// row of the same field.
    /// </summary>
    public static IValidationRule<S101DatasetView> ParentIndicesValid { get; } = Check(
        "100_0073", "Parent attribute indices point at a row",
        (view, rule) =>
        {
            var findings = view.Features
                .Where(f => !ParentsValid(f.Raw.Attributes))
                .Select(f => rule.Finding(view, f, $"{Describe(f)} has a parent attribute index (PAIX) that doesn't point at another row."))
                .ToList();
            findings.AddRange(view.Raw.InformationTypes.Values
                .Where(i => !ParentsValid(i.Attributes))
                .Select(i => rule.RecordFinding(view, $"info:{i.RecordId}", $"Information record {i.RecordId} has a parent attribute index (PAIX) that doesn't point at another row.")));
            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0074</c> (Critical; S-100 Part 10a §10a-5.1.1–§10a-5.1.5):
    /// in an inserted record, every attribute's update instruction
    /// (<c>ATIN</c>) is 1 (insert).
    /// </summary>
    public static IValidationRule<S101DatasetView> AttributeInstructionsInsert { get; } = Check(
        "100_0074", "Attributes of an inserted record are inserted",
        (view, rule) => view.Features
            .Where(f => f.Raw.UpdateInstruction == S101UpdateInstruction.Insert && f.Raw.Attributes.Any(a => a.UpdateInstruction != S101UpdateInstruction.Insert))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} is inserted but has an attribute whose ATIN isn't 1 (insert).")));

    /// <summary><c>S158-100-100_0075</c> (Critical; S-100 Part 10a §10a-4.4): every record id (<c>RCID</c>) is between 1 and 2³² − 2.</summary>
    public static IValidationRule<S101DatasetView> RecordIdsInRange { get; } = Check(
        "100_0075", "Record ids are between 1 and 2^32 - 2",
        (view, rule) => Records(view.Raw)
            .Where(r => r.Rcid is 0 or uint.MaxValue)
            .Select(r => rule.RecordFinding(view, r.RelatedId, $"Record (RCNM {r.Rcnm}) has RCID {r.Rcid}, outside 1 to 2^32 - 2.")));

    /// <summary>
    /// <c>S158-100-100_0076</c> (Critical; S-100 Part 10a §10a-5.2.1): a
    /// record's information associations are unique by target, association
    /// and role.
    /// </summary>
    public static IValidationRule<S101DatasetView> InformationAssociationsUnique { get; } = Check(
        "100_0076", "Information associations are unique",
        (view, rule) => view.Features
            .Where(f => f.InformationAssociations.GroupBy(a => (a.RecordId, a.NumericCode, a.RoleCode)).Any(g => g.Count() > 1))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} repeats an information association to the same record with the same association and role.")));

    /// <summary><c>S158-100-100_0077</c> (Critical; S-100 Part 10a §10a-5.2.2): every information association code (<c>INAS</c> <c>NIAC</c>) is declared in <c>IACS</c>.</summary>
    public static IValidationRule<S101DatasetView> InformationAssociationCodesDeclared { get; } = Check(
        "100_0077", "Information association codes are declared in IACS",
        (view, rule) => view.Features
            .SelectMany(f => f.InformationAssociations.Select(a => a.NumericCode).Distinct()
                .Where(c => !view.Raw.InformationAssociationCatalogue.ContainsKey(c))
                .Select(c => rule.Finding(view, f, $"{Describe(f)} has information association code {c}, which IACS doesn't declare."))));

    /// <summary><c>S158-100-100_0078</c> (Critical; S-100 Part 10a §10a-5.2.2): every information association role (<c>INAS</c> <c>NARC</c>) is declared in <c>ARCS</c>.</summary>
    public static IValidationRule<S101DatasetView> InformationRoleCodesDeclared { get; } = Check(
        "100_0078", "Information association roles are declared in ARCS",
        (view, rule) => view.Features
            .SelectMany(f => f.InformationAssociations.Select(a => a.RoleCode).Distinct()
                .Where(c => !view.Raw.RoleCatalogue.ContainsKey(c))
                .Select(c => rule.Finding(view, f, $"{Describe(f)} has information association role code {c}, which ARCS doesn't declare."))));

    /// <summary>
    /// <c>S158-100-100_0080</c> (Critical; S-100 Part 10a §10a-5.2.2): in an
    /// inserted record, every information association's update instruction
    /// (<c>IUIN</c>) is 1 (insert).
    /// </summary>
    public static IValidationRule<S101DatasetView> InformationAssociationInstructionsInsert { get; } = Check(
        "100_0080", "Information associations of an inserted record are inserted",
        (view, rule) => view.Features
            .Where(f => f.Raw.UpdateInstruction == S101UpdateInstruction.Insert && f.InformationAssociations.Any(a => a.UpdateInstruction != S101UpdateInstruction.Insert))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} is inserted but has an information association whose IUIN isn't 1 (insert).")));

    /// <summary><c>S158-100-100_0092</c> (Critical; S-100 Part 10a §10a-6.1.2.3): attribute codes (<c>ATCS</c> <c>ATCD</c>) are unique.</summary>
    public static IValidationRule<S101DatasetView> AttributeCatalogueUnique { get; } =
        UniqueCodes("100_0092", "ATCS", d => d.AttributeTypeCatalogue);

    /// <summary><c>S158-100-100_0094</c> (Critical; S-100 Part 10a §10a-6.1.2.3): attribute codes (<c>ATCS</c> <c>ATCD</c>) are defined in the feature catalogue.</summary>
    public static IValidationRule<S101DatasetView> AttributeCatalogueDefined { get; } =
        CodesDefined("100_0094", "ATCS", d => d.AttributeTypeCatalogue, fc => fc.Attributes);

    /// <summary><c>S158-100-100_0095</c> (Critical; S-100 Part 10a §10a-6.1.2.4): information type codes (<c>ITCS</c> <c>ITCD</c>) are unique.</summary>
    public static IValidationRule<S101DatasetView> InformationTypeCatalogueUnique { get; } =
        UniqueCodes("100_0095", "ITCS", d => d.InformationTypeCatalogue);

    /// <summary><c>S158-100-100_0097</c> (Critical; S-100 Part 10a §10a-6.1.2.4): information type codes (<c>ITCS</c> <c>ITCD</c>) are defined in the feature catalogue.</summary>
    public static IValidationRule<S101DatasetView> InformationTypeCatalogueDefined { get; } =
        CodesDefined("100_0097", "ITCS", d => d.InformationTypeCatalogue, fc => fc.InformationTypes.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase));

    /// <summary><c>S158-100-100_0098</c> (Critical; S-100 Part 10a §10a-6.1.2.5): feature type codes (<c>FTCS</c> <c>FTCD</c>) are unique.</summary>
    public static IValidationRule<S101DatasetView> FeatureTypeCatalogueUnique { get; } =
        UniqueCodes("100_0098", "FTCS", d => d.FeatureTypeCatalogue);

    /// <summary><c>S158-100-100_0100</c> (Critical; S-100 Part 10a §10a-6.1.2.5): feature type codes (<c>FTCS</c> <c>FTCD</c>) are defined in the feature catalogue.</summary>
    public static IValidationRule<S101DatasetView> FeatureTypeCatalogueDefined { get; } =
        CodesDefined("100_0100", "FTCS", d => d.FeatureTypeCatalogue, fc => fc.FeatureTypes.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase));

    /// <summary><c>S158-100-100_0101</c> (Critical; S-100 Part 10a §10a-6.1.2.6): information association codes (<c>IACS</c> <c>IACD</c>) are unique.</summary>
    public static IValidationRule<S101DatasetView> InformationAssociationCatalogueUnique { get; } =
        UniqueCodes("100_0101", "IACS", d => d.InformationAssociationCatalogue);

    /// <summary><c>S158-100-100_0103</c> (Critical; S-100 Part 10a §10a-6.1.2.6): information association codes (<c>IACS</c> <c>IACD</c>) are defined in the feature catalogue.</summary>
    public static IValidationRule<S101DatasetView> InformationAssociationCatalogueDefined { get; } =
        CodesDefined("100_0103", "IACS", d => d.InformationAssociationCatalogue, fc => fc.InformationAssociations);

    /// <summary><c>S158-100-100_0104</c> (Critical; S-100 Part 10a §10a-6.1.2.7): feature association codes (<c>FACS</c> <c>FACD</c>) are unique.</summary>
    public static IValidationRule<S101DatasetView> FeatureAssociationCatalogueUnique { get; } =
        UniqueCodes("100_0104", "FACS", d => d.FeatureAssociationCatalogue);

    /// <summary><c>S158-100-100_0106</c> (Critical; S-100 Part 10a §10a-6.1.2.7): feature association codes (<c>FACS</c> <c>FACD</c>) are defined in the feature catalogue.</summary>
    public static IValidationRule<S101DatasetView> FeatureAssociationCatalogueDefined { get; } =
        CodesDefined("100_0106", "FACS", d => d.FeatureAssociationCatalogue, fc => fc.FeatureAssociations);

    /// <summary><c>S158-100-100_0107</c> (Critical; S-100 Part 10a §10a-6.1.2.8): association role codes (<c>ARCS</c> <c>ARCD</c>) are unique.</summary>
    public static IValidationRule<S101DatasetView> RoleCatalogueUnique { get; } =
        UniqueCodes("100_0107", "ARCS", d => d.RoleCatalogue);

    /// <summary><c>S158-100-100_0109</c> (Critical; S-100 Part 10a §10a-6.1.2.8): association role codes (<c>ARCS</c> <c>ARCD</c>) are defined in the feature catalogue.</summary>
    public static IValidationRule<S101DatasetView> RoleCatalogueDefined { get; } =
        CodesDefined("100_0109", "ARCS", d => d.RoleCatalogue, fc => fc.Roles);

    /// <summary>
    /// <c>S158-100-100_0117</c> (Critical; S-100 Part 10a §10a-5.1.2.4,
    /// §10a-5.3.3): every information record's type code (<c>IRID</c>
    /// <c>NITC</c>) is declared in <c>ITCS</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> InformationTypeCodesDeclared { get; } = Check(
        "100_0117", "Information type codes are declared in ITCS",
        (view, rule) => view.Raw.InformationTypes.Values
            .Where(i => !view.Raw.InformationTypeCatalogue.ContainsKey(i.InformationTypeCode))
            .OrderBy(i => i.RecordId)
            .Select(i => rule.RecordFinding(view, $"info:{i.RecordId}", $"Information record {i.RecordId} has type code {i.InformationTypeCode}, which ITCS doesn't declare.")));

    /// <summary><c>S158-100-100_0139</c> (Critical; S-100 Part 10a §10a-7.2.4.2.2): a curve names one begin point.</summary>
    public static IValidationRule<S101DatasetView> OneBeginPoint { get; } = Check(
        "100_0139", "A curve has one begin point",
        (view, rule) => view.Raw.CurveSegments.Values
            .Where(c => c.PointAssociations.Count(p => p.Topology is 1 or 3) > 1)
            .OrderBy(c => c.RecordId)
            .Select(c => rule.SpatialFinding(view, RcnmCurve, c.RecordId, $"Curve {c.RecordId} has more than one begin point.")));

    /// <summary><c>S158-100-100_0140</c> (Critical; S-100 Part 10a §10a-7.2.4.2.2): a curve names one end point.</summary>
    public static IValidationRule<S101DatasetView> OneEndPoint { get; } = Check(
        "100_0140", "A curve has one end point",
        (view, rule) => view.Raw.CurveSegments.Values
            .Where(c => c.PointAssociations.Count(p => p.Topology is 2 or 3) > 1)
            .OrderBy(c => c.RecordId)
            .Select(c => rule.SpatialFinding(view, RcnmCurve, c.RecordId, $"Curve {c.RecordId} has more than one end point.")));

    /// <summary>
    /// <c>S158-100-100_0143</c> (Critical; S-100 Part 10a §10a-7.2.5.1): each
    /// composite curve component ends where the next begins, honouring each
    /// component's orientation. Was <c>S101-R-3.3</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> CompositeCurveContinuity { get; } = Check(
        "100_0143", "Composite curve components join end to start",
        (view, rule) =>
        {
            var doc = view.Raw;
            var cmf = S101SpatialGeometry.EffectiveCmf(doc.StructureInfo);
            var findings = new List<ValidationFinding>();
            foreach (var composite in doc.CompositeCurves.Values)
            {
                (int Y, int X)? previousEnd = null;
                for (int index = 0; index < composite.CurveComponents.Count; index++)
                {
                    var cu = composite.CurveComponents[index];
                    var path = new List<(int Y, int X)>();
                    if (!S101SpatialGeometry.AppendCurvePath(doc, cu.RecordName, cu.RecordId, cu.Orientation == 2, path) || path.Count == 0)
                        break; // 100_0010
                    if (previousEnd is { } pe && pe != path[0])
                    {
                        findings.Add(rule.RecordFinding(view, $"composite:{composite.RecordId}",
                            $"Composite curve {composite.RecordId} breaks at component {index}: the previous component ends at ({pe.Y}, {pe.X}) and this one starts at ({path[0].Y}, {path[0].X}).")
                            with
                        { Point = S101SpatialGeometry.ToGeoPosition(pe, cmf) });
                    }
                    previousEnd = path[^1];
                }
            }
            return findings;
        });

    /// <summary><c>S158-100-100_0145</c> (Critical; S-100 Part 7 §7-4.3.2, Part 10a §10a-7.2.6.1): a surface has one exterior ring.</summary>
    public static IValidationRule<S101DatasetView> OneExteriorRing { get; } = Check(
        "100_0145", "A surface has one exterior ring",
        (view, rule) => view.Raw.Surfaces.Values
            .Select(s => (Surface: s, Exteriors: S101SpatialGeometry.ResolveRings(view.Raw, s).Count(r => r.Usage == 1)))
            .Where(s => s.Exteriors != 1)
            .OrderBy(s => s.Surface.RecordId)
            .Select(s => rule.SpatialFinding(view, RcnmSurface, s.Surface.RecordId, $"Surface {s.Surface.RecordId} has {s.Exteriors} exterior rings; it must have one.")));

    /// <summary><c>S158-100-100_0146</c> (Critical; S-100 Part 7 §7-4.3.2, Part 10a §10a-7.2.6.1): every interior ring of a surface lies inside its exterior ring.</summary>
    public static IValidationRule<S101DatasetView> InteriorInsideExterior { get; } = Check(
        "100_0146", "Interior rings lie inside the exterior ring",
        (view, rule) => Surfaces(view)
            .Where(s => s.Exterior is { } e && s.Interiors.Any(i => !Area(e).Buffer(S101ValidationIndex.Tolerance).Covers(Area(i))))
            .Select(s => rule.SpatialFinding(view, RcnmSurface, s.Id, $"Surface {s.Id} has an interior ring outside its exterior ring.")));

    /// <summary>
    /// <c>S158-100-100_0147</c> (Critical; S-100 Part 7 §7-4.3.2, Part 10a
    /// §10a-7.2.6.1): an interior ring meets the exterior ring or another
    /// interior ring at one point at most.
    /// </summary>
    public static IValidationRule<S101DatasetView> InteriorTouchesOnce { get; } = Check(
        "100_0147", "An interior ring meets another ring at one point at most",
        (view, rule) => Surfaces(view)
            .Where(s => s.Interiors.Select((ring, i) => (ring, i)).Any(a =>
                (s.Exterior is { } e && SharesMoreThanOnePoint(e, a.ring))
                || s.Interiors.Skip(a.i + 1).Any(b => SharesMoreThanOnePoint(a.ring, b))))
            .Select(s => rule.SpatialFinding(view, RcnmSurface, s.Id, $"Surface {s.Id} has an interior ring that meets another ring at more than one point.")));

    /// <summary><c>S158-100-100_0148</c> (Critical; S-100 Part 7 §7-4.3.2, Part 10a §10a-7.2.6.1): an interior ring doesn't lie inside another interior ring.</summary>
    public static IValidationRule<S101DatasetView> InteriorNotInsideInterior { get; } = Check(
        "100_0148", "An interior ring doesn't lie inside another",
        (view, rule) => Surfaces(view)
            .Where(s => s.Interiors.Any(a => s.Interiors.Any(b => !ReferenceEquals(a, b) && Area(b).Covers(Area(a)))))
            .Select(s => rule.SpatialFinding(view, RcnmSurface, s.Id, $"Surface {s.Id} has an interior ring inside another interior ring.")));

    /// <summary>
    /// <c>S158-100-100_0149</c> (Critical; S-100 Part 10a §10a-6.1.2.5,
    /// §10a-7.3.2.1): every feature's type code (<c>FRID</c> <c>NFTC</c>) is
    /// declared in <c>FTCS</c>. Was <c>S101-R-1.1</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> FeatureTypeCodesDeclared { get; } = Check(
        "100_0149", "Feature type codes are declared in FTCS",
        (view, rule) => view.UnresolvedFeatures
            .Select(f => rule.Finding(view, f, $"Feature RCID {f.Raw.RecordId} has type code {f.Raw.FeatureTypeCode}, which FTCS doesn't declare.")));

    /// <summary><c>S158-100-100_0151</c> (Critical; S-100 Part 10a §10a-6.1.2.7, §10a-7.3.2.4): every feature association code (<c>FASC</c> <c>NFAC</c>) is declared in <c>FACS</c>.</summary>
    public static IValidationRule<S101DatasetView> FeatureAssociationCodesDeclared { get; } = Check(
        "100_0151", "Feature association codes are declared in FACS",
        (view, rule) => view.Features
            .SelectMany(f => f.FeatureAssociations.Select(a => a.NumericCode).Distinct()
                .Where(c => !view.Raw.FeatureAssociationCatalogue.ContainsKey(c))
                .Select(c => rule.Finding(view, f, $"{Describe(f)} has feature association code {c}, which FACS doesn't declare."))));

    /// <summary><c>S158-100-100_0152</c> (Critical; S-100 Part 10a §10a-6.1.2.8, §10a-7.3.2.4): every feature association role (<c>FASC</c> <c>NARC</c>) is declared in <c>ARCS</c>.</summary>
    public static IValidationRule<S101DatasetView> FeatureRoleCodesDeclared { get; } = Check(
        "100_0152", "Feature association roles are declared in ARCS",
        (view, rule) => view.Features
            .SelectMany(f => f.FeatureAssociations.Select(a => a.RoleCode).Distinct()
                .Where(c => !view.Raw.RoleCatalogue.ContainsKey(c))
                .Select(c => rule.Finding(view, f, $"{Describe(f)} has feature association role code {c}, which ARCS doesn't declare."))));

    /// <summary>
    /// <c>S158-100-100_0153</c> (Critical; S-100 Part 10a §10a-7.3.2.4): in an
    /// inserted feature record, every feature association's update instruction
    /// (<c>FAUI</c>) is 1 (insert).
    /// </summary>
    public static IValidationRule<S101DatasetView> FeatureAssociationInstructionsInsert { get; } = Check(
        "100_0153", "Feature associations of an inserted record are inserted",
        (view, rule) => view.Features
            .Where(f => f.Raw.UpdateInstruction == S101UpdateInstruction.Insert && f.FeatureAssociations.Any(a => a.UpdateInstruction != S101UpdateInstruction.Insert))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} is inserted but has a feature association whose FAUI isn't 1 (insert).")));

    /// <summary>
    /// Every rule in this class, in check-id order. Built on first use.
    /// </summary>
    public static ValidationRuleSet<S101DatasetView> Default => LazyDefault.Value;

    private static readonly Lazy<ValidationRuleSet<S101DatasetView>> LazyDefault = new(() => new(
        ElementsInCatalogue, PermittedPrimitive, AttributeBindings, ListedValues, ValueFormats, NoSelfAssociation,
        NoRepeatedAssociation, ReferencesResolve, AssociationBindings, CurveHasSegment, RingsDoNotSelfIntersect, RingsClosed,
        SpatialRecordsUsed, CurveFeaturesOnlyCurves, SpatialRecordNames, SurfaceFeaturesOnlySurfaces, ExteriorTouchesInteriorOnce,
        ExteriorClockwise, InteriorAnticlockwise, ExteriorNotInsideInterior, CurvesDoNotSelfIntersect,
        CurveHasPointAssociations, NoRepeatedVertices, ClosedCurveVertices, RecordsNotEmpty, SharedFoidSameContent,
        SharedFoidSamePrimitive, CurveBeginAndEnd, CurveUsedOncePerFeature, InsertedRecordVersionOne, CoordinatesInRange,
        AttributeCodesDeclared, AttributeIndicesSequence, ParentIndicesValid, AttributeInstructionsInsert, RecordIdsInRange,
        InformationAssociationsUnique, InformationAssociationCodesDeclared, InformationRoleCodesDeclared,
        InformationAssociationInstructionsInsert, AttributeCatalogueUnique, AttributeCatalogueDefined,
        InformationTypeCatalogueUnique, InformationTypeCatalogueDefined, FeatureTypeCatalogueUnique, FeatureTypeCatalogueDefined,
        InformationAssociationCatalogueUnique, InformationAssociationCatalogueDefined, FeatureAssociationCatalogueUnique,
        FeatureAssociationCatalogueDefined, RoleCatalogueUnique, RoleCatalogueDefined, InformationTypeCodesDeclared,
        OneBeginPoint, OneEndPoint, CompositeCurveContinuity, OneExteriorRing, InteriorInsideExterior, InteriorTouchesOnce,
        InteriorNotInsideInterior, FeatureTypeCodesDeclared, FeatureAssociationCodesDeclared, FeatureRoleCodesDeclared,
        FeatureAssociationInstructionsInsert));

    /// <summary>
    /// Applicable S-158:100 Critical checks that another rule here already
    /// reports, mapped to that rule's check: they describe the same condition
    /// in another Part.
    /// </summary>
    public static IReadOnlyDictionary<string, string> CoveredBy { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["100_0023"] = "100_0145",
        ["100_0035"] = "100_0143",
        ["100_0038"] = "100_0148",
        ["100_0039"] = "100_0146",
        ["100_0144"] = "100_0024",
    };

    /// <summary>
    /// The applicable S-158:100 Ed 1.0.0 Critical checks (S-158:101 Ed 1.1.0
    /// §5, Part 17 aside) this class doesn't implement, with why.
    /// </summary>
    public static IReadOnlyDictionary<string, string> NotImplemented { get; } = BuildNotImplemented();

    /// <summary>
    /// How many of the S-158:100 Ed 1.0.0 checks that apply to S-101
    /// (S-158:101 Ed 1.1.0 §5: the data checks of Parts 4a, 5, 5a, 7, 10a, 11
    /// and 17, less arcs and splines) <see cref="Default"/> implements, by
    /// class. A check in <see cref="CoveredBy"/> counts as implemented.
    /// </summary>
    public static ValidationCatalogueCoverage CheckCoverage => LazyCheckCoverage.Value;

    private static readonly Lazy<ValidationCatalogueCoverage> LazyCheckCoverage = new(() => new(
        Standard,
        Edition,
        nameof(S158Part100Rules),
        S158Part100Checks.ForS101.Select(c => (c.CheckId, S158CheckRule.SeverityOf(c.Classification))),
        Default.Rules.Select(r => r.SourceCheck)
            .OfType<ValidationCheckReference>()
            .Where(c => c.Standard == Standard)
            .Select(c => c.CheckId)
            .Concat(CoveredBy.Keys)));

    private static Dictionary<string, string> BuildNotImplemented()
    {
        var reasons = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string reason, params string[] ids)
        {
            foreach (var id in ids) reasons[id] = reason;
        }

        Add("Checks the raw ISO 8211 file (DDR, field repetition, null values, prohibited fields, record order, character set), which the reader doesn't keep.",
            "100_0052", "100_0053", "100_0054", "100_0060", "100_0067", "100_0068", "100_0069");
        Add("Checks that numeric codes in a catalogue field are unique; the reader keys the catalogue by code, so a repeat is lost.",
            "100_0093", "100_0096", "100_0099", "100_0102", "100_0105", "100_0108");
        Add("Checks update records against the dataset they update, or record versions across updates; with the exchange-set and update checks in #1827.",
            "100_0062", "100_0063", "100_0064", "100_0065", "100_0072", "100_0119", "100_0120", "100_0124", "100_0137", "100_0138",
            "100_0141", "100_0142", "100_0150", "100_0162");
        Add("Checks attributes carried on association fields (INAS, FASC) or THAS, which the reader doesn't keep.",
            "100_0079", "100_0081", "100_0082", "100_0083", "100_0084", "100_0154", "100_0155", "100_0156", "100_0157", "100_0158", "100_0159");
        Add("Needs the coordinate reference system records (CSID, CRSH, CSAX, VDAT) or the product specification's CRS and units, which the reader doesn't keep.",
            "100_0110", "100_0111", "100_0114", "100_0121", "100_0126", "100_0252", "100_0253", "100_0254");
        Add("Needs coordinate fields the reader merges: repeated C2IT tuples, or mixed coordinate list fields in one record.",
            "100_0025", "100_0026", "100_0125");
        Add("Needs the information associations of information records, which the reader doesn't keep.", "100_0011");
        Add("Not encodable in ISO 8211: indirect positions (GM_PointRef) and per-primitive CRSs.", "100_0014", "100_0020");
        Add("Spline knots and derivatives; S-101 has no splines (S-158:101 §5).", "100_0122", "100_0123");
        Add("The check's text ends in a question mark, and producers encode surface features with several surfaces (QualityOfBathymetricData, DockArea), so whether it applies isn't clear.", "100_0041");
        Add("The check's text includes curves, whose SPAS orientation is 1 or 2, so its intent for ORNT 255 isn't clear.", "100_0043");
        Add("Compares PTAS points with the first and last coordinates of the segment. Producers' C2IL repeats them, but the reader and writer model C2IL as the intermediate coordinates only, so the writer's own cells would fail; deferred until the writer writes whole segments.",
            "100_0135", "100_0136");
        return reasons;
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static IValidationRule<S101DatasetView> Check(
        string checkId, string description, Func<S101DatasetView, S158CheckRule, IEnumerable<ValidationFinding>> evaluate)
    {
        var check = S158Part100Checks.Get(checkId);
        var clause = check.ClauseReference is { } reference
            ? $"S-100 {string.Join(", ", check.StandardsDocuments)} {reference}"
            : $"S-100 {string.Join(", ", check.StandardsDocuments)}";
        var rule = new S158CheckRule($"S158-100-{checkId}", S158CheckRule.SeverityOf(check.Classification));
        return S158CheckRule.Build(rule,
            description,
            new ValidationCheckReference(Standard, Edition, checkId, clause),
            evaluate);
    }

    private static string Describe(S101FeatureView f) => $"{f.FeatureTypeAcronym ?? "Feature"} {f.FoidKey}";

    private static bool Exists(S101Document doc, byte rcnm, uint rcid) => rcnm switch
    {
        RcnmCurve => doc.CurveSegments.ContainsKey(rcid),
        RcnmCompositeCurve => doc.CompositeCurves.ContainsKey(rcid),
        RcnmSurface => doc.Surfaces.ContainsKey(rcid),
        RcnmPoint => doc.Points.ContainsKey(rcid),
        RcnmMultiPoint => doc.MultiPoints.ContainsKey(rcid),
        _ => false,
    };

    private static string? PrimitiveName(byte rcnm) => S101ValidationIndex.PrimitiveOf(rcnm) switch
    {
        S101Primitive.Point => "point",
        S101Primitive.MultiPoint => "pointSet",
        S101Primitive.Curve => "curve",
        S101Primitive.Surface => "surface",
        _ => null,
    };

    private static List<(int Y, int X)> Path(S101Document doc, S101CurveSegmentRecord curve)
    {
        var path = new List<(int Y, int X)>();
        S101SpatialGeometry.AppendCurvePath(doc, RcnmCurve, curve.RecordId, reverse: false, path);
        return path;
    }

    /// <summary>The vertices with consecutive repeats removed (producers repeat a segment's end points in C2IL).</summary>
    private static List<(int Y, int X)> Dedupe(List<(int Y, int X)> path)
    {
        var result = new List<(int Y, int X)>(path.Count);
        foreach (var p in path)
        {
            if (result.Count == 0 || result[^1] != p) result.Add(p);
        }
        return result;
    }

    private static LineString? Line(List<(int Y, int X)> path)
    {
        var vertices = Dedupe(path);
        return vertices.Count >= 2 ? S101ValidationIndex.Factory.CreateLineString(S101ValidationIndex.Coordinates(vertices)) : null;
    }

    private static Polygon Area(LinearRing ring) => S101ValidationIndex.Factory.CreatePolygon(ring);

    private static bool SharesMoreThanOnePoint(LinearRing a, LinearRing b)
    {
        if (!a.EnvelopeInternal.Intersects(b.EnvelopeInternal)) return false;
        var shared = a.Intersection(b);
        if (shared.IsEmpty) return false;
        return shared.Dimension >= Dimension.Curve || shared.NumPoints > 1;
    }

    private sealed record SurfaceRings(uint Id, LinearRing? Exterior, List<LinearRing> Interiors)
    {
        public IEnumerable<LinearRing> Rings => Exterior is null ? Interiors : Interiors.Prepend(Exterior);
    }

    /// <summary>
    /// The closed rings of every surface a surface feature uses, with
    /// consecutive repeated vertices removed.
    /// </summary>
    private static List<SurfaceRings> Surfaces(S101DatasetView view) => S101ValidationIndex.For(view).Memo("s158-100:rings", () =>
    {
        var ids = view.Features.SelectMany(f => f.SpatialAssociations).Where(sa => sa.RecordName == RcnmSurface).Select(sa => sa.RecordId).ToHashSet();
        var result = new List<SurfaceRings>();
        foreach (var id in ids.Order())
        {
            if (!view.Raw.Surfaces.TryGetValue(id, out var surface)) continue;
            LinearRing? exterior = null;
            var interiors = new List<LinearRing>();
            foreach (var (points, usage) in S101SpatialGeometry.ResolveRings(view.Raw, surface))
            {
                if (points is null) continue;
                var vertices = Dedupe(points);
                if (vertices.Count < 4 || vertices[0] != vertices[^1]) continue; // 100_0024
                var ring = S101ValidationIndex.Factory.CreateLinearRing(S101ValidationIndex.Coordinates(vertices));
                if (usage == 2) interiors.Add(ring);
                else exterior ??= ring;
            }
            result.Add(new SurfaceRings(id, exterior, interiors));
        }
        return result;
    });

    private static IEnumerable<ValidationFinding> MixedPrimitive(S101DatasetView view, S158CheckRule rule, S101Primitive primitive, string name)
        => view.Features
            .Where(f => f.SpatialAssociations.Count > 1
                && S101ValidationIndex.PrimitiveOf(f) == primitive
                && f.SpatialAssociations.Any(sa => S101ValidationIndex.PrimitiveOf(sa.RecordName) != primitive))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} is a {name} feature that also references other geometry."));

    private static List<List<S101FeatureView>> SharedFoids(S101DatasetView view)
        => S101ValidationIndex.For(view).Memo("s158-100:shared-foids", () => view.Features
            .GroupBy(f => f.FoidKey, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.ToList())
            .ToList());

    private static bool SameAttributes(S101FeatureView a, S101FeatureView b)
        => a.Raw.Attributes.Select(x => (x.NumericCode, x.ParentIndex, x.Value))
            .SequenceEqual(b.Raw.Attributes.Select(x => (x.NumericCode, x.ParentIndex, x.Value)));

    private static bool IndicesInSequence(IReadOnlyList<S101Attribute> attributes)
    {
        foreach (var group in attributes.GroupBy(a => (a.NumericCode, a.ParentIndex)))
        {
            ushort expected = 1;
            foreach (var a in group)
            {
                if (a.Index != expected++) return false;
            }
        }
        return true;
    }

    private static bool ParentsValid(IReadOnlyList<S101Attribute> attributes)
    {
        for (int i = 0; i < attributes.Count; i++)
        {
            var parent = attributes[i].ParentIndex;
            if (parent != 0 && (parent > attributes.Count || parent == i + 1)) return false;
        }
        return true;
    }

    private static IEnumerable<(byte Rcnm, uint Rcid, int Version, S101UpdateInstruction Instruction, string RelatedId)> Records(S101Document doc)
    {
        foreach (var f in doc.Features) yield return (RcnmFeature, f.RecordId, f.RecordVersion, f.UpdateInstruction, $"feature:{f.RecordId}");
        foreach (var i in doc.InformationTypes.Values) yield return (RcnmInformation, i.RecordId, i.RecordVersion, i.UpdateInstruction, $"info:{i.RecordId}");
        foreach (var p in doc.Points.Values) yield return (RcnmPoint, p.RecordId, p.RecordVersion, p.UpdateInstruction, $"point:{p.RecordId}");
        foreach (var m in doc.MultiPoints.Values) yield return (RcnmMultiPoint, m.RecordId, m.RecordVersion, m.UpdateInstruction, $"multipoint:{m.RecordId}");
        foreach (var c in doc.CurveSegments.Values) yield return (RcnmCurve, c.RecordId, c.RecordVersion, c.UpdateInstruction, $"curve:{c.RecordId}");
        foreach (var c in doc.CompositeCurves.Values) yield return (RcnmCompositeCurve, c.RecordId, c.RecordVersion, c.UpdateInstruction, $"composite:{c.RecordId}");
        foreach (var s in doc.Surfaces.Values) yield return (RcnmSurface, s.RecordId, s.RecordVersion, s.UpdateInstruction, $"surf:{s.RecordId}");
    }

    private static IValidationRule<S101DatasetView> UniqueCodes(string checkId, string field, Func<S101Document, IReadOnlyDictionary<ushort, string>> catalogue)
        => Check(checkId, $"{field} codes are unique", (view, rule) => catalogue(view.Raw)
            .GroupBy(e => e.Value, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => rule.DatasetFinding(view, $"{field} declares '{g.Key}' {g.Count()} times (numeric codes {string.Join(", ", g.Select(e => e.Key).Order())}).")));

    private static IValidationRule<S101DatasetView> CodesDefined(
        string checkId, string field, Func<S101Document, IReadOnlyDictionary<ushort, string>> catalogue, Func<Catalogue, IReadOnlySet<string>> defined)
        => Check(checkId, $"{field} codes are defined in the feature catalogue", (view, rule) =>
        {
            if (view.Decoder is not { } decoder) return [];
            var names = defined(Catalogue.For(decoder));
            return catalogue(view.Raw).Values.Where(v => !names.Contains(v)).Order(StringComparer.Ordinal)
                .Select(v => rule.DatasetFinding(view, $"{field} declares '{v}', which the feature catalogue doesn't define."));
        });

    /// <summary>
    /// Whether <paramref name="value"/> has the format of the S-100 value type
    /// <paramref name="valueType"/> (S-100 Part 1, Part 10a §10a-5.1.5).
    /// Types this doesn't know pass.
    /// </summary>
    private static bool HasFormat(string valueType, string value) => valueType.ToLowerInvariant() switch
    {
        "integer" or "enumeration" => value.Split(';', ',').All(v => long.TryParse(v.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)),
        "real" => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
        "boolean" => value is "0" or "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("false", StringComparison.OrdinalIgnoreCase),
        "time" => IsTime(value),
        _ => true,
    };

    private static bool IsTime(string value)
    {
        var digits = value.TrimEnd('Z');
        var offset = digits.IndexOfAny(['+', '-']);
        if (offset >= 0) digits = digits[..offset];
        return digits.Length == 6 && digits.All(char.IsAsciiDigit);
    }

    /// <summary>The feature catalogue, indexed for the checks; built once per decoder.</summary>
    internal sealed class Catalogue
    {
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FeatureCatalogueDecoder, Catalogue> Cache = new();

        private readonly Dictionary<string, Dictionary<string, Multiplicity>?> _bindings = new(StringComparer.OrdinalIgnoreCase);

        private Catalogue(FeatureCatalogue fc)
        {
            FeatureTypes = fc.FeatureTypes.Where(t => !string.IsNullOrEmpty(t.Code)).DistinctBy(t => t.Code, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(t => t.Code, StringComparer.OrdinalIgnoreCase);
            InformationTypes = fc.InformationTypes.Where(t => !string.IsNullOrEmpty(t.Code)).DistinctBy(t => t.Code, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(t => t.Code, StringComparer.OrdinalIgnoreCase);
            Attributes = fc.SimpleAttributes.Select(a => a.Code).Concat(fc.ComplexAttributes.Select(a => a.Code)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Roles = fc.Roles.Select(r => r.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
            FeatureAssociations = fc.FeatureAssociations.Select(a => a.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
            InformationAssociations = fc.InformationAssociations.Select(a => a.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
            SubAttributes = fc.ComplexAttributes.Where(c => !string.IsNullOrEmpty(c.Code)).GroupBy(c => c.Code, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => (IReadOnlySet<string>)g.SelectMany(c => c.SubAttributeBindings).Select(b => b.AttributeRef).ToHashSet(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        }

        public Dictionary<string, FeatureType> FeatureTypes { get; }

        public Dictionary<string, InformationType> InformationTypes { get; }

        public IReadOnlySet<string> Attributes { get; }

        public IReadOnlySet<string> Roles { get; }

        public IReadOnlySet<string> FeatureAssociations { get; }

        public IReadOnlySet<string> InformationAssociations { get; }

        public Dictionary<string, IReadOnlySet<string>> SubAttributes { get; }

        public static Catalogue For(FeatureCatalogueDecoder decoder) => Cache.GetValue(decoder, d => new Catalogue(d.Catalogue));

        /// <summary>The attribute bindings of a feature type and its super-types, or <see langword="null"/> when it isn't in the catalogue.</summary>
        public Dictionary<string, Multiplicity>? Bindings(string type)
        {
            if (_bindings.TryGetValue(type, out var cached)) return cached;
            Dictionary<string, Multiplicity>? bindings = null;
            if (FeatureTypes.ContainsKey(type))
            {
                bindings = new Dictionary<string, Multiplicity>(StringComparer.OrdinalIgnoreCase);
                foreach (var t in Chain(type))
                {
                    foreach (var b in t.AttributeBindings.Where(b => !string.IsNullOrEmpty(b.AttributeRef)))
                        bindings.TryAdd(b.AttributeRef, b.Multiplicity);
                }
            }
            _bindings[type] = bindings;
            return bindings;
        }

        public bool BindsFeature(string type, string association, string role, string target)
        {
            var targets = Chain(target).Select(t => t.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Chain(type).SelectMany(t => t.FeatureBindings).Any(b =>
                string.Equals(b.AssociationRef, association, StringComparison.OrdinalIgnoreCase)
                && string.Equals(b.RoleRef, role, StringComparison.OrdinalIgnoreCase)
                && b.FeatureTypeRefs.Append(b.FeatureTypeRef).Any(targets.Contains));
        }

        public bool BindsInformation(string type, string association, string role, string target)
        {
            var targets = InformationChain(target).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Chain(type).SelectMany(t => t.InformationBindings).Any(b =>
                string.Equals(b.AssociationRef, association, StringComparison.OrdinalIgnoreCase)
                && string.Equals(b.RoleRef, role, StringComparison.OrdinalIgnoreCase)
                && b.InformationTypeRefs.Append(b.InformationTypeRef).Any(targets.Contains));
        }

        private IEnumerable<FeatureType> Chain(string type)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var current = FeatureTypes.GetValueOrDefault(type);
            while (current is not null && seen.Add(current.Code))
            {
                yield return current;
                current = current.SuperType is { } super ? FeatureTypes.GetValueOrDefault(super) : null;
            }
        }

        private IEnumerable<string> InformationChain(string type)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var current = InformationTypes.GetValueOrDefault(type);
            while (current is not null && seen.Add(current.Code))
            {
                yield return current.Code;
                current = current.SuperType is { } super ? InformationTypes.GetValueOrDefault(super) : null;
            }
        }
    }
}
