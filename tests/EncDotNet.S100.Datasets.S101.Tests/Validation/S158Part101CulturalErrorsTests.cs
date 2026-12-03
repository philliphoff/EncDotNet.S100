using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Error check on cultural
/// features and landmarks (S-101 DCEG §6–§7) in <see cref="S101DatasetRules"/>
/// (issue #1826). The clean cell (<see cref="S101Fixture.Clean"/>) is one
/// DepthArea of 0–10 m over the whole coverage, 0–1° of latitude and
/// longitude, so a feature on the edge of the coverage is the only one out of
/// the water.
/// </summary>
public sealed class S158Part101CulturalErrorsTests
{
    private static bool InSection(S158Part101Check c)
        => c.Classification == S158CheckClassification.Error
            && (c.ClauseReference.StartsWith("6.", StringComparison.Ordinal) || c.ClauseReference.StartsWith("7.", StringComparison.Ordinal));

    [Fact]
    public void EveryCulturalErrorCheckIsImplemented()
    {
        var section = S158Part101Checks.All.Where(InSection).Select(c => c.CheckId).ToHashSet();
        var rules = S101DatasetRules.Default.Rules.Where(r => r.SourceCheck?.CheckId is { } id && section.Contains(id)).ToList();

        Assert.Equal(14, section.Count);
        Assert.Equal(section.Order(), rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().Order());
        Assert.All(rules, r => Assert.Equal(ValidationSeverity.Error, r.DefaultSeverity));
    }

    [Fact]
    public void CleanCellWithCulturalFeaturesHasNoFindings()
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("BuiltUpArea", Surf(f.Square(0.52, 0.52, 0.54, 0.54)));
        f.Add("LandArea", Pt(f.Point(0.3, 0.3)));
        f.Add("BuiltUpArea", Pt(f.Point(0.3, 0.3)));
        var bridge = f.Add("Bridge", []);
        var span = f.Add("SpanFixed", Crv(f.Curve((0.2, 0.2), (0.2, 0.3))));
        var pylon = f.Add("PylonBridgeSupport", Pt(f.Point(0.2, 0.25)), ("categoryOfPylon", "5"));
        f.Associate(span, bridge, "BridgeAggregation", "theCollection");
        f.Associate(pylon, bridge, "BridgeAggregation", "theCollection");
        f.Add("PylonBridgeSupport", Pt(f.Point(0.55, 0.55)), ("waterLevelEffect", "2"));
        f.Add("CableOverhead", [Crv(f.Curve((0.1, 0.1), (0.1, 0.2)))], Attr.Simple("verticalDatum", "12"),
            Attr.Complex("verticalClearanceFixed", ("verticalClearanceValue", "20")));
        f.Add("Landmark", Pt(f.Point(0.56, 0.56)), ("categoryOfLandmark", "18"), ("condition", "4"));
        f.Add("Landmark", Pt(f.Point(1.0, 0.57)), ("categoryOfLandmark", "26")); // at the shoreline
        f.Add("WindTurbine", Pt(f.Point(0.58, 0.58)), ("elevation", "40"));
        f.Add("WindTurbine", Pt(f.Point(0.7, 0.7)), ("inTheWater", "true"), ("waterLevelEffect", "7"), ("verticalLength", "100"));
        f.Add("WindTurbine", Pt(f.Point(0.75, 0.75)), ("inTheWater", "true"), ("waterLevelEffect", "3"), ("height", "100"));

        var ids = S158Part101Checks.All.Where(InSection).Select(c => $"S158-101-{c.CheckId}").ToHashSet();
        var findings = S101DatasetRules.Default.Run(S101DatasetView.From(f.Build(), decoder: null)).Findings
            .Where(x => ids.Contains(x.RuleId))
            .ToList();
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(x => $"{x.RuleId}: {x.Message}")));
    }

    // ── S-101 DCEG §6: cultural features ────────────────────────────────

    [Theory]
    [InlineData(0.55, 0)]
    [InlineData(0.3, 1)]
    public void Check1137_BuiltUpAreaOnLand(double latitude, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("BuiltUpArea", Pt(f.Point(latitude, 0.55)));
        var findings = f.Run(S101DatasetRules.BuiltUpAreaOnLand);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Error, x.Severity));
    }

    [Fact]
    public void Check1137_ABuiltUpAreaOnALandAreaPointIsOnLand()
    {
        var f = Clean();
        f.Add("LandArea", Pt(f.Point(0.3, 0.3)));
        f.Add("BuiltUpArea", Pt(f.Point(0.3, 0.3)));
        Assert.Empty(f.Run(S101DatasetRules.BuiltUpAreaOnLand));
    }

    [Theory]
    [InlineData("4", true, 0)]
    [InlineData("5", true, 0)]
    [InlineData("1", true, 1)]
    [InlineData("1", false, 0)]
    public void Check1143_BridgePylonCategory(string category, bool aggregated, int expected)
    {
        var f = Clean();
        var pylon = f.Add("PylonBridgeSupport", Pt(f.Point(0.2, 0.25)), ("categoryOfPylon", category));
        if (aggregated) f.Associate(pylon, f.Add("Bridge", []), "BridgeAggregation", "theCollection");
        Assert.Equal(expected, f.Run(S101DatasetRules.BridgePylonCategory).Count);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1146_UnlocatedBridgeAggregated(bool aggregated, int expected)
    {
        var f = Clean();
        var bridge = f.Add("Bridge", []);
        if (aggregated) f.Associate(f.Add("SpanFixed", Crv(f.Curve((0.2, 0.2), (0.2, 0.3)))), bridge, "BridgeAggregation", "theCollection");
        f.Add("Bridge", Crv(f.Curve((0.4, 0.2), (0.4, 0.3)))); // located: may stand alone
        Assert.Equal(expected, f.Run(S101DatasetRules.UnlocatedBridgeAggregated).Count);
    }

    [Theory]
    [InlineData(0.2, false, 1)]
    [InlineData(0.2, true, 0)]
    [InlineData(0.0, false, 0)]
    public void Check1147_BridgeOverWaterAggregated(double latitude, bool aggregated, int expected)
    {
        var f = Clean();
        var bridge = f.Add("Bridge", Crv(f.Curve((latitude, 0.2), (latitude, 0.3))));
        if (aggregated) f.Associate(f.Add("SpanFixed", Crv(f.Curve((0.2, 0.2), (0.2, 0.3)))), bridge, "BridgeAggregation", "theCollection");
        Assert.Equal(expected, f.Run(S101DatasetRules.BridgeOverWaterAggregated).Count);
    }

    [Theory]
    [InlineData(0.2, 0)]
    [InlineData(0.0, 1)]
    public void Check1149_UnlocatedBridgeOverWater(double latitude, int expected)
    {
        var f = Clean();
        var bridge = f.Add("Bridge", []);
        f.Associate(f.Add("SpanFixed", Crv(f.Curve((latitude, 0.2), (latitude, 0.3)))), bridge, "BridgeAggregation", "theCollection");
        Assert.Equal(expected, f.Run(S101DatasetRules.UnlocatedBridgeOverWater).Count);
    }

    [Theory]
    [InlineData("SpanFixed", true, 0)]
    [InlineData("SpanFixed", false, 1)]
    [InlineData("SpanOpening", false, 1)]
    public void Check1153_SpanAggregated(string type, bool aggregated, int expected)
    {
        var f = Clean();
        var span = f.Add(type, Crv(f.Curve((0.2, 0.2), (0.2, 0.3))));
        if (aggregated) f.Associate(span, f.Add("Bridge", []), "BridgeAggregation", "theCollection");
        Assert.Equal(expected, f.Run(S101DatasetRules.SpanAggregated).Count);
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("verticalClearanceFixed", 0)]
    [InlineData("verticalClearanceSafe", 0)]
    public void Check1156_CableDatumHasClearance(string? clearance, int expected)
    {
        var f = Clean();
        Attr[] attributes = clearance is null
            ? [Attr.Simple("verticalDatum", "12")]
            : [Attr.Simple("verticalDatum", "12"), Attr.Complex(clearance, ("verticalClearanceValue", "20"))];
        f.Add("CableOverhead", [Crv(f.Curve((0.1, 0.1), (0.1, 0.2)))], attributes);
        f.Add("CableOverhead", Crv(f.Curve((0.2, 0.1), (0.2, 0.2)))); // no datum: not checked
        Assert.Equal(expected, f.Run(S101DatasetRules.CableDatumHasClearance).Count);
    }

    [Theory]
    [InlineData("2", 0.55, 0)]
    [InlineData("2", 0.3, 1)]
    [InlineData("6", 0.3, 1)]
    [InlineData("3", 0.3, 0)]
    public void Check1160_DryPylonOnLand(string waterLevelEffect, double latitude, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("PylonBridgeSupport", Pt(f.Point(latitude, 0.55)), ("waterLevelEffect", waterLevelEffect));
        Assert.Equal(expected, f.Run(S101DatasetRules.DryPylonOnLand).Count);
    }

    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    public void Check1162_CanalTunnelClearance(bool coversCanal, bool withClearance, int expected)
    {
        var f = Clean();
        f.Add("Canal", Surf(f.Square(0.4, 0.4, 0.5, 0.5)));
        var tunnel = coversCanal ? f.Square(0.35, 0.35, 0.55, 0.55) : f.Square(0.1, 0.1, 0.2, 0.2);
        Attr[] attributes = withClearance ? [Attr.Complex("verticalClearanceFixed", ("verticalClearanceValue", "4"))] : [];
        f.Add("Tunnel", [Surf(tunnel)], attributes);
        Assert.Equal(expected, f.Run(S101DatasetRules.CanalTunnelClearance).Count);
    }

    // ── S-101 DCEG §7: landmarks ────────────────────────────────────────

    [Theory]
    [InlineData("18", "4", 0)]
    [InlineData("17", "4", 1)]
    [InlineData("17", "1", 0)]
    public void Check1163_WinglessWindmill(string category, string condition, int expected)
    {
        var f = Clean();
        f.Add("Landmark", Pt(f.Point(0.5, 0.5)), ("categoryOfLandmark", category), ("condition", condition));
        Assert.Equal(expected, f.Run(S101DatasetRules.WinglessWindmill).Count);
    }

    [Fact]
    public void Check1165_ABridgeLandmarkIsAPoint()
    {
        var f = Clean();
        f.Add("Landmark", Crv(f.Curve((1.0, 0.2), (1.0, 0.3))), ("categoryOfLandmark", "26"));
        Assert.Single(f.Run(S101DatasetRules.BridgeOrDamLandmark));
    }

    [Theory]
    [InlineData("27", 0.5, 1)]
    [InlineData("27", 1.0, 0)]
    [InlineData("17", 0.5, 0)]
    public void Check1165_ABridgeOrDamLandmarkIsOutOfNavigableWater(string category, double latitude, int expected)
    {
        var f = Clean();
        f.Add("Landmark", Pt(f.Point(latitude, 0.5)), ("categoryOfLandmark", category));
        Assert.Equal(expected, f.Run(S101DatasetRules.BridgeOrDamLandmark).Count);
    }

    [Theory]
    [InlineData(0.55, true, 0)]
    [InlineData(0.3, true, 1)]
    [InlineData(0.3, false, 0)]
    public void Check1167_WindTurbineElevationOnLand(double latitude, bool withElevation, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("WindTurbine", Pt(f.Point(latitude, 0.55)), withElevation ? [("elevation", "40")] : []);
        Assert.Equal(expected, f.Run(S101DatasetRules.WindTurbineElevationOnLand).Count);
    }

    [Theory]
    [InlineData("7", true, 1)]
    [InlineData("7", false, 0)]
    [InlineData("3", true, 0)]
    public void Check1169_FloatingTurbineHeight(string waterLevelEffect, bool withHeight, int expected)
    {
        var f = Clean();
        (string, string)[] attributes = withHeight
            ? [("inTheWater", "true"), ("waterLevelEffect", waterLevelEffect), ("height", "100")]
            : [("inTheWater", "true"), ("waterLevelEffect", waterLevelEffect)];
        f.Add("WindTurbine", Pt(f.Point(0.5, 0.5)), attributes);
        Assert.Equal(expected, f.Run(S101DatasetRules.FloatingTurbineHeight).Count);
    }

    [Theory]
    [InlineData("3", "true", 1)]
    [InlineData("7", "true", 0)]
    [InlineData("3", "false", 0)]
    public void Check1170_FixedTurbineVerticalLength(string waterLevelEffect, string inTheWater, int expected)
    {
        var f = Clean();
        f.Add("WindTurbine", Pt(f.Point(0.5, 0.5)), ("inTheWater", inTheWater), ("waterLevelEffect", waterLevelEffect), ("verticalLength", "100"));
        Assert.Equal(expected, f.Run(S101DatasetRules.FixedTurbineVerticalLength).Count);
    }
}
