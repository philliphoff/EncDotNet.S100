using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Error check on ports
/// (S-101 DCEG §8) in <see cref="S101DatasetRules"/> (issue #1826). The clean
/// cell (<see cref="S101Fixture.Clean"/>) is one DepthArea of 0–10 m over the
/// whole coverage, 0–1° of latitude and longitude, so a feature beyond 1° of
/// latitude is out of the water.
/// </summary>
public sealed class S158Part101PortErrorsTests
{
    private static bool InSection(S158Part101Check c)
        => c.Classification == S158CheckClassification.Error && c.ClauseReference.StartsWith("8.", StringComparison.Ordinal);

    [Fact]
    public void EveryPortErrorCheckIsImplemented()
    {
        var section = S158Part101Checks.All.Where(InSection).Select(c => c.CheckId).ToHashSet();
        var rules = S101DatasetRules.Default.Rules.Where(r => r.SourceCheck?.CheckId is { } id && section.Contains(id)).ToList();

        Assert.Equal(14, section.Count);
        Assert.Equal(section.Order(), rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().Order());
        Assert.All(rules, r => Assert.Equal(ValidationSeverity.Error, r.DefaultSeverity));
    }

    [Fact]
    public void CleanCellWithPortFeaturesHasNoFindings()
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("LandArea", Surf(f.Square(0.6, 0.5, 0.7, 0.6)), ("condition", "3"));
        f.Add("Coastline", Crv(f.Curve((0.6, 0.5), (0.6, 0.6))));
        f.Add("Pile", Crv(f.Curve((0.2, 0.2), (0.2, 0.3))), ("categoryOfPile", "5"));
        f.Add("Pile", Surf(f.Square(0.25, 0.2, 0.3, 0.3)), ("categoryOfPile", "6"));
        f.Add("Dyke", Surf(f.Square(0.52, 0.52, 0.54, 0.54)));
        f.Add("ShorelineConstruction", Surf(f.Square(0.3, 0.3, 0.32, 0.32)), ("waterLevelEffect", "4"));
        f.Add("Gate", [Crv(f.Curve((0.35, 0.3), (0.35, 0.4)))], Attr.Simple("verticalDatum", "12"),
            Attr.Complex("verticalClearanceOpen", ("verticalClearanceValue", "5")));
        f.Add("DryDock", Surf(f.Square(0.55, 0.55, 0.58, 0.58)));
        f.Add("FloatingDock", Surf(f.Square(0.1, 0.1, 0.12, 0.12)));
        f.Add("Pontoon", Surf(f.Square(0.1, 0.2, 0.12, 0.22)));
        f.Add("DockArea", Surf(f.Square(0.1, 0.4, 0.15, 0.45)));

        var ids = S158Part101Checks.All.Where(InSection).Select(c => $"S158-101-{c.CheckId}").ToHashSet();
        var findings = S101DatasetRules.Default.Run(S101DatasetView.From(f.Build(), decoder: null)).Findings
            .Where(x => ids.Contains(x.RuleId))
            .ToList();
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(x => $"{x.RuleId}: {x.Message}")));
    }

    // ── S-101 DCEG §8.1–§8.6: coastline, piles, dykes, shoreline ────────

    [Theory]
    [InlineData(null, 1)]
    [InlineData("1", 0)]
    [InlineData("3", 0)]
    public void Check1172_CoastlineNotBetweenLand(string? condition, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        var land = Surf(f.Square(0.6, 0.5, 0.7, 0.6));
        if (condition is null) f.Add("LandArea", land);
        else f.Add("LandArea", land, ("condition", condition));
        f.Add("Coastline", Crv(f.Curve((0.6, 0.5), (0.6, 0.6))));
        var findings = f.Run(S101DatasetRules.CoastlineNotBetweenLand);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Error, x.Severity));
    }

    [Fact]
    public void Check1172_ACoastlineAlongTwoNeighbouringLandAreasIsNotBetweenThem()
    {
        // Two land areas side by side, and one coastline along both their
        // southern edges: each bounds a different stretch of it.
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("LandArea", Surf(f.Square(0.5, 0.6, 0.6, 0.7)));
        f.Add("Coastline", Crv(f.Curve((0.5, 0.5), (0.5, 0.7))));
        Assert.Empty(f.Run(S101DatasetRules.CoastlineNotBetweenLand));
    }

    [Theory]
    [InlineData("5", 0)]
    [InlineData("1", 1)]
    [InlineData(null, 1)]
    public void Check1174_PilingCurve(string? category, int expected)
    {
        var f = Clean();
        var curve = Crv(f.Curve((0.2, 0.2), (0.2, 0.3)));
        if (category is null) f.Add("Pile", curve);
        else f.Add("Pile", curve, ("categoryOfPile", category));
        f.Add("Pile", Pt(f.Point(0.4, 0.4)), ("categoryOfPile", "1")); // a point: not checked
        Assert.Equal(expected, f.Run(S101DatasetRules.PilingCurve).Count);
    }

    [Theory]
    [InlineData("6", 0)]
    [InlineData("5", 1)]
    public void Check1175_PileAreaSurface(string category, int expected)
    {
        var f = Clean();
        f.Add("Pile", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("categoryOfPile", category));
        Assert.Equal(expected, f.Run(S101DatasetRules.PileAreaSurface).Count);
    }

    [Theory]
    [InlineData(0.52, 0)]
    [InlineData(0.32, 1)]
    public void Check1176_DykeOnLand(double south, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("Dyke", Surf(f.Square(south, 0.52, south + 0.02, 0.54)));
        f.Add("Dyke", Crv(f.Curve((0.3, 0.3), (0.3, 0.4)))); // a curve: not checked
        Assert.Equal(expected, f.Run(S101DatasetRules.DykeOnLand).Count);
    }

    [Theory]
    [InlineData(false, null, 1)]
    [InlineData(true, null, 0)]
    [InlineData(true, "6", 1)]
    public void Check1177_DykeShoreline(bool withShoreline, string? category, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("DredgedArea", Surf(f.Square(0.4, 0.5, 0.5, 0.6)));
        f.Add("Dyke", Crv(f.Curve((0.5, 0.5), (0.5, 0.6))));
        if (withShoreline)
        {
            var shore = Crv(f.Curve((0.5, 0.5), (0.5, 0.6)));
            if (category is null) f.Add("ShorelineConstruction", shore);
            else f.Add("ShorelineConstruction", shore, ("categoryOfShorelineConstruction", category));
        }
        Assert.Equal(expected, f.Run(S101DatasetRules.DykeShoreline).Count);
    }

    [Theory]
    [InlineData(0.3, 0)]
    [InlineData(1.1, 1)]
    public void Check1178_ShorelineConstructionOnSkin(double south, int expected)
    {
        var f = Clean();
        f.Add("ShorelineConstruction", Surf(f.Square(south, 0.3, south + 0.02, 0.32)));
        Assert.Equal(expected, f.Run(S101DatasetRules.ShorelineConstructionOnSkin).Count);
    }

    [Theory]
    [InlineData("4", 0.3, 0)]
    [InlineData("4", 1.1, 1)]
    [InlineData("2", 1.1, 0)]
    public void Check1179_WetShorelineConstructionInWater(string waterLevelEffect, double south, int expected)
    {
        var f = Clean();
        f.Add("ShorelineConstruction", Surf(f.Square(south, 0.3, south + 0.02, 0.32)), ("waterLevelEffect", waterLevelEffect));
        Assert.Equal(expected, f.Run(S101DatasetRules.WetShorelineConstructionInWater).Count);
    }

    // ── S-101 DCEG §8.11–§8.20: gates, dams, docks, pontoons ────────────

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1181_GateDatumHasClearance(bool withClearance, int expected)
    {
        var f = Clean();
        Attr[] attributes = withClearance
            ? [Attr.Simple("verticalDatum", "12"), Attr.Complex("verticalClearanceOpen", ("verticalClearanceValue", "5"))]
            : [Attr.Simple("verticalDatum", "12")];
        f.Add("Gate", [Crv(f.Curve((0.35, 0.3), (0.35, 0.4)))], attributes);
        f.Add("Gate", Crv(f.Curve((0.45, 0.3), (0.45, 0.4)))); // no datum: not checked
        Assert.Equal(expected, f.Run(S101DatasetRules.GateDatumHasClearance).Count);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Check1184_DamShoreline(bool withShoreline, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("DepthArea", Surf(f.Square(0.4, 0.5, 0.5, 0.6)), ("depthRangeMinimumValue", "0"), ("depthRangeMaximumValue", "5"));
        f.Add("Dam", Crv(f.Curve((0.5, 0.5), (0.5, 0.6))));
        if (withShoreline) f.Add("ShorelineConstruction", Crv(f.Curve((0.5, 0.5), (0.5, 0.6))));
        Assert.Equal(expected, f.Run(S101DatasetRules.DamShoreline).Count);
    }

    [Theory]
    [InlineData(0.55, 0)]
    [InlineData(0.3, 1)]
    public void Check1186_DryDockOnLand(double south, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("DryDock", Surf(f.Square(south, 0.55, south + 0.03, 0.58)));
        Assert.Equal(expected, f.Run(S101DatasetRules.DryDockOnLand).Count);
    }

    [Theory]
    [InlineData("DryDock", "Coastline", true, 1)]
    [InlineData("DryDock", "ShorelineConstruction", true, 1)]
    [InlineData("DryDock", "Coastline", false, 0)]
    [InlineData("FloatingDock", "ShorelineConstruction", true, 1)]
    [InlineData("FloatingDock", "Coastline", false, 0)]
    [InlineData("DockArea", "Coastline", true, 1)]
    [InlineData("DockArea", "ShorelineConstruction", false, 0)]
    public void Checks1187_1188_1192_DockApartFromShoreline(string dock, string shore, bool onEdge, int expected)
    {
        var f = Clean();
        f.Add(dock, Surf(f.Square(0.2, 0.2, 0.3, 0.3)));
        var latitude = onEdge ? 0.3 : 0.4;
        f.Add(shore, Crv(f.Curve((latitude, 0.2), (latitude, 0.3))));
        var rule = dock switch
        {
            "DryDock" => S101DatasetRules.DryDockApartFromShoreline,
            "FloatingDock" => S101DatasetRules.FloatingDockApartFromShoreline,
            _ => S101DatasetRules.DockAreaApartFromShoreline,
        };
        Assert.Equal(expected, f.Run(rule).Count);
    }

    [Theory]
    [InlineData(0.5, 0)]
    [InlineData(1.2, 1)]
    public void Check1190_PontoonInWater(double latitude, int expected)
    {
        var f = Clean();
        f.Add("Pontoon", Pt(f.Point(latitude, 0.5)));
        Assert.Equal(expected, f.Run(S101DatasetRules.PontoonInWater).Count);
    }
}
