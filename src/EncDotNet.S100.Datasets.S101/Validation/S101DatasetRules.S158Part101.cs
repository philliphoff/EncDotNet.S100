using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Noding;

namespace EncDotNet.S100.Datasets.S101.Validation;

public static partial class S101DatasetRules
{
    /// <summary>The check catalogue the <c>S158-101-*</c> rules implement.</summary>
    public const string S158Part101Standard = "S-158:101";

    /// <summary>The S-158:101 edition the <c>S158-101-*</c> rules implement.</summary>
    public const string S158Part101Edition = S158Part101Checks.Edition;

    /// <summary>
    /// How many of the live S-158:101 Ed 1.1.0 checks <see cref="Default"/>
    /// implements, by class (Critical, Error, Warning). The S-158:100 checks
    /// it also runs are <see cref="S158Part100Rules.CheckCoverage"/>.
    /// </summary>
    public static ValidationCatalogueCoverage S158Part101CheckCoverage => LazyS158Part101CheckCoverage.Value;

    private static readonly Lazy<ValidationCatalogueCoverage> LazyS158Part101CheckCoverage = new(() => new(
        S158Part101Standard,
        S158Part101Edition,
        nameof(S101DatasetRules),
        S158Part101Checks.All.Select(c => (c.CheckId, c.Classification.ToSeverity())),
        Default.Rules.Select(r => r.SourceCheck)
            .OfType<ValidationCheckReference>()
            .Where(c => c.Standard == S158Part101Standard)
            .Select(c => c.CheckId)));

    // Skin of the earth features (S-101 PS §4.3.2.1.1).
    private static readonly string[] SkinOfTheEarth = ["DepthArea", "DredgedArea", "LandArea", "UnsurveyedArea"];

    // The water areas of the skin of the earth.
    private static readonly string[] WaterAreas = ["DepthArea", "DredgedArea", "UnsurveyedArea"];

    // Optimum and minimum display scales allowed by S-101 PS §3, Table 3-1.
    // 1:1,000 is allowed on optimum (and maximum) display scale only.
    private static readonly HashSet<int> DisplayScales =
        [10_000_000, 3_500_000, 1_500_000, 700_000, 350_000, 180_000, 90_000, 45_000, 22_000, 12_000, 8_000, 4_000, 3_000, 2_000, 1_000];

    // Features that may play the structure role of the StructureEquipment
    // association in the bundled S-101 Ed 2.0.0 Feature Catalogue: the
    // "navigation aid structure" of check 101_1318.
    private static readonly HashSet<string> StructureTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Bridge", "Building", "CableOverhead", "CardinalBeacon", "CardinalBuoy", "Conveyor", "Crane", "Daymark",
        "Dolphin", "EmergencyWreckMarkingBuoy", "FishingFacility", "FloatingDock", "FortifiedStructure", "Hulk",
        "InstallationBuoy", "IsolatedDangerBeacon", "IsolatedDangerBuoy", "Landmark", "LateralBeacon", "LateralBuoy",
        "LightAllAround", "LightFloat", "LightSectored", "LightVessel", "MooringBuoy", "OffshorePlatform", "Pile",
        "PipelineOverhead", "Pontoon", "PylonBridgeSupport", "SafeWaterBeacon", "SafeWaterBuoy",
        "ShorelineConstruction", "SiloTank", "SpanFixed", "SpanOpening", "SpecialPurposeGeneralBeacon",
        "SpecialPurposeGeneralBuoy", "StructureOverNavigableWater", "WindTurbine", "Wreck",
    };

    // ── S-101 PS §4: data structure ─────────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_0001</c> (Critical; S-101 PS §4.3.2.1.1, Annex B):
    /// every curve of the skin of the earth that isn't on the edge of the data
    /// coverage is used exactly twice, once in each direction, so the skin of
    /// the earth has no holes or overlaps.
    /// </summary>
    /// <remarks>
    /// A curve is on the edge of the data coverage when a DataCoverage uses
    /// it, or when it lies on the coverage boundary within the 1/CMF
    /// tolerance: some producers bound the DataCoverage with curves of its
    /// own rather than sharing the skin of the earth's.
    /// </remarks>
    public static IValidationRule<S101DatasetView> SkinOfTheEarthCurvesUsedTwice { get; } = Check(
        "101_0001", "Skin of the earth curves inside the data coverage are used twice, once in each direction",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var coverage = index.CurveUsers(["DataCoverage"]);
            var uses = new Dictionary<uint, List<bool>>();
            foreach (var type in SkinOfTheEarth)
            {
                foreach (var f in view.OfType(type))
                {
                    if (S101ValidationIndex.PrimitiveOf(f) != S101Primitive.Surface) continue;
                    foreach (var (curve, reversed) in index.Segments(f))
                    {
                        if (!uses.TryGetValue(curve, out var list)) uses[curve] = list = [];
                        list.Add(reversed);
                    }
                }
            }

            var coverageArea = index.SurfaceUnion("DataCoverage");
            var edge = coverageArea.IsEmpty ? null : S101ValidationIndex.Tolerant(coverageArea.Boundary);
            var findings = new List<ValidationFinding>();
            foreach (var (curve, directions) in uses.OrderBy(u => u.Key))
            {
                if (coverage.ContainsKey(curve)) continue;
                var forward = directions.Count(d => !d);
                var reverse = directions.Count - forward;
                if (forward == 1 && reverse == 1) continue;
                if (directions.Count == 1 && edge is not null && index.CurveLine(curve) is { } line && edge.Covers(line)) continue;
                findings.Add(rule.SpatialFinding(view, 120, curve, directions.Count == 1
                    ? (ValidationMessage)$"Curve {curve} of the skin of the earth is used once; inside the data coverage it must be used twice, once in each direction."
                    : $"Curve {curve} of the skin of the earth is used {directions.Count} times ({forward} forward, {reverse} reverse); inside the data coverage it must be used twice, once in each direction."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_0002</c> (Critical; S-101 PS §4.3.2.1.1): the skin of
    /// the earth (DepthArea, DredgedArea, LandArea, UnsurveyedArea) covers
    /// exactly the area of the DataCoverage features.
    /// </summary>
    public static IValidationRule<S101DatasetView> SkinOfTheEarthMatchesCoverage { get; } = Check(
        "101_0002", "The skin of the earth covers exactly the data coverage",
        (view, rule) =>
        {
            if (view.Raw.Identification.IsUpdate) return [];
            var index = S101ValidationIndex.For(view);
            var coverage = index.SurfaceUnion("DataCoverage");
            if (coverage.IsEmpty) return [];
            var skin = index.SurfaceUnion(SkinOfTheEarth);
            if (!S101ValidationIndex.DifferBeyondTolerance(coverage, skin)) return [];
            var difference = coverage.SymmetricDifference(skin);
            return [rule.DatasetFinding(view, $"The skin of the earth doesn't cover exactly the data coverage: it has gaps in or extends beyond it.", index.Locate(difference))];
        });

    /// <summary>
    /// <c>S158-101-101_0003</c> (Critical; S-101 PS §4.3.2.1.1): skin of the
    /// earth surfaces don't overlap one another.
    /// </summary>
    public static IValidationRule<S101DatasetView> SkinOfTheEarthDoesNotOverlap { get; } = Check(
        "101_0003", "Skin of the earth surfaces don't overlap",
        (view, rule) => Overlaps(view, rule, SkinOfTheEarth));

    /// <summary>
    /// <c>S158-101-101_0004</c> (Critical; S-101 PS §4.3.2.1): a curve on the
    /// edge of the data coverage (used by one DataCoverage) is used by no more
    /// than one skin of the earth feature.
    /// </summary>
    public static IValidationRule<S101DatasetView> CoverageEdgeUsedOnceBySkin { get; } = Check(
        "101_0004", "A data coverage edge is used by at most one skin of the earth feature",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var coverage = index.CurveUsers(["DataCoverage"]);
            var skin = index.CurveUsers(SkinOfTheEarth);
            var findings = new List<ValidationFinding>();
            foreach (var (curve, users) in skin.OrderBy(s => s.Key))
            {
                if (users.Count < 2 || !coverage.TryGetValue(curve, out var covers) || covers.Count != 1) continue;
                findings.Add(rule.SpatialFinding(view, 120, curve,
                    $"Curve {curve} on the edge of the data coverage is used by {users.Count} skin of the earth features ({string.Join(", ", users.Select(Describe))})."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_0007</c> (Critical; S-101 PS §4.5.2): the dataset
    /// doesn't cross the 180° meridian: no longitude is outside ±180° and no
    /// curve or surface edge jumps more than 180° in longitude.
    /// </summary>
    public static IValidationRule<S101DatasetView> DoesNotCrossAntimeridian { get; } = Check(
        "101_0007", "The dataset doesn't cross the 180° meridian",
        (view, rule) =>
        {
            var (cmfX, _) = S101SpatialGeometry.EffectiveCmf(view.Raw.StructureInfo);
            var limit = 180.0 * cmfX;
            foreach (var p in view.Raw.Points.Values)
            {
                if (Math.Abs((double)p.X) > limit)
                    return [rule.DatasetFinding(view, $"Point {p.RecordId} lies beyond the 180° meridian.", view.LocateSpatial(110, p.RecordId))];
            }
            foreach (var curve in view.Raw.CurveSegments.Values)
            {
                var path = new List<(int Y, int X)>();
                S101SpatialGeometry.AppendCurvePath(view.Raw, 120, curve.RecordId, reverse: false, path);
                for (int i = 0; i < path.Count; i++)
                {
                    if (Math.Abs((double)path[i].X) > limit || (i > 0 && Math.Abs((double)path[i].X - path[i - 1].X) > limit))
                        return [rule.DatasetFinding(view, $"Curve {curve.RecordId} crosses the 180° meridian.", view.LocateSpatial(120, curve.RecordId))];
                }
            }
            return [];
        });

    /// <summary>
    /// <c>S158-101-101_0014</c> (Critical; S-101 PS §4.8.1): every curve
    /// segment is loxodromic (SEGH <c>INTP</c> 4).
    /// </summary>
    public static IValidationRule<S101DatasetView> CurvesAreLoxodromic { get; } = Check(
        "101_0014", "Curve segments use loxodromic interpolation",
        (view, rule) => view.Raw.CurveSegments.Values
            .Where(c => c.Interpolation != S101CurveSegmentRecord.LoxodromicInterpolation)
            .OrderBy(c => c.RecordId)
            .Select(c => rule.SpatialFinding(view, 120, c.RecordId, c.Interpolation == 0
                ? (ValidationMessage)$"Curve {c.RecordId} has no segment header (SEGH); its interpolation must be 4 (loxodromic)."
                : $"Curve {c.RecordId} has interpolation {c.Interpolation}; it must be 4 (loxodromic).")));

    /// <summary>
    /// <c>S158-101-101_0015</c> (Critical; S-101 PS §4.8.2, Annex B): no
    /// spatial association has a scale minimum or maximum (SPAS <c>SMIN</c>,
    /// <c>SMAX</c>).
    /// </summary>
    public static IValidationRule<S101DatasetView> NoSpatialAssociationScales { get; } = Check(
        "101_0015", "Spatial associations have no scale minimum or maximum",
        (view, rule) => view.Features
            .Where(f => f.SpatialAssociations.Any(sa => sa.ScaleMinimum is not null || sa.ScaleMaximum is not null))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has a spatial association with a scale minimum or maximum (SPAS SMIN/SMAX), which S-101 doesn't use.")));

    /// <summary>
    /// <c>S158-101-101_0016</c> (Critical; S-101 PS §4.8.1): a feature
    /// references spatial records of one geometric primitive only.
    /// </summary>
    public static IValidationRule<S101DatasetView> OnePrimitivePerFeature { get; } = Check(
        "101_0016", "A feature references one geometric primitive",
        (view, rule) => view.Features
            .Select(f => (Feature: f, Primitives: f.SpatialAssociations.Select(sa => S101ValidationIndex.PrimitiveOf(sa.RecordName)).Distinct().ToList()))
            .Where(p => p.Primitives.Count > 1)
            .Select(p => rule.Finding(view, p.Feature, $"{Describe(p.Feature)} references more than one geometric primitive ({string.Join(", ", p.Primitives)}).")));

    /// <summary>
    /// <c>S158-101-101_2006</c> (Critical; S-101 Annex B §6.1.14): a Sounding
    /// or DepthNoBottomFound references 3-D coordinates: a point with a Z
    /// value (<c>C3IT</c>) or a multi-point (<c>C3IL</c>).
    /// </summary>
    public static IValidationRule<S101DatasetView> SoundingsAreThreeDimensional { get; } = Check(
        "101_2006", "Soundings reference 3-D coordinates",
        (view, rule) => view.OfType("Sounding").Concat(view.OfType("DepthNoBottomFound"))
            .Where(f => f.SpatialAssociations.Any(sa => sa.RecordName switch
            {
                110 => view.Raw.Points.TryGetValue(sa.RecordId, out var p) && p.Z is null,
                115 => false,
                _ => true,
            }))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} references a spatial record without a depth (Z) value.")));

    /// <summary>
    /// <c>S158-101-101_2019</c> (Critical; S-101 Annex B §7.1.1): a
    /// cancellation dataset (DSID <c>DSED</c> 0) holds nothing but its
    /// dataset identification.
    /// </summary>
    public static IValidationRule<S101DatasetView> CancellationHoldsOnlyDsid { get; } = Check(
        "101_2019", "A cancellation dataset holds only the DSID",
        (view, rule) =>
        {
            var doc = view.Raw;
            if (doc.Identification.EditionNumber != 0) return [];
            var records = doc.Features.Count + doc.InformationTypes.Count + doc.Points.Count + doc.MultiPoints.Count
                + doc.CurveSegments.Count + doc.CompositeCurves.Count + doc.Surfaces.Count;
            return records == 0
                ? []
                : [rule.DatasetFinding(view, $"Cancellation dataset {doc.Identification.DatasetName} (edition 0) holds {records} records besides its DSID.")];
        });

    // ── S-101 DCEG §2: general ───────────────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1012</c> (Critical; S-101 DCEG §2.4.8): an equipment
    /// feature doesn't start (<c>fixedDateRange</c> or <c>periodicDateRange</c>
    /// <c>dateStart</c>) before its structure.
    /// </summary>
    public static IValidationRule<S101DatasetView> EquipmentStartsNotBeforeStructure { get; } = Check(
        "101_1012", "Equipment doesn't start before its structure",
        (view, rule) => CompareEquipmentDates(view, rule, "dateStart", before: true));

    /// <summary>
    /// <c>S158-101-101_1013</c> (Critical; S-101 DCEG §2.4.8): an equipment
    /// feature doesn't end (<c>fixedDateRange</c> or <c>periodicDateRange</c>
    /// <c>dateEnd</c>) after its structure.
    /// </summary>
    public static IValidationRule<S101DatasetView> EquipmentEndsNotAfterStructure { get; } = Check(
        "101_1013", "Equipment doesn't end after its structure",
        (view, rule) => CompareEquipmentDates(view, rule, "dateEnd", before: false));

    /// <summary><c>S158-101-101_1014</c> (Critical; S-101 DCEG §2.4.8): equipment has a <c>fixedDateRange.dateStart</c> when its structure does.</summary>
    public static IValidationRule<S101DatasetView> EquipmentHasStructureFixedStart { get; } =
        EquipmentDateRule("101_1014", "fixedDateRange", "dateStart");

    /// <summary><c>S158-101-101_1015</c> (Critical; S-101 DCEG §2.4.8): equipment has a <c>periodicDateRange.dateStart</c> when its structure does.</summary>
    public static IValidationRule<S101DatasetView> EquipmentHasStructurePeriodicStart { get; } =
        EquipmentDateRule("101_1015", "periodicDateRange", "dateStart");

    /// <summary><c>S158-101-101_1016</c> (Critical; S-101 DCEG §2.4.8): equipment has a <c>fixedDateRange.dateEnd</c> when its structure does.</summary>
    public static IValidationRule<S101DatasetView> EquipmentHasStructureFixedEnd { get; } =
        EquipmentDateRule("101_1016", "fixedDateRange", "dateEnd");

    /// <summary><c>S158-101-101_1017</c> (Critical; S-101 DCEG §2.4.8): equipment has a <c>periodicDateRange.dateEnd</c> when its structure does.</summary>
    public static IValidationRule<S101DatasetView> EquipmentHasStructurePeriodicEnd { get; } =
        EquipmentDateRule("101_1017", "periodicDateRange", "dateEnd");

    /// <summary>
    /// <c>S158-101-101_1021</c> (Critical; S-101 DCEG §2.5.1): every feature's
    /// geometry is covered by the DataCoverage features.
    /// </summary>
    public static IValidationRule<S101DatasetView> FeaturesInsideCoverage { get; } = Check(
        "101_1021", "Features lie inside the data coverage",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var coverage = index.SurfaceUnion("DataCoverage");
            if (coverage.IsEmpty) return [];
            var tolerant = S101ValidationIndex.Tolerant(coverage);
            return view.Features
                .Where(f => index.Geometry(f) is { } g && !tolerant.Covers(g))
                .Select(f => rule.Finding(view, f, $"{Describe(f)} lies partly or wholly outside the data coverage."));
        });

    /// <summary>
    /// <c>S158-101-101_1023</c> (Critical; S-101 DCEG §2.5.5, §3.5): a
    /// DataCoverage's <c>maximumDisplayScale</c> isn't smaller in scale
    /// (a larger denominator) than its <c>optimumDisplayScale</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> MaximumNotSmallerThanOptimumScale { get; } = Check(
        "101_1023", "A DataCoverage's maximum display scale isn't smaller than its optimum display scale",
        (view, rule) => view.OfType("DataCoverage")
            .Select(f => (Feature: f, Max: S101ValidationIndex.Number(f, "maximumDisplayScale"), Optimum: S101ValidationIndex.Number(f, "optimumDisplayScale")))
            .Where(c => c.Max is { } max && c.Optimum is { } optimum && max > optimum)
            .Select(c => rule.Finding(view, c.Feature, $"{Describe(c.Feature)} has maximumDisplayScale 1:{c.Max:0} at a smaller scale than its optimumDisplayScale 1:{c.Optimum:0}.")));

    /// <summary>
    /// <c>S158-101-101_1024</c> (Critical; S-101 DCEG §2.5.5, §3.5.1; S-101 PS
    /// §3 Table 3-1): a DataCoverage's <c>optimumDisplayScale</c> and
    /// <c>minimumDisplayScale</c> come from the table of display scales
    /// (1:1,000 is allowed on the optimum scale only).
    /// </summary>
    public static IValidationRule<S101DatasetView> DisplayScalesFromTable { get; } = Check(
        "101_1024", "A DataCoverage's optimum and minimum display scales come from the S-101 table",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var f in view.OfType("DataCoverage"))
            {
                if (S101ValidationIndex.Number(f, "optimumDisplayScale") is { } optimum && !DisplayScales.Contains((int)optimum))
                    findings.Add(rule.Finding(view, f, $"{Describe(f)} has optimumDisplayScale 1:{optimum:0}, which isn't in S-101 Table 3-1."));
                if (S101ValidationIndex.Number(f, "minimumDisplayScale") is { } minimum && (minimum == 1_000 || !DisplayScales.Contains((int)minimum)))
                    findings.Add(rule.Finding(view, f, $"{Describe(f)} has minimumDisplayScale 1:{minimum:0}, which isn't allowed by S-101 Table 3-1."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1025</c> (Critical; S-101 DCEG §2.5.5, §3.5.1):
    /// DataCoverage features don't overlap one another.
    /// </summary>
    public static IValidationRule<S101DatasetView> CoverageDoesNotOverlap { get; } = Check(
        "101_1025", "DataCoverage features don't overlap",
        (view, rule) => Overlaps(view, rule, ["DataCoverage"]));

    /// <summary>
    /// <c>S158-101-101_1026</c> (Critical; S-101 DCEG §2.5.5, §3.5.1): every
    /// DataCoverage in the dataset has the same <c>minimumDisplayScale</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> SameMinimumDisplayScale { get; } = Check(
        "101_1026", "Every DataCoverage has the same minimum display scale",
        (view, rule) => Deviants(view, rule, "DataCoverage", "minimumDisplayScale"));

    /// <summary>
    /// <c>S158-101-101_1040</c> (Critical; S-101 DCEG §2.5.9, §5.4, §27.148):
    /// a LandArea surface has no <c>scaleMinimum</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> NoScaleMinimumOnLandArea { get; } = Check(
        "101_1040", "A LandArea surface has no scale minimum",
        (view, rule) => view.OfType("LandArea")
            .Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface && S101ValidationIndex.Attribute(f, "scaleMinimum").Present)
            .Select(f => rule.Finding(view, f, $"{Describe(f)} is a surface with scaleMinimum; skin of the earth surfaces must be displayed at every scale.")));

    /// <summary>
    /// <c>S158-101-101_1050</c> (Critical; S-101 DCEG §3.5.1, §3.6.1): the
    /// NavigationalSystemOfMarks features cover exactly the data coverage.
    /// </summary>
    public static IValidationRule<S101DatasetView> NavigationalSystemCoversData { get; } = Check(
        "101_1050", "NavigationalSystemOfMarks features cover exactly the data coverage",
        (view, rule) =>
        {
            if (view.Raw.Identification.IsUpdate) return [];
            var index = S101ValidationIndex.For(view);
            var coverage = index.SurfaceUnion("DataCoverage");
            var systems = index.SurfaceUnion("NavigationalSystemOfMarks");
            if (coverage.IsEmpty || systems.IsEmpty || !S101ValidationIndex.DifferBeyondTolerance(coverage, systems)) return [];
            return [rule.DatasetFinding(view, $"The NavigationalSystemOfMarks features don't cover exactly the data coverage.", index.Locate(coverage.SymmetricDifference(systems)))];
        });

    /// <summary>
    /// <c>S158-101-101_1051</c> (Critical; S-101 DCEG §3.5.1): every
    /// DataCoverage in the dataset has the same <c>drawingIndex</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> SameDrawingIndex { get; } = Check(
        "101_1051", "Every DataCoverage has the same drawing index",
        (view, rule) => Deviants(view, rule, "DataCoverage", "drawingIndex"));

    /// <summary><c>S158-101-101_1054</c> (Critical; S-101 DCEG §3.5): a base dataset has a DataCoverage feature.</summary>
    public static IValidationRule<S101DatasetView> HasDataCoverage { get; } = Check(
        "101_1054", "The dataset has a DataCoverage feature",
        (view, rule) => view.Raw.Identification.IsUpdate || view.OfType("DataCoverage").Any()
            ? []
            : [rule.DatasetFinding(view, $"The dataset has no DataCoverage feature.")]);

    /// <summary>
    /// <c>S158-101-101_1055</c> (Critical; S-101 DCEG §3.6.1):
    /// NavigationalSystemOfMarks features don't overlap one another.
    /// </summary>
    public static IValidationRule<S101DatasetView> NavigationalSystemsDoNotOverlap { get; } = Check(
        "101_1055", "NavigationalSystemOfMarks features don't overlap",
        (view, rule) => Overlaps(view, rule, ["NavigationalSystemOfMarks"]));

    /// <summary><c>S158-101-101_1056</c> (Critical; S-101 DCEG §3.6): a base dataset has a NavigationalSystemOfMarks feature.</summary>
    public static IValidationRule<S101DatasetView> HasNavigationalSystemOfMarks { get; } = Check(
        "101_1056", "The dataset has a NavigationalSystemOfMarks feature",
        (view, rule) => view.Raw.Identification.IsUpdate || view.OfType("NavigationalSystemOfMarks").Any()
            ? []
            : [rule.DatasetFinding(view, $"The dataset has no NavigationalSystemOfMarks feature.")]);

    // ── S-101 DCEG §6–§13: topography, depths and hazards ────────────────

    /// <summary>
    /// <c>S158-101-101_1140</c> (Critical; S-101 DCEG §6.1, §6.2, §7.2–§7.5,
    /// §8.13): a Building, BuiltUpArea, Crane, FortifiedStructure, Landmark,
    /// SiloTank or WindTurbine that isn't <c>inTheWater</c> doesn't lie in a
    /// DepthArea, DredgedArea or UnsurveyedArea.
    /// </summary>
    public static IValidationRule<S101DatasetView> LandFeaturesNotInWater { get; } = Check(
        "101_1140", "Land features that aren't in the water don't lie in water areas",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var water = index.SurfaceUnion(WaterAreas);
            if (water.IsEmpty) return [];
            var interior = S101ValidationIndex.Interior(water);
            return new[] { "Building", "BuiltUpArea", "Crane", "FortifiedStructure", "Landmark", "SiloTank", "WindTurbine" }
                .SelectMany(view.OfType)
                .Where(f => !IsTrue(S101ValidationIndex.Attribute(f, "inTheWater").Value))
                .Where(f => index.Geometry(f) is { } g && interior.Intersects(g))
                .Select(f => rule.Finding(view, f, $"{Describe(f)} lies in a DepthArea, DredgedArea or UnsurveyedArea without inTheWater set to true."));
        });

    /// <summary>
    /// <c>S158-101-101_1182</c> (Critical; S-101 DCEG §8.11.1): a Gate whose
    /// <c>verticalClearanceOpen.verticalClearanceUnlimited</c> is false has a
    /// <c>verticalClearanceValue</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> GateClearanceValue { get; } = Check(
        "101_1182", "A Gate with a limited open clearance gives its value",
        (view, rule) => view.OfType("Gate")
            .Where(f => S101ValidationIndex.Instances(f, "verticalClearanceOpen").Any(instance =>
                instance.Any(a => string.Equals(a.Acronym, "verticalClearanceUnlimited", StringComparison.OrdinalIgnoreCase) && IsFalse(a.Value))
                && !instance.Any(a => string.Equals(a.Acronym, "verticalClearanceValue", StringComparison.OrdinalIgnoreCase))))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has a limited verticalClearanceOpen without a verticalClearanceValue.")));

    /// <summary>
    /// <c>S158-101-101_1183</c> (Critical; S-101 DCEG §8.12.1): a Dam surface
    /// lies on LandArea surfaces.
    /// </summary>
    public static IValidationRule<S101DatasetView> DamOnLand { get; } = Check(
        "101_1183", "A Dam surface lies on LandArea",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var land = S101ValidationIndex.Tolerant(index.SurfaceUnion("LandArea"));
            return view.OfType("Dam")
                .Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface && index.Geometry(f) is { } g && !land.Covers(g))
                .Select(f => rule.Finding(view, f, $"{Describe(f)} is a surface that isn't covered by LandArea surfaces."));
        });

    /// <summary>
    /// <c>S158-101-101_1409</c> (Critical; S-101 DCEG §11.3, §11.8): every
    /// point of a Sounding or DepthNoBottomFound lies in a DepthArea,
    /// DredgedArea or UnsurveyedArea.
    /// </summary>
    public static IValidationRule<S101DatasetView> SoundingsInWater { get; } = Check(
        "101_1409", "Soundings lie in water areas",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var water = S101ValidationIndex.Tolerant(index.SurfaceUnion(WaterAreas));
            var findings = new List<ValidationFinding>();
            foreach (var f in view.OfType("Sounding").Concat(view.OfType("DepthNoBottomFound")))
            {
                if (index.Geometry(f) is not { } g) continue;
                var outside = g.Coordinates.Count(c => !water.Covers(S101ValidationIndex.Factory.CreatePoint(c)));
                if (outside > 0)
                    findings.Add(rule.Finding(view, f, $"{Describe(f)} has {outside} of {g.NumPoints} points outside DepthArea, DredgedArea and UnsurveyedArea."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1204</c> (Critical; S-101 DCEG §11.4): a DepthContour
    /// inside a DredgedArea (not on the skin of the earth) isn't shallower
    /// than the area's <c>depthRangeMinimumValue</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> ContourNotShallowerThanDredgedArea { get; } = Check(
        "101_1204", "A depth contour inside a dredged area isn't shallower than the dredged depth",
        (view, rule) => ContoursOutOfRange(view, rule, "DredgedArea", checkMaximum: false));

    /// <summary>
    /// <c>S158-101-101_1205</c> (Critical; S-101 DCEG §11.5.1): a SweptArea is
    /// covered by DepthArea and DredgedArea features.
    /// </summary>
    public static IValidationRule<S101DatasetView> SweptAreaOnWater { get; } = Check(
        "101_1205", "A SweptArea lies on DepthArea and DredgedArea",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var water = S101ValidationIndex.Tolerant(index.SurfaceUnion("DepthArea", "DredgedArea"));
            return view.OfType("SweptArea")
                .Where(f => index.Geometry(f) is { } g && !water.Covers(g))
                .Select(f => rule.Finding(view, f, $"{Describe(f)} isn't covered by DepthArea and DredgedArea features."));
        });

    /// <summary>
    /// <c>S158-101-101_1209</c> (Critical; S-101 DCEG §11.6): depth contours
    /// don't cross one another. Contours that meet at a vertex or node
    /// without crossing are allowed, so only proper crossings (inside a
    /// segment of both) are reported.
    /// </summary>
    public static IValidationRule<S101DatasetView> ContoursDoNotCross { get; } = Check(
        "101_1209", "Depth contours don't cross",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var contours = view.OfType("DepthContour").ToList();
            var strings = new List<ISegmentString>();
            for (int i = 0; i < contours.Count; i++)
            {
                if (index.Geometry(contours[i]) is not { } g) continue;
                for (int n = 0; n < g.NumGeometries; n++)
                {
                    if (g.GetGeometryN(n) is LineString line && line.NumPoints >= 2)
                        strings.Add(new NodedSegmentString(line.Coordinates, i));
                }
            }
            var finder = new CrossingFinder();
            new MCIndexNoder(finder).ComputeNodes(strings);
            var cmf = S101SpatialGeometry.EffectiveCmf(view.Raw.StructureInfo);
            return finder.Crossings.Select(c => rule.Finding(view, contours[c.B],
                $"{Describe(contours[c.B])} crosses {Describe(contours[c.A])}.") with
            { Point = new GeoPosition(c.At.Y / cmf.CmfY, c.At.X / cmf.CmfX), BoundingBox = null });
        });

    /// <summary>
    /// <c>S158-101-101_1219</c> (Critical; S-101 DCEG §11.7): a DepthContour
    /// inside a DepthArea (not on the skin of the earth) has a value within
    /// the area's depth range.
    /// </summary>
    public static IValidationRule<S101DatasetView> ContourInsideDepthRange { get; } = Check(
        "101_1219", "A depth contour inside a depth area is within the area's depth range",
        (view, rule) => ContoursOutOfRange(view, rule, "DepthArea", checkMaximum: true));

    /// <summary>
    /// <c>S158-101-101_1229</c> (Critical; S-101 DCEG §13.4–§13.6): a Wreck,
    /// Obstruction or UnderwaterAwashRock doesn't have both a known
    /// <c>valueOfSounding</c> and a known <c>defaultClearanceDepth</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> SoundingOrDefaultClearance { get; } = Check(
        "101_1229", "A hazard doesn't have both a sounding and a default clearance depth",
        (view, rule) => Hazards(view)
            .Where(f => S101ValidationIndex.Attribute(f, "valueOfSounding").Value is not null
                && S101ValidationIndex.Attribute(f, "defaultClearanceDepth").Value is not null)
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has both valueOfSounding and defaultClearanceDepth.")));

    /// <summary>
    /// <c>S158-101-101_1239</c> (Critical; S-101 DCEG §13.4–§13.6): an
    /// Obstruction, UnderwaterAwashRock or Wreck point doesn't lie on a curve
    /// shared by two or more DepthArea, DredgedArea or UnsurveyedArea features.
    /// </summary>
    public static IValidationRule<S101DatasetView> HazardsOffDepthAreaEdges { get; } = Check(
        "101_1239", "A hazard point doesn't lie on a depth area edge",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var edges = new STRtree<LineString>();
            foreach (var (curve, users) in index.CurveUsers(WaterAreas))
            {
                if (users.Count >= 2 && index.CurveLine(curve) is { } line) edges.Insert(line.EnvelopeInternal, line);
            }
            return Hazards(view)
                .Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Point && index.Geometry(f) is { } g
                    && edges.Query(Grow(g.EnvelopeInternal)).Any(line => line.Distance(g) <= S101ValidationIndex.Tolerance))
                .Select(f => rule.Finding(view, f, $"{Describe(f)} lies on a curve shared by depth areas; move it off the edge."));
        });

    /// <summary>
    /// <c>S158-101-101_1240</c> (Critical; S-101 DCEG §13.4–§13.6): a Wreck,
    /// Obstruction or UnderwaterAwashRock doesn't have both
    /// <c>valueOfSounding</c> and <c>defaultClearanceDepth</c> present but unknown.
    /// </summary>
    public static IValidationRule<S101DatasetView> SoundingAndDefaultClearanceNotBothUnknown { get; } = Check(
        "101_1240", "A hazard doesn't have both sounding and default clearance depth unknown",
        (view, rule) => Hazards(view)
            .Where(f => IsUnknown(S101ValidationIndex.Attribute(f, "valueOfSounding"))
                && IsUnknown(S101ValidationIndex.Attribute(f, "defaultClearanceDepth")))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has valueOfSounding and defaultClearanceDepth both unknown.")));

    /// <summary>
    /// <c>S158-101-101_1251</c> (Critical; S-101 DCEG §13.5): a Wreck doesn't
    /// have both <c>valueOfSounding</c> and <c>categoryOfWreck</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> WreckSoundingOrCategory { get; } = Check(
        "101_1251", "A Wreck doesn't have both a sounding and a category",
        (view, rule) => view.OfType("Wreck")
            .Where(f => S101ValidationIndex.Attribute(f, "valueOfSounding").Present && S101ValidationIndex.Attribute(f, "categoryOfWreck").Present)
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has both valueOfSounding and categoryOfWreck.")));

    /// <summary>
    /// <c>S158-101-101_1254</c> (Critical; S-101 DCEG §13.6.1.1): an
    /// Obstruction curve isn't <c>categoryOfObstruction</c> 23 (mangrove).
    /// </summary>
    public static IValidationRule<S101DatasetView> NoMangroveCurve { get; } = Check(
        "101_1254", "An Obstruction curve isn't a mangrove",
        (view, rule) => view.OfType("Obstruction")
            .Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Curve && S101ValidationIndex.Number(f, "categoryOfObstruction") == 23)
            .Select(f => rule.Finding(view, f, $"{Describe(f)} is a curve with categoryOfObstruction 23 (mangrove), which must be a point or surface.")));

    /// <summary>
    /// <c>S158-101-101_1268</c> (Critical; S-101 DCEG §13.5, §13.6, §13.10):
    /// an Obstruction, Wreck or MarineFarmCulture doesn't have both
    /// <c>valueOfSounding</c> and <c>height</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> SoundingOrHeight { get; } = Check(
        "101_1268", "A feature doesn't have both a sounding and a height",
        (view, rule) => new[] { "Obstruction", "Wreck", "MarineFarmCulture" }.SelectMany(view.OfType)
            .Where(f => S101ValidationIndex.Attribute(f, "valueOfSounding").Present && S101ValidationIndex.Attribute(f, "height").Present)
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has both valueOfSounding and height.")));

    // ── S-101 DCEG §15: routeing ─────────────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1279</c> (Critical; S-101 DCEG §15.4.1): a
    /// NavigationLine with a known <c>orientation.orientationValue</c> runs
    /// within 5° of it or its reciprocal.
    /// </summary>
    public static IValidationRule<S101DatasetView> NavigationLineOrientation { get; } = Check(
        "101_1279", "A NavigationLine runs along its orientation",
        (view, rule) => Misoriented(view, rule, "NavigationLine", _ => true, limit: 5, reciprocal: true));

    /// <summary>
    /// <c>S158-101-101_1286</c> (Critical; S-101 DCEG §15.5.1): a one-way
    /// RecommendedTrack (<c>trafficFlow</c> 1, 2 or 3) runs within 3° of its
    /// orientation.
    /// </summary>
    public static IValidationRule<S101DatasetView> OneWayRecommendedTrackOrientation { get; } = Check(
        "101_1286", "A one-way RecommendedTrack runs along its orientation",
        (view, rule) => Misoriented(view, rule, "RecommendedTrack", OneWay, limit: 3, reciprocal: false));

    /// <summary>
    /// <c>S158-101-101_1287</c> (Critical; S-101 DCEG §15.5.1): a two-way
    /// RecommendedTrack (<c>trafficFlow</c> 4) runs within 5° of its
    /// orientation or its reciprocal.
    /// </summary>
    public static IValidationRule<S101DatasetView> TwoWayRecommendedTrackOrientation { get; } = Check(
        "101_1287", "A two-way RecommendedTrack runs along its orientation",
        (view, rule) => Misoriented(view, rule, "RecommendedTrack", TwoWay, limit: 5, reciprocal: true));

    /// <summary>
    /// <c>S158-101-101_1289</c> (Critical; S-101 DCEG §15.6.1): in a range
    /// system with one NavigationLine and one RecommendedTrack, the track's
    /// orientation is within 3° of the line's or its reciprocal.
    /// </summary>
    public static IValidationRule<S101DatasetView> RangeSystemOrientation { get; } = Check(
        "101_1289", "A range system's track and navigation line agree in orientation",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var findings = new List<ValidationFinding>();
            foreach (var group in index.Associated("RangeSystemAggregation", "theCollection").GroupBy(p => p.First.Raw.RecordId))
            {
                var components = group.Select(p => p.Second).ToList();
                var lines = components.Where(c => c.FeatureTypeAcronym == "NavigationLine").ToList();
                var tracks = components.Where(c => c.FeatureTypeAcronym == "RecommendedTrack").ToList();
                if (lines.Count != 1 || tracks.Count != 1) continue;
                if (Orientation(lines[0]) is not { } line || Orientation(tracks[0]) is not { } track) continue;
                var off = Math.Min(AngleBetween(line, track), AngleBetween(line + 180, track));
                if (off > 3)
                {
                    findings.Add(rule.Finding(view, tracks[0],
                        $"{Describe(tracks[0])} has orientation {track:0.#}°, {off:0.#}° off the {line:0.#}° of {Describe(lines[0])} in range system {Describe(group.First().First)}."));
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1293</c> (Critical; S-101 DCEG §15.9.1): a one-way
    /// RecommendedRouteCentreline runs within 5° of its orientation.
    /// </summary>
    public static IValidationRule<S101DatasetView> OneWayRecommendedRouteOrientation { get; } = Check(
        "101_1293", "A one-way RecommendedRouteCentreline runs along its orientation",
        (view, rule) => Misoriented(view, rule, "RecommendedRouteCentreline", OneWay, limit: 5, reciprocal: false));

    /// <summary>
    /// <c>S158-101-101_1294</c> (Critical; S-101 DCEG §15.9.1): a two-way
    /// RecommendedRouteCentreline runs within 5° of its orientation or its
    /// reciprocal.
    /// </summary>
    public static IValidationRule<S101DatasetView> TwoWayRecommendedRouteOrientation { get; } = Check(
        "101_1294", "A two-way RecommendedRouteCentreline runs along its orientation",
        (view, rule) => Misoriented(view, rule, "RecommendedRouteCentreline", TwoWay, limit: 5, reciprocal: true));

    /// <summary>
    /// <c>S158-101-101_1295</c> (Critical; S-101 DCEG §15.13.1): a one-way
    /// DeepWaterRouteCentreline runs within 5° of its orientation.
    /// </summary>
    public static IValidationRule<S101DatasetView> OneWayDeepWaterRouteOrientation { get; } = Check(
        "101_1295", "A one-way DeepWaterRouteCentreline runs along its orientation",
        (view, rule) => Misoriented(view, rule, "DeepWaterRouteCentreline", OneWay, limit: 5, reciprocal: false));

    /// <summary>
    /// <c>S158-101-101_1296</c> (Critical; S-101 DCEG §15.13.1): a two-way
    /// DeepWaterRouteCentreline runs within 5° of its orientation or its
    /// reciprocal.
    /// </summary>
    public static IValidationRule<S101DatasetView> TwoWayDeepWaterRouteOrientation { get; } = Check(
        "101_1296", "A two-way DeepWaterRouteCentreline runs along its orientation",
        (view, rule) => Misoriented(view, rule, "DeepWaterRouteCentreline", TwoWay, limit: 5, reciprocal: true));

    // ── S-101 DCEG §18, §24, §32: aids, quality, Chart 1 ─────────────────

    /// <summary>
    /// <c>S158-101-101_1317</c> (Critical; S-101 DCEG §18.2): the point
    /// features of one navigational aid (a structure and its equipment)
    /// reference the same point record.
    /// </summary>
    public static IValidationRule<S101DatasetView> AidPartsSharePoint { get; } = Check(
        "101_1317", "The parts of a navigational aid share a point",
        (view, rule) => S101ValidationIndex.For(view).Associated("StructureEquipment", "theStructure")
            .Where(p => S101ValidationIndex.PrimitiveOf(p.First) == S101Primitive.Point
                && S101ValidationIndex.PrimitiveOf(p.Second) == S101Primitive.Point
                && p.First.SpatialAssociations[0].RecordId != p.Second.SpatialAssociations[0].RecordId)
            .Select(p => rule.Finding(view, p.Second,
                $"{Describe(p.Second)} references point {p.Second.SpatialAssociations[0].RecordId}, not point {p.First.SpatialAssociations[0].RecordId} of its structure {Describe(p.First)}.")));

    /// <summary>
    /// <c>S158-101-101_1318</c> (Critical; S-101 DCEG §18.2): a piece of
    /// equipment (DistanceMark, FogSignal, LightAllAround, LightFogDetector,
    /// PhysicalAISAidToNavigation, RadarTransponderBeacon, Retroreflector,
    /// SignalStationTraffic, SignalStationWarning) in the water either has a
    /// structure (StructureEquipment) or lies on a feature that can support it.
    /// </summary>
    /// <remarks>
    /// The supporting features are the ones the check lists (bridge spans and
    /// pylons, overhead cables and pipelines, Coastline, Conveyor, a flood
    /// barrage Dam, LandArea, Pontoon, ShorelineConstruction) and every
    /// feature the S-101 Feature Catalogue lets play the structure role. A
    /// DistanceMark that isn't physically installed (its <c>distanceMarkVisible</c>
    /// attribute is false) has nothing to support, so it isn't checked.
    /// </remarks>
    public static IValidationRule<S101DatasetView> EquipmentSupported { get; } = Check(
        "101_1318", "Equipment in the water has a structure",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var waterArea = index.SurfaceUnion(WaterAreas);
            if (waterArea.IsEmpty) return [];
            var water = S101ValidationIndex.Tolerant(waterArea);
            var supported = index.Associated("StructureEquipment", "theStructure").Select(p => p.Second.Raw.RecordId).ToHashSet();
            var supports = new STRtree<Geometry>();
            foreach (var f in view.Features)
            {
                if (f.FeatureTypeAcronym is not { } type) continue;
                var isSupport = StructureTypes.Contains(type) || type is "Coastline" or "LandArea"
                    || (type == "Dam" && S101ValidationIndex.Number(f, "categoryOfDam") == 3);
                if (isSupport && index.Geometry(f) is { } g) supports.Insert(g.EnvelopeInternal, g);
            }
            return new[]
                {
                    "DistanceMark", "FogSignal", "LightAllAround", "LightFogDetector", "PhysicalAISAidToNavigation",
                    "RadarTransponderBeacon", "Retroreflector", "SignalStationTraffic", "SignalStationWarning",
                }
                .SelectMany(view.OfType)
                .Where(f => !(f.FeatureTypeAcronym == "DistanceMark" && IsFalse(S101ValidationIndex.Attribute(f, "distanceMarkVisible").Value)))
                .Where(f => !supported.Contains(f.Raw.RecordId) && index.Geometry(f) is { } g && water.Covers(g)
                    && !supports.Query(Grow(g.EnvelopeInternal)).Any(s => s.Buffer(S101ValidationIndex.Tolerance).Covers(g)))
                .Select(f => rule.Finding(view, f, $"{Describe(f)} lies in the water with no structure and no supporting feature."));
        });

    /// <summary>
    /// <c>S158-101-101_1408</c> (Critical; S-101 DCEG §32.1.1): the dataset
    /// has no Chart1Feature, which is for the IHO Chart 1 test data only.
    /// </summary>
    public static IValidationRule<S101DatasetView> NoChart1Features { get; } = Check(
        "101_1408", "The dataset has no Chart1Feature",
        (view, rule) => view.OfType("Chart1Feature")
            .Select(f => rule.Finding(view, f, $"{Describe(f)} is a Chart1Feature, which is only for Chart 1 test data.")));

    /// <summary>
    /// The S-158:101 Ed 1.1.0 Critical checks this pack doesn't implement,
    /// with why. Empty: all 71 are implemented.
    /// </summary>
    public static IReadOnlyDictionary<string, string> S158Part101Deferred { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The <c>S158-101-*</c> rules in check-id order.</summary>
    private static IValidationRule<S101DatasetView>[] S158Part101Rules =>
    [
        SkinOfTheEarthCurvesUsedTwice,
        SkinOfTheEarthMatchesCoverage,
        SkinOfTheEarthDoesNotOverlap,
        CoverageEdgeUsedOnceBySkin,
        FoidUniqueness,
        DoesNotCrossAntimeridian,
        CurvesAreLoxodromic,
        NoSpatialAssociationScales,
        OnePrimitivePerFeature,
        ConditionalMandatoryAttributes,
        EquipmentStartsNotBeforeStructure,
        EquipmentEndsNotAfterStructure,
        EquipmentHasStructureFixedStart,
        EquipmentHasStructurePeriodicStart,
        EquipmentHasStructureFixedEnd,
        EquipmentHasStructurePeriodicEnd,
        FeaturesInsideCoverage,
        MaximumNotSmallerThanOptimumScale,
        DisplayScalesFromTable,
        CoverageDoesNotOverlap,
        SameMinimumDisplayScale,
        NoScaleMinimumOnLandArea,
        NavigationalSystemCoversData,
        SameDrawingIndex,
        HasDataCoverage,
        NavigationalSystemsDoNotOverlap,
        HasNavigationalSystemOfMarks,
        LandFeaturesNotInWater,
        GateClearanceValue,
        DamOnLand,
        ContourNotShallowerThanDredgedArea,
        SweptAreaOnWater,
        ContoursDoNotCross,
        ContourInsideDepthRange,
        SoundingOrDefaultClearance,
        HazardsOffDepthAreaEdges,
        SoundingAndDefaultClearanceNotBothUnknown,
        WreckSoundingOrCategory,
        NoMangroveCurve,
        SoundingOrHeight,
        NavigationLineOrientation,
        OneWayRecommendedTrackOrientation,
        TwoWayRecommendedTrackOrientation,
        RangeSystemOrientation,
        OneWayRecommendedRouteOrientation,
        TwoWayRecommendedRouteOrientation,
        OneWayDeepWaterRouteOrientation,
        TwoWayDeepWaterRouteOrientation,
        AidPartsSharePoint,
        EquipmentSupported,
        NoChart1Features,
        SpatialAccuracyMatchesZones,
        SoundingsInWater,
        SoundingsAreThreeDimensional,
        CancellationHoldsOnlyDsid,
        .. S158Part101FileRules,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    private static IEnumerable<S101FeatureView> Hazards(S101DatasetView view)
        => view.OfType("Wreck").Concat(view.OfType("Obstruction")).Concat(view.OfType("UnderwaterAwashRock"));

    private static bool OneWay(S101FeatureView f) => S101ValidationIndex.Number(f, "trafficFlow") is 1 or 2 or 3;

    private static bool TwoWay(S101FeatureView f) => S101ValidationIndex.Number(f, "trafficFlow") == 4;

    // S-101 FC: NavigationLine carries orientationValue in the complex
    // attribute orientation; RecommendedTrack, Fairway and the route
    // centrelines carry it as a simple attribute.
    private static double? Orientation(S101FeatureView f)
        => S101ValidationIndex.SubNumber(f, "orientation", "orientationValue") ?? S101ValidationIndex.Number(f, "orientationValue");

    private static bool IsUnknown((bool Present, string? Value) attribute) => attribute.Present && attribute.Value is null;

    // S-100 Part 10a §10a-5.8.3: Boolean values are encoded 1 (true) and 0 (false).
    private static bool IsTrue(string? value) => value is "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    private static bool IsFalse(string? value) => value is "0" || string.Equals(value, "false", StringComparison.OrdinalIgnoreCase);

    private static string Describe(S101FeatureView f) => $"{f.FeatureTypeAcronym ?? "Feature"} {f.FoidKey}";

    private static Envelope Grow(Envelope envelope)
    {
        var grown = envelope.Copy();
        grown.ExpandBy(S101ValidationIndex.Tolerance);
        return grown;
    }

    private static double AngleBetween(double a, double b)
    {
        var d = Math.Abs((((a - b) % 360) + 360) % 360);
        return d > 180 ? 360 - d : d;
    }

    /// <summary>One finding for each surface of <paramref name="types"/> that overlaps an earlier one.</summary>
    /// <remarks>
    /// The surfaces overlap only when their areas add up to more than the area
    /// of their union. That is checked first, with a slack of the tolerance
    /// along every boundary, so the pairwise intersections run only on a
    /// dataset that has an overlap.
    /// </remarks>
    private static IEnumerable<ValidationFinding> Overlaps(S101DatasetView view, S158CheckRule rule, string[] types)
    {
        var index = S101ValidationIndex.For(view);
        var areas = types.SelectMany(view.OfType)
            .Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)
            .Select(f => (Feature: f, Area: index.Geometry(f)))
            .Where(a => a.Area is { IsEmpty: false })
            .ToList();
        if (areas.Count < 2) return [];
        var excess = areas.Sum(a => a.Area!.Area) - index.SurfaceUnion(types).Area;
        if (excess <= areas.Sum(a => a.Area!.Length) * S101ValidationIndex.Tolerance) return [];
        var tree = new STRtree<int>();
        for (int i = 0; i < areas.Count; i++) tree.Insert(areas[i].Area!.EnvelopeInternal, i);

        var findings = new List<ValidationFinding>();
        for (int i = 0; i < areas.Count; i++)
        {
            foreach (var j in tree.Query(areas[i].Area!.EnvelopeInternal).Where(j => j < i).Order())
            {
                if (!S101ValidationIndex.OverlapBeyondTolerance(areas[i].Area!, areas[j].Area!)) continue;
                findings.Add(rule.Finding(view, areas[i].Feature, $"{Describe(areas[i].Feature)} overlaps {Describe(areas[j].Feature)}."));
                break;
            }
        }
        return findings;
    }

    /// <summary>
    /// One finding for each feature of <paramref name="type"/> whose
    /// <paramref name="attribute"/> differs from the value most of them have.
    /// </summary>
    private static IEnumerable<ValidationFinding> Deviants(S101DatasetView view, S158CheckRule rule, string type, string attribute)
    {
        var values = view.OfType(type).Select(f => (Feature: f, Value: S101ValidationIndex.Attribute(f, attribute).Value)).ToList();
        if (values.Select(v => v.Value).Distinct().Count() < 2) return [];
        var usual = values.GroupBy(v => v.Value).OrderByDescending(g => g.Count()).First().Key;
        return values.Where(v => v.Value != usual).Select(v => rule.Finding(view, v.Feature, (v.Value, usual) switch
        {
            (null, _) => $"{Describe(v.Feature)} has no {attribute}; the dataset's other {type} features have {usual}.",
            (_, null) => $"{Describe(v.Feature)} has {attribute} {v.Value}; the dataset's other {type} features have none.",
            _ => (ValidationMessage)$"{Describe(v.Feature)} has {attribute} {v.Value}; the dataset's other {type} features have {usual}.",
        }));
    }

    private static IEnumerable<ValidationFinding> CompareEquipmentDates(S101DatasetView view, S158CheckRule rule, string sub, bool before)
    {
        var findings = new List<ValidationFinding>();
        foreach (var (structure, equipment) in S101ValidationIndex.For(view).Associated("StructureEquipment", "theStructure"))
        {
            foreach (var range in new[] { "fixedDateRange", "periodicDateRange" })
            {
                var own = S101ValidationIndex.SubAttribute(equipment, range, sub).Value;
                var theirs = S101ValidationIndex.SubAttribute(structure, range, sub).Value;
                if (CompareDates(own, theirs) is not { } order || (before ? order >= 0 : order <= 0)) continue;
                findings.Add(rule.Finding(view, equipment, before
                    ? (ValidationMessage)$"{Describe(equipment)} has {range}.{sub} {own}, before {theirs} on its structure {Describe(structure)}."
                    : $"{Describe(equipment)} has {range}.{sub} {own}, after {theirs} on its structure {Describe(structure)}."));
            }
        }
        return findings;
    }

    private static IValidationRule<S101DatasetView> EquipmentDateRule(string checkId, string range, string sub) => Check(
        checkId, $"Equipment has a {range}.{sub} when its structure does",
        (view, rule) => S101ValidationIndex.For(view).Associated("StructureEquipment", "theStructure")
            .Where(p => S101ValidationIndex.SubAttribute(p.First, range, sub).Value is not null
                && S101ValidationIndex.SubAttribute(p.Second, range, sub).Value is null)
            .Select(p => rule.Finding(view, p.Second,
                $"{Describe(p.Second)} has no known {range}.{sub}, but its structure {Describe(p.First)} has {S101ValidationIndex.SubAttribute(p.First, range, sub).Value}.")));

    /// <summary>
    /// Compares two S-100 dates (<c>CCYYMMDD</c>, or a truncated form such as
    /// <c>--MMDD</c>) of the same form; <see langword="null"/> when they
    /// can't be compared.
    /// </summary>
    private static int? CompareDates(string? a, string? b)
    {
        if (a is null || b is null || a.Length != b.Length) return null;
        for (int i = 0; i < a.Length; i++)
        {
            if ((a[i] == '-') != (b[i] == '-')) return null;
        }
        return Math.Sign(string.CompareOrdinal(a, b));
    }

    private static IEnumerable<ValidationFinding> ContoursOutOfRange(S101DatasetView view, S158CheckRule rule, string areaType, bool checkMaximum)
    {
        var index = S101ValidationIndex.For(view);
        var skinCurves = index.CurveUsers(SkinOfTheEarth);
        var areas = view.OfType(areaType)
            .Where(a => S101ValidationIndex.PrimitiveOf(a) == S101Primitive.Surface)
            .Select(a => (Area: a, Minimum: S101ValidationIndex.Number(a, "depthRangeMinimumValue"), Maximum: S101ValidationIndex.Number(a, "depthRangeMaximumValue"), Geometry: index.Geometry(a)))
            .Where(a => a.Minimum is not null && (!checkMaximum || a.Maximum is not null) && a.Geometry is not null)
            .Select(a => (a.Area, a.Minimum, a.Maximum, Tolerant: S101ValidationIndex.Tolerant(a.Geometry!)))
            .ToList();
        if (areas.Count == 0) return [];

        var findings = new List<ValidationFinding>();
        foreach (var contour in view.OfType("DepthContour"))
        {
            if (S101ValidationIndex.Number(contour, "valueOfDepthContour") is not { } value) continue;
            if (index.Segments(contour).Any(s => skinCurves.ContainsKey(s.Curve))) continue;
            if (index.Geometry(contour) is not { } line) continue;
            foreach (var (area, minimum, maximum, tolerant) in areas)
            {
                if (!tolerant.Covers(line)) continue;
                if (value < minimum || (checkMaximum && value > maximum))
                {
                    findings.Add(rule.Finding(view, contour, checkMaximum
                        ? (ValidationMessage)$"{Describe(contour)} has valueOfDepthContour {value} m, outside the {minimum}–{maximum} m of {Describe(area)} it lies in."
                        : $"{Describe(contour)} has valueOfDepthContour {value} m, outside the {minimum} m of {Describe(area)} it lies in."));
                    break;
                }
            }
        }
        return findings;
    }

    private static IEnumerable<ValidationFinding> Misoriented(
        S101DatasetView view, S158CheckRule rule, string type, Func<S101FeatureView, bool> select, double limit, bool reciprocal)
    {
        var cmf = S101SpatialGeometry.EffectiveCmf(view.Raw.StructureInfo);
        var findings = new List<ValidationFinding>();
        foreach (var f in view.OfType(type))
        {
            if (S101ValidationIndex.PrimitiveOf(f) != S101Primitive.Curve || !select(f) || Orientation(f) is not { } orientation) continue;
            var path = new List<(int Y, int X)>();
            foreach (var sa in f.SpatialAssociations)
                S101SpatialGeometry.AppendCurvePath(view.Raw, sa.RecordName, sa.RecordId, sa.Orientation == 2, path);
            if (path.Count < 2 || path[0] == path[^1]) continue;
            var bearing = Wgs84Geodesy.RhumbBearingDegrees(
                S101SpatialGeometry.ToGeoPosition(path[0], cmf), S101SpatialGeometry.ToGeoPosition(path[^1], cmf));
            var off = AngleBetween(orientation, bearing);
            if (reciprocal) off = Math.Min(off, AngleBetween(orientation + 180, bearing));
            if (off > limit)
            {
                findings.Add(rule.Finding(view, f, reciprocal
                    ? (ValidationMessage)$"{Describe(f)} runs at {bearing:0.#}°, more than {limit}° off its orientation of {orientation:0.#}° or its reciprocal."
                    : $"{Describe(f)} runs at {bearing:0.#}°, more than {limit}° off its orientation of {orientation:0.#}°."));
            }
        }
        return findings;
    }

    /// <summary>Records proper crossings between segment strings of different features.</summary>
    private sealed class CrossingFinder : ISegmentIntersector
    {
        private readonly NetTopologySuite.Algorithm.RobustLineIntersector _intersector = new();
        private readonly HashSet<(int, int)> _pairs = [];

        public List<(int A, int B, Coordinate At)> Crossings { get; } = [];

        public bool IsDone => false;

        public void ProcessIntersections(ISegmentString e0, int segIndex0, ISegmentString e1, int segIndex1)
        {
            var a = (int)e0.Context;
            var b = (int)e1.Context;
            if (a == b) return;
            _intersector.ComputeIntersection(e0.Coordinates[segIndex0], e0.Coordinates[segIndex0 + 1], e1.Coordinates[segIndex1], e1.Coordinates[segIndex1 + 1]);
            if (!_intersector.IsProper) return;
            var (first, second) = a < b ? (a, b) : (b, a);
            if (_pairs.Add((first, second))) Crossings.Add((first, second, _intersector.GetIntersection(0)));
        }
    }
}
