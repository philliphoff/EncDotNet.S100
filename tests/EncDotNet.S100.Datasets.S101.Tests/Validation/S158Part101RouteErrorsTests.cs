using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Error check on tracks and
/// routeing measures (S-101 DCEG §15) in <see cref="S101DatasetRules"/>
/// (issue #1826). The clean cell (<see cref="S101Fixture.Clean"/>) is one
/// DepthArea of 0–10 m over the whole coverage, 0–1° of latitude and
/// longitude.
/// </summary>
public sealed class S158Part101RouteErrorsTests
{
    [Fact]
    public void EveryRouteErrorCheckIsImplemented()
    {
        var section = S158Part101Checks.All
            .Where(c => c.Classification == S158CheckClassification.Error && c.ClauseReference.StartsWith("15.", StringComparison.Ordinal))
            .Select(c => c.CheckId)
            .ToHashSet();
        var rules = S101DatasetRules.Default.Rules.Where(r => r.SourceCheck?.CheckId is { } id && section.Contains(id)).ToList();

        Assert.Equal(15, section.Count);
        Assert.Equal(section.Order(), rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().Order());
        Assert.All(rules, r => Assert.Equal(ValidationSeverity.Error, r.DefaultSeverity));
    }

    [Fact]
    public void CleanCellWithRouteingMeasuresHasNoFindings()
    {
        var f = Clean();
        var leading = f.Curve((0.2, 0.2), (0.3, 0.3), (0.4, 0.4));
        var range = f.Add("RangeSystem", []);
        f.Associate(f.Add("NavigationLine", [Crv(leading)], Attr.Simple("categoryOfNavigationLine", "3"), Attr.Complex("orientation", ("orientationValue", "45"))),
            range, "RangeSystemAggregation", "theCollection");
        f.Associate(f.Add("RecommendedTrack", Crv(leading), ("basedOnFixedMarks", "1"), ("orientationValue", "225")), range, "RangeSystemAggregation", "theCollection");
        var system = f.Add("FairwaySystem", [], Attr.Simple("maximumPermittedDraught", "8"));
        f.Associate(f.Add("Fairway", Surf(f.Square(0.6, 0.1, 0.7, 0.2))), system, "FairwayAggregation", "theCollection");
        f.Associate(f.Add("Fairway", Surf(f.Square(0.6, 0.3, 0.7, 0.4))), system, "FairwayAggregation", "theCollection");
        Scheme(f);
        f.Add("TrafficSeparationSchemeBoundary", Crv(f.Curve((0.2, 0.5), (0.2, 0.9))));
        f.Add("DeepWaterRoutePart", Surf(f.Square(0.8, 0.1, 0.9, 0.2)));

        var findings = S101DatasetRules.Default.Run(S101DatasetView.From(f.Build(), decoder: null)).Findings
            .Where(x => x.RuleId.StartsWith("S158-101-101_12", StringComparison.Ordinal) || x.RuleId.StartsWith("S158-101-101_13", StringComparison.Ordinal))
            .ToList();
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(x => $"{x.RuleId}: {x.Message}")));
    }

    // ── S-101 DCEG §15.4–§15.6: navigation lines, tracks, range systems ─

    [Theory]
    [InlineData("45", 0)]
    [InlineData("225", 0)]
    [InlineData("50", 1)]
    public void Check1280_NavigationLineAndTrackOrientationAgree(string trackOrientation, int expected)
    {
        var f = Clean();
        var shared = f.Curve((0.2, 0.2), (0.4, 0.4));
        f.Add("NavigationLine", [Crv(shared)], Attr.Complex("orientation", ("orientationValue", "45")));
        f.Add("RecommendedTrack", Crv(shared), ("orientationValue", trackOrientation));
        var findings = f.Run(S101DatasetRules.NavigationLineAndTrackOrientationAgree);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Error, x.Severity));
    }

    [Fact]
    public void Check1280_ComparesTracksThatShareGeometryWithoutSharingACurve()
    {
        var f = Clean();
        f.Add("NavigationLine", [Crv(f.Curve((0.2, 0.2), (0.4, 0.4)))], Attr.Complex("orientation", ("orientationValue", "45")));
        f.Add("RecommendedTrack", Crv(f.Curve((0.2, 0.2), (0.4, 0.4))), ("orientationValue", "60"));
        f.Add("RecommendedTrack", Crv(f.Curve((0.5, 0.2), (0.7, 0.4))), ("orientationValue", "90"));
        Assert.Single(f.Run(S101DatasetRules.NavigationLineAndTrackOrientationAgree));
    }

    [Theory]
    [InlineData(true, "1", 0)]
    [InlineData(true, "0", 1)]
    [InlineData(false, "1", 1)]
    public void Check1281_LeadingLineHasTrack(bool sameCurve, string basedOnFixedMarks, int expected)
    {
        var f = Clean();
        var line = f.Curve((0.2, 0.2), (0.4, 0.4));
        f.Add("NavigationLine", Crv(line), ("categoryOfNavigationLine", "3"));
        f.Add("RecommendedTrack", Crv(sameCurve ? line : f.Curve((0.5, 0.2), (0.7, 0.4))), ("basedOnFixedMarks", basedOnFixedMarks));
        Assert.Equal(expected, f.Run(S101DatasetRules.LeadingLineHasTrack).Count);
    }

    [Theory]
    [InlineData("3", 0)]
    [InlineData("2", 1)]
    [InlineData(null, 1)]
    public void Check1282_FixedMarksTrackHasLeadingLine(string? category, int expected)
    {
        var f = Clean();
        var track = f.Curve((0.2, 0.2), (0.4, 0.4));
        f.Add("RecommendedTrack", Crv(track), ("basedOnFixedMarks", "1"));
        if (category is not null) f.Add("NavigationLine", Crv(track), ("categoryOfNavigationLine", category));
        Assert.Equal(expected, f.Run(S101DatasetRules.FixedMarksTrackHasLeadingLine).Count);
    }

    [Fact]
    public void Check1282_IgnoresTracksNotBasedOnFixedMarks()
    {
        var f = Clean();
        f.Add("RecommendedTrack", Crv(f.Curve((0.2, 0.2), (0.4, 0.4))), ("basedOnFixedMarks", "0"));
        Assert.Empty(f.Run(S101DatasetRules.FixedMarksTrackHasLeadingLine));
    }

    [Theory]
    [InlineData("NavigationLine", 0.3, null, 0)]
    [InlineData("NavigationLine", 0.35, null, 1)]
    [InlineData("RecommendedTrack", 0.35, "1", 1)]
    [InlineData("RecommendedTrack", 0.35, "0", 0)]
    public void Check1285_TrackAndLineStraight(string type, double middleLatitude, string? basedOnFixedMarks, int expected)
    {
        var f = Clean();
        var curve = f.Curve((0.2, 0.2), (middleLatitude, 0.3), (0.4, 0.4));
        if (basedOnFixedMarks is null) f.Add(type, Crv(curve));
        else f.Add(type, Crv(curve), ("basedOnFixedMarks", basedOnFixedMarks));
        Assert.Equal(expected, f.Run(S101DatasetRules.TrackAndLineStraight).Count);
    }

    [Theory]
    [InlineData("LandArea", null, 0.5, 1)]
    [InlineData("LandArea", null, 0.4, 0)]
    [InlineData("Obstruction", "2", 0.5, 1)]
    [InlineData("Obstruction", "3", 0.5, 0)]
    public void Check1288_TrackAvoidsLand(string type, string? waterLevelEffect, double trackEnd, int expected)
    {
        // The barrier is a square at 0.4–0.6; the track runs west to east along 0.5° N.
        var f = Clean();
        var barrier = Surf(f.Square(0.4, 0.4, 0.6, 0.6));
        if (waterLevelEffect is null) f.Add(type, barrier);
        else f.Add(type, barrier, ("waterLevelEffect", waterLevelEffect));
        f.Add("RecommendedTrack", Crv(f.Curve((0.5, 0.1), (0.5, trackEnd))));
        Assert.Equal(expected, f.Run(S101DatasetRules.TrackAvoidsLand).Count);
    }

    [Fact]
    public void Check1288_IgnoresLandAreaPoints()
    {
        var f = Clean();
        f.Add("LandArea", Pt(f.Point(0.5, 0.3)));
        f.Add("RecommendedTrack", Crv(f.Curve((0.5, 0.1), (0.5, 0.5))));
        Assert.Empty(f.Run(S101DatasetRules.TrackAvoidsLand));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1290_MeasuredDistanceInRangeSystem(bool grouped, int expected)
    {
        var f = Clean();
        var line = f.Add("NavigationLine", Crv(f.Curve((0.2, 0.2), (0.4, 0.4))), ("categoryOfNavigationLine", "2"), ("measuredDistance", "1852"));
        f.Add("NavigationLine", Crv(f.Curve((0.5, 0.2), (0.7, 0.4))), ("categoryOfNavigationLine", "2"));
        if (grouped) f.Associate(line, f.Add("RangeSystem", []), "RangeSystemAggregation", "theCollection");
        Assert.Equal(expected, f.Run(S101DatasetRules.MeasuredDistanceInRangeSystem).Count);
    }

    // ── S-101 DCEG §15.7–§15.14: fairways and deep water routes ─────────

    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    public void Check1291_FairwayInSystemHasNoDraught(bool inSystem, bool draught, int expected)
    {
        var f = Clean();
        var fairway = draught
            ? f.Add("Fairway", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("maximumPermittedDraught", "8"))
            : f.Add("Fairway", Surf(f.Square(0.2, 0.2, 0.3, 0.3)));
        if (inSystem) f.Associate(fairway, f.Add("FairwaySystem", []), "FairwayAggregation", "theCollection");
        Assert.Equal(expected, f.Run(S101DatasetRules.FairwayInSystemHasNoDraught).Count);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public void Check1292_FairwaySystemHasTwoFairways(int fairways, int expected)
    {
        var f = Clean();
        var system = f.Add("FairwaySystem", []);
        for (int i = 0; i < fairways; i++)
            f.Associate(f.Add("Fairway", Surf(f.Square(0.2, 0.1 + (0.2 * i), 0.3, 0.2 + (0.2 * i)))), system, "FairwayAggregation", "theCollection");
        Assert.Equal(expected, f.Run(S101DatasetRules.FairwaySystemHasTwoFairways).Count);
    }

    [Theory]
    [InlineData(0.2, 0)]
    [InlineData(0.95, 1)]
    public void Check1298_DeepWaterRouteInSurveyedWater(double south, int expected)
    {
        var f = Clean();
        f.Add("DeepWaterRoutePart", Surf(f.Square(south, 0.2, south + 0.1, 0.3)));
        Assert.Equal(expected, f.Run(S101DatasetRules.DeepWaterRouteInSurveyedWater).Count);
    }

    // ── S-101 DCEG §15.19–§15.22: traffic separation schemes ───────────

    [Theory]
    [InlineData(new[] { "TrafficSeparationSchemeLanePart", "TrafficSeparationSchemeLanePart" }, 0)]
    [InlineData(new[] { "TrafficSeparationSchemeLanePart", "InshoreTrafficZone" }, 0)]
    [InlineData(new[] { "DeepWaterRoutePart", "DeepWaterRoutePart" }, 0)]
    [InlineData(new[] { "TrafficSeparationSchemeRoundabout", "InshoreTrafficZone" }, 0)]
    [InlineData(new[] { "TrafficSeparationSchemeLanePart" }, 1)]
    [InlineData(new[] { "InshoreTrafficZone", "InshoreTrafficZone" }, 1)]
    [InlineData(new string[0], 1)]
    public void Check1300_SeparationZoneSeparatesRouteing(string[] neighbours, int expected)
    {
        // A zone at 0.4–0.5° N between a feature to its south (0.3–0.4) and one to its north (0.5–0.6).
        var f = Clean();
        f.Add("SeparationZoneOrLine", Surf(f.Square(0.4, 0.2, 0.5, 0.8)));
        for (int i = 0; i < neighbours.Length; i++)
            f.Add(neighbours[i], Surf(i == 0 ? f.Square(0.3, 0.2, 0.4, 0.8) : f.Square(0.5, 0.2, 0.6, 0.8)));
        Assert.Equal(expected, f.Run(S101DatasetRules.SeparationSeparatesRouteing).Count);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1300_SeparationLineBetweenLanes(bool secondLane, int expected)
    {
        var f = Clean();
        var line = f.Curve((0.4, 0.2), (0.4, 0.8));
        f.Add("SeparationZoneOrLine", Crv(line));
        f.Add("TrafficSeparationSchemeLanePart", Surf(f.Square(0.3, 0.2, 0.4, 0.8)));
        if (secondLane) f.Add("TrafficSeparationSchemeLanePart", Surf(f.Square(0.4, 0.2, 0.5, 0.8)));
        Assert.Equal(expected, f.Run(S101DatasetRules.SeparationSeparatesRouteing).Count);
    }

    [Theory]
    [InlineData(0.2, 0)]
    [InlineData(0.1, 1)]
    public void Check1301_TssBoundaryOnScheme(double latitude, int expected)
    {
        var f = Clean();
        Scheme(f);
        f.Add("TrafficSeparationSchemeBoundary", Crv(f.Curve((latitude, 0.5), (latitude, 0.9))));
        Assert.Equal(expected, f.Run(S101DatasetRules.TssBoundaryOnScheme).Count);
    }

    [Theory]
    [InlineData(0.2, 0)]
    [InlineData(0.3, 1)]
    public void Check1302_TssBoundaryNotOnSeparation(double latitude, int expected)
    {
        var f = Clean();
        Scheme(f);
        f.Add("TrafficSeparationSchemeBoundary", Crv(f.Curve((latitude, 0.5), (latitude, 0.9))));
        Assert.Equal(expected, f.Run(S101DatasetRules.TssBoundaryNotOnSeparation).Count);
    }

    [Theory]
    [InlineData(4, 0)]
    [InlineData(3, 1)]
    public void Check1303_TssCrossingOfFourLanes(int lanes, int expected)
    {
        // A crossing at 0.4–0.6 with lane parts and two-way route parts on its four sides.
        var f = Clean();
        f.Add("TrafficSeparationSchemeCrossing", Surf(f.Square(0.4, 0.4, 0.6, 0.6)));
        (string Type, double South, double West, double North, double East)[] sides =
        [
            ("TrafficSeparationSchemeLanePart", 0.2, 0.4, 0.4, 0.6),
            ("TrafficSeparationSchemeLanePart", 0.6, 0.4, 0.8, 0.6),
            ("TwoWayRoutePart", 0.4, 0.2, 0.6, 0.4),
            ("TwoWayRoutePart", 0.4, 0.6, 0.6, 0.8),
        ];
        foreach (var side in sides.Take(lanes))
            f.Add(side.Type, Surf(f.Square(side.South, side.West, side.North, side.East)));
        Assert.Equal(expected, f.Run(S101DatasetRules.TssCrossingOfFourLanes).Count);
    }

    [Theory]
    [InlineData("TrafficSeparationSchemeCrossing", 0.5, 1)]
    [InlineData("TrafficSeparationSchemeCrossing", 0.6, 0)]
    [InlineData("TrafficSeparationSchemeRoundabout", 0.5, 1)]
    [InlineData("TrafficSeparationSchemeRoundabout", 0.6, 0)]
    public void Check1304_1305_ClearOfSeparationZones(string type, double zoneSouth, int expected)
    {
        var f = Clean();
        f.Add(type, Surf(f.Square(0.4, 0.4, 0.6, 0.6)));
        f.Add("SeparationZoneOrLine", Surf(f.Square(zoneSouth, 0.4, zoneSouth + 0.1, 0.6)));
        var rule = type == "TrafficSeparationSchemeCrossing" ? S101DatasetRules.TssCrossingClearOfSeparation : S101DatasetRules.TssRoundaboutClearOfSeparation;
        Assert.Equal(expected, f.Run(rule).Count);
    }

    [Theory]
    [InlineData(0.5, 1)]
    [InlineData(0.6, 0)]
    public void Check1304_SeparationLineInsideCrossing(double latitude, int expected)
    {
        var f = Clean();
        f.Add("TrafficSeparationSchemeCrossing", Surf(f.Square(0.4, 0.4, 0.6, 0.6)));
        f.Add("SeparationZoneOrLine", Crv(f.Curve((latitude, 0.3), (latitude, 0.7))));
        Assert.Equal(expected, f.Run(S101DatasetRules.TssCrossingClearOfSeparation).Count);
    }

    // ── Orientation (S-158:101 checks 101_1286, 101_1293) ───────────────

    [Theory]
    [InlineData("RecommendedTrack", "90", 1)]
    [InlineData("RecommendedTrack", "45", 0)]
    [InlineData("RecommendedRouteCentreline", "90", 1)]
    public void OneWayOrientationReadsTheSimpleOrientationValue(string type, string orientation, int expected)
    {
        // RecommendedTrack and the route centrelines carry orientationValue as a simple attribute (S-101 FC).
        var f = Clean();
        f.Add(type, Crv(f.Curve((0.2, 0.2), (0.4, 0.4))), ("trafficFlow", "1"), ("orientationValue", orientation));
        var rule = type == "RecommendedTrack" ? S101DatasetRules.OneWayRecommendedTrackOrientation : S101DatasetRules.OneWayRecommendedRouteOrientation;
        Assert.Equal(expected, f.Run(rule).Count);
    }

    /// <summary>
    /// A traffic separation scheme from south to north: a lane part at
    /// 0.2–0.3° N, a separation zone at 0.3–0.4 and a lane part at 0.4–0.5,
    /// each 0.5–0.9° E.
    /// </summary>
    private static void Scheme(S101Fixture f)
    {
        f.Add("TrafficSeparationSchemeLanePart", Surf(f.Square(0.2, 0.5, 0.3, 0.9)), ("orientationValue", "90"));
        f.Add("SeparationZoneOrLine", Surf(f.Square(0.3, 0.5, 0.4, 0.9)));
        f.Add("TrafficSeparationSchemeLanePart", Surf(f.Square(0.4, 0.5, 0.5, 0.9)), ("orientationValue", "270"));
    }
}
