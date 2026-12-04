using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Warning check on natural
/// features, cultural features, landmarks and ports (S-101 DCEG §5–§8) in
/// <see cref="S101DatasetRules"/> (issue #1826). The clean cell's DepthArea
/// covers 0–1° in both directions; surfaces added here overlay it.
/// </summary>
public sealed class S158Part101FeatureWarningsTests
{
    private static readonly string[] Checks =
    [
        "101_1111", "101_1112", "101_1113", "101_1114", "101_1115", "101_1123", "101_1124", "101_1126", "101_1128",
        "101_1130", "101_1131", "101_1138", "101_1139", "101_1141", "101_1142A", "101_1142B", "101_1144", "101_1145",
        "101_1148", "101_1152", "101_1154", "101_1158", "101_1161", "101_1173", "101_1180", "101_1191", "101_1193",
    ];

    [Fact]
    public void EveryFeatureWarningCheckIsImplemented()
    {
        var rules = S101DatasetRules.Default.Rules.ToDictionary(r => r.RuleId);
        foreach (var check in Checks)
        {
            Assert.True(rules.TryGetValue($"S158-101-{check}", out var rule), check);
            Assert.Equal(S158CheckClassification.Warning, S158Part101Checks.All.Single(c => c.CheckId == check).Classification);
            Assert.Equal(ValidationSeverity.Warning, rule.DefaultSeverity);
        }
    }

    [Fact]
    public void CleanCellHasNoFeatureWarnings()
    {
        var f = Clean();
        var shore = f.Curve((0.2, 0.2), (0.2, 0.4));
        f.Add("Coastline", Crv(shore), ("categoryOfCoastline", "1"));
        f.Add("LandArea", Surf(f.Square(0.2, 0.2, 0.3, 0.4)));
        f.Add("Building", Pt(f.Point(0.25, 0.3)), ("function", "33"));
        var bridge = f.Add("Bridge", [], Attr.Simple("openingBridge", "false"));
        f.Associate(f.Add("SpanFixed", Crv(f.Curve((0.5, 0.5), (0.5, 0.6))), ("verticalClearanceFixed", "")), bridge, "BridgeAggregation", "theCollection");

        var rules = S101DatasetRules.Default.Rules.Where(r => Checks.Contains(r.SourceCheck?.CheckId)).ToList();
        Assert.Equal(Checks.Length, rules.Count);
        var findings = rules.SelectMany(r => f.Run(r, withCatalogue: true)).ToList();
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(x => $"{x.RuleId}: {x.Message}")));
    }

    // ── S-101 DCEG §5: natural features ─────────────────────────────────

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Check1111_CoastlineNotOnCurveConstruction(bool shared, int expected)
    {
        var f = Clean();
        var shore = f.Curve((0.2, 0.2), (0.2, 0.4));
        f.Add("Coastline", Crv(shore));
        f.Add("ShorelineConstruction", Crv(shared ? shore : f.Curve((0.6, 0.2), (0.6, 0.4))), ("categoryOfShorelineConstruction", "1"));
        var findings = f.Run(S101DatasetRules.CoastlineNotOnCurveConstruction);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Warning, x.Severity));
    }

    [Theory]
    [InlineData("2", true, 1)]
    [InlineData("4", true, 0)]
    [InlineData("2", false, 0)]
    public void Check1112_CoastlineNotOnLandConstruction(string waterLevelEffect, bool onLand, int expected)
    {
        var f = Clean();
        var edge = f.Curve((0.2, 0.2), (0.3, 0.2), (0.3, 0.3), (0.2, 0.3), (0.2, 0.2));
        f.Add("Coastline", Crv(edge));
        f.Add("ShorelineConstruction", Surf(f.Surface(edge)), ("waterLevelEffect", waterLevelEffect));
        if (onLand) f.Add("LandArea", Surf(f.Square(0.1, 0.1, 0.4, 0.4)));
        Assert.Equal(expected, f.Run(S101DatasetRules.CoastlineNotOnLandConstruction).Count);
    }

    [Theory]
    [InlineData("8", true, 0)]
    [InlineData("8", false, 1)]
    [InlineData("1", true, 1)]
    public void Check1113_MarshCoastlineMarshy(string category, bool approximate, int expected)
    {
        var f = Clean();
        var edge = f.Curve((0.2, 0.2), (0.3, 0.2), (0.3, 0.3), (0.2, 0.3), (0.2, 0.2));
        var coast = f.Add("Coastline", Crv(edge), ("categoryOfCoastline", category));
        if (approximate)
        {
            f.AssociateInformation(coast, f.Information("SpatialQuality", Attr.Simple("qualityOfHorizontalMeasurement", "4")),
                "SpatialAssociation", "theQualityInformation");
        }
        f.Add("LandRegion", Surf(f.Surface(edge)), ("categoryOfLandRegion", "2"));
        Assert.Equal(expected, f.Run(S101DatasetRules.MarshCoastlineMarshy).Count);
    }

    [Theory]
    [InlineData("6", 1)]
    [InlineData("2", 0)]
    public void Check1114_CliffToplineNotOnCoastline(string category, int expected)
    {
        var f = Clean();
        var shore = f.Curve((0.2, 0.2), (0.2, 0.4));
        f.Add("Coastline", Crv(shore));
        f.Add("SlopeTopline", Crv(shore), ("categoryOfSlope", category));
        Assert.Equal(expected, f.Run(S101DatasetRules.CliffToplineNotOnCoastline).Count);
    }

    [Theory]
    [InlineData("1", "5", 1)]
    [InlineData("6", "5", 0)]
    [InlineData("1", "1", 0)]
    public void Check1115_GlacierCoastline(string coastline, string ice, int expected)
    {
        var f = Clean();
        var edge = f.Curve((0.2, 0.2), (0.3, 0.2), (0.3, 0.3), (0.2, 0.3), (0.2, 0.2));
        f.Add("Coastline", Crv(edge), ("categoryOfCoastline", coastline));
        f.Add("IceArea", Surf(f.Surface(edge)), ("categoryOfIce", ice));
        Assert.Equal(expected, f.Run(S101DatasetRules.GlacierCoastline).Count);
    }

    [Theory]
    [InlineData("river", 0)]
    [InlineData("water", 0)]
    [InlineData("none", 1)]
    public void Check1123_RapidsOnRiverOrWater(string where, int expected)
    {
        // The clean cell's DepthArea covers 0–1°; the rapids lie outside it.
        var f = Clean();
        var line = f.Curve((1.2, 0.2), (1.2, 0.3));
        if (where == "river") f.Add("River", Crv(line));
        var rapids = where == "water" ? f.Curve((0.5, 0.5), (0.5, 0.6)) : line;
        f.Add("Rapids", Crv(rapids));
        Assert.Equal(expected, f.Run(S101DatasetRules.RapidsOnRiverOrWater).Count);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1124_RapidsOnLand(bool onLand, int expected)
    {
        var f = Clean();
        if (onLand) f.Add("LandArea", Surf(f.Square(0.1, 0.1, 0.4, 0.4)));
        f.Add("Rapids", Crv(f.Curve((0.2, 0.2), (0.2, 0.3))));
        Assert.Equal(expected, f.Run(S101DatasetRules.RapidsOnLand).Count);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1126_WaterfallOnRiver(bool onRiver, int expected)
    {
        var f = Clean();
        if (onRiver) f.Add("River", Surf(f.Square(0.1, 0.1, 0.4, 0.4)));
        f.Add("Waterfall", Pt(f.Point(0.2, 0.2)));
        Assert.Equal(expected, f.Run(S101DatasetRules.WaterfallOnRiver).Count);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("2", 0)]
    public void Check1128_SaltPanCoastlineFlat(string category, int expected)
    {
        var f = Clean();
        var edge = f.Curve((0.2, 0.2), (0.3, 0.2), (0.3, 0.3), (0.2, 0.3), (0.2, 0.2));
        f.Add("Coastline", Crv(edge), ("categoryOfCoastline", category));
        f.Add("LandRegion", Surf(f.Surface(edge)), ("categoryOfLandRegion", "15"));
        Assert.Equal(expected, f.Run(S101DatasetRules.SaltPanCoastlineFlat).Count);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1130_LandRegionOnLand(bool onLand, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.1, 0.1, 0.4, 0.4)));
        f.Add("LandRegion", onLand ? Surf(f.Square(0.2, 0.2, 0.3, 0.3)) : Surf(f.Square(0.6, 0.6, 0.7, 0.7)), ("categoryOfLandRegion", "1"));
        Assert.Equal(expected, f.Run(S101DatasetRules.LandRegionOnLand).Count);
    }

    [Theory]
    [InlineData("Isle of Gulls", 1)]
    [InlineData("Gull Marsh", 0)]
    public void Check1131_LandRegionNameOwn(string name, int expected)
    {
        var f = Clean();
        f.Add("LandArea", [Surf(f.Square(0.1, 0.1, 0.4, 0.4))], Attr.Complex("featureName", ("name", "Isle of Gulls")));
        f.Add("LandRegion", [Surf(f.Square(0.2, 0.2, 0.3, 0.3))], Attr.Simple("categoryOfLandRegion", "2"), Attr.Complex("featureName", ("name", name)));
        Assert.Equal(expected, f.Run(S101DatasetRules.LandRegionNameOwn).Count);
    }

    // ── S-101 DCEG §6 and §7: cultural features and landmarks ───────────

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Check1138_WaterOutsideBuiltUpArea(bool inTown, int expected)
    {
        var f = Clean();
        f.Add("BuiltUpArea", Surf(f.Square(0.1, 0.1, 0.4, 0.4)));
        f.Add("Lake", Surf(inTown ? f.Square(0.2, 0.2, 0.3, 0.3) : f.Square(0.6, 0.6, 0.7, 0.7)));
        Assert.Equal(expected, f.Run(S101DatasetRules.WaterOutsideBuiltUpArea).Count);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("2", 0)]
    public void Check1139_BuiltUpAreaNotSplit(string category, int expected)
    {
        var f = Clean();
        f.Add("BuiltUpArea", Surf(f.Square(0.1, 0.1, 0.2, 0.2)), ("categoryOfBuiltUpArea", "1"));
        f.Add("BuiltUpArea", Surf(f.Square(0.1, 0.2, 0.2, 0.3)), ("categoryOfBuiltUpArea", category));
        Assert.Equal(expected, f.Run(S101DatasetRules.BuiltUpAreaNotSplit).Count);
    }

    [Theory]
    [InlineData("land", 0)]
    [InlineData("two lands", 0)]
    [InlineData("pontoon", 0)]
    [InlineData("water", 1)]
    public void Check1141_BuildingSupported(string support, int expected)
    {
        var f = Clean();
        switch (support)
        {
            case "land":
                f.Add("LandArea", Surf(f.Square(0.1, 0.1, 0.4, 0.4)));
                break;
            case "two lands":
                f.Add("LandArea", Surf(f.Square(0.1, 0.1, 0.4, 0.25)));
                f.Add("LandArea", Surf(f.Square(0.1, 0.25, 0.4, 0.4)));
                break;
            case "pontoon":
                f.Add("Pontoon", Surf(f.Square(0.1, 0.1, 0.4, 0.4)));
                break;
        }
        f.Add("Building", Surf(f.Square(0.2, 0.2, 0.3, 0.3)));
        Assert.Equal(expected, f.Run(S101DatasetRules.BuildingSupported).Count);
    }

    [Theory]
    [InlineData("LightAllAround", "1", "", 1)]
    [InlineData("LightAllAround", "1", "33", 0)]
    [InlineData("LightAllAround", "8", "", 0)]
    [InlineData("LightSectored", "1", "", 1)]
    public void Check1142_LightSupport(string lightType, string category, string function, int expected)
    {
        var f = Clean();
        var point = f.Point(0.5, 0.5);
        var structure = function.Length > 0
            ? f.Add("Landmark", Pt(point), ("categoryOfLandmark", "17"), ("function", function))
            : f.Add("Landmark", Pt(point), ("categoryOfLandmark", "17"));
        var light = f.Add(lightType, Pt(point), ("categoryOfLight", category));
        f.Associate(light, structure, "StructureEquipment", "theStructure");
        var rule = lightType == "LightAllAround" ? S101DatasetRules.AllAroundLightSupport : S101DatasetRules.SectoredLightSupport;
        Assert.Equal(expected, f.Run(rule).Count);
    }

    [Theory]
    [InlineData("SpanOpening", "false", 1, 0)]
    [InlineData("SpanOpening", "true", 0, 0)]
    [InlineData("SpanFixed", "true", 0, 1)]
    [InlineData("SpanFixed", "false", 0, 0)]
    public void Check1144_1145_OpeningBridge(string span, string opening, int expectedOpening, int expectedFixed)
    {
        var f = Clean();
        var bridge = f.Add("Bridge", [], Attr.Simple("openingBridge", opening));
        f.Associate(f.Add(span, Crv(f.Curve((0.5, 0.5), (0.5, 0.6)))), bridge, "BridgeAggregation", "theCollection");
        Assert.Equal(expectedOpening, f.Run(S101DatasetRules.OpeningBridgeFlagged).Count);
        Assert.Equal(expectedFixed, f.Run(S101DatasetRules.FixedBridgeFlagged).Count);
    }

    [Theory]
    [InlineData(0.5, 0)]
    [InlineData(1.5, 1)]
    public void Check1148_AggregatedBridgeOverWater(double latitude, int expected)
    {
        var f = Clean();
        var bridge = f.Add("Bridge", []);
        f.Associate(f.Add("SpanFixed", Crv(f.Curve((latitude, 0.5), (latitude, 0.6)))), bridge, "BridgeAggregation", "theCollection");
        Assert.Equal(expected, f.Run(S101DatasetRules.AggregatedBridgeOverWater).Count);
    }

    [Theory]
    [InlineData("12.5", 1)]
    [InlineData("10.0", 1)]
    [InlineData("12", 0)]
    [InlineData("9.5", 0)]
    public void Check1152_LargeClearanceWholeMetres(string clearance, int expected)
    {
        var f = Clean();
        f.Add("SpanFixed", [Crv(f.Curve((0.5, 0.5), (0.5, 0.6)))],
            Attr.Complex("verticalClearanceFixed", ("verticalClearanceValue", clearance)));
        Assert.Equal(expected, f.Run(S101DatasetRules.LargeClearanceWholeMetres).Count);
    }

    [Theory]
    [InlineData(0.5, 0)]
    [InlineData(1.5, 1)]
    public void Check1154_SpanOverWater(double latitude, int expected)
    {
        var f = Clean();
        f.Add("SpanOpening", Pt(f.Point(latitude, 0.5)));
        Assert.Equal(expected, f.Run(S101DatasetRules.SpanOverWater).Count);
    }

    [Theory]
    [InlineData("4", true, 1)]
    [InlineData("4", false, 0)]
    [InlineData("1", true, 0)]
    public void Check1158_DisusedPipelineHasNoProduct(string status, bool product, int expected)
    {
        var f = Clean();
        var attributes = new List<Attr> { Attr.Simple("status", status) };
        if (product) attributes.Add(Attr.Simple("product", "3"));
        f.Add("PipelineOverhead", [Crv(f.Curve((0.5, 0.5), (0.5, 0.6)))], [.. attributes]);
        Assert.Equal(expected, f.Run(S101DatasetRules.DisusedPipelineHasNoProduct).Count);
    }

    [Theory]
    [InlineData("2", false, 1)]
    [InlineData("2", true, 0)]
    [InlineData("4", false, 0)]
    public void Check1161_DrySurfaceOnLand(string waterLevelEffect, bool onLand, int expected)
    {
        var f = Clean();
        if (onLand) f.Add("LandArea", Surf(f.Square(0.1, 0.1, 0.4, 0.4)));
        f.Add("Obstruction", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("waterLevelEffect", waterLevelEffect));
        Assert.Equal(expected, f.Run(S101DatasetRules.DrySurfaceOnLand).Count);
    }

    // ── S-101 DCEG §8: ports ────────────────────────────────────────────

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Check1173_FloatingEdgeOnLand(bool landShares, int expected)
    {
        var f = Clean();
        var shore = f.Curve((0.2, 0.2), (0.2, 0.3));
        var rest = f.Curve((0.2, 0.3), (0.25, 0.3), (0.25, 0.2), (0.2, 0.2));
        f.Add("Pontoon", Surf(f.Surface(shore, rest)));
        f.Add("Coastline", Crv(shore));
        if (landShares) f.Add("LandArea", Surf(f.Surface(shore, f.Curve((0.2, 0.3), (0.1, 0.3), (0.1, 0.2), (0.2, 0.2)))));
        Assert.Equal(expected, f.Run(S101DatasetRules.FloatingEdgeOnLand).Count);
    }

    [Theory]
    [InlineData("Canal", true, 1)]
    [InlineData("Canal", false, 0)]
    [InlineData("DockArea", true, 1)]
    [InlineData("LockBasin", true, 1)]
    public void Check1180_1191_1193_NotSeaArea(string type, bool same, int expected)
    {
        var f = Clean();
        f.Add("SeaAreaNamedWaterArea", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("categoryOfSeaArea", "3"));
        f.Add(type, Surf(same ? f.Square(0.2, 0.2, 0.3, 0.3) : f.Square(0.2, 0.2, 0.3, 0.25)));
        var rule = type switch
        {
            "Canal" => S101DatasetRules.CanalNotSeaArea,
            "DockArea" => S101DatasetRules.DockNotSeaArea,
            _ => S101DatasetRules.LockBasinNotSeaArea,
        };
        Assert.Equal(expected, f.Run(rule).Count);
    }
}
