using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Warning check on water
/// turbulence, depths and the seabed (S-101 DCEG §10–§12) in
/// <see cref="S101DatasetRules"/> (issue #1826).
/// </summary>
public sealed class S158Part101SeabedWarningsTests
{
    private static readonly string[] Checks =
    [
        "101_1194", "101_1202", "101_1203", "101_1208", "101_1211", "101_1212", "101_1213", "101_1214", "101_1215",
        "101_1216", "101_1217", "101_1218", "101_1222", "101_1223", "101_1224", "101_1225", "101_1226",
    ];

    [Fact]
    public void EverySeabedWarningCheckIsImplemented()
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
    public void ContouredCellHasNoSeabedWarnings()
    {
        var f = TwoBands(contour: "5", shallowMaximum: "5", deepMinimum: "5");
        f.Add("SeabedArea", [Surf(f.Square(0.6, 0.6, 0.7, 0.7))],
            Attr.Complex("surfaceCharacteristics", ("natureOfSurface", "4"), ("underlyingLayer", "1")));

        var rules = S101DatasetRules.Default.Rules.Where(r => Checks.Contains(r.SourceCheck?.CheckId)).ToList();
        Assert.Equal(Checks.Length, rules.Count);
        var findings = rules.SelectMany(r => f.Run(r, withCatalogue: true)).ToList();
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(x => $"{x.RuleId}: {x.Message}")));
    }

    // ── S-101 DCEG §10: water turbulence ────────────────────────────────

    [Theory]
    [InlineData(0.2, 0)]
    [InlineData(1.2, 1)]
    public void Check1194_TurbulenceOnWater(double latitude, int expected)
    {
        var f = Clean(); // the clean DepthArea covers 0–1°
        f.Add("WaterTurbulence", Surf(f.Square(latitude, 0.2, latitude + 0.1, 0.3)), ("categoryOfWaterTurbulence", "1"));
        var findings = f.Run(S101DatasetRules.TurbulenceOnWater);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Warning, x.Severity));
    }

    // ── S-101 DCEG §11: depths ──────────────────────────────────────────

    [Theory]
    [InlineData("10", 1)]
    [InlineData("12", 0)]
    public void Check1202_DredgedRangeNotEmpty(string maximum, int expected)
    {
        var f = Clean();
        f.Add("DredgedArea", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("depthRangeMinimumValue", "10"), ("depthRangeMaximumValue", maximum));
        Assert.Equal(expected, f.Run(S101DatasetRules.DredgedRangeNotEmpty).Count);
    }

    [Theory]
    [InlineData("NavigationLine", 1)]
    [InlineData("Coastline", 0)]
    public void Check1203_DredgedEdgeShared(string type, int expected)
    {
        var f = Clean();
        var edge = f.Curve((0.2, 0.2), (0.3, 0.2), (0.3, 0.3), (0.2, 0.3), (0.2, 0.2));
        f.Add("DredgedArea", Surf(f.Surface(edge)), ("depthRangeMinimumValue", "10"));
        f.Add(type, Crv(edge));
        Assert.Equal(expected, f.Run(S101DatasetRules.DredgedEdgeShared).Count);
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    public void Check1208_ZeroContourAtDryingLine(bool contour, bool dam, int expected)
    {
        var f = Clean();
        var line = f.Curve((0.5, 0.0), (0.5, 1.0));
        var south = f.Curve((0.5, 1.0), (0.0, 1.0), (0.0, 0.0), (0.5, 0.0));
        var north = f.Curve((0.5, 0.0), (1.0, 0.0), (1.0, 1.0), (0.5, 1.0));
        f.Add("DepthArea", Surf(f.Surface(line, south)), ("depthRangeMinimumValue", "-2"), ("depthRangeMaximumValue", "0"));
        f.Add("DepthArea", Surf(f.Surface(-line, north)), ("depthRangeMinimumValue", "0"), ("depthRangeMaximumValue", "5"));
        f.Add("SeabedArea", [Surf(f.Surface(line, south))], Attr.Simple("waterLevelEffect", "4"),
            Attr.Complex("surfaceCharacteristics", ("natureOfSurface", "4")));
        if (contour) f.Add("DepthContour", Crv(line), ("valueOfDepthContour", "0"));
        if (dam) f.Add("Dam", Crv(line), ("categoryOfDam", "1"));
        Assert.Equal(expected, f.Run(S101DatasetRules.ZeroContourAtDryingLine).Count);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1211_ContourBetweenAreas(bool shared, int expected)
    {
        var f = shared ? TwoBands(contour: "5", shallowMaximum: "5", deepMinimum: "5") : Clean();
        if (!shared) f.Add("DepthContour", Crv(f.Curve((0.5, 0.2), (0.5, 0.4))), ("valueOfDepthContour", "5"));
        Assert.Equal(expected, f.Run(S101DatasetRules.ContourBetweenAreas).Count);
    }

    [Fact]
    public void Check1211_LineWorkAlongTwoAreasCounts()
    {
        var f = TwoBands(contour: "5", shallowMaximum: "5", deepMinimum: "5");
        f.Add("DepthContour", Crv(f.Curve((0.5, 0.2), (0.5, 0.4))), ("valueOfDepthContour", "5")); // its own curve on the shared edge
        Assert.Empty(f.Run(S101DatasetRules.ContourBetweenAreas));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Check1212_NoCurveOnCoverageEdge(bool onEdge, int expected)
    {
        var f = Clean();
        f.Add("NavigationLine", Crv(onEdge ? f.CoverageCurve : f.Curve((0.5, 0.2), (0.5, 0.4))), ("orientation", "90"));
        Assert.Equal(expected, f.Run(S101DatasetRules.NoCurveOnCoverageEdge).Count);
    }

    [Theory]
    [InlineData("5", "5", "5", 0, 0, 0)]
    [InlineData("5", "5", "4", 0, 0, 0)]
    [InlineData("5", "7", "7", 1, 1, 1)]
    [InlineData("10", "5", "5", 0, 1, 1)]
    public void Check1213_1214_1216_DepthsOnContours(string contour, string shallowMaximum, string deepMinimum, int minimumFindings, int maximumFindings, int contourFindings)
    {
        var f = TwoBands(contour, shallowMaximum, deepMinimum);
        Assert.Equal(minimumFindings, f.Run(S101DatasetRules.MinimumDepthOnContour).Count);
        Assert.Equal(maximumFindings, f.Run(S101DatasetRules.MaximumDepthOnContour).Count);
        Assert.Equal(contourFindings, f.Run(S101DatasetRules.ContourBetweenDepths).Count);
    }

    [Fact]
    public void Check1213_AMinimumOffTheContoursIsFlagged()
    {
        var f = TwoBands(contour: "5", shallowMaximum: "5", deepMinimum: "6");
        var finding = Assert.Single(f.Run(S101DatasetRules.MinimumDepthOnContour));
        Assert.Contains("6 m", finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("3", "3", 1)]
    [InlineData("3", "5", 0)]
    public void Check1215_DepthRangeNotEmpty(string minimum, string maximum, int expected)
    {
        var f = Clean();
        f.Add("DepthArea", Surf(f.Square(1.1, 0.1, 1.2, 0.2)), ("depthRangeMinimumValue", minimum), ("depthRangeMaximumValue", maximum));
        Assert.Equal(expected, f.Run(S101DatasetRules.DepthRangeNotEmpty).Count);
    }

    [Theory]
    [InlineData("3.4", "3.4", 0)]
    [InlineData("3.4", "3.6", 1)]
    [InlineData("5", "3.6", 0)]
    public void Check1217_ShoalMinimumDepth(string shoal, string sounding, int expected)
    {
        var f = Shoal(shoal, "10", "5");
        f.Add("DepthContour", Crv(f.Curve((0.9, 0.1), (0.9, 0.2))), ("valueOfDepthContour", "2")); // a shallower contour elsewhere
        f.Add("Sounding", [Multi(f.MultiPoint((0.45, 0.45, double.Parse(sounding, System.Globalization.CultureInfo.InvariantCulture))))]);
        Assert.Equal(expected, f.Run(S101DatasetRules.ShoalMinimumDepth).Count);
    }

    [Fact]
    public void Check1217_ARockGivesTheShoalsDepth()
    {
        var f = Shoal("3.4", "10", "5");
        f.Add("UnderwaterAwashRock", Pt(f.Point(0.45, 0.45)), ("valueOfSounding", "3.4"), ("waterLevelEffect", "3"));
        Assert.Empty(f.Run(S101DatasetRules.ShoalMinimumDepth));
    }

    [Theory]
    [InlineData("12.5", "12.5", 0)]
    [InlineData("12.5", "12", 1)]
    public void Check1218_HoleMaximumDepth(string hole, string sounding, int expected)
    {
        // A hole 10–12.5 m in a 5–10 m area: isolated deep.
        var f = Clean();
        var inner = f.Curve((0.4, 0.4), (0.5, 0.4), (0.5, 0.5), (0.4, 0.5), (0.4, 0.4));
        f.Add("DepthContour", Crv(inner), ("valueOfDepthContour", "10"));
        f.Add("DepthContour", Crv(f.Curve((0.9, 0.1), (0.9, 0.2))), ("valueOfDepthContour", "20"));
        f.Add("DepthArea", Surf(f.Surface([f.Curve((0.3, 0.3), (0.6, 0.3), (0.6, 0.6), (0.3, 0.6), (0.3, 0.3))], [[-inner]])),
            ("depthRangeMinimumValue", "5"), ("depthRangeMaximumValue", "10"));
        f.Add("DepthArea", Surf(f.Surface(inner)), ("depthRangeMinimumValue", "10"), ("depthRangeMaximumValue", hole));
        f.Add("DepthArea", Surf(f.Square(1.1, 0.1, 1.2, 0.2)), ("depthRangeMinimumValue", "20"), ("depthRangeMaximumValue", "50")); // deeper elsewhere
        f.Add("Sounding", [Multi(f.MultiPoint((0.45, 0.45, double.Parse(sounding, System.Globalization.CultureInfo.InvariantCulture))))]);
        Assert.Equal(expected, f.Run(S101DatasetRules.HoleMaximumDepth).Count);
    }

    // ── S-101 DCEG §12: seabed ──────────────────────────────────────────

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Check1222_SeabedCurveNotOnSurface(bool shared, int expected)
    {
        var f = Clean();
        var edge = f.Curve((0.2, 0.2), (0.3, 0.2), (0.3, 0.3), (0.2, 0.3), (0.2, 0.2));
        f.Add("SeabedArea", [Surf(f.Surface(edge))], Attr.Complex("surfaceCharacteristics", ("natureOfSurface", "4")));
        f.Add("SeabedArea", [Crv(shared ? edge : f.Curve((0.6, 0.6), (0.7, 0.7)))], Attr.Complex("surfaceCharacteristics", ("natureOfSurface", "5")));
        Assert.Equal(expected, f.Run(S101DatasetRules.SeabedCurveNotOnSurface).Count);
    }

    [Theory]
    [InlineData(0.25, 1)]
    [InlineData(0.6, 0)]
    public void Check1223_SeabedOffLand(double latitude, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.1, 0.1, 0.4, 0.4)));
        f.Add("SeabedArea", [Pt(f.Point(latitude, 0.25))], Attr.Complex("surfaceCharacteristics", ("natureOfSurface", "4")));
        Assert.Equal(expected, f.Run(S101DatasetRules.SeabedOffLand).Count);
    }

    [Theory]
    [InlineData("1", "2", 1)]
    [InlineData("2", "1", 0)]
    public void Check1224_RockOnlyUnderneath(string rockLayer, string sandLayer, int expected)
    {
        var f = Clean();
        f.Add("SeabedArea", [Surf(f.Square(0.2, 0.2, 0.3, 0.3))],
            Attr.Complex("surfaceCharacteristics", ("natureOfSurface", "9"), ("underlyingLayer", rockLayer)),
            Attr.Complex("surfaceCharacteristics", ("natureOfSurface", "4"), ("underlyingLayer", sandLayer)));
        Assert.Equal(expected, f.Run(S101DatasetRules.RockOnlyUnderneath).Count);
    }

    [Theory]
    [InlineData("-2", "3", 1)]
    [InlineData("-2", "4", 0)]
    [InlineData("2", "3", 0)]
    public void Check1225_IntertidalSeabedCovers(string minimum, string waterLevelEffect, int expected)
    {
        var f = Clean();
        f.Add("DepthArea", Surf(f.Square(1.1, 0.1, 1.4, 0.4)), ("depthRangeMinimumValue", minimum), ("depthRangeMaximumValue", "3"));
        f.Add("SeabedArea", [Surf(f.Square(1.2, 0.2, 1.3, 0.3))], Attr.Simple("waterLevelEffect", waterLevelEffect),
            Attr.Complex("surfaceCharacteristics", ("natureOfSurface", "4")));
        Assert.Equal(expected, f.Run(S101DatasetRules.IntertidalSeabedCovers).Count);
    }

    [Fact]
    public void Check1226_NatureOfSurfacePairs()
    {
        var (nature, term) = (1, 1);
        while (S158Part101LinkedTables.IsLogicalNatureOfSurface(nature, term)) term++;
        var f = Clean();
        f.Add("SeabedArea", [Surf(f.Square(0.2, 0.2, 0.3, 0.3))],
            Attr.Complex("surfaceCharacteristics", ("natureOfSurface", $"{nature}"), ("natureOfSurfaceQualifyingTerms", $"{term}")));
        Assert.Single(f.Run(S101DatasetRules.NatureOfSurfacePairs));

        var (goodNature, goodTerm) = S158Part101LinkedTables.NatureOfSurfaceCombinations.First();
        var g = Clean();
        g.Add("SeabedArea", [Surf(g.Square(0.2, 0.2, 0.3, 0.3))],
            Attr.Complex("surfaceCharacteristics", ("natureOfSurface", $"{goodNature}"), ("natureOfSurfaceQualifyingTerms", $"{goodTerm}")));
        Assert.Empty(g.Run(S101DatasetRules.NatureOfSurfacePairs));
    }

    // ── fixtures ────────────────────────────────────────────────────────

    /// <summary>
    /// A cell whose coverage is two DepthAreas split at latitude 0.5° by a
    /// shared curve carrying a DepthContour: 0–<paramref name="shallowMaximum"/>
    /// to the south, <paramref name="deepMinimum"/>–20 m to the north.
    /// </summary>
    private static S101Fixture TwoBands(string contour, string shallowMaximum, string deepMinimum)
    {
        var f = new S101Fixture();
        var line = f.Curve((0.5, 0.0), (0.5, 1.0));
        var south = f.Curve((0.5, 1.0), (0.0, 1.0), (0.0, 0.0), (0.5, 0.0));
        var north = f.Curve((0.5, 0.0), (1.0, 0.0), (1.0, 1.0), (0.5, 1.0));
        f.Add("DataCoverage", Surf(f.Square(0, 0, 1, 1)), ("maximumDisplayScale", "8000"), ("minimumDisplayScale", "45000"), ("optimumDisplayScale", "12000"));
        f.Add("DepthArea", Surf(f.Surface(line, south)), ("depthRangeMinimumValue", "0"), ("depthRangeMaximumValue", shallowMaximum));
        f.Add("DepthArea", Surf(f.Surface(-line, north)), ("depthRangeMinimumValue", deepMinimum), ("depthRangeMaximumValue", "20"));
        f.Add("DepthContour", Crv(line), ("valueOfDepthContour", contour));
        return f;
    }

    /// <summary>
    /// A shoal (<paramref name="shoal"/>–<paramref name="contour"/> m) inside a
    /// <paramref name="contour"/>–<paramref name="outer"/> m DepthArea, ringed
    /// by its contour: an isolated shallow area.
    /// </summary>
    private static S101Fixture Shoal(string shoal, string outer, string contour)
    {
        var f = Clean();
        var ring = f.Curve((0.4, 0.4), (0.5, 0.4), (0.5, 0.5), (0.4, 0.5), (0.4, 0.4));
        f.Add("DepthContour", Crv(ring), ("valueOfDepthContour", contour));
        f.Add("DepthArea", Surf(f.Surface([f.Curve((0.3, 0.3), (0.6, 0.3), (0.6, 0.6), (0.3, 0.6), (0.3, 0.3))], [[-ring]])),
            ("depthRangeMinimumValue", contour), ("depthRangeMaximumValue", outer));
        f.Add("DepthArea", Surf(f.Surface(ring)), ("depthRangeMinimumValue", shoal), ("depthRangeMaximumValue", contour));
        return f;
    }
}
