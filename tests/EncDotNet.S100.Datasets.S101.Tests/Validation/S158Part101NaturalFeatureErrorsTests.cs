using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Error check on natural
/// features (S-101 DCEG §5) in <see cref="S101DatasetRules"/> (issue #1826).
/// The clean cell (<see cref="S101Fixture.Clean"/>) is one DepthArea of 0–10 m
/// over the whole coverage, 0–1° of latitude and longitude. Most fixtures add
/// an island, a LandArea surface from 0.5° to 0.6°, bounded by a Coastline on
/// the same curve.
/// </summary>
public sealed class S158Part101NaturalFeatureErrorsTests
{
    [Fact]
    public void EveryNaturalFeatureErrorCheckIsImplemented()
    {
        var section = S158Part101Checks.All
            .Where(c => c.Classification == S158CheckClassification.Error && c.ClauseReference.StartsWith("5.", StringComparison.Ordinal))
            .Select(c => c.CheckId)
            .ToHashSet();
        var rules = S101DatasetRules.Default.Rules.Where(r => r.SourceCheck?.CheckId is { } id && section.Contains(id)).ToList();

        Assert.Equal(17, section.Count);
        Assert.Equal(section.Order(), rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().Order());
        Assert.All(rules, r => Assert.Equal(ValidationSeverity.Error, r.DefaultSeverity));
    }

    [Fact]
    public void CleanCellWithNaturalFeaturesHasNoFindings()
    {
        var f = Clean();
        var island = Island(f);
        f.Add("River", Surf(f.Square(0.56, 0.56, 0.58, 0.58)));
        f.Add("LandArea", Pt(f.Point(0.57, 0.57)));
        var group = f.Add("IslandGroup", [Surf(f.Square(0.45, 0.45, 0.65, 0.65))], Attr.Complex("featureName", ("name", "The Group")));
        f.Associate(island, group, "IslandAggregation", "theCollection");
        f.Add("LandElevation", Crv(f.Curve((0.52, 0.52), (0.52, 0.54))), ("elevation", "10"));
        f.Add("LandElevation", Pt(f.Point(0.53, 0.53)), ("elevation", "12"));
        f.Add("Waterfall", Pt(f.Point(0.54, 0.51)));
        f.Add("SlopingGround", Surf(f.Square(0.51, 0.56, 0.53, 0.58)));
        f.Add("SlopeTopline", Crv(f.Curve((0.54, 0.56), (0.54, 0.58))));
        f.Add("IceArea", Surf(f.Square(0.1, 0.1, 0.2, 0.2)));
        f.Add("DepthArea", Surf(f.Square(0.3, 0.1, 0.4, 0.2)), ("depthRangeMinimumValue", "-2"), ("depthRangeMaximumValue", "0"));
        f.Add("Tideway", Crv(f.Curve((0.35, 0.12), (0.35, 0.18))));

        var ids = S158Part101Checks.All
            .Where(c => c.Classification == S158CheckClassification.Error && c.ClauseReference.StartsWith("5.", StringComparison.Ordinal))
            .Select(c => $"S158-101-{c.CheckId}")
            .ToHashSet();
        var findings = S101DatasetRules.Default.Run(S101DatasetView.From(f.Build(), decoder: null)).Findings
            .Where(x => ids.Contains(x.RuleId))
            .ToList();
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(x => $"{x.RuleId}: {x.Message}")));
    }

    // ── S-101 DCEG §5.3: coastline ──────────────────────────────────────

    [Theory]
    [InlineData(0.5, 0)]
    [InlineData(0.3, 1)]
    public void Check1108_CoastlineOnLandArea(double latitude, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("Coastline", Crv(f.Curve((latitude, 0.5), (latitude, 0.6))));
        var findings = f.Run(S101DatasetRules.CoastlineOnLandArea);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Error, x.Severity));
    }

    [Fact]
    public void Check1109_FlagsACoastlineInsideLand()
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("Coastline", Crv(f.Curve((0.55, 0.52), (0.55, 0.58))));
        Assert.Single(f.Run(S101DatasetRules.CoastlineNotInland));
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("1", 0)]
    public void Check1109_FlagsACoastlineBetweenLandAlongAFinishedConstruction(string? condition, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("LandArea", Surf(f.Square(0.6, 0.5, 0.7, 0.6)));
        f.Add("Coastline", Crv(f.Curve((0.6, 0.5), (0.6, 0.6))));
        var quay = Crv(f.Curve((0.6, 0.5), (0.6, 0.6)));
        if (condition is null) f.Add("ShorelineConstruction", quay);
        else f.Add("ShorelineConstruction", quay, ("condition", condition));
        Assert.Equal(expected, f.Run(S101DatasetRules.CoastlineNotInland).Count);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Check1110_ShorelineBoundsWater(bool withDepthArea, int expected)
    {
        var f = Clean();
        f.Add("Lake", Surf(f.Square(0.2, 0.2, 0.3, 0.3)));
        if (withDepthArea) f.Add("DepthArea", Surf(f.Square(0.1, 0.2, 0.2, 0.3)), ("depthRangeMinimumValue", "0"), ("depthRangeMaximumValue", "5"));
        f.Add("Coastline", Crv(f.Curve((0.2, 0.2), (0.2, 0.3))));
        Assert.Equal(expected, f.Run(S101DatasetRules.ShorelineBoundsWater).Count);
    }

    // ── S-101 DCEG §5.4–§5.6: land area, island group, land elevation ───

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1116_LandAreaEnclosed(bool withCoastline, int expected)
    {
        var f = Clean();
        var ring = f.Curve((0.5, 0.5), (0.5, 0.6), (0.6, 0.6), (0.6, 0.5), (0.5, 0.5));
        f.Add("LandArea", Surf(f.Surface(ring)));
        if (withCoastline) f.Add("Coastline", Crv(ring));
        Assert.Equal(expected, f.Run(S101DatasetRules.LandAreaEnclosed).Count);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1116_TheCoverageLimitBoundsLand(bool withCoastline, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.9, 0.4, 1.0, 0.5)));
        if (withCoastline) f.Add("Coastline", Crv(f.Curve((1.0, 0.4), (0.9, 0.4), (0.9, 0.5), (1.0, 0.5))));
        Assert.Equal(expected, f.Run(S101DatasetRules.LandAreaEnclosed).Count);
    }

    [Fact]
    public void Check1116_AnAdjacentLandAreaBoundsLand()
    {
        var f = Clean();
        Island(f);
        f.Add("LandArea", Surf(f.Square(0.6, 0.5, 0.7, 0.6)));
        f.Add("Coastline", Crv(f.Curve((0.6, 0.5), (0.7, 0.5), (0.7, 0.6), (0.6, 0.6))));
        Assert.Empty(f.Run(S101DatasetRules.LandAreaEnclosed));
    }

    [Theory]
    [InlineData(0.55, false, 1)]
    [InlineData(0.55, true, 0)]
    [InlineData(0.5, false, 0)]
    [InlineData(0.3, false, 0)]
    public void Check1117_LandOnLandInWater(double latitude, bool inRiver, int expected)
    {
        var f = Clean();
        Island(f);
        if (inRiver) f.Add("River", Surf(f.Square(0.54, 0.54, 0.56, 0.56)));
        f.Add("LandArea", Pt(f.Point(latitude, 0.55)));
        Assert.Equal(expected, f.Run(S101DatasetRules.LandOnLandInWater).Count);
    }

    [Theory]
    [InlineData("Ile Longue", 1)]
    [InlineData("Les Iles", 0)]
    public void Check1118_IslandGroupNamedApart(string groupName, int expected)
    {
        var f = Clean();
        var island = f.Add("LandArea", [Surf(f.Square(0.5, 0.5, 0.6, 0.6))], Attr.Complex("featureName", ("name", "Ile Longue")));
        var group = f.Add("IslandGroup", [Surf(f.Square(0.4, 0.4, 0.7, 0.7))], Attr.Complex("featureName", ("name", groupName)));
        f.Associate(island, group, "IslandAggregation", "theCollection");
        Assert.Equal(expected, f.Run(S101DatasetRules.IslandGroupNamedApart).Count);
    }

    [Theory]
    [InlineData(0.55, 0)]
    [InlineData(0.3, 1)]
    public void Check1119_ContourOnLand(double latitude, int expected)
    {
        var f = Clean();
        Island(f);
        f.Add("LandElevation", Crv(f.Curve((latitude, 0.52), (latitude, 0.58))), ("elevation", "10"));
        Assert.Equal(expected, f.Run(S101DatasetRules.ContourOnLand).Count);
    }

    [Theory]
    [InlineData("land", 0)]
    [InlineData("wreck", 0)]
    [InlineData("submergedWreck", 1)]
    [InlineData("water", 1)]
    public void Check1120_SpotHeightOnLand(string where, int expected)
    {
        var f = Clean();
        Island(f);
        var (lat, lon) = where == "land" ? (0.55, 0.55) : (0.3, 0.3);
        if (where == "wreck") f.Add("Wreck", Pt(f.Point(lat, lon)), ("waterLevelEffect", "2"));
        if (where == "submergedWreck") f.Add("Wreck", Pt(f.Point(lat, lon)), ("waterLevelEffect", "3"));
        f.Add("LandElevation", Pt(f.Point(lat, lon)), ("elevation", "3"));
        Assert.Equal(expected, f.Run(S101DatasetRules.SpotHeightOnLand).Count);
    }

    // ── S-101 DCEG §5.7–§5.16: rivers, lakes and other natural features ─

    [Theory]
    [InlineData("River", 0.2, 1)]
    [InlineData("River", 0.25, 0)]
    [InlineData("Lake", 0.2, 1)]
    [InlineData("Lake", 0.25, 0)]
    public void Check1121_1127_InlandWaterNotSeaArea(string type, double seaSouth, int expected)
    {
        var f = Clean();
        f.Add(type, Surf(f.Square(0.2, 0.2, 0.3, 0.3)));
        f.Add("SeaAreaNamedWaterArea", Surf(f.Square(seaSouth, 0.2, 0.3, 0.3)));
        var rule = type == "River" ? S101DatasetRules.RiverNotSeaArea : S101DatasetRules.LakeNotSeaArea;
        Assert.Equal(expected, f.Run(rule).Count);
    }

    [Theory]
    [InlineData("River", 0.52, 0)]
    [InlineData("Canal", 0.3, 1)]
    [InlineData("Lake", 0.3, 1)]
    public void Check1122_InlandWaterOnLand(string type, double south, int expected)
    {
        var f = Clean();
        Island(f);
        f.Add(type, Surf(f.Square(south, 0.52, south + 0.02, 0.54)));
        Assert.Equal(expected, f.Run(S101DatasetRules.InlandWaterOnLand).Count);
    }

    [Theory]
    [InlineData("land", 0)]
    [InlineData("landCurve", 0)]
    [InlineData("water", 1)]
    public void Check1125_WaterfallOnLand(string where, int expected)
    {
        var f = Clean();
        Island(f);
        var (lat, lon) = where == "land" ? (0.55, 0.55) : (0.3, 0.3);
        if (where == "landCurve") f.Add("LandArea", Crv(f.Curve((0.3, 0.2), (0.3, 0.4))));
        f.Add("Waterfall", Pt(f.Point(lat, lon)));
        Assert.Equal(expected, f.Run(S101DatasetRules.WaterfallOnLand).Count);
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("11", 0)]
    public void Check1129_LavaCoastline(string? nature, int expected)
    {
        var f = Clean();
        f.Add("LandRegion", Surf(f.Square(0.5, 0.5, 0.6, 0.6)), ("categoryOfLandRegion", "14"));
        var coast = Crv(f.Curve((0.5, 0.5), (0.5, 0.6)));
        if (nature is null) f.Add("Coastline", coast);
        else f.Add("Coastline", coast, ("natureOfSurface", nature));
        Assert.Equal(expected, f.Run(S101DatasetRules.LavaCoastline).Count);
    }

    [Theory]
    [InlineData(0.2, 0)]
    [InlineData(1.2, 1)]
    public void Check1133_IceAreaOnSkinOfTheEarth(double south, int expected)
    {
        var f = Clean();
        f.Add("IceArea", Surf(f.Square(south, 0.2, south + 0.1, 0.3)));
        Assert.Equal(expected, f.Run(S101DatasetRules.IceAreaOnSkinOfTheEarth).Count);
    }

    [Theory]
    [InlineData("SlopingGround", 0.52, 0)]
    [InlineData("SlopingGround", 0.3, 1)]
    [InlineData("SlopeTopline", 0.52, 0)]
    [InlineData("SlopeTopline", 0.3, 1)]
    public void Check1134_1135_SlopesOnLand(string type, double south, int expected)
    {
        var f = Clean();
        Island(f);
        var spatial = type == "SlopingGround" ? Surf(f.Square(south, 0.52, south + 0.02, 0.54)) : Crv(f.Curve((south, 0.52), (south, 0.54)));
        f.Add(type, spatial);
        var rule = type == "SlopingGround" ? S101DatasetRules.SlopingGroundOnLand : S101DatasetRules.SlopeToplineOnLand;
        Assert.Equal(expected, f.Run(rule).Count);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1136_TidewayIntertidal(bool intertidal, int expected)
    {
        var f = Clean();
        if (intertidal) f.Add("DepthArea", Surf(f.Square(0.3, 0.1, 0.4, 0.2)), ("depthRangeMinimumValue", "-2"), ("depthRangeMaximumValue", "0"));
        f.Add("Tideway", Crv(f.Curve((0.35, 0.12), (0.35, 0.18))));
        Assert.Equal(expected, f.Run(S101DatasetRules.TidewayIntertidal).Count);
    }

    /// <summary>An island from 0.5° to 0.6°: a LandArea surface bounded by a Coastline on the same curve.</summary>
    private static Draft Island(S101Fixture f)
    {
        var ring = f.Curve((0.5, 0.5), (0.5, 0.6), (0.6, 0.6), (0.6, 0.5), (0.5, 0.5));
        f.Add("Coastline", Crv(ring));
        return f.Add("LandArea", Surf(f.Surface(ring)));
    }
}
