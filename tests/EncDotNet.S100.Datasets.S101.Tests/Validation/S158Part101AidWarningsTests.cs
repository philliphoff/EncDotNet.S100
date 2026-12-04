using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Warning check on
/// routeing, areas, aids to navigation, lights and attribute values (S-101
/// DCEG §15–§27) in <see cref="S101DatasetRules"/> (issue #1826).
/// </summary>
public sealed class S158Part101AidWarningsTests
{
    private static readonly string[] Checks =
    [
        "101_1283", "101_1284", "101_1297", "101_1299", "101_1308", "101_1311", "101_1315", "101_1319", "101_1410",
        "101_1324", "101_1329", "101_1331", "101_1332", "101_1337", "101_1343", "101_1355", "101_1356", "101_1360",
        "101_1378", "101_1382", "101_1388",
    ];

    // The S-158:101 Warning checks the reader can't support yet: both need the
    // MASK field of feature records.
    private static readonly string[] Pending = ["101_0017", "101_2002"];

    [Fact]
    public void EveryS158Part101WarningCheckIsImplementedOrPending()
    {
        var warnings = S158Part101Checks.All.Where(c => c.Classification == S158CheckClassification.Warning).Select(c => c.CheckId).ToHashSet();
        var rules = S101DatasetRules.Default.Rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().Where(warnings.Contains).ToHashSet();

        Assert.Equal(106, warnings.Count);
        Assert.Equal(warnings.Except(Pending).Order(), rules.Order());
        Assert.Subset(warnings, Checks.ToHashSet());
        foreach (var check in Checks)
        {
            Assert.Equal(ValidationSeverity.Warning, S101DatasetRules.Default.Rules.Single(r => r.SourceCheck?.CheckId == check).DefaultSeverity);
        }
    }

    // ── S-101 DCEG §15: tracks and routeing measures ────────────────────

    [Theory]
    [InlineData("NavigationLine", null, false, 1)]
    [InlineData("NavigationLine", null, true, 0)]
    [InlineData("RecommendedTrack", "false", false, 0)]
    [InlineData("RecommendedTrack", "true", false, 1)]
    public void Check1283_TrackInRangeSystem(string type, string? fixedMarks, bool aggregated, int expected)
    {
        var f = Clean();
        var attributes = new List<Attr> { Attr.Simple("orientation", "90") };
        if (fixedMarks is not null) attributes.Add(Attr.Simple("basedOnFixedMarks", fixedMarks));
        var line = f.Add(type, [Crv(f.Curve((0.5, 0.2), (0.5, 0.4)))], [.. attributes]);
        if (aggregated) f.Associate(line, f.Add("RangeSystem", []), "RangeSystemAggregation", "theCollection");
        var findings = f.Run(S101DatasetRules.TrackInRangeSystem);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Warning, x.Severity));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1284_CoincidentTrackSameRangeSystem(bool sameSystem, int expected)
    {
        var f = Clean();
        var curve = f.Curve((0.5, 0.2), (0.5, 0.4));
        var line = f.Add("NavigationLine", Crv(curve), ("orientation", "90"));
        var track = f.Add("RecommendedTrack", Crv(curve), ("orientation", "90"));
        var system = f.Add("RangeSystem", []);
        f.Associate(line, system, "RangeSystemAggregation", "theCollection");
        f.Associate(track, sameSystem ? system : f.Add("RangeSystem", []), "RangeSystemAggregation", "theCollection");
        Assert.Equal(expected, f.Run(S101DatasetRules.CoincidentTrackSameRangeSystem).Count);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Check1297_DeepWaterRoutePartUnnamed(bool named, int expected)
    {
        var f = Clean();
        var attributes = named ? new[] { Attr.Complex("featureName", ("name", "North route")) } : [];
        var part = f.Add("DeepWaterRoutePart", [Surf(f.Square(0.2, 0.2, 0.3, 0.3))], attributes);
        f.Associate(part, f.Add("DeepWaterRoute", []), "DeepWaterRouteAggregation", "theCollection");
        Assert.Equal(expected, f.Run(S101DatasetRules.DeepWaterRoutePartUnnamed).Count);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Check1299_PrecautionaryAreaInSchemeNotAdopted(bool adopted, int expected)
    {
        var f = Clean();
        var area = adopted
            ? f.Add("PrecautionaryArea", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("iMOAdopted", "true"))
            : f.Add("PrecautionaryArea", Surf(f.Square(0.2, 0.2, 0.3, 0.3)));
        f.Associate(area, f.Add("TrafficSeparationScheme", []), "TrafficSeparationSchemeAggregation", "theCollection");
        Assert.Equal(expected, f.Run(S101DatasetRules.PrecautionaryAreaInSchemeNotAdopted).Count);
    }

    // ── S-101 DCEG §16 and §17: areas and restrictions ──────────────────

    [Theory]
    [InlineData("1", 1)]
    [InlineData("7", 0)]
    public void Check1308_AnchorageNotWhereProhibited(string restriction, int expected)
    {
        var f = Clean();
        f.Add("RestrictedArea", Surf(f.Square(0.1, 0.1, 0.4, 0.4)), ("restriction", restriction));
        f.Add("AnchorageArea", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("categoryOfAnchorage", "1"));
        Assert.Equal(expected, f.Run(S101DatasetRules.AnchorageNotWhereProhibited).Count);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Check1311_CautionAreaOffContours(bool shared, int expected)
    {
        var f = Clean();
        var edge = f.Curve((0.2, 0.2), (0.3, 0.2), (0.3, 0.3), (0.2, 0.3), (0.2, 0.2));
        f.Add("CautionArea", Surf(f.Surface(edge)));
        f.Add("DepthContour", Crv(shared ? edge : f.Curve((0.6, 0.6), (0.7, 0.7))), ("valueOfDepthContour", "5"));
        Assert.Equal(expected, f.Run(S101DatasetRules.CautionAreaOffContours).Count);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Check1315_SpeedRestrictionHasLimit(bool limit, int expected)
    {
        var f = Clean();
        var attributes = new List<Attr> { Attr.Simple("restriction", "27") };
        if (limit) attributes.Add(Attr.Complex("vesselSpeedLimit", ("speedLimit", "8")));
        f.Add("RestrictedArea", [Surf(f.Square(0.2, 0.2, 0.3, 0.3))], [.. attributes]);
        Assert.Equal(expected, f.Run(S101DatasetRules.SpeedRestrictionHasLimit).Count);
    }

    // ── S-101 DCEG §18–§20: aids to navigation ──────────────────────────

    [Theory]
    [InlineData("Gull Rock", 1)]
    [InlineData("Gull Rock Light", 0)]
    public void Check1319_EquipmentNameOwn(string lightName, int expected)
    {
        var f = Clean();
        var point = f.Point(0.5, 0.5);
        var structure = f.Add("LateralBeacon", [Pt(point)], Attr.Simple("categoryOfLateralMark", "1"), Attr.Complex("featureName", ("name", "Gull Rock")));
        var light = f.Add("LightAllAround", [Pt(point)], Attr.Complex("featureName", ("name", lightName)));
        f.Associate(light, structure, "StructureEquipment", "theStructure");
        Assert.Equal(expected, f.Run(S101DatasetRules.EquipmentNameOwn).Count);
    }

    [Theory]
    [InlineData("1", "1", "3", "3", 0)] // IALA A port: red
    [InlineData("1", "1", "4", "3", 1)]
    [InlineData("2", "1", "4", "4", 0)] // IALA B port: green
    [InlineData("1", "2", "4", "3", 1)] // IALA A starboard with a red light
    public void Check1410_LateralMarkColours(string system, string category, string colour, string lightColour, int expected)
    {
        // The clean cell's NavigationalSystemOfMarks is IALA A; IALA B is set on the buoy.
        var f = Clean();
        var point = f.Point(0.5, 0.5);
        var buoy = system == "1"
            ? f.Add("LateralBuoy", Pt(point), ("categoryOfLateralMark", category), ("colour", colour))
            : f.Add("LateralBuoy", Pt(point), ("categoryOfLateralMark", category), ("colour", colour), ("marksNavigationalSystemOf", system));
        var light = f.Add("LightAllAround", Pt(point), ("colour", lightColour));
        f.Associate(light, buoy, "StructureEquipment", "theStructure");
        Assert.Equal(expected, f.Run(S101DatasetRules.LateralMarkColours).Count);
    }

    // ── S-101 DCEG §19: lights ──────────────────────────────────────────

    [Fact]
    public void Check1324_SignalGroupOfCharacteristic()
    {
        var (characteristic, group) = S158Part101LinkedTables.LightSignalGroups.First();
        Assert.Single(Light(characteristic, group == "()" ? "(1)" : "()").Run(S101DatasetRules.SignalGroupOfCharacteristic));
        Assert.Empty(Light(characteristic, group).Run(S101DatasetRules.SignalGroupOfCharacteristic));

        static S101Fixture Light(int characteristic, string group)
        {
            var f = Clean();
            f.Add("LightAllAround", [Pt(f.Point(0.5, 0.5))],
                Attr.Complex("rhythmOfLight", ("lightCharacteristic", $"{characteristic}"), ("signalGroup", group)));
            return f;
        }
    }

    [Theory]
    [InlineData("false", "18", 1)]
    [InlineData("true", "18", 0)]
    [InlineData("false", "10", 0)]
    public void Check1329_LongRangeLightMajor(string major, string range, int expected)
    {
        var f = Clean();
        f.Add("LightAllAround", Pt(f.Point(0.5, 0.5)), ("majorLight", major), ("valueOfNominalRange", range));
        Assert.Equal(expected, f.Run(S101DatasetRules.LongRangeLightMajor).Count);
    }

    [Theory]
    [InlineData("2", "90", "180", 1)]
    [InlineData("2", "120", "200", 0)]
    [InlineData("1", "90", "180", 0)]
    public void Check1331_SameSectorsApart(string secondCharacteristic, string start, string end, int expected)
    {
        var f = Clean();
        f.Add("LightSectored", [Pt(f.Point(0.5, 0.5))],
            Sector("2", "0", "120"), Sector(secondCharacteristic, start, end));
        Assert.Equal(expected, f.Run(S101DatasetRules.SameSectorsApart).Count);
    }

    [Theory]
    [InlineData("90", "104", 1)]
    [InlineData("90", "96", 0)]
    public void Check1332_DirectionalSectorNarrow(string one, string two, int expected)
    {
        var f = Clean();
        f.Add("LightSectored", [Pt(f.Point(0.5, 0.5))],
            Attr.Complex("sectorCharacteristics", Attr.Simple("lightCharacteristic", "1"),
                Attr.Complex("lightSector", Attr.Complex("directionalCharacter", Attr.Complex("orientation", ("orientationValue", ""))),
                    Attr.Complex("sectorLimit", Attr.Complex("sectorLimitOne", ("sectorBearing", one)), Attr.Complex("sectorLimitTwo", ("sectorBearing", two))))));
        Assert.Equal(expected, f.Run(S101DatasetRules.DirectionalSectorNarrow).Count);
    }

    [Theory]
    [InlineData("", false, 1)]
    [InlineData("95", false, 0)]
    [InlineData("", true, 0)]
    public void Check1337_DirectionalSectorOriented(string orientation, bool inRangeSystem, int expected)
    {
        var f = Clean();
        var point = f.Point(0.5, 0.5);
        var beacon = f.Add("LateralBeacon", Pt(point), ("categoryOfLateralMark", "1"));
        var light = f.Add("LightSectored", [Pt(point)],
            Attr.Complex("sectorCharacteristics", Attr.Simple("lightCharacteristic", "1"),
                Attr.Complex("lightSector", Attr.Complex("directionalCharacter", Attr.Complex("orientation", ("orientationValue", orientation))))));
        f.Associate(light, beacon, "StructureEquipment", "theStructure");
        if (inRangeSystem)
        {
            var system = f.Add("RangeSystem", []);
            f.Associate(beacon, system, "RangeSystemAggregation", "theCollection");
            f.Associate(f.Add("NavigationLine", Crv(f.Curve((0.5, 0.2), (0.5, 0.5))), ("orientation", "90")), system, "RangeSystemAggregation", "theCollection");
        }
        Assert.Equal(expected, f.Run(S101DatasetRules.DirectionalSectorOriented).Count);
    }

    // ── S-101 DCEG §20: buoys and beacons ───────────────────────────────

    [Theory]
    [InlineData("LandArea", null, 1)]
    [InlineData("Pontoon", null, 0)]
    [InlineData("Pontoon", "2", 1)]
    public void Check1343_FloatingAidOffLand(string type, string? waterLevelEffect, int expected)
    {
        var f = Clean();
        if (waterLevelEffect is null) f.Add(type, Surf(f.Square(0.1, 0.1, 0.4, 0.4)));
        else f.Add(type, Surf(f.Square(0.1, 0.1, 0.4, 0.4)), ("waterLevelEffect", waterLevelEffect));
        f.Add("LateralBuoy", Pt(f.Point(0.25, 0.25)), ("categoryOfLateralMark", "1"));
        Assert.Equal(expected, f.Run(S101DatasetRules.FloatingAidOffLand).Count);
    }

    [Theory]
    [InlineData("land", 0)]
    [InlineData("structure", 0)]
    [InlineData("water", 1)]
    public void Check1355_DaymarkSupported(string support, int expected)
    {
        var f = Clean();
        var point = f.Point(0.25, 0.25);
        var daymark = f.Add("Daymark", Pt(point), ("categoryOfSpecialPurposeMark", "1"));
        if (support == "land") f.Add("LandArea", Surf(f.Square(0.1, 0.1, 0.4, 0.4)));
        if (support == "structure") f.Associate(daymark, f.Add("Pile", Pt(point)), "StructureEquipment", "theStructure");
        Assert.Equal(expected, f.Run(S101DatasetRules.DaymarkSupported).Count);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Check1356_DaymarkOnStructureEquipped(bool associated, int expected)
    {
        var f = Clean();
        var point = f.Point(0.25, 0.25);
        var daymark = f.Add("Daymark", Pt(point), ("categoryOfSpecialPurposeMark", "1"));
        var pile = f.Add("Pile", Pt(point));
        if (associated) f.Associate(daymark, pile, "StructureEquipment", "theStructure");
        Assert.Equal(expected, f.Run(S101DatasetRules.DaymarkOnStructureEquipped).Count);
    }

    // ── S-101 DCEG §22 and §25: services and equipment ──────────────────

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1360_SmallCraftFacilityOnLand(bool onLand, int expected)
    {
        var f = Clean();
        if (onLand) f.Add("LandArea", Surf(f.Square(0.1, 0.1, 0.4, 0.4)));
        f.Add("SmallCraftFacility", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("categoryOfSmallCraftFacility", "1"));
        Assert.Equal(expected, f.Run(S101DatasetRules.SmallCraftFacilityOnLand).Count);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1378_EquipmentAssociated(bool associated, int expected)
    {
        var f = Clean();
        var point = f.Point(0.5, 0.5);
        var light = f.Add("LightAllAround", Pt(point), ("colour", "1"));
        if (associated) f.Associate(light, f.Add("Landmark", Pt(point), ("categoryOfLandmark", "17")), "StructureEquipment", "theStructure");
        Assert.Equal(expected, f.Run(S101DatasetRules.EquipmentAssociated).Count);
    }

    // ── S-101 DCEG §27: attribute values ────────────────────────────────

    [Theory]
    [InlineData("1", null, 1)]
    [InlineData("1", "20250101", 0)]
    [InlineData("2", null, 0)]
    public void Check1382_ConstructionReported(string condition, string? reported, int expected)
    {
        var f = Clean();
        var attributes = new List<Attr> { Attr.Simple("categoryOfLandmark", "17"), Attr.Simple("condition", condition) };
        if (reported is not null) attributes.Add(Attr.Simple("reportedDate", reported));
        f.Add("Landmark", [Pt(f.Point(0.5, 0.5))], [.. attributes]);
        Assert.Equal(expected, f.Run(S101DatasetRules.ConstructionReported).Count);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Check1388_PeriodicHasDates(bool dated, int expected)
    {
        var f = Clean();
        var attributes = new List<Attr> { Attr.Simple("categoryOfLateralMark", "1"), Attr.Simple("status", "5") };
        if (dated) attributes.Add(Attr.Complex("periodicDateRange", ("dateStart", "--0401"), ("dateEnd", "--1031")));
        f.Add("LateralBuoy", [Pt(f.Point(0.5, 0.5))], [.. attributes]);
        Assert.Equal(expected, f.Run(S101DatasetRules.PeriodicHasDates, withCatalogue: true).Count);
        Assert.Empty(f.Run(S101DatasetRules.PeriodicHasDates));
    }

    private static Attr Sector(string characteristic, string one, string two)
        => Attr.Complex("sectorCharacteristics", Attr.Simple("lightCharacteristic", characteristic),
            Attr.Complex("lightSector", Attr.Simple("colour", "1"),
                Attr.Complex("sectorLimit", Attr.Complex("sectorLimitOne", ("sectorBearing", one)), Attr.Complex("sectorLimitTwo", ("sectorBearing", two)))));
}
