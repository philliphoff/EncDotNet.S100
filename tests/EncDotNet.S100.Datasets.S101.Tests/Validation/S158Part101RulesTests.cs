using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 check in
/// <see cref="S101DatasetRules"/>: each test adds one fault to a clean cell
/// (<see cref="S101Fixture.Clean"/>), writes it with
/// <see cref="S101DocumentWriter"/>, reads it back and runs the rule.
/// </summary>
public sealed class S158Part101RulesTests
{
    // ── Catalogue wiring ────────────────────────────────────────────────

    [Fact]
    public void EveryCheckRuleIsKeyedToTheCatalogue()
    {
        foreach (var rule in S101DatasetRules.Default.Rules.Where(r => r.RuleId.StartsWith("S158-101-", StringComparison.Ordinal)))
        {
            var checkId = rule.RuleId["S158-101-".Length..];
            var check = S158Part101Checks.Get(checkId);
            Assert.Equal(new ValidationCheckReference("S-158:101", "1.1.0", checkId, rule.SourceCheck?.Clause), rule.SourceCheck);
            Assert.StartsWith("S-101 ", rule.SourceCheck!.Clause);
            var expected = check.Classification switch
            {
                S158CheckClassification.CriticalError => ValidationSeverity.Critical,
                S158CheckClassification.Error => ValidationSeverity.Error,
                _ => ValidationSeverity.Warning,
            };
            Assert.Equal(expected, rule.DefaultSeverity);
        }
    }

    [Fact]
    public void EveryCriticalCheckIsImplementedOrDeferred()
    {
        var critical = S158Part101Checks.All.Where(c => c.Classification == S158CheckClassification.CriticalError).Select(c => c.CheckId).ToHashSet();
        var implemented = S101DatasetRules.Default.Rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().Where(critical.Contains).ToHashSet();
        var deferred = S101DatasetRules.S158Part101Deferred.Keys.ToHashSet();

        Assert.Equal(71, critical.Count);
        Assert.Equal(71, implemented.Count);
        Assert.Empty(implemented.Intersect(deferred));
        Assert.Equal(critical.Order(), implemented.Union(deferred).Order());
    }

    [Fact]
    public void FoidUniquenessIsCheck0005Warning()
    {
        Assert.Equal("S158-101-101_0005", S101DatasetRules.FoidUniqueness.RuleId);
        Assert.Equal(ValidationSeverity.Warning, S101DatasetRules.FoidUniqueness.DefaultSeverity);
    }

    [Fact]
    public void CleanCellHasNoFindings()
    {
        var findings = S101DatasetRules.Default.Run(S101DatasetView.From(Clean().Build(), decoder: null)).Findings;
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(f => $"{f.RuleId}: {f.Message}")));
    }

    // ── S-101 PS §4: data structure ─────────────────────────────────────

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check0001_SkinCurvesInsideCoverageAreUsedOnceEachWay(bool reverseIsland, int expected)
    {
        var f = IslandCell(reverseIsland, out _);
        var findings = f.Run(S101DatasetRules.SkinOfTheEarthCurvesUsedTwice);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Critical, x.Severity));
    }

    [Fact]
    public void Check0001_SkinCurveOnTheCoverageEdgeNeedNotBeShared()
    {
        // The DataCoverage has its own boundary curve; the DepthArea's lies on it.
        var f = new S101Fixture();
        f.Add("DataCoverage", Surf(f.Square(0, 0, 1, 1)), ("optimumDisplayScale", "12000"));
        f.Add("DepthArea", Surf(f.Square(0, 0, 1, 1)));
        f.Add("LandArea", Surf(f.Square(1, 1, 2, 2))); // outside the coverage: reported
        Assert.Single(f.Run(S101DatasetRules.SkinOfTheEarthCurvesUsedTwice));
    }

    [Fact]
    public void Check0002_SkinMustMatchCoverage()
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(1.5, 1.5, 1.8, 1.8)));
        Assert.Single(f.Run(S101DatasetRules.SkinOfTheEarthMatchesCoverage));
        Assert.Empty(Clean().Run(S101DatasetRules.SkinOfTheEarthMatchesCoverage));
    }

    [Fact]
    public void Check0003_SkinSurfacesDoNotOverlap()
    {
        var f = Clean();
        var land = f.Add("LandArea", Surf(f.Square(0.2, 0.2, 0.4, 0.4)));
        var finding = Assert.Single(f.Run(S101DatasetRules.SkinOfTheEarthDoesNotOverlap));
        Assert.Contains(land.FoidKey, finding.Message);
    }

    [Fact]
    public void Check0004_CoverageEdgeUsedByOneSkinFeature()
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.CoverageSurface));
        f.Add("LandArea", Crv(f.CoverageCurve)); // a LandArea curve isn't skin of the earth
        Assert.Single(f.Run(S101DatasetRules.CoverageEdgeUsedOnceBySkin));
    }

    [Fact]
    public void Check0007_DoesNotCrossTheAntimeridian()
    {
        var f = Clean();
        f.Add("Landmark", Pt(f.Point(0.5, 180.5)));
        Assert.Single(f.Run(S101DatasetRules.DoesNotCrossAntimeridian));
        Assert.Empty(Clean().Run(S101DatasetRules.DoesNotCrossAntimeridian));
    }

    [Fact]
    public void Check0014_CurvesAreLoxodromic()
    {
        var f = Clean();
        f.Add("Coastline", Crv(f.CurveWith(1, (0.1, 0.1), (0.2, 0.2))));
        var finding = Assert.Single(f.Run(S101DatasetRules.CurvesAreLoxodromic));
        Assert.StartsWith("curve:", finding.RelatedFeatureId);
    }

    [Fact]
    public void Check0015_NoSpatialAssociationScales()
    {
        var f = Clean();
        f.Add("Landmark", new S101SpatialAssociation(110, f.Point(0.5, 0.5), 1, ScaleMinimum: 90_000));
        Assert.Single(f.Run(S101DatasetRules.NoSpatialAssociationScales));
    }

    [Fact]
    public void Check0016_OnePrimitivePerFeature()
    {
        var f = Clean();
        f.Add("Landmark", [Pt(f.Point(0.5, 0.5)), Crv(f.Curve((0.1, 0.1), (0.2, 0.2)))]);
        Assert.Single(f.Run(S101DatasetRules.OnePrimitivePerFeature));
    }

    [Fact]
    public void Check2006_SoundingsAreThreeDimensional()
    {
        var f = Clean();
        f.Add("Sounding", Pt(f.Point(0.5, 0.5)));
        f.Add("Sounding", Pt(f.Point(0.6, 0.6, depth: 4.2)));
        f.Add("DepthNoBottomFound", Multi(f.MultiPoint((0.7, 0.7, 30))));
        Assert.Single(f.Run(S101DatasetRules.SoundingsAreThreeDimensional));
    }

    [Fact]
    public void Check2019_CancellationHoldsOnlyTheDsid()
    {
        var f = Clean();
        f.Edition = "0";
        Assert.Single(f.Run(S101DatasetRules.CancellationHoldsOnlyDsid));
        Assert.Empty(Clean().Run(S101DatasetRules.CancellationHoldsOnlyDsid));
    }

    // ── S-101 DCEG §2 ───────────────────────────────────────────────────

    [Fact]
    public void Check1012_EquipmentStartsNotBeforeStructure()
    {
        var f = AidCell(("fixedDateRange", "dateStart", "20200101"), ("fixedDateRange", "dateStart", "20190101"));
        Assert.Single(f.Run(S101DatasetRules.EquipmentStartsNotBeforeStructure));
        Assert.Empty(AidCell(("fixedDateRange", "dateStart", "20200101"), ("fixedDateRange", "dateStart", "20210101"))
            .Run(S101DatasetRules.EquipmentStartsNotBeforeStructure));
    }

    [Fact]
    public void Check1013_EquipmentEndsNotAfterStructure()
    {
        var f = AidCell(("periodicDateRange", "dateEnd", "--0930"), ("periodicDateRange", "dateEnd", "--1031"));
        Assert.Single(f.Run(S101DatasetRules.EquipmentEndsNotAfterStructure));
    }

    public static TheoryData<string, string, string> EquipmentDateChecks() => new()
    {
        { "101_1014", "fixedDateRange", "dateStart" },
        { "101_1015", "periodicDateRange", "dateStart" },
        { "101_1016", "fixedDateRange", "dateEnd" },
        { "101_1017", "periodicDateRange", "dateEnd" },
    };

    [Theory]
    [MemberData(nameof(EquipmentDateChecks))]
    public void Check1014To1017_EquipmentHasTheStructuresDate(string checkId, string range, string sub)
    {
        var rule = Rule(checkId);
        Assert.Single(AidCell((range, sub, "20200101"), null).Run(rule));
        Assert.Empty(AidCell((range, sub, "20200101"), (range, sub, "20200101")).Run(rule));
        Assert.Empty(AidCell(null, null).Run(rule));
    }

    [Fact]
    public void Check1021_FeaturesInsideCoverage()
    {
        var f = Clean();
        f.Add("Landmark", Pt(f.Point(2, 2)));
        f.Add("Landmark", Pt(f.Point(1, 0.5))); // on the edge: covered
        Assert.Single(f.Run(S101DatasetRules.FeaturesInsideCoverage));
    }

    [Fact]
    public void Check1023_MaximumNotSmallerThanOptimumScale()
    {
        var f = Clean(("maximumDisplayScale", "45000"), ("minimumDisplayScale", "90000"), ("optimumDisplayScale", "12000"), ("drawingIndex", "1"));
        Assert.Single(f.Run(S101DatasetRules.MaximumNotSmallerThanOptimumScale));
    }

    [Theory]
    [InlineData("12000", "45000", 0)]
    [InlineData("13000", "45000", 1)]
    [InlineData("12000", "1000", 1)]
    [InlineData("1000", "50000", 1)]
    public void Check1024_DisplayScalesFromTheTable(string optimum, string minimum, int expected)
    {
        var f = Clean(("maximumDisplayScale", "1000"), ("minimumDisplayScale", minimum), ("optimumDisplayScale", optimum), ("drawingIndex", "1"));
        Assert.Equal(expected, f.Run(S101DatasetRules.DisplayScalesFromTable).Count);
    }

    [Fact]
    public void Check1025_CoverageDoesNotOverlap()
    {
        var f = Clean();
        f.Add("DataCoverage", Surf(f.Square(0.5, 0.5, 1.5, 1.5)), ("optimumDisplayScale", "12000"));
        Assert.Single(f.Run(S101DatasetRules.CoverageDoesNotOverlap));
    }

    [Fact]
    public void Check1026_SameMinimumDisplayScale()
    {
        var f = Clean();
        var other = f.Add("DataCoverage", Surf(f.Square(0, 1, 1, 2)), ("minimumDisplayScale", "90000"), ("drawingIndex", "1"));
        var finding = Assert.Single(f.Run(S101DatasetRules.SameMinimumDisplayScale));
        Assert.Equal(other.FoidKey, finding.RelatedFeatureId);
    }

    [Fact]
    public void Check1040_NoScaleMinimumOnLandArea()
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("scaleMinimum", "90000"));
        f.Add("LandArea", Pt(f.Point(0.5, 0.5)), ("scaleMinimum", "90000"));
        Assert.Single(f.Run(S101DatasetRules.NoScaleMinimumOnLandArea));
    }

    [Fact]
    public void Check1050_NavigationalSystemsCoverTheData()
    {
        var f = Clean();
        f.Add("NavigationalSystemOfMarks", Surf(f.Square(1.5, 1.5, 1.8, 1.8)), ("marksNavigationalSystemOf", "2"));
        Assert.Single(f.Run(S101DatasetRules.NavigationalSystemCoversData));
    }

    [Fact]
    public void Check1051_SameDrawingIndex()
    {
        var f = Clean();
        f.Add("DataCoverage", Surf(f.Square(0, 1, 1, 2)), ("minimumDisplayScale", "45000"), ("drawingIndex", "2"));
        Assert.Single(f.Run(S101DatasetRules.SameDrawingIndex));
    }

    [Fact]
    public void Check1054And1056_BaseCellHasCoverageAndNavigationalSystem()
    {
        var f = new S101Fixture();
        f.Add("Landmark", Pt(f.Point(0.5, 0.5)));
        Assert.Single(f.Run(S101DatasetRules.HasDataCoverage));
        Assert.Single(f.Run(S101DatasetRules.HasNavigationalSystemOfMarks));

        f.ApplicationProfile = "2";
        Assert.Empty(f.Run(S101DatasetRules.HasDataCoverage));
        Assert.Empty(f.Run(S101DatasetRules.HasNavigationalSystemOfMarks));
    }

    [Fact]
    public void Check1055_NavigationalSystemsDoNotOverlap()
    {
        var f = Clean();
        f.Add("NavigationalSystemOfMarks", Surf(f.Square(0.2, 0.2, 0.4, 0.4)), ("marksNavigationalSystemOf", "2"));
        Assert.Single(f.Run(S101DatasetRules.NavigationalSystemsDoNotOverlap));
    }

    // ── S-101 DCEG §6–§13 ───────────────────────────────────────────────

    [Theory]
    [InlineData(null, 1)]
    [InlineData("0", 1)]
    [InlineData("1", 0)]
    public void Check1140_LandFeaturesNotInWater(string? inTheWater, int expected)
    {
        var f = Clean();
        f.Add("Building", Pt(f.Point(0.5, 0.5)), inTheWater is null ? [] : [("inTheWater", inTheWater)]);
        f.Add("Building", Pt(f.Point(0, 0.5))); // on the edge of the water: not inside it
        Assert.Equal(expected, f.Run(S101DatasetRules.LandFeaturesNotInWater).Count);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Check1182_GateWithLimitedClearanceHasAValue(bool withValue, int expected)
    {
        var f = Clean();
        Attr[] subs = withValue
            ? [Attr.Simple("verticalClearanceUnlimited", "0"), Attr.Simple("verticalClearanceValue", "4.5")]
            : [Attr.Simple("verticalClearanceUnlimited", "0")];
        f.Add("Gate", [Crv(f.Curve((0.2, 0.2), (0.2, 0.3)))], Attr.Complex("verticalClearanceOpen", subs));
        Assert.Equal(expected, f.Run(S101DatasetRules.GateClearanceValue).Count);
    }

    [Fact]
    public void Check1183_DamOnLand()
    {
        var f = Clean();
        var land = f.Square(0.2, 0.2, 0.6, 0.6);
        f.Add("LandArea", Surf(land));
        f.Add("Dam", Surf(f.Square(0.3, 0.3, 0.4, 0.4)));
        f.Add("Dam", Surf(f.Square(0.7, 0.7, 0.8, 0.8)));
        Assert.Single(f.Run(S101DatasetRules.DamOnLand));
    }

    [Fact]
    public void Check1409_SoundingsInWater()
    {
        var f = Clean();
        f.Add("Sounding", Multi(f.MultiPoint((0.5, 0.5, 5), (2, 2, 6))));
        f.Add("Sounding", Multi(f.MultiPoint((0.6, 0.6, 5))));
        var finding = Assert.Single(f.Run(S101DatasetRules.SoundingsInWater));
        Assert.Contains("1 of 2", finding.Message);
    }

    [Theory]
    [InlineData("3", 1)]
    [InlineData("6", 0)]
    public void Check1204_ContourNotShallowerThanDredgedArea(string value, int expected)
    {
        var f = Clean();
        f.Add("DredgedArea", Surf(f.Square(0.2, 0.2, 0.4, 0.4)), ("depthRangeMinimumValue", "5"));
        f.Add("DepthContour", Crv(f.Curve((0.25, 0.25), (0.25, 0.35))), ("valueOfDepthContour", value));
        Assert.Equal(expected, f.Run(S101DatasetRules.ContourNotShallowerThanDredgedArea).Count);
    }

    [Fact]
    public void Check1205_SweptAreaOnWater()
    {
        var f = Clean();
        f.Add("SweptArea", Surf(f.Square(0.2, 0.2, 0.4, 0.4)));
        f.Add("SweptArea", Surf(f.Square(0.8, 0.8, 1.2, 1.2)));
        Assert.Single(f.Run(S101DatasetRules.SweptAreaOnWater));
    }

    [Fact]
    public void Check1209_ContoursDoNotCross()
    {
        var f = Clean();
        f.Add("DepthContour", Crv(f.Curve((0.2, 0.2), (0.4, 0.4))), ("valueOfDepthContour", "5"));
        f.Add("DepthContour", Crv(f.Curve((0.2, 0.4), (0.4, 0.2))), ("valueOfDepthContour", "10"));
        // Meets the first at its end vertex without crossing.
        f.Add("DepthContour", Crv(f.Curve((0.4, 0.4), (0.5, 0.3))), ("valueOfDepthContour", "5"));
        var finding = Assert.Single(f.Run(S101DatasetRules.ContoursDoNotCross));
        Assert.Equal(0.3, finding.Point!.Value.Latitude, 6);
    }

    [Theory]
    [InlineData("15", 1)]
    [InlineData("5", 0)]
    public void Check1219_ContourInsideDepthRange(string value, int expected)
    {
        var f = Clean();
        f.Add("DepthContour", Crv(f.Curve((0.25, 0.25), (0.25, 0.35))), ("valueOfDepthContour", value));
        Assert.Equal(expected, f.Run(S101DatasetRules.ContourInsideDepthRange).Count);
    }

    [Fact]
    public void Check1229_SoundingOrDefaultClearanceDepth()
    {
        var f = Clean();
        f.Add("Obstruction", Pt(f.Point(0.5, 0.5)), ("valueOfSounding", "5"), ("defaultClearanceDepth", "4"));
        f.Add("Obstruction", Pt(f.Point(0.6, 0.6)), ("valueOfSounding", "5"));
        Assert.Single(f.Run(S101DatasetRules.SoundingOrDefaultClearance));
    }

    [Fact]
    public void Check1239_HazardsOffDepthAreaEdges()
    {
        var f = IslandCell(reverseIsland: true, out var island);
        f.Add("Wreck", Pt(f.Point(0.4, 0.4)), ("valueOfSounding", "3")); // a vertex of the island edge
        f.Add("Wreck", Pt(f.Point(0.5, 0.5)), ("valueOfSounding", "3"));
        Assert.Single(f.Run(S101DatasetRules.HazardsOffDepthAreaEdges));
    }

    [Fact]
    public void Check1240_SoundingAndDefaultClearanceNotBothUnknown()
    {
        var f = Clean();
        f.Add("Wreck", Pt(f.Point(0.5, 0.5)), ("valueOfSounding", ""), ("defaultClearanceDepth", ""));
        f.Add("Wreck", Pt(f.Point(0.6, 0.6)), ("valueOfSounding", ""), ("defaultClearanceDepth", "4"));
        Assert.Single(f.Run(S101DatasetRules.SoundingAndDefaultClearanceNotBothUnknown));
    }

    [Fact]
    public void Check1251_WreckSoundingOrCategory()
    {
        var f = Clean();
        f.Add("Wreck", Pt(f.Point(0.5, 0.5)), ("valueOfSounding", "5"), ("categoryOfWreck", "1"));
        Assert.Single(f.Run(S101DatasetRules.WreckSoundingOrCategory));
    }

    [Fact]
    public void Check1254_NoMangroveCurve()
    {
        var f = Clean();
        f.Add("Obstruction", Crv(f.Curve((0.2, 0.2), (0.2, 0.3))), ("categoryOfObstruction", "23"));
        f.Add("Obstruction", Pt(f.Point(0.5, 0.5)), ("categoryOfObstruction", "23"));
        Assert.Single(f.Run(S101DatasetRules.NoMangroveCurve));
    }

    [Fact]
    public void Check1268_SoundingOrHeight()
    {
        var f = Clean();
        f.Add("MarineFarmCulture", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("valueOfSounding", "5"), ("height", "2"));
        Assert.Single(f.Run(S101DatasetRules.SoundingOrHeight));
    }

    // ── S-101 DCEG §15 ──────────────────────────────────────────────────

    public static TheoryData<string, string, string?, string, int> OrientationCases() => new()
    {
        // An eastbound line on the equator runs at 90°.
        { "101_1279", "NavigationLine", null, "270", 0 },
        { "101_1279", "NavigationLine", null, "84", 1 },
        { "101_1286", "RecommendedTrack", "1", "92", 0 },
        { "101_1286", "RecommendedTrack", "2", "94", 1 },
        { "101_1286", "RecommendedTrack", "4", "120", 0 },
        { "101_1287", "RecommendedTrack", "4", "274", 0 },
        { "101_1287", "RecommendedTrack", "4", "276", 1 },
        { "101_1293", "RecommendedRouteCentreline", "3", "95", 0 },
        { "101_1293", "RecommendedRouteCentreline", "3", "270", 1 },
        { "101_1294", "RecommendedRouteCentreline", "4", "264", 1 },
        { "101_1295", "DeepWaterRouteCentreline", "1", "96", 1 },
        { "101_1296", "DeepWaterRouteCentreline", "4", "275", 0 },
        { "101_1296", "DeepWaterRouteCentreline", "4", "100", 1 },
    };

    [Theory]
    [MemberData(nameof(OrientationCases))]
    public void Check1279To1296_LinesRunAlongTheirOrientation(string checkId, string type, string? trafficFlow, string orientation, int expected)
    {
        var f = Clean();
        var attributes = new List<Attr> { Attr.Complex("orientation", ("orientationValue", orientation)) };
        if (trafficFlow is not null) attributes.Add(Attr.Simple("trafficFlow", trafficFlow));
        f.Add(type, [Crv(f.Curve((0, 0.2), (0, 0.8)))], [.. attributes]);
        Assert.Equal(expected, f.Run(Rule(checkId)).Count);
    }

    [Theory]
    [InlineData("92", 0)]
    [InlineData("272", 0)]
    [InlineData("274", 1)]
    [InlineData("94", 1)]
    public void Check1289_RangeSystemTrackAgreesWithNavigationLine(string trackOrientation, int expected)
    {
        var f = Clean();
        var system = f.Add("RangeSystem", Pt(f.Point(0.5, 0.5)));
        var line = f.Add("NavigationLine", [Crv(f.Curve((0.5, 0.2), (0.5, 0.4)))], Attr.Complex("orientation", ("orientationValue", "90")));
        var track = f.Add("RecommendedTrack", [Crv(f.Curve((0.5, 0.4), (0.5, 0.8)))], Attr.Complex("orientation", ("orientationValue", trackOrientation)));
        f.Associate(system, line, "RangeSystemAggregation", "theComponent");
        f.Associate(system, track, "RangeSystemAggregation", "theComponent");
        Assert.Equal(expected, f.Run(S101DatasetRules.RangeSystemOrientation).Count);
    }

    // ── S-101 DCEG §18, §32 ─────────────────────────────────────────────

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1317_AidPartsSharePoint(bool shared, int expected)
    {
        var f = Clean();
        var point = f.Point(0.5, 0.5);
        var structure = f.Add("Landmark", Pt(point));
        var light = f.Add("LightAllAround", Pt(shared ? point : f.Point(0.5, 0.5)));
        f.Associate(light, structure, "StructureEquipment", "theStructure");
        Assert.Equal(expected, f.Run(S101DatasetRules.AidPartsSharePoint).Count);
    }

    [Fact]
    public void Check1318_EquipmentInTheWaterHasAStructure()
    {
        var f = Clean();
        f.Add("FogSignal", Pt(f.Point(0.5, 0.5)));
        var onPile = f.Point(0.6, 0.6);
        f.Add("Pile", Pt(onPile));
        f.Add("FogSignal", Pt(onPile));
        var buoy = f.Add("LateralBuoy", Pt(f.Point(0.7, 0.7)));
        var light = f.Add("LightAllAround", Pt(f.Point(0.7, 0.7)));
        f.Associate(light, buoy, "StructureEquipment", "theStructure");
        f.Add("DistanceMark", Pt(f.Point(0.3, 0.3)), ("distanceMarkVisible", "0"));
        Assert.Single(f.Run(S101DatasetRules.EquipmentSupported));
    }

    [Fact]
    public void Check1408_NoChart1Features()
    {
        var f = Clean();
        f.Add("Chart1Feature", Pt(f.Point(0.5, 0.5)));
        Assert.Single(f.Run(S101DatasetRules.NoChart1Features));
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static IValidationRule<S101DatasetView> Rule(string checkId)
        => S101DatasetRules.Default.Rules.Single(r => r.RuleId == $"S158-101-{checkId}");

    /// <summary>
    /// A clean cell whose DepthArea has a hole filled by a second DepthArea
    /// (0.4°–0.6°). The hole's curve is used once each way when
    /// <paramref name="reverseIsland"/> is set.
    /// </summary>
    private static S101Fixture IslandCell(bool reverseIsland, out uint island)
    {
        var f = new S101Fixture();
        var outer = f.Curve((0, 0), (1, 0), (1, 1), (0, 1), (0, 0));
        var hole = f.Curve((0.4, 0.4), (0.4, 0.6), (0.6, 0.6), (0.6, 0.4), (0.4, 0.4));
        var coverage = f.Surface(outer);
        f.Add("DataCoverage", Surf(coverage), ("optimumDisplayScale", "12000"));
        f.Add("NavigationalSystemOfMarks", Surf(coverage));
        f.Add("DepthArea", Surf(f.Surface([outer], [[hole]])), ("depthRangeMinimumValue", "5"), ("depthRangeMaximumValue", "10"));
        island = f.Surface(reverseIsland ? -hole : hole);
        f.Add("DepthArea", Surf(island), ("depthRangeMinimumValue", "0"), ("depthRangeMaximumValue", "5"));
        return f;
    }

    /// <summary>
    /// A clean cell with a Landmark and a LightAllAround on one point, linked
    /// by StructureEquipment, each with an optional date sub-attribute.
    /// </summary>
    private static S101Fixture AidCell((string Range, string Sub, string Value)? structureDate, (string Range, string Sub, string Value)? equipmentDate)
    {
        var f = Clean();
        var point = f.Point(0.5, 0.5);
        var structure = f.Add("Landmark", [Pt(point)], Dates(structureDate));
        var light = f.Add("LightAllAround", [Pt(point)], Dates(equipmentDate));
        f.Associate(light, structure, "StructureEquipment", "theStructure");
        return f;

        static Attr[] Dates((string Range, string Sub, string Value)? date)
            => date is { } d ? [Attr.Complex(d.Range, (d.Sub, d.Value))] : [];
    }
}
