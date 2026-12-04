using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Warning check on
/// hazards, cables and pipelines (S-101 DCEG §13–§14) in
/// <see cref="S101DatasetRules"/> (issue #1826). The clean cell's DepthArea
/// is 0–10 m over 0–1°.
/// </summary>
public sealed class S158Part101HazardWarningsTests
{
    private static readonly string[] Checks =
    [
        "101_1236", "101_1237", "101_1247", "101_1248", "101_1249", "101_1253", "101_1261", "101_1262", "101_1263",
        "101_1264", "101_1267", "101_1272", "101_1274", "101_1275", "101_1276", "101_1277", "101_1278",
    ];

    [Fact]
    public void EveryHazardWarningCheckIsImplemented()
    {
        var rules = S101DatasetRules.Default.Rules.ToDictionary(r => r.RuleId);
        foreach (var check in Checks)
        {
            Assert.True(rules.TryGetValue($"S158-101-{check}", out var rule), check);
            Assert.Equal(S158CheckClassification.Warning, S158Part101Checks.All.Single(c => c.CheckId == check).Classification);
            Assert.Equal(ValidationSeverity.Warning, rule.DefaultSeverity);
        }
    }

    // ── S-101 DCEG §13: hazards ─────────────────────────────────────────

    [Theory]
    [InlineData("-1", "4", 0)]
    [InlineData("-1", "3", 1)]
    public void Check1236_RockAttributesLogical(string sounding, string waterLevelEffect, int expected)
    {
        var f = Clean();
        f.Add("UnderwaterAwashRock", Pt(f.Point(0.5, 0.5)), ("valueOfSounding", sounding), ("waterLevelEffect", waterLevelEffect), ("qualityOfVerticalMeasurement", "1"));
        var findings = f.Run(S101DatasetRules.RockAttributesLogical);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Warning, x.Severity));
    }

    [Theory]
    [InlineData("2", "12", 1)]
    [InlineData("2", "0", 0)]
    [InlineData("1", "12", 0)]
    public void Check1237_ShoalRockShoalerThanArea(string exposition, string sounding, int expected)
    {
        var f = Clean(); // DepthArea 0–10 m: shoaler means at most 0 m
        f.Add("UnderwaterAwashRock", Pt(f.Point(0.5, 0.5)), ("valueOfSounding", sounding), ("expositionOfSounding", exposition), ("waterLevelEffect", "3"));
        Assert.Equal(expected, f.Run(S101DatasetRules.ShoalRockShoalerThanArea).Count);
    }

    [Theory]
    [InlineData("12", "3", "2", 0)]
    [InlineData("-1", "3", "2", 1)]
    public void Check1247_WreckAttributesLogical(string sounding, string waterLevelEffect, string category, int expected)
    {
        var f = Clean();
        f.Add("Wreck", Pt(f.Point(0.5, 0.5)), ("valueOfSounding", sounding), ("waterLevelEffect", waterLevelEffect), ("categoryOfWreck", category),
            ("qualityOfVerticalMeasurement", "1"));
        Assert.Equal(expected, f.Run(S101DatasetRules.WreckAttributesLogical).Count);
    }

    [Theory]
    [InlineData("6", 0)]
    [InlineData("7", 1)]
    public void Check1248_DangerAreaFromShoalest(string areaSounding, int expected)
    {
        var f = Clean();
        f.Add("Obstruction", Surf(f.Square(0.2, 0.2, 0.4, 0.4)), ("valueOfSounding", areaSounding), ("waterLevelEffect", "3"));
        f.Add("Obstruction", Pt(f.Point(0.3, 0.3)), ("valueOfSounding", "6"), ("waterLevelEffect", "3"));
        f.Add("Wreck", Pt(f.Point(0.35, 0.35)), ("valueOfSounding", "9"), ("waterLevelEffect", "3"));
        Assert.Equal(expected, f.Run(S101DatasetRules.DangerAreaFromShoalest).Count);
    }

    [Fact]
    public void Check1248_AnAreaWithoutPointDangersIsSkipped()
    {
        var f = Clean();
        f.Add("Obstruction", Surf(f.Square(0.2, 0.2, 0.4, 0.4)), ("valueOfSounding", "6"), ("waterLevelEffect", "3"));
        f.Add("Wreck", Pt(f.Point(0.7, 0.7)), ("valueOfSounding", "2"), ("waterLevelEffect", "3"));
        Assert.Empty(f.Run(S101DatasetRules.DangerAreaFromShoalest));
    }

    [Fact]
    public void Check1248_TheVerticalUncertaintyIsCompared()
    {
        var f = Clean();
        var area = f.Add("Obstruction", Surf(f.Square(0.2, 0.2, 0.4, 0.4)), ("valueOfSounding", "6"), ("waterLevelEffect", "3"));
        f.AssociateInformation(area, f.Information("SpatialQuality",
            Attr.Complex("spatialAccuracy", Attr.Complex("verticalUncertainty", ("uncertaintyFixed", "1")))), "SpatialAssociation", "theQualityInformation");
        f.Add("Obstruction", Pt(f.Point(0.3, 0.3)), ("valueOfSounding", "6"), ("waterLevelEffect", "3"));
        Assert.Contains("verticalUncertainty", Assert.Single(f.Run(S101DatasetRules.DangerAreaFromShoalest)).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("3", 1)]
    [InlineData("1", 0)]
    public void Check1249_WreckHeightAboveWater(string waterLevelEffect, int expected)
    {
        var f = Clean();
        f.Add("Wreck", Pt(f.Point(0.5, 0.5)), ("height", "4"), ("waterLevelEffect", waterLevelEffect), ("categoryOfWreck", "4"));
        Assert.Equal(expected, f.Run(S101DatasetRules.WreckHeightAboveWater).Count);
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    public void Check1253_MangroveApproximate(bool approximate, bool onCoast, int expected)
    {
        var f = Clean();
        var edge = f.Curve((0.2, 0.2), (0.3, 0.2), (0.3, 0.3), (0.2, 0.3), (0.2, 0.2));
        var mangrove = f.Add("Obstruction", Surf(f.Surface(edge)), ("categoryOfObstruction", "23"), ("waterLevelEffect", "4"));
        if (approximate)
        {
            f.AssociateInformation(mangrove, f.Information("SpatialQuality", Attr.Simple("qualityOfHorizontalMeasurement", "4")),
                "SpatialAssociation", "theQualityInformation");
        }
        if (onCoast) f.Add("Coastline", Crv(edge));
        Assert.Equal(expected, f.Run(S101DatasetRules.MangroveApproximate).Count);
    }

    [Theory]
    [InlineData("12", "3", 0)]
    [InlineData("-1", "3", 1)]
    public void Check1261_ObstructionAttributesLogical(string sounding, string waterLevelEffect, int expected)
    {
        var f = Clean();
        f.Add("Obstruction", Pt(f.Point(0.5, 0.5)), ("valueOfSounding", sounding), ("waterLevelEffect", waterLevelEffect), ("qualityOfVerticalMeasurement", "1"));
        Assert.Equal(expected, f.Run(S101DatasetRules.ObstructionAttributesLogical).Count);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("2", 0)]
    public void Check1262_ObstructionProductCategory(string category, int expected)
    {
        var f = Clean();
        f.Add("Obstruction", Pt(f.Point(0.5, 0.5)), ("categoryOfObstruction", category), ("product", "1"));
        Assert.Equal(expected, f.Run(S101DatasetRules.ObstructionProductCategory).Count);
    }

    [Theory]
    [InlineData("2", false, 1)]
    [InlineData("2", true, 0)]
    [InlineData("3", false, 0)]
    public void Check1263_DryObstructionHasHeight(string waterLevelEffect, bool height, int expected)
    {
        var f = Clean();
        var attributes = new List<Attr> { Attr.Simple("waterLevelEffect", waterLevelEffect) };
        if (height) attributes.Add(Attr.Simple("height", "3"));
        f.Add("Obstruction", [Pt(f.Point(0.5, 0.5))], [.. attributes]);
        Assert.Equal(expected, f.Run(S101DatasetRules.DryObstructionHasHeight).Count);
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("3", 1)]
    [InlineData("", 0)]
    public void Check1264_FloatingObstructionHeightUnknown(string? height, int expected)
    {
        var f = Clean();
        var attributes = new List<Attr> { Attr.Simple("waterLevelEffect", "7") };
        if (height is not null) attributes.Add(Attr.Simple("height", height));
        f.Add("Obstruction", [Pt(f.Point(0.5, 0.5))], [.. attributes]);
        Assert.Equal(expected, f.Run(S101DatasetRules.FloatingObstructionHeightUnknown).Count);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Check1267_ObstructionCurveNotOnSurface(bool shared, int expected)
    {
        var f = Clean();
        var edge = f.Curve((0.2, 0.2), (0.3, 0.2), (0.3, 0.3), (0.2, 0.3), (0.2, 0.2));
        f.Add("Obstruction", Surf(f.Surface(edge)), ("categoryOfObstruction", "6"));
        f.Add("Obstruction", Crv(shared ? edge : f.Curve((0.6, 0.6), (0.7, 0.7))), ("categoryOfObstruction", "6"));
        Assert.Equal(expected, f.Run(S101DatasetRules.ObstructionCurveNotOnSurface).Count);
    }

    [Theory]
    [InlineData("12", "3", 0)]
    [InlineData("-1", "3", 1)]
    public void Check1272_MarineFarmAttributesLogical(string sounding, string waterLevelEffect, int expected)
    {
        var f = Clean();
        f.Add("MarineFarmCulture", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("valueOfSounding", sounding), ("waterLevelEffect", waterLevelEffect),
            ("qualityOfVerticalMeasurement", "1"), ("categoryOfMarineFarmCulture", "1"));
        Assert.Equal(expected, f.Run(S101DatasetRules.MarineFarmAttributesLogical).Count);
    }

    // ── S-101 DCEG §14: cables and pipelines ────────────────────────────

    [Theory]
    [InlineData(0.35, 1)]
    [InlineData(0.6, 0)]
    public void Check1274_SubmarineCableOffLand(double north, int expected)
    {
        // Land is 0.1–0.3°; a cable ending on its edge touches without entering.
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.1, 0.1, 0.3, 0.3)));
        var south = expected == 1 ? 0.2 : 0.3;
        f.Add("CableSubmarine", Crv(f.Curve((south, 0.2), (north, 0.2))), ("categoryOfCable", "1"));
        Assert.Equal(expected, f.Run(S101DatasetRules.SubmarineCableOffLand).Count);
    }

    [Theory]
    [InlineData("4", true, 1)]
    [InlineData("4", false, 0)]
    [InlineData("1", true, 0)]
    public void Check1275_1277_DisusedCablesAndPipelines(string status, bool category, int expected)
    {
        var f = Clean();
        var cable = new List<Attr> { Attr.Simple("status", status) };
        var pipe = new List<Attr> { Attr.Simple("status", status) };
        if (category)
        {
            cable.Add(Attr.Simple("categoryOfCable", "1"));
            pipe.Add(Attr.Simple("categoryOfPipelinePipe", "2"));
        }
        f.Add("CableSubmarine", [Crv(f.Curve((0.5, 0.2), (0.5, 0.3)))], [.. cable]);
        f.Add("PipelineSubmarineOnLand", [Crv(f.Curve((0.6, 0.2), (0.6, 0.3)))], [.. pipe]);
        Assert.Equal(expected, f.Run(S101DatasetRules.DisusedCableHasNoCategory).Count);
        Assert.Equal(expected, f.Run(S101DatasetRules.DisusedPipelineHasNoCategory).Count);
    }

    [Theory]
    [InlineData(0.25, 1)]
    [InlineData(0.6, 0)]
    public void Check1276_CableAreaOffLand(double south, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.1, 0.1, 0.3, 0.3)));
        f.Add("CableArea", Surf(f.Square(south, 0.15, south + 0.1, 0.25)));
        Assert.Equal(expected, f.Run(S101DatasetRules.CableAreaOffLand).Count);
    }

    [Theory]
    [InlineData("2", 0.2, 1)]
    [InlineData(null, 0.2, 0)]
    [InlineData("2", 0.3, 0)]
    public void Check1278_BuriedPipelineOffLand(string? buried, double south, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.1, 0.1, 0.3, 0.3)));
        var attributes = new List<Attr> { Attr.Simple("categoryOfPipelinePipe", "2") };
        if (buried is not null) attributes.Add(Attr.Simple("buriedDepth", buried));
        f.Add("PipelineSubmarineOnLand", [Crv(f.Curve((south, 0.2), (0.6, 0.2)))], [.. attributes]);
        Assert.Equal(expected, f.Run(S101DatasetRules.BuriedPipelineOffLand).Count);
    }
}
