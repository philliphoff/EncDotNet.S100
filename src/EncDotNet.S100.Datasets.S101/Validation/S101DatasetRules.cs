using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>
/// The default <see cref="ValidationRuleSet{TModel}"/> for an S-101 dataset,
/// evaluated through the spec-vocabulary <see cref="S101DatasetView"/> façade:
/// the IHO S-158:101 Ed 1.1.0 ENC validation checks this pack implements, and
/// a few generic S-100 rules.
/// </summary>
/// <remarks>
/// <para>
/// A rule that implements an S-158:101 check has the id <c>S158-101-</c> plus
/// the check id (<c>S158-101-101_1226</c>), the severity of the check's class
/// (Critical Error → <see cref="ValidationSeverity.Critical"/>, Error,
/// Warning) and a <see cref="IValidationRule{TModel}.SourceCheck"/> citing the
/// check and the S-101 clause it conforms to. The class comes from the
/// generated catalogue (<c>S158Part101Checks</c>), so it can't drift. The
/// finding messages are our own; the IHO check text isn't reproduced. See
/// <c>docs/design/enc-validation-checks.md</c> §4.4.
/// </para>
/// <para>
/// The generic rules (<c>S101-R-*</c>) check catalogue resolution, attribute
/// bindings, record references, rings and coordinate ranges; they have no
/// S-158:101 counterpart. <c>S101-PROJ-PARSE</c> is a placeholder for reader
/// diagnostics.
/// </para>
/// <para>
/// Finding payloads: a feature finding has <c>RelatedFeatureId</c>
/// <c>"{agency}:{FIDN}.{FIDS}"</c>; a spatial record finding has
/// <c>"surf:{RCID}"</c>, <c>"curve:{RCID}"</c> or <c>"point:{RCID}"</c>.
/// </para>
/// </remarks>
public static partial class S101DatasetRules
{
    /// <summary>
    /// <c>S101-R-1.1</c> — Every feature record's
    /// <see cref="S101FeatureRecord.FeatureTypeCode"/> must resolve to
    /// a Feature Catalogue acronym through the dataset's embedded
    /// <see cref="S101Document.FeatureTypeCatalogue"/>.
    /// </summary>
    /// <remarks>
    /// Spec reference: S-101 Edition 1.2.0 §6 (Encoding) and S-100
    /// Part 10a §4.3 — the FRID record's feature type code is a
    /// numeric reference into the embedded feature-type catalogue.
    /// Implements the <c>s101-enc</c> skill review checklist item
    /// "feature type code resolves to FC acronym".
    /// </remarks>
    public static IValidationRule<S101DatasetView> FeatureTypeResolves { get; } =
        ValidationRuleBuilder.RuleFor<S101DatasetView>("S101-R-1.1")
            .WithDescription("Every feature record's feature type code must resolve to an FC acronym.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((view, _) =>
            {
                var datasetId = view.Raw.Identification.DatasetName;
                var findings = new List<ValidationFinding>();
                foreach (var f in view.UnresolvedFeatures)
                {
                    findings.Add(new ValidationFinding
                    {
                        RuleId = "S101-R-1.1",
                        Severity = ValidationSeverity.Error,
                        Message = $"Feature (RCID {f.Raw.RecordId}) has feature type code " +
                            $"{f.Raw.FeatureTypeCode} which is not declared in the dataset's " +
                            "feature type catalogue.",
                        DatasetId = datasetId,
                        RelatedFeatureId = f.FoidKey,
                    }.At(view.Locate(f)));
                }
                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S101-R-1.2</c> — Every attribute on every feature must
    /// resolve through <see cref="S101Document.AttributeTypeCatalogue"/>
    /// AND be bound where it sits: a top-level attribute (<c>PAIX</c> 0)
    /// must be a permitted attribute of the host feature class per the
    /// Feature Catalogue (including inherited bindings from any super-type
    /// chain); a sub-attribute (<c>PAIX</c> &gt; 0) must be a sub-attribute
    /// binding of the complex attribute its <c>PAIX</c> points at.
    /// </summary>
    /// <remarks>
    /// Spec reference: S-101 Edition 1.2.0 §6, S-100 Part 5 (ISO
    /// 19110) — feature-type attribute bindings define the set of
    /// attributes a feature instance may carry. Implements the
    /// <c>s101-enc</c> skill review checklist items "attribute codes
    /// resolve" and "attribute bindings match FC for feature class".
    /// Degrades to a no-op when no <see cref="FeatureCatalogueDecoder"/>
    /// is available (the decoder lookup returned <c>null</c>).
    /// </remarks>
    public static IValidationRule<S101DatasetView> AttributeBindingsValid { get; } =
        ValidationRuleBuilder.RuleFor<S101DatasetView>("S101-R-1.2")
            .WithDescription("Every attribute's numeric code must resolve and its acronym must be a permitted attribute of the host feature class.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((view, _) =>
            {
                var findings = new List<ValidationFinding>();
                var datasetId = view.Raw.Identification.DatasetName;
                Dictionary<string, HashSet<string>>? complexBindings = null;

                foreach (var f in view.Features)
                {
                    foreach (var a in f.Attributes)
                    {
                        if (a.Acronym is null)
                        {
                            findings.Add(new ValidationFinding
                            {
                                RuleId = "S101-R-1.2",
                                Severity = ValidationSeverity.Error,
                                Message = $"Feature '{f.FeatureTypeAcronym ?? f.Raw.FeatureTypeCode.ToString(CultureInfo.InvariantCulture)}' " +
                                    $"(RCID {f.Raw.RecordId}) carries attribute code {a.NumericCode} " +
                                    "which is not declared in the dataset's attribute type catalogue.",
                                DatasetId = datasetId,
                                RelatedFeatureId = f.FoidKey,
                            }.At(view.Locate(f)));
                        }
                    }

                    if (view.Decoder is null || f.FeatureTypeAcronym is null)
                        continue;

                    var permitted = CollectPermittedAttributes(view.Decoder, f.FeatureTypeAcronym);
                    if (permitted is null)
                        continue; // Unknown feature class; R-1.1 already fires.

                    complexBindings ??= CollectComplexSubAttributes(view.Decoder);
                    foreach (var a in f.Attributes)
                    {
                        if (a.Acronym is null) continue;

                        string? message;
                        if (a.ParentIndex == 0)
                        {
                            if (permitted.Contains(a.Acronym)) continue;
                            message = $"Feature '{f.FeatureTypeAcronym}' (RCID {f.Raw.RecordId}) carries " +
                                $"attribute '{a.Acronym}' which is not bound to that feature class in the " +
                                "S-101 Feature Catalogue.";
                        }
                        else
                        {
                            var parent = a.ParentIndex <= f.Attributes.Count
                                ? f.Attributes[a.ParentIndex - 1].Acronym
                                : null;
                            if (parent is not null && complexBindings.TryGetValue(parent, out var subs))
                            {
                                if (subs.Contains(a.Acronym)) continue;
                                message = $"Feature '{f.FeatureTypeAcronym}' (RCID {f.Raw.RecordId}) carries " +
                                    $"attribute '{a.Acronym}' inside complex attribute '{parent}', which does " +
                                    "not bind it in the S-101 Feature Catalogue.";
                            }
                            else
                            {
                                message = $"Feature '{f.FeatureTypeAcronym}' (RCID {f.Raw.RecordId}) carries " +
                                    $"attribute '{a.Acronym}' whose parent index {a.ParentIndex} does not " +
                                    "point at a complex attribute of the feature.";
                            }
                        }

                        findings.Add(new ValidationFinding
                        {
                            RuleId = "S101-R-1.2",
                            Severity = ValidationSeverity.Error,
                            Message = message,
                            DatasetId = datasetId,
                            RelatedFeatureId = f.FoidKey,
                        }.At(view.Locate(f)));
                    }
                }

                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S158-101-101_0005</c> (Warning; S-101 PS §4.4): Feature Object
    /// Identifier triples (<c>producingAgency</c>, <c>FIDN</c>, <c>FIDS</c>)
    /// are unique across <see cref="S101DatasetView.Features"/>. Each
    /// duplicate emits one finding; the first occurrence is the anchor and
    /// isn't flagged. Was <c>S101-R-2.1</c> (Error).
    /// </summary>
    public static IValidationRule<S101DatasetView> FoidUniqueness { get; } = Check(
        "101_0005", "Feature object identifiers are unique within the dataset",
        (view, rule) =>
        {
            var anchors = new Dictionary<string, S101FeatureView>(StringComparer.Ordinal);
            var findings = new List<ValidationFinding>();
            foreach (var f in view.Features)
            {
                var key = f.FoidKey;
                if (anchors.TryGetValue(key, out var anchor))
                {
                    findings.Add(rule.Finding(view, f,
                        $"Duplicate FOID '{key}': feature RCID {f.Raw.RecordId} repeats the identifier first used by feature RCID {anchor.Raw.RecordId}."));
                }
                else
                {
                    anchors[key] = f;
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S101-R-3.1</c> — Every spatial association on every feature
    /// must reference a record present in the matching
    /// <c>(RecordName, RecordId)</c> dictionary of the document.
    /// </summary>
    /// <remarks>
    /// Spec reference: S-100 Part 10a §4.3.3 — the SPAS field carries
    /// (RCNM, RCID, orientation) tuples that must resolve to a point
    /// (110), multipoint (115), curve (120), composite curve (125),
    /// or surface (130) record present in the same dataset.
    /// Implements the <c>s101-enc</c> skill review checklist item
    /// "spatial association referential integrity".
    /// </remarks>
    public static IValidationRule<S101DatasetView> SpatialAssociationsResolve { get; } =
        ValidationRuleBuilder.RuleFor<S101DatasetView>("S101-R-3.1")
            .WithDescription("Every spatial association must reference an existing spatial record.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((view, _) =>
            {
                var datasetId = view.Raw.Identification.DatasetName;
                var findings = new List<ValidationFinding>();
                foreach (var f in view.Features)
                {
                    foreach (var sa in f.SpatialAssociations)
                    {
                        if (view.TryGetSpatial(sa, out var _record)) continue;
                        findings.Add(new ValidationFinding
                        {
                            RuleId = "S101-R-3.1",
                            Severity = ValidationSeverity.Error,
                            Message = $"Feature '{f.FeatureTypeAcronym ?? f.Raw.FeatureTypeCode.ToString(CultureInfo.InvariantCulture)}' " +
                                $"(RCID {f.Raw.RecordId}) references spatial record " +
                                $"(RCNM={sa.RecordName}, RCID={sa.RecordId}) which is not present in the dataset.",
                            DatasetId = datasetId,
                            RelatedFeatureId = f.FoidKey,
                        }.At(view.Locate(f)));
                    }
                }
                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S101-R-3.2</c> — Every surface record's rings (exterior and
    /// interior) must be closed and contain at least three distinct
    /// vertices. A ring is closed when its constituent curves form a
    /// cycle (end of the last curve equals start of the first), walking
    /// each curve, composite curve component, and ring association in its
    /// encoded orientation; a degenerate ring (fewer than three distinct
    /// points) is reported regardless of closure per the design note §8.2.
    /// </summary>
    /// <remarks>
    /// Spec reference: S-100 Part 10a §4.3.3 (Surface records) and
    /// ISO 19107 — a polygon boundary is a closed simple ring.
    /// Implements the <c>s101-enc</c> skill review checklist item
    /// "surface ring closure".
    /// </remarks>
    public static IValidationRule<S101DatasetView> SurfaceRingsClosed { get; } =
        ValidationRuleBuilder.RuleFor<S101DatasetView>("S101-R-3.2")
            .WithDescription("Surface rings must be closed and contain at least three distinct vertices.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((view, _) =>
            {
                var datasetId = view.Raw.Identification.DatasetName;
                var findings = new List<ValidationFinding>();
                foreach (var surface in view.Raw.Surfaces.Values)
                {
                    EvaluateSurface(view, surface, datasetId, findings);
                }
                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S101-R-3.3</c> — Composite curve continuity: when iterating
    /// a composite curve's component curves in their declared order
    /// (and honouring per-component orientation), the end point of
    /// each curve segment must equal the start point of the next.
    /// </summary>
    /// <remarks>
    /// Spec reference: S-100 Part 10a §4.3.3 (Composite curve
    /// records) and ISO 19107 — a composite curve is a connected
    /// sequence of curve segments.
    /// </remarks>
    public static IValidationRule<S101DatasetView> CompositeCurveContinuity { get; } =
        ValidationRuleBuilder.RuleFor<S101DatasetView>("S101-R-3.3")
            .WithDescription("Composite curve component endpoints must be continuous.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((view, _) =>
            {
                var datasetId = view.Raw.Identification.DatasetName;
                var findings = new List<ValidationFinding>();
                foreach (var composite in view.Raw.CompositeCurves.Values)
                {
                    EvaluateComposite(view, composite, datasetId, findings);
                }
                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S101-R-4.1</c> — Enumerated simple-attribute values must be
    /// one of the listed values declared for that attribute by the
    /// Feature Catalogue. Issued as a warning because authoring tools
    /// sometimes carry out-of-domain codes that are nonetheless
    /// renderable.
    /// </summary>
    /// <remarks>
    /// Spec reference: S-100 Part 5 (ISO 19110) — listed-value
    /// attributes constrain values to a closed code list.
    /// Implements the <c>s101-enc</c> skill review checklist item
    /// "enumerated attribute domain conformance". Degrades to a
    /// no-op when no decoder is available.
    /// </remarks>
    public static IValidationRule<S101DatasetView> EnumeratedAttributeDomain { get; } =
        ValidationRuleBuilder.RuleFor<S101DatasetView>("S101-R-4.1")
            .WithDescription("Enumerated attribute values must be one of the listed values declared by the Feature Catalogue.")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((view, _) =>
            {
                if (view.Decoder is null) return Array.Empty<ValidationFinding>();
                var datasetId = view.Raw.Identification.DatasetName;
                var findings = new List<ValidationFinding>();
                foreach (var f in view.Features)
                {
                    foreach (var a in f.Attributes)
                    {
                        if (a.Acronym is null) continue;
                        if (string.IsNullOrEmpty(a.Value)) continue;
                        if (!view.Decoder.IsEnumeratedAttribute(a.Acronym)) continue;
                        if (view.Decoder.ResolveListedValue(a.Acronym, a.Value) is not null) continue;

                        findings.Add(new ValidationFinding
                        {
                            RuleId = "S101-R-4.1",
                            Severity = ValidationSeverity.Warning,
                            Message = $"Feature '{f.FeatureTypeAcronym ?? "?"}' (RCID {f.Raw.RecordId}) " +
                                $"attribute '{a.Acronym}' value '{a.Value}' is not a listed value of the " +
                                "S-101 Feature Catalogue.",
                            DatasetId = datasetId,
                            RelatedFeatureId = f.FoidKey,
                        }.At(view.Locate(f)));
                    }
                }
                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S101-R-5.1</c> — Every resolved coordinate (latitude /
    /// longitude after applying the dataset's coordinate
    /// multiplication factors) on every point, multi-point,
    /// curve-segment intermediate coordinate, and composite-curve
    /// vertex must lie within the WGS-84 bounds: latitude in
    /// <c>[-90, 90]</c>, longitude in <c>[-180, 180]</c>.
    /// </summary>
    /// <remarks>
    /// Spec reference: S-100 Part 10b §6.2 (geographic coordinates
    /// for <c>EPSG:4326</c>) — the same bounds the GML packs apply.
    /// Issued as a warning because some chart compilers permit
    /// dateline-crossing geometry whose normalised form falls
    /// slightly outside the canonical range.
    /// </remarks>
    public static IValidationRule<S101DatasetView> CoordinatesInWgs84Range { get; } =
        ValidationRuleBuilder.RuleFor<S101DatasetView>("S101-R-5.1")
            .WithDescription("Resolved coordinates must lie within the WGS-84 latitude/longitude ranges.")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((view, _) =>
            {
                var datasetId = view.Raw.Identification.DatasetName;
                var (cmfX, cmfY) = EffectiveCmf(view.Raw.StructureInfo);
                var findings = new List<ValidationFinding>();

                foreach (var p in view.Raw.Points.Values)
                {
                    var (lat, lon) = ToLatLon(p.Y, p.X, cmfY, cmfX);
                    EmitIfOutOfRange(findings, datasetId, $"point:{p.RecordId}", "Point", lat, lon);
                }
                foreach (var mp in view.Raw.MultiPoints.Values)
                {
                    foreach (var pt in mp.Points)
                    {
                        var (lat, lon) = ToLatLon(pt.Y, pt.X, cmfY, cmfX);
                        EmitIfOutOfRange(findings, datasetId, $"multipoint:{mp.RecordId}", "MultiPoint", lat, lon);
                    }
                }
                foreach (var cs in view.Raw.CurveSegments.Values)
                {
                    foreach (var ic in cs.IntermediateCoordinates)
                    {
                        var (lat, lon) = ToLatLon(ic.Y, ic.X, cmfY, cmfX);
                        EmitIfOutOfRange(findings, datasetId, $"curve:{cs.RecordId}", "CurveSegment", lat, lon);
                    }
                }
                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S101-R-5.2</c> — Every information association on every
    /// feature must reference an information-type record present in
    /// <see cref="S101Document.InformationTypes"/>. Issued as a
    /// warning because unresolved information associations degrade
    /// gracefully (the feature still renders) but lose the linked
    /// information content.
    /// </summary>
    /// <remarks>
    /// Spec reference: S-100 Part 10a §4.3.3 (INAS field on feature
    /// records) — the association references an information record
    /// by RCID. Implements the <c>s101-enc</c> skill review checklist
    /// item "information association referential integrity".
    /// </remarks>
    public static IValidationRule<S101DatasetView> InformationAssociationsResolve { get; } =
        ValidationRuleBuilder.RuleFor<S101DatasetView>("S101-R-5.2")
            .WithDescription("Information associations must reference an existing information-type record.")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((view, _) =>
            {
                var datasetId = view.Raw.Identification.DatasetName;
                var findings = new List<ValidationFinding>();
                foreach (var f in view.Features)
                {
                    foreach (var ia in f.InformationAssociations)
                    {
                        if (view.Raw.InformationTypes.ContainsKey(ia.RecordId)) continue;
                        findings.Add(new ValidationFinding
                        {
                            RuleId = "S101-R-5.2",
                            Severity = ValidationSeverity.Warning,
                            Message = $"Feature '{f.FeatureTypeAcronym ?? "?"}' (RCID {f.Raw.RecordId}) " +
                                $"references information record RCID {ia.RecordId} which is not present in " +
                                "the dataset.",
                            DatasetId = datasetId,
                            RelatedFeatureId = f.FoidKey,
                        }.At(view.Locate(f)));
                    }
                }
                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S101-PROJ-PARSE</c> — Placeholder for parser warnings
    /// emitted by <see cref="S101DocumentReader"/>. The rule body is
    /// intentionally empty in v1; this entry commits the rule-id
    /// namespace so a future change that surfaces non-fatal reader
    /// diagnostics can populate findings without breaking
    /// downstream consumers.
    /// </summary>
    /// <remarks>
    /// Spec reference: design note §5.2 (Stance A) — the reader does
    /// not yet surface non-fatal warnings; promoting Stance B is a
    /// separate PR. Until then the rule reads
    /// <see cref="S101DatasetView.Diagnostics"/> (always empty) and
    /// emits one warning per diagnostic.
    /// </remarks>
    public static IValidationRule<S101DatasetView> ParserDiagnosticPlaceholder { get; } =
        ValidationRuleBuilder.RuleFor<S101DatasetView>("S101-PROJ-PARSE")
            .WithDescription("S-101 parser warnings (placeholder for future reader diagnostics surface).")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((view, _) =>
            {
                if (view.Diagnostics.Count == 0) return Array.Empty<ValidationFinding>();
                var datasetId = view.Raw.Identification.DatasetName;
                var findings = new List<ValidationFinding>(view.Diagnostics.Count);
                foreach (var d in view.Diagnostics)
                {
                    findings.Add(new ValidationFinding
                    {
                        RuleId = "S101-PROJ-PARSE",
                        Severity = ValidationSeverity.Warning,
                        Message = $"[{d.Code}] {d.Message}",
                        DatasetId = datasetId,
                    });
                }
                return findings;
            })
            .Build();

    /// <summary>
    /// The canonical default rule set for S-101 datasets: the generic
    /// <c>S101-R-*</c> rules, then the <c>S158-101-*</c> checks in check-id
    /// order.
    /// </summary>
    /// <remarks>
    /// Built on first use: the rules are declared across the partial files of
    /// this class, whose static initializers run in no guaranteed order.
    /// </remarks>
    public static ValidationRuleSet<S101DatasetView> Default => LazyDefault.Value;

    private static readonly Lazy<ValidationRuleSet<S101DatasetView>> LazyDefault = new(() => new(
    [
        FeatureTypeResolves,
        AttributeBindingsValid,
        SpatialAssociationsResolve,
        SurfaceRingsClosed,
        CompositeCurveContinuity,
        EnumeratedAttributeDomain,
        CoordinatesInWgs84Range,
        InformationAssociationsResolve,
        ParserDiagnosticPlaceholder,
        .. S158Part101Rules,
    ]));

    /// <summary>
    /// Convenience wrapper around <see cref="ValidationRuleSet{T}.Run(T, ValidationContext?)"/>
    /// using the <see cref="Default"/> rule set.
    /// </summary>
    public static ValidationReport Validate(S101DatasetView view, ValidationContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        return Default.Run(view, context);
    }

    // ----- helpers -----

    /// <summary>
    /// Collects the set of attribute acronyms permitted on a feature
    /// class, walking the super-type chain to gather inherited
    /// bindings. Returns <c>null</c> when the feature class itself
    /// is not present in the catalogue (so R-1.1 owns the report).
    /// </summary>
    private static HashSet<string>? CollectPermittedAttributes(FeatureCatalogueDecoder decoder, string acronym)
    {
        var fc = decoder.Catalogue;
        var byCode = new Dictionary<string, FeatureType>(StringComparer.OrdinalIgnoreCase);
        foreach (var ft in fc.FeatureTypes) byCode[ft.Code] = ft;
        if (!byCode.TryGetValue(acronym, out var current))
            return null;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var permitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (current is not null && seen.Add(current.Code))
        {
            foreach (var binding in current.AttributeBindings)
            {
                if (!string.IsNullOrEmpty(binding.AttributeRef))
                    permitted.Add(binding.AttributeRef);
            }
            if (string.IsNullOrEmpty(current.SuperType)) break;
            byCode.TryGetValue(current.SuperType, out current);
        }
        return permitted;
    }

    /// <summary>
    /// Maps each complex attribute code in the Feature Catalogue to the codes
    /// of the attributes its sub-attribute bindings permit.
    /// </summary>
    private static Dictionary<string, HashSet<string>> CollectComplexSubAttributes(FeatureCatalogueDecoder decoder)
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var ca in decoder.Catalogue.ComplexAttributes)
        {
            if (string.IsNullOrEmpty(ca.Code)) continue;
            if (!map.TryGetValue(ca.Code, out var subs))
            {
                subs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                map[ca.Code] = subs;
            }
            foreach (var binding in ca.SubAttributeBindings)
            {
                if (!string.IsNullOrEmpty(binding.AttributeRef))
                    subs.Add(binding.AttributeRef);
            }
        }
        return map;
    }

    private static (uint cmfX, uint cmfY) EffectiveCmf(S101DatasetStructureInfo si)
        => S101SpatialGeometry.EffectiveCmf(si);

    private static GeoPosition ToLatLon(int y, int x, uint cmfY, uint cmfX)
        => new((double)y / cmfY, (double)x / cmfX);

    private static void EmitIfOutOfRange(
        List<ValidationFinding> sink, string? datasetId, string relatedId, string kind, double lat, double lon)
    {
        bool latOk = lat is >= -90 and <= 90;
        bool lonOk = lon is >= -180 and <= 180;
        if (latOk && lonOk) return;
        sink.Add(new ValidationFinding
        {
            RuleId = "S101-R-5.1",
            Severity = ValidationSeverity.Warning,
            Message = $"{kind} (RCID from {relatedId}) coordinate (lat={lat}, lon={lon}) is outside the WGS-84 range.",
            Point = new GeoPosition(Latitude: lat, Longitude: lon),
            DatasetId = datasetId,
            RelatedFeatureId = relatedId,
        });
    }

    private static void EvaluateSurface(
        S101DatasetView view,
        S101SurfaceRecord surface,
        string? datasetId,
        List<ValidationFinding> findings)
    {
        var relatedId = $"surf:{surface.RecordId}";
        var cmf = S101SpatialGeometry.EffectiveCmf(view.Raw.StructureInfo);

        foreach (var (pts, _) in S101SpatialGeometry.ResolveRings(view.Raw, surface))
        {
            if (pts is null) continue; // Dangling reference — R-3.1 territory.

            var distinct = CountDistinct(pts);
            if (distinct < 3)
            {
                findings.Add(new ValidationFinding
                {
                    RuleId = "S101-R-3.2",
                    Severity = ValidationSeverity.Error,
                    Message = $"Surface (RCID {surface.RecordId}) ring has only {distinct} distinct vertex/vertices; " +
                        "a ring requires at least three.",
                    Point = pts.Count > 0 ? S101SpatialGeometry.ToGeoPosition(pts[0], cmf) : null,
                    BoundingBox = S101SpatialGeometry.Envelope(pts, cmf),
                    DatasetId = datasetId,
                    RelatedFeatureId = relatedId,
                });
                continue;
            }

            var first = pts[0];
            var last = pts[^1];
            if (first != last)
            {
                findings.Add(new ValidationFinding
                {
                    RuleId = "S101-R-3.2",
                    Severity = ValidationSeverity.Error,
                    Message = $"Surface (RCID {surface.RecordId}) ring is not closed: first vertex " +
                        $"({first.Y}, {first.X}) ≠ last vertex ({last.Y}, {last.X}).",
                    Point = S101SpatialGeometry.ToGeoPosition(last, cmf),
                    BoundingBox = S101SpatialGeometry.Envelope(pts, cmf),
                    DatasetId = datasetId,
                    RelatedFeatureId = relatedId,
                });
            }
        }
    }

    private static int CountDistinct(List<(int Y, int X)> pts)
    {
        var set = new HashSet<(int, int)>();
        foreach (var p in pts) set.Add(p);
        return set.Count;
    }

    private static void EvaluateComposite(
        S101DatasetView view,
        S101CompositeCurveRecord composite,
        string? datasetId,
        List<ValidationFinding> findings)
    {
        var relatedId = $"composite:{composite.RecordId}";
        (int Y, int X)? previousEnd = null;
        int index = 0;
        foreach (var cu in composite.CurveComponents)
        {
            if (!view.Raw.CurveSegments.TryGetValue(cu.RecordId, out var seg))
            {
                // R-3.1 handles dangling references; skip continuity
                // analysis for this composite.
                return;
            }
            (int Y, int X)? begin = null, end = null;
            foreach (var pa in seg.PointAssociations)
            {
                if (!view.Raw.Points.TryGetValue(pa.RecordId, out var p)) continue;
                if (pa.Topology == 1) begin = (p.Y, p.X);
                else if (pa.Topology == 2) end = (p.Y, p.X);
            }

            // Honour the per-component orientation flag.
            if (cu.Orientation == 2) (begin, end) = (end, begin);

            if (previousEnd is { } pe && begin is { } b && (pe.Y != b.Y || pe.X != b.X))
            {
                findings.Add(new ValidationFinding
                {
                    RuleId = "S101-R-3.3",
                    Severity = ValidationSeverity.Error,
                    Message = $"Composite curve (RCID {composite.RecordId}) is not continuous at " +
                        $"component index {index}: previous endpoint ({pe.Y}, {pe.X}) ≠ next start " +
                        $"({b.Y}, {b.X}).",
                    Point = S101SpatialGeometry.ToGeoPosition(pe, S101SpatialGeometry.EffectiveCmf(view.Raw.StructureInfo)),
                    DatasetId = datasetId,
                    RelatedFeatureId = relatedId,
                });
            }
            previousEnd = end;
            index++;
        }
    }

    /// <summary>
    /// Builds the rule for S-158:101 check <paramref name="checkId"/>: id
    /// <c>S158-101-{checkId}</c>, the severity of the check's class and a
    /// source-check reference to the catalogue entry.
    /// </summary>
    private static IValidationRule<S101DatasetView> Check(
        string checkId, string description, Func<S101DatasetView, CheckRule, IEnumerable<ValidationFinding>> evaluate)
    {
        var check = S158Part101Checks.Get(checkId);
        var clause = $"S-101 {string.Join(", ", check.StandardsDocuments)} {check.ClauseReference}";
        var rule = new CheckRule($"S158-101-{checkId}", Severity(check.Classification));
        return ValidationRuleBuilder.RuleFor<S101DatasetView>(rule.RuleId)
            .WithDescription($"{description} (S-158:101 Ed {S158Part101Edition} check {checkId}; {clause}).")
            .WithSeverity(rule.Severity)
            .WithSourceCheck(new ValidationCheckReference(S158Part101Standard, S158Part101Edition, checkId, clause))
            .Yield((view, _) => evaluate(view, rule))
            .Build();
    }

    private static ValidationSeverity Severity(S158CheckClassification classification) => classification switch
    {
        S158CheckClassification.CriticalError => ValidationSeverity.Critical,
        S158CheckClassification.Error => ValidationSeverity.Error,
        _ => ValidationSeverity.Warning,
    };

    /// <summary>A rule's id and severity, and the findings it writes.</summary>
    private sealed record CheckRule(string RuleId, ValidationSeverity Severity)
    {
        /// <summary>A finding about a feature, located at its geometry.</summary>
        public ValidationFinding Finding(S101DatasetView view, S101FeatureView feature, string message)
            => Create(view, message, feature.FoidKey).At(view.Locate(feature));

        /// <summary>A finding about a spatial record, located at its geometry.</summary>
        public ValidationFinding SpatialFinding(S101DatasetView view, byte recordName, uint recordId, string message)
            => Create(view, message, S101DatasetView.SpatialRelatedId(new S101SpatialAssociation(recordName, recordId, 1)))
                .At(view.LocateSpatial(recordName, recordId));

        /// <summary>A finding about the dataset as a whole.</summary>
        public ValidationFinding DatasetFinding(S101DatasetView view, string message, S101FindingLocation location = default)
            => Create(view, message, null).At(location);

        private ValidationFinding Create(S101DatasetView view, string message, string? relatedId) => new()
        {
            RuleId = RuleId,
            Severity = Severity,
            Message = message,
            DatasetId = view.Raw.Identification.DatasetName,
            RelatedFeatureId = relatedId,
        };
    }

    /// <summary>
    /// Returns <paramref name="finding"/> carrying <paramref name="location"/>
    /// so the finding can be drawn on a map.
    /// </summary>
    private static ValidationFinding At(this ValidationFinding finding, S101FindingLocation location)
        => finding with { Point = location.Point, BoundingBox = location.BoundingBox };
}
