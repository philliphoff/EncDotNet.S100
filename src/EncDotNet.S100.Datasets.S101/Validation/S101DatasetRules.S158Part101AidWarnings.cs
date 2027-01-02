using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Warning checks on routeing, areas, aids to navigation,
// lights and attribute values (S-101 DCEG §15–§27), issue #1826.
public static partial class S101DatasetRules
{
    // The navigational aid equipment of the S-101 Ed 2.0.0 Feature Catalogue:
    // the feature types that bind the theStructure role of StructureEquipment,
    // less Bollard, DistanceMark and Helipad (S-101 DCEG §18, §25.16; checks
    // 101_1319 and 101_1378).
    private static readonly string[] AidEquipmentTypes =
    [
        "Daymark", "FogSignal", "LightAirObstruction", "LightAllAround", "LightFogDetector", "LightSectored",
        "PhysicalAISAidToNavigation", "RadarReflector", "RadarTransponderBeacon", "Retroreflector", "SignalStationTraffic",
        "SignalStationWarning",
    ];

    // The floating aids of check 101_1343 (S-101 DCEG §20).
    private static readonly string[] FloatingAidTypes =
    [
        "LateralBuoy", "CardinalBuoy", "IsolatedDangerBuoy", "SafeWaterBuoy", "SpecialPurposeGeneralBuoy",
        "EmergencyWreckMarkingBuoy", "InstallationBuoy", "LightVessel", "LightFloat",
    ];

    // The features a Daymark may stand on without a structure (S-101 DCEG
    // §20.14.1, check 101_1355).
    private static readonly string[] DaymarkSupportTypes =
    [
        "Bridge", "Coastline", "Dam", "Dolphin", "Hulk", "FloatingDock", "LandArea", "OffshorePlatform", "Pile", "Pontoon",
        "PylonBridgeSupport", "ShorelineConstruction", "UnderwaterAwashRock",
    ];

    // The features a SmallCraftFacility surface may lie on (S-101 DCEG
    // §22.8.1, check 101_1360).
    private static readonly string[] SmallCraftSupportTypes = ["LandArea", "ShorelineConstruction", "Hulk", "Pontoon"];

    // ── S-101 DCEG §15: tracks and routeing measures ────────────────────

    /// <summary>
    /// <c>S158-101-101_1283</c> (Warning; S-101 DCEG §15.4.1, §15.5.1): a
    /// NavigationLine, or a RecommendedTrack whose <c>basedOnFixedMarks</c>
    /// isn't false, is part of a RangeSystemAggregation.
    /// </summary>
    public static IValidationRule<S101DatasetView> TrackInRangeSystem { get; } = Check(
        "101_1283", "A navigation line or fixed-mark track is part of a range system",
        (view, rule) =>
        {
            var members = RangeSystemMembers(view);
            return view.OfType("NavigationLine")
                .Concat(view.OfType("RecommendedTrack").Where(t => S101ValidationIndex.Attribute(t, "basedOnFixedMarks").Value is not ("0" or "false" or "False")))
                .Where(f => !members.ContainsKey(f.Raw.RecordId))
                .Select(f => rule.Finding(view, f, $"{Describe(f)} isn't part of a RangeSystemAggregation."));
        });

    /// <summary>
    /// <c>S158-101-101_1284</c> (Warning; S-101 DCEG §15.4.1–§15.6.1): a
    /// NavigationLine that shares line work with a RecommendedTrack is in the
    /// same RangeSystemAggregation.
    /// </summary>
    public static IValidationRule<S101DatasetView> CoincidentTrackSameRangeSystem { get; } = Check(
        "101_1284", "A navigation line along a track is in the track's range system",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var tracks = Curves(index, view.OfType("RecommendedTrack")).ToList();
            if (tracks.Count == 0) return [];
            var members = RangeSystemMembers(view);
            var findings = new List<ValidationFinding>();
            foreach (var (line, g) in Curves(index, view.OfType("NavigationLine")))
            {
                var systems = members.GetValueOrDefault(line.Raw.RecordId) ?? [];
                var track = tracks.FirstOrDefault(t => Coincident(index, line, g, t.Feature, t.Geometry)
                    && !(members.GetValueOrDefault(t.Feature.Raw.RecordId) ?? []).Overlaps(systems));
                if (track.Feature is not null)
                    findings.Add(rule.Finding(view, line, $"{Describe(line)} runs along {Describe(track.Feature)} but isn't in a RangeSystemAggregation with it."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1297</c> (Warning; S-101 DCEG §15.13.1, §15.14.1): a
    /// DeepWaterRoutePart or DeepWaterRouteCentreline in a
    /// DeepWaterRouteAggregation has no <c>featureName</c>; the name belongs
    /// on the aggregation.
    /// </summary>
    public static IValidationRule<S101DatasetView> DeepWaterRoutePartUnnamed { get; } = Check(
        "101_1297", "A deep water route component is unnamed",
        (view, rule) => S101ValidationIndex.For(view).Associated("DeepWaterRouteAggregation", "theCollection")
            .Select(p => p.Second)
            .Where(c => c.FeatureTypeAcronym is "DeepWaterRoutePart" or "DeepWaterRouteCentreline" && FeatureNames(c).Count > 0)
            .DistinctBy(c => c.Raw.RecordId)
            .Select(c => rule.Finding(view, c, $"{Describe(c)} is part of a DeepWaterRouteAggregation but has a featureName.")));

    /// <summary>
    /// <c>S158-101-101_1299</c> (Warning; S-101 DCEG §15.17.1): a
    /// PrecautionaryArea in a TrafficSeparationSchemeAggregation has no
    /// <c>iMOAdopted</c>; the scheme carries it.
    /// </summary>
    public static IValidationRule<S101DatasetView> PrecautionaryAreaInSchemeNotAdopted { get; } = Check(
        "101_1299", "A precautionary area in a traffic separation scheme leaves iMOAdopted to the scheme",
        (view, rule) => S101ValidationIndex.For(view).Associated("TrafficSeparationSchemeAggregation", "theCollection")
            .Select(p => p.Second)
            .Where(c => c.FeatureTypeAcronym == "PrecautionaryArea" && S101ValidationIndex.Attribute(c, "iMOAdopted").Present)
            .DistinctBy(c => c.Raw.RecordId)
            .Select(c => rule.Finding(view, c, $"{Describe(c)} is part of a TrafficSeparationSchemeAggregation but has iMOAdopted.")));

    // ── S-101 DCEG §16 and §17: areas and restrictions ──────────────────

    /// <summary>
    /// <c>S158-101-101_1308</c> (Warning; S-101 DCEG §16.3.1): an
    /// AnchorageArea doesn't lie in or overlap an area where anchoring is
    /// prohibited (<c>restriction</c> 1).
    /// </summary>
    public static IValidationRule<S101DatasetView> AnchorageNotWhereProhibited { get; } = Check(
        "101_1308", "An anchorage area isn't where anchoring is prohibited",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var anchorages = Located(index, view.OfType("AnchorageArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
            if (anchorages.Count == 0) return [];
            var prohibited = Located(index, view.Features.Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface && Values(f, "restriction").Contains("1"))).ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (area, g) in anchorages)
            {
                var hit = prohibited.FirstOrDefault(p => !ReferenceEquals(p.Feature, area) && S101ValidationIndex.OverlapBeyondTolerance(g, p.Geometry));
                if (hit.Feature is not null)
                    findings.Add(rule.Finding(view, area, $"{Describe(area)} lies in or overlaps {Describe(hit.Feature)}, where anchoring is prohibited."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1311</c> (Warning; S-101 DCEG §16.11.1): the boundary
    /// of a CautionArea surface doesn't share line work with a DepthContour.
    /// </summary>
    public static IValidationRule<S101DatasetView> CautionAreaOffContours { get; } = Check(
        "101_1311", "A caution area doesn't share its boundary with a depth contour",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var contours = Curves(index, view.OfType("DepthContour")).ToList();
            if (contours.Count == 0) return [];
            return Located(index, view.OfType("CautionArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface))
                .Select(a => (a.Feature, Contour: contours.FirstOrDefault(c => Coincident(index, a.Feature, a.Geometry, c.Feature, c.Geometry)).Feature))
                .Where(a => a.Contour is not null)
                .Select(a => rule.Finding(view, a.Feature, $"{Describe(a.Feature)} shares its boundary with {Describe(a.Contour)}."));
        });

    /// <summary>
    /// <c>S158-101-101_1315</c> (Warning; S-101 DCEG §17.4): a feature
    /// restricted in speed (<c>restriction</c> 27) has a
    /// <c>vesselSpeedLimit</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> SpeedRestrictionHasLimit { get; } = Check(
        "101_1315", "A speed restriction has a speed limit",
        (view, rule) => view.Features
            .Where(f => Values(f, "restriction").Contains("27") && !S101ValidationIndex.Attribute(f, "vesselSpeedLimit").Present)
            .Select(f => rule.Finding(view, f, $"{Describe(f)} is speed restricted (restriction 27) but has no vesselSpeedLimit.")));

    // ── S-101 DCEG §18–§20: aids to navigation ──────────────────────────

    /// <summary>
    /// <c>S158-101-101_1319</c> (Warning; S-101 DCEG §18.2): navigational aid
    /// equipment doesn't repeat a name of its structure.
    /// </summary>
    public static IValidationRule<S101DatasetView> EquipmentNameOwn { get; } = Check(
        "101_1319", "Aid equipment doesn't repeat its structure's name",
        (view, rule) => S101ValidationIndex.For(view).Associated("StructureEquipment", "theStructure")
            .Where(p => AidEquipmentTypes.Contains(p.Second.FeatureTypeAcronym) && FeatureNames(p.Second).Overlaps(FeatureNames(p.First)))
            .DistinctBy(p => p.Second.Raw.RecordId)
            .Select(p => rule.Finding(view, p.Second, $"{Describe(p.Second)} has the name of its structure {Describe(p.First)}.")));

    /// <summary>
    /// <c>S158-101-101_1410</c> (Warning; S-101 DCEG §18.3.1): a port or
    /// starboard LateralBuoy or LateralBeacon (<c>categoryOfLateralMark</c> 1
    /// or 2), its topmark and its lights have the colour of its IALA system
    /// (<c>marksNavigationalSystemOf</c> 1, IALA A: port red, starboard green;
    /// 2, IALA B: the reverse), from the mark or the NavigationalSystemOfMarks
    /// that covers it. Preferred channel marks aren't checked.
    /// </summary>
    public static IValidationRule<S101DatasetView> LateralMarkColours { get; } = Check(
        "101_1410", "A lateral mark has the colours of its IALA system",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var systems = Located(index, view.OfType("NavigationalSystemOfMarks"))
                .Select(s => (s.Geometry, Area: S101ValidationIndex.Tolerant(s.Geometry), System: S101ValidationIndex.Attribute(s.Feature, "marksNavigationalSystemOf").Value))
                .ToList();
            var lights = index.Associated("StructureEquipment", "theStructure")
                .Where(p => p.Second.FeatureTypeAcronym is "LightAllAround" or "LightSectored")
                .ToLookup(p => p.First.Raw.RecordId, p => p.Second);
            var findings = new List<ValidationFinding>();
            foreach (var mark in view.OfType("LateralBuoy").Concat(view.OfType("LateralBeacon")))
            {
                var category = S101ValidationIndex.Attribute(mark, "categoryOfLateralMark").Value;
                if (category is not ("1" or "2")) continue;
                var system = S101ValidationIndex.Attribute(mark, "marksNavigationalSystemOf").Value;
                if (system is not ("1" or "2") && index.Geometry(mark) is { IsEmpty: false } g)
                    system = systems.FirstOrDefault(s => s.Geometry.EnvelopeInternal.Covers(g.EnvelopeInternal) && s.Area.Covers(g)).System;
                if (system is not ("1" or "2")) continue;
                var expected = (category == "1") == (system == "1") ? "3" : "4"; // 3 red, 4 green
                var wrong = expected == "3" ? "4" : "3";
                // Port marks are red in IALA A and green in IALA B.
                var region = system == "1" ? "A" : "B";
                ValidationMessage? message = (category, wrong) switch
                {
                    ("1", "3") when FirstColour(mark, 0) == wrong => $"{Describe(mark)} is a port mark in IALA {region} but its colour is red.",
                    ("1", _) when FirstColour(mark, 0) == wrong => $"{Describe(mark)} is a port mark in IALA {region} but its colour is green.",
                    (_, "3") when FirstColour(mark, 0) == wrong => $"{Describe(mark)} is a starboard mark in IALA {region} but its colour is red.",
                    _ when FirstColour(mark, 0) == wrong => $"{Describe(mark)} is a starboard mark in IALA {region} but its colour is green.",
                    ("1", "3") when TopmarkIsWrong() => $"{Describe(mark)} is a port mark in IALA {region} but its topmark is red.",
                    ("1", _) when TopmarkIsWrong() => $"{Describe(mark)} is a port mark in IALA {region} but its topmark is green.",
                    (_, "3") when TopmarkIsWrong() => $"{Describe(mark)} is a starboard mark in IALA {region} but its topmark is red.",
                    _ when TopmarkIsWrong() => $"{Describe(mark)} is a starboard mark in IALA {region} but its topmark is green.",
                    ("1", "3") when LightIsWrong() => $"{Describe(mark)} is a port mark in IALA {region} but its light is red.",
                    ("1", _) when LightIsWrong() => $"{Describe(mark)} is a port mark in IALA {region} but its light is green.",
                    (_, "3") when LightIsWrong() => $"{Describe(mark)} is a starboard mark in IALA {region} but its light is red.",
                    _ when LightIsWrong() => $"{Describe(mark)} is a starboard mark in IALA {region} but its light is green.",
                    _ => null,
                };
                if (message is not null)
                    findings.Add(rule.Finding(view, mark, message));

                bool TopmarkIsWrong() => Children(mark, 0, "topmark").Any(t => FirstColour(mark, t) == wrong);
                bool LightIsWrong() => lights[mark.Raw.RecordId].Any(l => FirstColour(l, 0) == wrong);
            }
            return findings;
        });

    // ── S-101 DCEG §19: lights ──────────────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1324</c> (Warning; S-101 DCEG §19.1.1): a light's
    /// known <c>lightCharacteristic</c> and <c>signalGroup</c> (of each
    /// rhythm) go together, as the check's linked table lists.
    /// </summary>
    public static IValidationRule<S101DatasetView> SignalGroupOfCharacteristic { get; } = Check(
        "101_1324", "A light's signal group suits its characteristic",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var group in Rhythms(view).GroupBy(r => r.Light.Raw.RecordId))
            {
                var light = group.First().Light;
                foreach (var (_, rhythm) in group)
                {
                    var characteristic = ValuesUnder(light, rhythm, "lightCharacteristic").Select(ParseNumber).FirstOrDefault();
                    var signal = ValuesUnder(light, rhythm, "signalGroup").FirstOrDefault();
                    if (characteristic is not { } c || signal is null
                        || !S158Part101LinkedTables.LightSignalGroups.TryGetValue((int)c, out var required) || signal == required)
                        continue;
                    findings.Add(rule.Finding(view, light, $"{Describe(light)} has lightCharacteristic {c} with signalGroup {signal}, not {required}."));
                    break;
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1329</c> (Warning; S-101 DCEG §19.2.1): a
    /// LightAllAround with a <c>valueOfNominalRange</c> of 15 NM or more is a
    /// major light (<c>majorLight</c> not false).
    /// </summary>
    public static IValidationRule<S101DatasetView> LongRangeLightMajor { get; } = Check(
        "101_1329", "A light of 15 NM or more is a major light",
        (view, rule) => view.OfType("LightAllAround")
            .Where(f => S101ValidationIndex.Attribute(f, "majorLight").Value is "0" or "false" or "False"
                && S101ValidationIndex.Number(f, "valueOfNominalRange") is >= 15)
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has a valueOfNominalRange of 15 NM or more but majorLight is false.")));

    /// <summary>
    /// <c>S158-101-101_1331</c> (Warning; S-101 DCEG §19.2–§19.5): no two
    /// sectors of a LightSectored with the same <c>lightCharacteristic</c>,
    /// <c>signalPeriod</c> and <c>signalGroup</c> overlap. A sector runs
    /// clockwise from <c>sectorLimitOne</c> to <c>sectorLimitTwo</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> SameSectorsApart { get; } = Check(
        "101_1331", "Light sectors with the same character don't overlap",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var light in view.OfType("LightSectored"))
            {
                var arcs = new List<(string Key, double Start, double Length)>();
                foreach (var characteristics in Children(light, 0, "sectorCharacteristics"))
                {
                    var key = string.Join("|", new[] { "lightCharacteristic", "signalPeriod", "signalGroup" }
                        .Select(a => string.Join(",", ValuesUnder(light, characteristics, a).Order(StringComparer.Ordinal))));
                    foreach (var sector in Children(light, characteristics, "lightSector"))
                    {
                        if (SectorArc(light, sector) is { } arc) arcs.Add((key, arc.Start, arc.Length));
                    }
                }
                var overlap = arcs.SelectMany((a, i) => arcs.Skip(i + 1).Select(b => (a, b))).Any(p => p.a.Key == p.b.Key && ArcsOverlap(p.a.Start, p.a.Length, p.b.Start, p.b.Length));
                if (overlap) findings.Add(rule.Finding(view, light, $"{Describe(light)} has overlapping sectors with the same light characteristic, period and group."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1332</c> (Warning; S-101 DCEG §19.3.1.2): a
    /// directional light sector (with a <c>directionalCharacter</c>) spans no
    /// more than 10° between its sector limits.
    /// </summary>
    public static IValidationRule<S101DatasetView> DirectionalSectorNarrow { get; } = Check(
        "101_1332", "A directional light sector is no wider than 10°",
        (view, rule) => view.OfType("LightSectored")
            .Where(f => LightSectors(f).Any(s => Children(f, s, "directionalCharacter").Any() && SectorArc(f, s) is { Length: > 10 }))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has a directional sector wider than 10°.")));

    /// <summary>
    /// <c>S158-101-101_1337</c> (Warning; S-101 DCEG §19.3.1.2): a directional
    /// light sector without sector limits has a known orientation, unless the
    /// light's structure is in a RangeSystemAggregation with a
    /// RecommendedTrack or NavigationLine that gives it.
    /// </summary>
    public static IValidationRule<S101DatasetView> DirectionalSectorOriented { get; } = Check(
        "101_1337", "A directional light sector without limits has an orientation",
        (view, rule) =>
        {
            var lights = view.OfType("LightSectored")
                .Where(f => LightSectors(f).Any(s => Children(f, s, "directionalCharacter").Any()
                    && !Children(f, s, "sectorLimit").Any() && DirectionalOrientation(f, s) is null))
                .ToList();
            if (lights.Count == 0) return [];
            var members = RangeSystemMembers(view);
            var withTracks = members.Values.SelectMany(s => s).ToHashSet();
            withTracks.IntersectWith(view.OfType("RecommendedTrack").Concat(view.OfType("NavigationLine"))
                .SelectMany(t => members.GetValueOrDefault(t.Raw.RecordId) ?? []));
            var structures = S101ValidationIndex.For(view).Associated("StructureEquipment", "theStructure")
                .ToLookup(p => p.Second.Raw.RecordId, p => p.First.Raw.RecordId);
            return lights
                .Where(l => !structures[l.Raw.RecordId].Append(l.Raw.RecordId)
                    .Any(s => (members.GetValueOrDefault(s) ?? []).Overlaps(withTracks)))
                .Select(l => rule.Finding(view, l, $"{Describe(l)} has a directional sector with no sector limits and no known orientation."));
        });

    // ── S-101 DCEG §20: buoys and beacons ───────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1343</c> (Warning; S-101 DCEG §20): a buoy, light
    /// vessel or light float doesn't lie on a LandArea surface, or on a
    /// FloatingDock, Hulk, Pontoon or ShorelineConstruction surface that is
    /// always dry (<c>waterLevelEffect</c> 2).
    /// </summary>
    public static IValidationRule<S101DatasetView> FloatingAidOffLand { get; } = Check(
        "101_1343", "A floating aid isn't on land",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var aids = Located(index, FloatingAidTypes.SelectMany(view.OfType)).ToList();
            if (aids.Count == 0) return [];
            var dry = Located(index, view.OfType("LandArea")
                    .Concat(new[] { "FloatingDock", "Hulk", "Pontoon", "ShorelineConstruction" }.SelectMany(view.OfType)
                        .Where(f => S101ValidationIndex.Attribute(f, "waterLevelEffect").Value == "2"))
                    .Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface))
                .Select(d => (d.Feature, d.Geometry, Interior: S101ValidationIndex.Interior(d.Geometry)))
                .ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (aid, g) in aids)
            {
                var hit = dry.FirstOrDefault(d => d.Geometry.EnvelopeInternal.Covers(g.EnvelopeInternal) && d.Interior.Covers(g));
                if (hit.Feature is not null) findings.Add(rule.Finding(view, aid, $"{Describe(aid)} is a floating aid on {Describe(hit.Feature)}."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1355</c> (Warning; S-101 DCEG §20.14.1): a Daymark
    /// that isn't equipment of a structure stands on a Bridge, Coastline, Dam,
    /// Dolphin, Hulk, FloatingDock, LandArea, OffshorePlatform, Pile, Pontoon,
    /// PylonBridgeSupport, ShorelineConstruction or UnderwaterAwashRock.
    /// </summary>
    public static IValidationRule<S101DatasetView> DaymarkSupported { get; } = Check(
        "101_1355", "A daymark stands on a structure or a supporting feature",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var equipped = index.Associated("StructureEquipment", "theStructure").Select(p => p.Second.Raw.RecordId).ToHashSet();
            var daymarks = Located(index, view.OfType("Daymark").Where(d => !equipped.Contains(d.Raw.RecordId))).ToList();
            return UnsupportedFindings(view, rule, daymarks, DaymarkSupportTypes,
                daymark => $"{Describe(daymark)} doesn't stand on a structure or a supporting feature.");
        });

    /// <summary>
    /// <c>S158-101-101_1356</c> (Warning; S-101 DCEG §20.14.1, §25.16): a
    /// Daymark at the position of another structure is its equipment
    /// (associated to it by StructureEquipment).
    /// </summary>
    public static IValidationRule<S101DatasetView> DaymarkOnStructureEquipped { get; } = Check(
        "101_1356", "A daymark on a structure is its equipment",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var daymarks = Located(index, view.OfType("Daymark")).ToList();
            if (daymarks.Count == 0) return [];
            var linked = index.Associated("StructureEquipment", "theStructure")
                .Select(p => (p.First.Raw.RecordId, p.Second.Raw.RecordId)).ToHashSet();
            var structures = Located(index, StructureTypes.Where(t => t != "Daymark").SelectMany(view.OfType)).ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (daymark, g) in daymarks)
            {
                var same = structures.FirstOrDefault(s => s.Geometry.EnvelopeInternal.Intersects(Grow(g.EnvelopeInternal))
                    && !S101ValidationIndex.DifferBeyondTolerance(g, s.Geometry)
                    && !linked.Contains((s.Feature.Raw.RecordId, daymark.Raw.RecordId)) && !linked.Contains((daymark.Raw.RecordId, s.Feature.Raw.RecordId)));
                if (same.Feature is not null)
                    findings.Add(rule.Finding(view, daymark, $"{Describe(daymark)} is at the position of {Describe(same.Feature)} but isn't its equipment."));
            }
            return findings;
        });

    // ── S-101 DCEG §22 and §25: services and equipment ──────────────────

    /// <summary>
    /// <c>S158-101-101_1360</c> (Warning; S-101 DCEG §22.8.1): a
    /// SmallCraftFacility surface lies on LandArea, ShorelineConstruction,
    /// Hulk or Pontoon features.
    /// </summary>
    public static IValidationRule<S101DatasetView> SmallCraftFacilityOnLand { get; } = Check(
        "101_1360", "A small craft facility area lies on land or a structure",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var facilities = Located(index, view.OfType("SmallCraftFacility").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
            return UnsupportedFindings(view, rule, facilities, SmallCraftSupportTypes,
                facility => $"{Describe(facility)} doesn't lie on LandArea, ShorelineConstruction, Hulk or Pontoon features.");
        });

    /// <summary>
    /// <c>S158-101-101_1378</c> (Warning; S-101 DCEG §25.16): navigational aid
    /// equipment takes part in a StructureEquipment association, with a
    /// structure or other equipment.
    /// </summary>
    public static IValidationRule<S101DatasetView> EquipmentAssociated { get; } = Check(
        "101_1378", "Aid equipment is associated with a structure",
        (view, rule) =>
        {
            var associated = S101ValidationIndex.For(view).Associated("StructureEquipment", "theStructure")
                .SelectMany(p => new[] { p.First.Raw.RecordId, p.Second.Raw.RecordId }).ToHashSet();
            return AidEquipmentTypes.SelectMany(view.OfType)
                .Where(f => !associated.Contains(f.Raw.RecordId))
                .Select(f => rule.Finding(view, f, $"{Describe(f)} isn't in a StructureEquipment association."));
        });

    // ── S-101 DCEG §27: attribute values ────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1382</c> (Warning; S-101 DCEG §27.78, §27.154): a
    /// feature under construction, under reclamation or planned
    /// (<c>condition</c> 1, 3 or 5) has a known <c>reportedDate</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> ConstructionReported { get; } = Check(
        "101_1382", "A feature under construction or planned has a reported date",
        (view, rule) => view.Features
            .Where(f => Values(f, "condition").Overlaps(["1", "3", "5"]) && Values(f, "reportedDate").Count == 0)
            .Select(f => rule.Finding(view, f, $"{Describe(f)} is under construction, reclamation or planned but has no known reportedDate.")));

    /// <summary>
    /// <c>S158-101-101_1388</c> (Warning; S-101 DCEG §27.81, §27.83): a
    /// periodic or intermittent feature (<c>status</c> 5) whose type allows
    /// <c>periodicDateRange</c> has one with a known <c>dateStart</c> and
    /// <c>dateEnd</c>. Needs the feature catalogue.
    /// </summary>
    public static IValidationRule<S101DatasetView> PeriodicHasDates { get; } = Check(
        "101_1388", "A periodic feature has its periodic dates",
        (view, rule) =>
        {
            if (view.Decoder is not { } decoder) return [];
            var catalogue = S158Part100Rules.Catalogue.For(decoder);
            return view.Features
                .Where(f => Values(f, "status").Contains("5") && f.FeatureTypeAcronym is { } type
                    && catalogue.Bindings(type) is { } bindings && bindings.ContainsKey("periodicDateRange")
                    && !Children(f, 0, "periodicDateRange").Any(r => ValuesUnder(f, r, "dateStart").Count > 0 && ValuesUnder(f, r, "dateEnd").Count > 0))
                .Select(f => rule.Finding(view, f, $"{Describe(f)} is periodic (status 5) but has no periodicDateRange with a known dateStart and dateEnd."));
        });

    /// <summary>
    /// The Warning checks on routeing, areas, aids to navigation, lights and
    /// attribute values, of S-101 DCEG §15–§27, in check-id order.
    /// </summary>
    private static IValidationRule<S101DatasetView>[] S158Part101AidWarningRules =>
    [
        TrackInRangeSystem,
        CoincidentTrackSameRangeSystem,
        DeepWaterRoutePartUnnamed,
        PrecautionaryAreaInSchemeNotAdopted,
        AnchorageNotWhereProhibited,
        CautionAreaOffContours,
        SpeedRestrictionHasLimit,
        EquipmentNameOwn,
        LateralMarkColours,
        SignalGroupOfCharacteristic,
        LongRangeLightMajor,
        SameSectorsApart,
        DirectionalSectorNarrow,
        DirectionalSectorOriented,
        FloatingAidOffLand,
        DaymarkSupported,
        DaymarkOnStructureEquipped,
        SmallCraftFacilityOnLand,
        EquipmentAssociated,
        ConstructionReported,
        PeriodicHasDates,
    ];

    // ── helpers ─────────────────────────────────────────────────────────

    /// <summary>For each feature in a RangeSystemAggregation, the record ids of its aggregations.</summary>
    private static Dictionary<uint, HashSet<uint>> RangeSystemMembers(S101DatasetView view)
    {
        var members = new Dictionary<uint, HashSet<uint>>();
        foreach (var (collection, part) in S101ValidationIndex.For(view).Associated("RangeSystemAggregation", "theCollection"))
        {
            if (!members.TryGetValue(part.Raw.RecordId, out var set)) members[part.Raw.RecordId] = set = [];
            set.Add(collection.Raw.RecordId);
        }
        return members;
    }

    /// <summary>The first known <c>colour</c> under <paramref name="parent"/> (0: the feature itself).</summary>
    private static string? FirstColour(S101FeatureView f, int parent) => Children(f, parent, "colour").Select(p => f.Attributes[p - 1].Value).FirstOrDefault(v => !string.IsNullOrEmpty(v));

    /// <summary>The arc of a light sector, clockwise from its <c>sectorLimitOne</c> to its <c>sectorLimitTwo</c> bearing, or <see langword="null"/>.</summary>
    private static (double Start, double Length)? SectorArc(S101FeatureView f, int sector)
    {
        foreach (var limit in Children(f, sector, "sectorLimit"))
        {
            var one = Children(f, limit, "sectorLimitOne").Select(l => NumberUnder(f, l, "sectorBearing")).FirstOrDefault(v => v is not null);
            var two = Children(f, limit, "sectorLimitTwo").Select(l => NumberUnder(f, l, "sectorBearing")).FirstOrDefault(v => v is not null);
            if (one is { } a && two is { } b)
            {
                var length = ((b - a) % 360 + 360) % 360;
                return (a, length == 0 ? 360 : length);
            }
        }
        return null;
    }

    /// <summary>Whether two clockwise arcs share more than a bearing.</summary>
    private static bool ArcsOverlap(double startA, double lengthA, double startB, double lengthB)
    {
        static bool Inside(double bearing, double start, double length)
        {
            var offset = ((bearing - start) % 360 + 360) % 360;
            return offset > 1e-6 && offset < length - 1e-6;
        }
        return Inside(startA, startB, lengthB) || Inside(startB, startA, lengthA)
            || (Math.Abs(((startA - startB) % 360 + 360) % 360) < 1e-6 && lengthA > 0 && lengthB > 0);
    }

    /// <summary>
    /// One finding for each of <paramref name="features"/> that features of
    /// <paramref name="supportTypes"/> don't cover, alone or together.
    /// </summary>
    private static List<ValidationFinding> UnsupportedFindings(
        S101DatasetView view, S158CheckRule rule, List<(S101FeatureView Feature, Geometry Geometry)> features, string[] supportTypes,
        Func<S101FeatureView, ValidationMessage> message)
    {
        if (features.Count == 0) return [];
        var index = S101ValidationIndex.For(view);
        var supports = Located(index, supportTypes.SelectMany(view.OfType)).Select(s => s.Geometry).ToList();
        return [.. features.Where(f => !CoveredByUnion(supports, f.Geometry)).Select(f => rule.Finding(view, f.Feature, message(f.Feature)))];
    }
}
