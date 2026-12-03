using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Error check of the last
/// batch (S-101 DCEG §2.4.7, §3.3, §3.8.1, §4.8, §10, §13, §20, §22) in
/// <see cref="S101DatasetRules"/> (issue #1826). The clean cell
/// (<see cref="S101Fixture.Clean"/>) has a QualityOfBathymetricData over its
/// whole coverage with zone of confidence A2: a vertical accuracy of
/// 1 m + 2 % of the depth.
/// </summary>
public sealed class S158Part101RemainingErrorsTests
{
    private static readonly string[] Checks =
    [
        "101_0010", "101_0018", "101_0019", "101_1010", "101_1011", "101_1046", "101_1047", "101_1048", "101_1049",
        "101_1071", "101_1072", "101_1073", "101_1196", "101_1238", "101_1250", "101_1265", "101_1358", "101_1359",
    ];

    [Fact]
    public void EveryS158Part101ErrorCheckIsImplemented()
    {
        var errors = S158Part101Checks.All.Where(c => c.Classification == S158CheckClassification.Error).Select(c => c.CheckId).ToHashSet();
        var rules = S101DatasetRules.Default.Rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().Where(errors.Contains).ToHashSet();

        Assert.Equal(214, errors.Count);
        Assert.Equal(errors.Order(), rules.Order());
        Assert.Subset(errors, Checks.ToHashSet());
    }

    [Fact]
    public void CleanCellWithTheLastCheckedFeaturesHasNoFindings()
    {
        var f = Clean();
        f.Add("Building", Pt(f.Point(0.5, 0.5)), ("height", "20.5"));
        f.Add("Building", Surf(f.Square(0.4, 0.4, 0.6, 0.6)), ("height", "12"));
        f.Add("UnderwaterAwashRock", [Pt(f.Point(0.2, 0.2))], Attr.Simple("valueOfSounding", "10"), Attr.Simple("waterLevelEffect", "3"));
        f.Add("CoastGuardStation", [Pt(f.Point(0.3, 0.3))], Attr.Simple("isMRCC", "true"), Attr.Complex("featureName", ("name", "Falmouth MRCC")));
        f.Add("TidalStreamFloodEbb", [Pt(f.Point(0.3, 0.4))], Attr.Complex("tidalStreamValue",
            Attr.Simple("speedMaximum", "1.5"), Attr.Complex("orientation", ("orientationValue", "90"))));

        var ids = Checks.Select(c => $"S158-101-{c}").ToHashSet();
        var findings = S101DatasetRules.Default.Run(S101DatasetView.From(f.Build(), decoder: null)).Findings
            .Where(x => ids.Contains(x.RuleId))
            .ToList();
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(x => $"{x.RuleId}: {x.Message}")));
    }

    [Fact]
    public void CurveRecordInformationAssociationsRoundTrip()
    {
        var f = Clean();
        var curve = f.Curve((0.2, 0.2), (0.2, 0.3));
        f.Add("DepthContour", Crv(curve), ("valueOfDepthContour", "5"));
        var quality = f.Information("SpatialQuality", Attr.Simple("qualityOfHorizontalMeasurement", "4"));
        f.AssociateCurveInformation(curve, quality, "SpatialAssociation", "theQualityInformation");

        var association = Assert.Single(f.Build().CurveSegments[curve].InformationAssociations);
        Assert.Equal(quality, association.RecordId);
    }

    // ── S-101 DCEG §2.4.7: spatial quality ──────────────────────────────

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Check1010_SpatialQualityNotOnSurface(bool surface, int expected)
    {
        var f = Clean();
        var feature = surface
            ? f.Add("SeabedArea", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("natureOfSurface", "4"))
            : f.Add("Landmark", Pt(f.Point(0.5, 0.5)), ("categoryOfLandmark", "17"));
        f.AssociateInformation(feature, f.Information("SpatialQuality", Attr.Simple("qualityOfHorizontalMeasurement", "4")),
            "SpatialAssociation", "theQualityInformation");
        var findings = f.Run(S101DatasetRules.SpatialQualityNotOnSurface);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Error, x.Severity));
    }

    [Fact]
    public void Check1010_AQualityOfBathymetricDataCompositionIsAllowed()
    {
        var f = Clean();
        var quality = f.Add("QualityOfBathymetricData", [Surf(f.Square(1.1, 0.1, 1.2, 0.2))], QualityOfBathymetry);
        f.AssociateInformation(quality, f.Information("SpatialQuality", Attr.Simple("qualityOfHorizontalMeasurement", "4")),
            "QualityOfBathymetricDataComposition", "theQualityInformation");
        Assert.Empty(f.Run(S101DatasetRules.SpatialQualityNotOnSurface));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Check1011_CurveSpatialQualityHorizontal(bool withVertical, int expected)
    {
        var f = Clean();
        var curve = f.Curve((0.2, 0.2), (0.2, 0.3));
        f.Add("DepthContour", Crv(curve), ("valueOfDepthContour", "5"));
        var accuracy = withVertical
            ? Attr.Complex("spatialAccuracy", Attr.Complex("horizontalPositionUncertainty", ("uncertaintyFixed", "5")), Attr.Complex("verticalUncertainty", ("uncertaintyFixed", "1")))
            : Attr.Complex("spatialAccuracy", Attr.Complex("horizontalPositionUncertainty", ("uncertaintyFixed", "5")));
        f.AssociateCurveInformation(curve, f.Information("SpatialQuality", accuracy), "SpatialAssociation", "theQualityInformation");
        Assert.Equal(expected, f.Run(S101DatasetRules.CurveSpatialQualityHorizontal).Count);
    }

    // ── S-101 DCEG §3.3 and §3.8.1: meta features and zones of confidence ─

    [Theory]
    [InlineData("13", 1)]
    [InlineData("7", 0)]
    public void Check1046_NoAttributeFromMeta(string datum, int expected)
    {
        var f = Clean();
        f.Add("VerticalDatumOfData", Surf(f.CoverageSurface), ("verticalDatum", "13"));
        f.Add("Landmark", Pt(f.Point(0.5, 0.5)), ("categoryOfLandmark", "17"), ("height", "20"), ("verticalDatum", datum));
        Assert.Equal(expected, f.Run(S101DatasetRules.NoAttributeFromMeta).Count);
    }

    [Theory]
    [InlineData("UnderwaterAwashRock", "1.5", 1)]
    [InlineData("UnderwaterAwashRock", "1", 0)]
    [InlineData("Wreck", "1.2", 1)]
    [InlineData("Obstruction", "3", 1)]
    [InlineData("Obstruction", "0.5", 0)]
    public void Checks1047_1048_1049_OwnUncertaintyBeatsZone(string type, string uncertainty, int expected)
    {
        // At 10 m, zone of confidence A2 gives 1 m + 0.2 m.
        var f = Clean();
        f.Add(type, [Pt(f.Point(0.5, 0.5))], Attr.Simple("valueOfSounding", "10"), Attr.Complex("verticalUncertainty", ("uncertaintyFixed", uncertainty)));
        var rule = type switch
        {
            "UnderwaterAwashRock" => S101DatasetRules.RockBeatsZone,
            "Wreck" => S101DatasetRules.WreckBeatsZone,
            _ => S101DatasetRules.ObstructionBeatsZone,
        };
        Assert.Equal(expected, f.Run(rule).Count);
    }

    [Theory]
    [InlineData("UnderwaterAwashRock", "1.5", null, 1)]
    [InlineData("UnderwaterAwashRock", "0.5", null, 0)]
    [InlineData("Wreck", "1.5", "20200101", 0)]
    [InlineData("Obstruction", "2", null, 1)]
    public void Checks1071_1072_1073_SpatialQualityBeatsZone(string type, string uncertainty, string? dateStart, int expected)
    {
        // The clean cell's zone of confidence has no fixed date range, so a
        // SpatialQuality with one doesn't match it.
        var f = Clean();
        var hazard = f.Add(type, [Pt(f.Point(0.5, 0.5))], Attr.Simple("valueOfSounding", "10"));
        var accuracy = dateStart is null
            ? Attr.Complex("spatialAccuracy", Attr.Complex("verticalUncertainty", ("uncertaintyFixed", uncertainty)))
            : Attr.Complex("spatialAccuracy", Attr.Complex("verticalUncertainty", ("uncertaintyFixed", uncertainty)), Attr.Complex("fixedDateRange", ("dateStart", dateStart)));
        f.AssociateInformation(hazard, f.Information("SpatialQuality", accuracy), "SpatialAssociation", "theQualityInformation");
        var rule = type switch
        {
            "UnderwaterAwashRock" => S101DatasetRules.RockQualityBeatsZone,
            "Wreck" => S101DatasetRules.WreckQualityBeatsZone,
            _ => S101DatasetRules.ObstructionQualityBeatsZone,
        };
        Assert.Equal(expected, f.Run(rule).Count);
    }

    // ── S-101 DCEG §4.8, §10: geometry and attribute values ─────────────

    [Theory]
    [InlineData("Building", "12", 1)]
    [InlineData("Building", "20", 0)]
    [InlineData("Wreck", "12", 0)]
    public void Check0010_PointNotInSameSurface(string type, string pointHeight, int expected)
    {
        var f = Clean();
        f.Add(type, Surf(f.Square(0.4, 0.4, 0.6, 0.6)), ("height", "12"));
        f.Add(type, Pt(f.Point(0.5, 0.5)), ("height", pointHeight));
        Assert.Equal(expected, f.Run(S101DatasetRules.PointNotInSameSurface).Count);
    }

    [Theory]
    [InlineData("20.5", 0)]
    [InlineData("0.5", 0)]
    [InlineData("20.50", 1)]
    [InlineData("20.0", 1)]
    [InlineData("020", 1)]
    public void Check0018_RealValuesNotPadded(string height, int expected)
    {
        var f = Clean();
        f.Add("Building", Pt(f.Point(0.5, 0.5)), ("height", height));
        Assert.Equal(expected, f.Run(S101DatasetRules.RealValuesNotPadded, withCatalogue: true).Count);
    }

    [Theory]
    [InlineData("45000", 0)]
    [InlineData("045000", 1)]
    public void Check0019_IntegerValuesNotPadded(string scale, int expected)
    {
        var f = Clean();
        f.Add("Building", Pt(f.Point(0.5, 0.5)), ("scaleMinimum", scale));
        Assert.Equal(expected, f.Run(S101DatasetRules.IntegerValuesNotPadded, withCatalogue: true).Count);
    }

    [Fact]
    public void Checks0018_0019_NeedTheCatalogue()
    {
        var f = Clean();
        f.Add("Building", Pt(f.Point(0.5, 0.5)), ("height", "020.50"));
        Assert.Empty(f.Run(S101DatasetRules.RealValuesNotPadded));
    }

    [Theory]
    [InlineData("0", 1)]
    [InlineData("1.5", 0)]
    public void Check1196_SlackStreamHasNoDirection(string speed, int expected)
    {
        var f = Clean();
        f.Add("TidalStreamFloodEbb", [Pt(f.Point(0.3, 0.4))], Attr.Complex("tidalStreamValue",
            Attr.Simple("speedMaximum", speed), Attr.Complex("orientation", ("orientationValue", "90"))));
        Assert.Equal(expected, f.Run(S101DatasetRules.SlackStreamHasNoDirection).Count);
    }

    // ── S-101 DCEG §13: hazards ─────────────────────────────────────────

    [Theory]
    [InlineData("UnderwaterAwashRock", null, 1)]
    [InlineData("UnderwaterAwashRock", "10", 0)]
    [InlineData("Wreck", null, 1)]
    [InlineData("Obstruction", null, 1)]
    public void Checks1238_1250_1265_UncertaintyWithoutDepth(string type, string? depth, int expected)
    {
        var f = Clean();
        var hazard = depth is null
            ? f.Add(type, Pt(f.Point(0.5, 0.5)), ("waterLevelEffect", "3"))
            : f.Add(type, Pt(f.Point(0.5, 0.5)), ("waterLevelEffect", "3"), ("valueOfSounding", depth));
        f.AssociateInformation(hazard, f.Information("SpatialQuality", Attr.Complex("spatialAccuracy",
            Attr.Complex("verticalUncertainty", ("uncertaintyFixed", "1")))), "SpatialAssociation", "theQualityInformation");
        Assert.Equal(expected, f.Run(Rule1238(type)).Count);
    }

    [Fact]
    public void Check1265_ReadsTheSpatialQualityOfTheGeometry()
    {
        var f = Clean();
        var curve = f.Curve((0.2, 0.2), (0.2, 0.3));
        f.Add("Obstruction", Crv(curve), ("waterLevelEffect", "3"));
        f.AssociateCurveInformation(curve, f.Information("SpatialQuality", Attr.Complex("spatialAccuracy",
            Attr.Complex("verticalUncertainty", ("uncertaintyFixed", "1")))), "SpatialAssociation", "theQualityInformation");
        Assert.Single(f.Run(S101DatasetRules.ObstructionWithoutDepthHasNoUncertainty));
    }

    // ── S-101 DCEG §20, §22 ─────────────────────────────────────────────

    [Theory]
    [InlineData(0.5, 1)]
    [InlineData(0.6, 0)]
    public void Check1358_RadarReflectorNotOnConspicuous(double latitude, int expected)
    {
        var f = Clean();
        f.Add("Landmark", Pt(f.Point(0.5, 0.5)), ("categoryOfLandmark", "17"));
        f.Add("RadarReflector", Pt(f.Point(latitude, 0.5)));
        Assert.Equal(expected, f.Run(S101DatasetRules.RadarReflectorNotOnConspicuous, withCatalogue: true).Count);
    }

    [Theory]
    [InlineData("Falmouth MRCC", null, 1)]
    [InlineData("Falmouth MRCC", "true", 0)]
    [InlineData("Falmouth Coastguard", null, 0)]
    public void Check1359_MrccFlagged(string name, string? isMrcc, int expected)
    {
        var f = Clean();
        Attr[] attributes = isMrcc is null
            ? [Attr.Complex("featureName", ("name", name))]
            : [Attr.Complex("featureName", ("name", name)), Attr.Simple("isMRCC", isMrcc)];
        f.Add("CoastGuardStation", [Pt(f.Point(0.3, 0.3))], attributes);
        Assert.Equal(expected, f.Run(S101DatasetRules.MrccFlagged).Count);
    }

    private static IValidationRule<S101DatasetView> Rule1238(string type) => type switch
    {
        "UnderwaterAwashRock" => S101DatasetRules.RockWithoutDepthHasNoUncertainty,
        "Wreck" => S101DatasetRules.WreckWithoutDepthHasNoUncertainty,
        _ => S101DatasetRules.ObstructionWithoutDepthHasNoUncertainty,
    };
}
