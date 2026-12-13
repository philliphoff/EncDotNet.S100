using System.Globalization;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Error checks on regulated and restricted areas (S-101
// DCEG §16, §17) and on lights (DCEG §19), issue #1826.
public static partial class S101DatasetRules
{
    // S-101 FC lightCharacteristic 1: fixed.
    private const string FixedLight = "1";

    // The light feature types S-158:101 checks 101_1323, 101_1325 and 101_1327 name.
    private static readonly string[] LightTypes = ["LightAllAround", "LightSectored", "LightFogDetector", "LightAirObstruction"];

    // The parts of a rhythm of light a fixed light doesn't have (S-101 FC rhythmOfLight).
    private static readonly string[] RhythmParts = ["signalGroup", "signalPeriod", "signalSequence"];

    // The buoys S-158:101 checks 101_1326 and 101_1336 name.
    private static readonly HashSet<string> Buoys = new(StringComparer.Ordinal)
    {
        "LateralBuoy", "CardinalBuoy", "IsolatedDangerBuoy", "SafeWaterBuoy", "SpecialPurposeGeneralBuoy", "EmergencyWreckMarkingBuoy", "InstallationBuoy",
    };

    // ── S-101 DCEG §16, §17: regulated and restricted areas ─────────────

    /// <summary>
    /// <c>S158-101-101_1307</c> (Error; S-101 DCEG §16.2.1): a
    /// TerritorialSeaArea doesn't overlap, contain or lie in an
    /// ExclusiveEconomicZone.
    /// </summary>
    public static IValidationRule<S101DatasetView> TerritorialSeaClearOfEez { get; } = Check(
        "101_1307", "A territorial sea area doesn't overlap an exclusive economic zone",
        (view, rule) => OverlapsAny(view, rule, "TerritorialSeaArea", "ExclusiveEconomicZone"));

    /// <summary>
    /// <c>S158-101-101_1309</c> (Error; S-101 DCEG §16.3.1): a reported
    /// anchorage (<c>categoryOfAnchorage</c> 15) is a point, not a surface.
    /// </summary>
    public static IValidationRule<S101DatasetView> ReportedAnchorageIsPoint { get; } = Check(
        "101_1309", "A reported anchorage is a point",
        (view, rule) => view.OfType("AnchorageArea")
            .Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface && Values(f, "categoryOfAnchorage").Contains("15"))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} is a reported anchorage (categoryOfAnchorage 15) encoded as a surface; encode it as a point.")));

    /// <summary>
    /// <c>S158-101-101_1310</c> (Error; S-101 DCEG §16.7.1): a DumpingGround
    /// is covered by DepthArea and UnsurveyedArea features.
    /// </summary>
    public static IValidationRule<S101DatasetView> DumpingGroundInWater { get; } = Check(
        "101_1310", "A dumping ground lies in depth or unsurveyed areas",
        (view, rule) => NotInWater(view, rule, ["DumpingGround"], ["DepthArea", "UnsurveyedArea"], _ => true));

    /// <summary>
    /// <c>S158-101-101_1314</c> (Error; S-101 DCEG §16.28.1): a
    /// MarinePollutionRegulationsArea has an <c>information</c>, or is
    /// associated with a NauticalInformation that has one.
    /// </summary>
    public static IValidationRule<S101DatasetView> PollutionAreaHasInformation { get; } = Check(
        "101_1314", "A marine pollution regulations area carries its information",
        (view, rule) => view.OfType("MarinePollutionRegulationsArea")
            .Where(f => !S101ValidationIndex.Attribute(f, "information").Present && !HasNauticalInformation(view, f))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has no information, and no associated NauticalInformation has one.")));

    /// <summary>
    /// <c>S158-101-101_1316</c> (Error; S-101 DCEG §17.8.1): a RestrictedArea
    /// has a known <c>restriction</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> RestrictedAreaHasRestriction { get; } = Check(
        "101_1316", "A restricted area has a restriction",
        (view, rule) => view.OfType("RestrictedArea")
            .Where(f => Values(f, "restriction").Count == 0)
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has no known restriction.")));

    // ── S-101 DCEG §19: lights ──────────────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1322</c> (Error; S-101 DCEG §19.1.1): where a feature
    /// gives a <c>signalSequence</c>, its <c>signalPeriod</c> is the sum of
    /// the sequence's <c>signalDuration</c> values. The pair is read from the
    /// feature itself (a FogSignal, for example) and from each
    /// <c>rhythmOfLight</c> and <c>sectorCharacteristics</c> of a light.
    /// </summary>
    public static IValidationRule<S101DatasetView> SignalPeriodMatchesSequence { get; } = Check(
        "101_1322", "A signal period is the sum of its signal sequence",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var f in view.Features)
            {
                foreach (var rhythm in Children(f, 0, "rhythmOfLight").Concat(Children(f, 0, "sectorCharacteristics")).Prepend(0))
                {
                    var durations = Children(f, rhythm, "signalSequence").SelectMany(s => Children(f, s, "signalDuration")).Select(p => NumberAt(f, p)).ToList();
                    if (durations.Count == 0 || durations.Any(d => d is null) || NumberUnder(f, rhythm, "signalPeriod") is not { } period) continue;
                    var sum = durations.Sum(d => d ?? 0);
                    if (Math.Abs(sum - period) <= 0.001) continue;
                    findings.Add(rule.Finding(view, f,
                        $"{Describe(f)} has signalPeriod {Seconds(period)}, but its signalSequence adds up to {Seconds(sum)}."));
                    break;
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1323</c> (Error; S-101 DCEG §19.1.1): a fixed light
    /// (<c>lightCharacteristic</c> 1) has no <c>signalGroup</c>,
    /// <c>signalPeriod</c> or <c>signalSequence</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> FixedLightHasNoRhythm { get; } = Check(
        "101_1323", "A fixed light has no signal group, period or sequence",
        (view, rule) => Rhythms(view)
            .Where(r => ValuesUnder(r.Light, r.Rhythm, "lightCharacteristic").Contains(FixedLight)
                && RhythmParts.Any(part => Children(r.Light, r.Rhythm, part).Any()))
            .DistinctBy(r => r.Light.Raw.RecordId)
            .Select(r => rule.Finding(view, r.Light,
                $"{Describe(r.Light)} is fixed (lightCharacteristic 1) but has a {RhythmParts.First(part => Children(r.Light, r.Rhythm, part).Any())}.")));

    /// <summary>
    /// <c>S158-101-101_1325</c> (Error; S-101 DCEG §19.1.1, §19.2.1,
    /// §19.3.1): a light with a known <c>lightCharacteristic</c> other than
    /// fixed (1) has a known <c>signalGroup</c> and <c>signalPeriod</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> RhythmicLightHasGroupAndPeriod { get; } = Check(
        "101_1325", "A light that isn't fixed has a signal group and period",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var group in Rhythms(view).GroupBy(r => r.Light.Raw.RecordId))
            {
                foreach (var (light, rhythm) in group)
                {
                    var characteristics = ValuesUnder(light, rhythm, "lightCharacteristic");
                    if (characteristics.Count == 0 || characteristics.Contains(FixedLight)) continue;
                    var missing = new[] { "signalGroup", "signalPeriod" }.Where(a => ValuesUnder(light, rhythm, a).Count == 0).ToList();
                    if (missing.Count == 0) continue;
                    findings.Add(rule.Finding(view, light,
                        $"{Describe(light)} has lightCharacteristic {string.Join(", ", characteristics.Order(StringComparer.Ordinal))} and no known {string.Join(" or ", missing)}."));
                    break;
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1326</c> (Error; S-101 DCEG §19.1.2, §19.1.4): a
    /// LightAllAround or LightFogDetector on a buoy (through a
    /// StructureEquipment association) has no <c>height</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> LightOnBuoyHasNoHeight { get; } = Check(
        "101_1326", "A light on a buoy has no height",
        (view, rule) => S101ValidationIndex.For(view).Associated("StructureEquipment", "theStructure")
            .Where(p => p.First.FeatureTypeAcronym is { } s && Buoys.Contains(s)
                && p.Second.FeatureTypeAcronym is "LightAllAround" or "LightFogDetector"
                && S101ValidationIndex.Attribute(p.Second, "height").Present)
            .DistinctBy(p => p.Second.Raw.RecordId)
            .Select(p => rule.Finding(view, p.Second, $"{Describe(p.Second)} is on {Describe(p.First)} and has a height; a light on a buoy has none.")));

    /// <summary>
    /// <c>S158-101-101_1327</c> (Error; S-101 DCEG §19.1.7): a light whose
    /// lights are horizontally or vertically disposed (<c>categoryOfLight</c>
    /// 19 or 20) gives a <c>multiplicityOfFeatures.numberOfFeatures</c>
    /// greater than 1.
    /// </summary>
    public static IValidationRule<S101DatasetView> DisposedLightsCounted { get; } = Check(
        "101_1327", "Horizontally or vertically disposed lights give their number",
        (view, rule) => LightTypes.SelectMany(view.OfType)
            .Where(f => Values(f, "categoryOfLight") is var categories && (categories.Contains("19") || categories.Contains("20"))
                && !(S101ValidationIndex.SubNumber(f, "multiplicityOfFeatures", "numberOfFeatures") > 1))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} is horizontally or vertically disposed (categoryOfLight 19 or 20) and gives no multiplicityOfFeatures.numberOfFeatures greater than 1.")));

    /// <summary>
    /// <c>S158-101-101_1328</c> (Error; S-101 DCEG §19.1.7): an emergency
    /// light (<c>categoryOfLight</c> 17) shares its position with another
    /// LightAllAround or LightSectored, its primary light.
    /// </summary>
    public static IValidationRule<S101DatasetView> EmergencyLightHasPrimary { get; } = Check(
        "101_1328", "An emergency light is at the position of its primary light",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var lights = Located(index, view.OfType("LightAllAround").Concat(view.OfType("LightSectored"))).ToList();
            return lights
                .Where(l => Values(l.Feature, "categoryOfLight").Contains("17")
                    && !lights.Any(o => !ReferenceEquals(o.Feature, l.Feature) && o.Geometry.Distance(l.Geometry) <= S101ValidationIndex.Tolerance))
                .Select(l => rule.Finding(view, l.Feature, $"{Describe(l.Feature)} is an emergency light (categoryOfLight 17) with no other light at its position."));
        });

    /// <summary>
    /// <c>S158-101-101_1330</c> (Error; S-101 DCEG §19.2.1): a major
    /// LightAllAround (<c>majorLight</c> true) on land stands on a structure:
    /// it is equipment of one, or a structure feature's geometry covers it.
    /// </summary>
    public static IValidationRule<S101DatasetView> MajorLightOnLandHasStructure { get; } = Check(
        "101_1330", "A major light on land stands on a structure",
        (view, rule) =>
        {
            var majors = view.OfType("LightAllAround").Where(f => IsTrue(S101ValidationIndex.Attribute(f, "majorLight").Value)).ToList();
            if (majors.Count == 0) return [];
            var index = S101ValidationIndex.For(view);
            var land = index.SurfaceUnion("LandArea");
            var onLand = land.IsEmpty ? null : S101ValidationIndex.Tolerant(land);
            var landPoints = Located(index, view.OfType("LandArea").Where(f => S101ValidationIndex.PrimitiveOf(f) != S101Primitive.Surface)).ToList();
            var supported = index.Associated("StructureEquipment", "theStructure").Select(p => p.Second.Raw.RecordId).ToHashSet();
            var structures = Located(index, StructureTypes.Where(t => t is not "LightAllAround" and not "LightSectored").SelectMany(view.OfType)).ToList();
            var findings = new List<ValidationFinding>();
            foreach (var light in majors)
            {
                if (supported.Contains(light.Raw.RecordId) || index.Geometry(light) is not { IsEmpty: false } g) continue;
                var isOnLand = (onLand?.Covers(g) ?? false) || landPoints.Any(l => l.Geometry.Distance(g) <= S101ValidationIndex.Tolerance);
                if (!isOnLand || structures.Any(s => s.Geometry.Distance(g) <= S101ValidationIndex.Tolerance)) continue;
                findings.Add(rule.Finding(view, light, $"{Describe(light)} is a major light on land with no structure at its position."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1333</c> (Error; S-101 DCEG §19.3.1.2): a light sector
    /// of a LightSectored doesn't give both a directional
    /// <c>orientationValue</c> and a <c>sectorLimitOne</c> or
    /// <c>sectorLimitTwo</c> bearing.
    /// </summary>
    public static IValidationRule<S101DatasetView> DirectionalSectorHasNoLimits { get; } = Check(
        "101_1333", "A directional light sector has no sector limits",
        (view, rule) => view.OfType("LightSectored")
            .Where(f => LightSectors(f).Any(s => DirectionalOrientation(f, s) is not null
                && Descend(f, s, "sectorLimit").SelectMany(l => Children(f, l, "sectorLimitOne").Concat(Children(f, l, "sectorLimitTwo")))
                    .Any(limit => NumberUnder(f, limit, "sectorBearing") is not null)))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has a light sector with both a directional orientationValue and a sector limit bearing.")));

    /// <summary>
    /// <c>S158-101-101_1334</c> (Error; S-101 DCEG §19.3.1.2): a
    /// LightSectored with a directional <c>orientationValue</c> isn't in an
    /// aggregation (a feature association whose code ends in
    /// <c>Aggregation</c>) with a RecommendedTrack or NavigationLine that
    /// gives the orientation.
    /// </summary>
    public static IValidationRule<S101DatasetView> DirectionalLightNotAggregatedWithTrack { get; } = Check(
        "101_1334", "A directional light isn't aggregated with a track or navigation line",
        (view, rule) => DirectionalLightsWithTracks(view, rule, association => association.EndsWith("Aggregation", StringComparison.OrdinalIgnoreCase), "an aggregation"));

    /// <summary>
    /// <c>S158-101-101_1335</c> (Error; S-101 DCEG §19.3.1.2): as
    /// <c>101_1334</c>, for a RangeSystemAggregation: the orientation is
    /// given on the track or navigation line, not again on the light.
    /// </summary>
    public static IValidationRule<S101DatasetView> DirectionalLightNotInRangeSystem { get; } = Check(
        "101_1335", "A directional light in a range system leaves its orientation to the track",
        (view, rule) => DirectionalLightsWithTracks(view, rule, association => string.Equals(association, "RangeSystemAggregation", StringComparison.OrdinalIgnoreCase), "a RangeSystemAggregation"));

    /// <summary>
    /// <c>S158-101-101_1336</c> (Error; S-101 DCEG §19.3.1.2): a
    /// LightSectored with a <c>directionalCharacter</c> isn't on a buoy
    /// (through a StructureEquipment association).
    /// </summary>
    public static IValidationRule<S101DatasetView> DirectionalLightNotOnBuoy { get; } = Check(
        "101_1336", "A directional light isn't on a buoy",
        (view, rule) => S101ValidationIndex.For(view).Associated("StructureEquipment", "theStructure")
            .Where(p => p.First.FeatureTypeAcronym is { } s && Buoys.Contains(s) && p.Second.FeatureTypeAcronym == "LightSectored"
                && LightSectors(p.Second).Any(sector => Children(p.Second, sector, "directionalCharacter").Any()))
            .DistinctBy(p => p.Second.Raw.RecordId)
            .Select(p => rule.Finding(view, p.Second, $"{Describe(p.Second)} is a directional light on {Describe(p.First)}, a floating structure.")));

    /// <summary>
    /// <c>S158-101-101_1338</c> (Error; S-101 DCEG §19.3.1): not every light
    /// sector of a LightSectored has its visibility deliberately restricted
    /// (<c>lightVisibility</c> 6).
    /// </summary>
    public static IValidationRule<S101DatasetView> NotEverySectorRestricted { get; } = Check(
        "101_1338", "Not every light sector is deliberately restricted",
        (view, rule) => view.OfType("LightSectored")
            .Where(f => LightSectors(f).ToList() is { Count: > 0 } sectors && sectors.All(s => ValuesUnder(f, s, "lightVisibility").Contains("6")))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has lightVisibility 6 (deliberately restricted) on every light sector.")));

    /// <summary>
    /// <c>S158-101-101_1339</c> (Error; S-101 DCEG §19.3.1): a light sector's
    /// <c>sectorLineLength</c> isn't greater than its
    /// <c>valueOfNominalRange</c>; both are in nautical miles.
    /// </summary>
    public static IValidationRule<S101DatasetView> SectorLineWithinRange { get; } = Check(
        "101_1339", "A sector line is no longer than the sector's nominal range",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var f in view.OfType("LightSectored"))
            {
                foreach (var sector in LightSectors(f))
                {
                    if (NumberUnder(f, sector, "valueOfNominalRange") is not { } range) continue;
                    var longest = Descend(f, sector, "sectorLimit")
                        .SelectMany(l => Children(f, l, "sectorLimitOne").Concat(Children(f, l, "sectorLimitTwo")))
                        .Select(limit => NumberUnder(f, limit, "sectorLineLength"))
                        .Max();
                    if (longest is not { } length || length <= range) continue;
                    findings.Add(rule.Finding(view, f,
                        $"{Describe(f)} has a sector line {Number(length)} NM long, longer than the sector's valueOfNominalRange of {Number(range)} NM."));
                    break;
                }
            }
            return findings;
        });

    /// <summary>
    /// The S-158:101 Ed 1.1.0 Error checks on regulated and restricted areas
    /// and on lights, in check-id order.
    /// </summary>
    private static IValidationRule<S101DatasetView>[] S158Part101AreaAndLightErrorRules =>
    [
        TerritorialSeaClearOfEez,
        ReportedAnchorageIsPoint,
        DumpingGroundInWater,
        PollutionAreaHasInformation,
        RestrictedAreaHasRestriction,
        SignalPeriodMatchesSequence,
        FixedLightHasNoRhythm,
        RhythmicLightHasGroupAndPeriod,
        LightOnBuoyHasNoHeight,
        DisposedLightsCounted,
        EmergencyLightHasPrimary,
        MajorLightOnLandHasStructure,
        DirectionalSectorHasNoLimits,
        DirectionalLightNotAggregatedWithTrack,
        DirectionalLightNotInRangeSystem,
        DirectionalLightNotOnBuoy,
        NotEverySectorRestricted,
        SectorLineWithinRange,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    private static string Seconds(double value) => $"{value.ToString("0.###", CultureInfo.InvariantCulture)} s";

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>
    /// The 1-based positions of the attribute rows named <paramref name="acronym"/>
    /// whose parent (<c>PAIX</c>) is <paramref name="parent"/>, or that are
    /// bound to the feature itself when <paramref name="parent"/> is 0
    /// (S-100 Part 10a §10a-5.8.3).
    /// </summary>
    private static IEnumerable<int> Children(S101FeatureView f, int parent, string acronym)
    {
        var rows = f.Attributes;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].ParentIndex == parent && string.Equals(rows[i].Acronym, acronym, StringComparison.OrdinalIgnoreCase))
                yield return i + 1;
        }
    }

    /// <summary>The positions reached from <paramref name="from"/> by following <paramref name="path"/>, one complex attribute at a time.</summary>
    private static List<int> Descend(S101FeatureView f, int from, params string[] path)
    {
        List<int> level = [from];
        foreach (var step in path) level = [.. level.SelectMany(p => Children(f, p, step))];
        return level;
    }

    private static double? NumberAt(S101FeatureView f, int position)
        => double.TryParse(f.Attributes[position - 1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>The first known number among the <paramref name="acronym"/> rows under <paramref name="parent"/>.</summary>
    private static double? NumberUnder(S101FeatureView f, int parent, string acronym)
        => Children(f, parent, acronym).Select(p => NumberAt(f, p)).FirstOrDefault(v => v is not null);

    /// <summary>The known values of the <paramref name="acronym"/> rows under <paramref name="parent"/>.</summary>
    private static HashSet<string> ValuesUnder(S101FeatureView f, int parent, string acronym)
        => [.. Children(f, parent, acronym).Select(p => f.Attributes[p - 1].Value).Where(v => !string.IsNullOrEmpty(v)).OfType<string>()];

    /// <summary>
    /// Each rhythm of the light features of <see cref="LightTypes"/>: a
    /// <c>rhythmOfLight</c>, or a <c>sectorCharacteristics</c> of a
    /// LightSectored, by its position.
    /// </summary>
    private static IEnumerable<(S101FeatureView Light, int Rhythm)> Rhythms(S101DatasetView view)
        => LightTypes.SelectMany(view.OfType)
            .SelectMany(f => Children(f, 0, "rhythmOfLight").Concat(Children(f, 0, "sectorCharacteristics")).Select(r => (f, r)));

    /// <summary>The positions of the <c>sectorCharacteristics.lightSector</c> instances of a LightSectored.</summary>
    private static List<int> LightSectors(S101FeatureView f) => Descend(f, 0, "sectorCharacteristics", "lightSector");

    /// <summary>The known <c>directionalCharacter.orientation.orientationValue</c> of a light sector, or <see langword="null"/>.</summary>
    private static double? DirectionalOrientation(S101FeatureView f, int sector)
        => Descend(f, sector, "directionalCharacter", "orientation").Select(o => NumberUnder(f, o, "orientationValue")).FirstOrDefault(v => v is not null);

    /// <summary>
    /// One finding for each LightSectored with a directional
    /// <c>orientationValue</c> that is a component of a collection, through
    /// an association <paramref name="select"/> accepts, together with a
    /// RecommendedTrack or NavigationLine.
    /// </summary>
    private static IEnumerable<ValidationFinding> DirectionalLightsWithTracks(
        S101DatasetView view, S158CheckRule rule, Func<string, bool> select, string what)
    {
        var lights = view.OfType("LightSectored").Where(f => LightSectors(f).Any(s => DirectionalOrientation(f, s) is not null)).ToList();
        if (lights.Count == 0) return [];
        var index = S101ValidationIndex.For(view);
        var findings = new List<ValidationFinding>();
        var associations = view.Raw.FeatureAssociationCatalogue.Values.Where(select).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var groups = associations
            .SelectMany(a => index.Associated(a, "theCollection").Select(p => (Association: a, Collection: p.First, Component: p.Second)))
            .GroupBy(p => (p.Association, p.Collection.Raw.RecordId))
            .ToList();
        foreach (var light in lights)
        {
            var group = groups.FirstOrDefault(g => g.Any(p => ReferenceEquals(p.Component, light))
                && g.Any(p => p.Component.FeatureTypeAcronym is "RecommendedTrack" or "NavigationLine"));
            if (group is null) continue;
            var track = group.First(p => p.Component.FeatureTypeAcronym is "RecommendedTrack" or "NavigationLine").Component;
            findings.Add(rule.Finding(view, light,
                $"{Describe(light)} has a directional orientationValue and is in {what} ({group.Key.Association}) with {Describe(track)}; give the orientation on the {track.FeatureTypeAcronym} only."));
        }
        return findings;
    }

    /// <summary>Whether a feature is associated with a NauticalInformation that has an <c>information</c>.</summary>
    private static bool HasNauticalInformation(S101DatasetView view, S101FeatureView feature)
    {
        var doc = view.Raw;
        foreach (var a in feature.InformationAssociations)
        {
            if (!doc.InformationTypes.TryGetValue(a.RecordId, out var info)
                || !doc.InformationTypeCatalogue.TryGetValue(info.InformationTypeCode, out var type)
                || !string.Equals(type, "NauticalInformation", StringComparison.OrdinalIgnoreCase))
                continue;
            if (info.Attributes.Any(r => r.ParentIndex == 0 && doc.AttributeTypeCatalogue.TryGetValue(r.NumericCode, out var code)
                && string.Equals(code, "information", StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }
}
