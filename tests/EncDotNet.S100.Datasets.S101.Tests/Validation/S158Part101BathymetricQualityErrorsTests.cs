using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Error check on local
/// direction of buoyage and quality of bathymetric data (S-101 DCEG
/// §3.7–§3.8) in <see cref="S101DatasetRules"/> (issue #1826). The clean cell
/// (<see cref="S101Fixture.Clean"/>) has a QualityOfBathymetricData over its
/// whole coverage, 0–1° of latitude and longitude, with a vertical
/// uncertainty of 0.5 m; fixtures that need quality data of their own put it
/// north of the coverage, from 1.1° to 1.2°.
/// </summary>
public sealed class S158Part101BathymetricQualityErrorsTests
{
    private static readonly string[] Checks =
    [
        "101_1057", "101_1058", "101_1059", "101_1061", "101_1062", "101_1063", "101_1065", "101_1066", "101_1067",
        "101_1069", "101_1075", "101_1076", "101_1077", "101_1079", "101_1083", "101_1084", "101_1085", "101_1086",
        "101_1087A", "101_1087B",
    ];

    // The checks that compare a feature's uncertainty from a SpatialQuality
    // with a zone of confidence category, in the last batch.
    private static readonly string[] ZoneChecks = ["101_1071", "101_1072", "101_1073"];

    [Fact]
    public void EveryBuoyageAndQualityErrorCheckIsImplemented()
    {
        var section = S158Part101Checks.All
            .Where(c => c.Classification == S158CheckClassification.Error
                && (c.ClauseReference.StartsWith("3.7", StringComparison.Ordinal) || c.ClauseReference.StartsWith("3.8", StringComparison.Ordinal)))
            .Select(c => c.CheckId)
            .ToHashSet();
        var rules = S101DatasetRules.Default.Rules.Where(r => r.SourceCheck?.CheckId is { } id && section.Contains(id)).ToList();

        Assert.Equal(Checks.Concat(ZoneChecks).Order(), section.Order());
        Assert.Equal(Checks.Concat(ZoneChecks).Order(), rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().Order());
        Assert.All(rules, r => Assert.Equal(ValidationSeverity.Error, r.DefaultSeverity));
    }

    [Fact]
    public void CleanCellWithBuoyageAndQualityHasNoFindings()
    {
        var f = Clean();
        f.Add("LocalDirectionOfBuoyage", Surf(f.Square(0.1, 0.1, 0.3, 0.3)), ("marksNavigationalSystemOf", "1"), ("orientationValue", "45"));
        f.Add("QualityOfSurvey", [Surf(f.Square(0.1, 0.1, 0.4, 0.4))], Attr.Complex("surveyDateRange", ("dateStart", "20200101"), ("dateEnd", "20210101")));
        f.Add("Wreck", Pt(f.Point(0.5, 0.5)), ("categoryOfWreck", "2"));
        f.Add("DredgedArea", [Surf(f.Square(0.6, 0.6, 0.7, 0.7))], Attr.Simple("depthRangeMinimumValue", "5"),
            Attr.Complex("verticalUncertainty", ("uncertaintyFixed", "0.3")));

        var ids = Checks.Select(c => $"S158-101-{c}").ToHashSet();
        var findings = S101DatasetRules.Default.Run(S101DatasetView.From(f.Build(), decoder: null)).Findings
            .Where(x => ids.Contains(x.RuleId))
            .ToList();
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(x => $"{x.RuleId}: {x.Message}")));
    }

    // ── S-101 DCEG §3.7: local direction of buoyage ─────────────────────

    [Theory]
    [InlineData(0.5, 0)]
    [InlineData(0.4, 1)]
    public void Check1057_BuoyageDirectionsApart(double west, int expected)
    {
        var f = Clean();
        f.Add("LocalDirectionOfBuoyage", Surf(f.Square(0.1, 0.1, 0.3, 0.5)), ("orientationValue", "45"));
        f.Add("LocalDirectionOfBuoyage", Surf(f.Square(0.1, west, 0.3, 0.8)), ("orientationValue", "90"));
        var findings = f.Run(S101DatasetRules.BuoyageDirectionsApart);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Error, x.Severity));
    }

    [Theory]
    [InlineData(0.1, 0)]
    [InlineData(1.1, 1)]
    public void Check1058_BuoyageDirectionInSystem(double south, int expected)
    {
        var f = Clean();
        f.Add("LocalDirectionOfBuoyage", Surf(f.Square(south, 0.1, south + 0.1, 0.2)), ("orientationValue", "45"));
        Assert.Equal(expected, f.Run(S101DatasetRules.BuoyageDirectionInSystem).Count);
    }

    [Theory]
    [InlineData("1", 0)]
    [InlineData("2", 1)]
    public void Check1059_BuoyageDirectionSystemMatches(string system, int expected)
    {
        var f = Clean();
        f.Add("LocalDirectionOfBuoyage", Surf(f.Square(0.1, 0.1, 0.2, 0.2)), ("marksNavigationalSystemOf", system), ("orientationValue", "45"));
        Assert.Equal(expected, f.Run(S101DatasetRules.BuoyageDirectionSystemMatches).Count);
    }

    // ── S-101 DCEG §3.8: quality of bathymetric data ────────────────────

    [Theory]
    [InlineData("12000", 1)]
    [InlineData("1000000", 0)]
    public void Check1061_DepthsHaveQuality(string optimum, int expected)
    {
        // A second coverage north of the first, with no quality data.
        var f = Clean();
        f.Add("DataCoverage", Surf(Outside(f)), ("maximumDisplayScale", "8000"), ("optimumDisplayScale", optimum));
        f.Add("DepthArea", Surf(Outside(f)), ("depthRangeMinimumValue", "0"), ("depthRangeMaximumValue", "10"));
        Assert.Equal(expected, f.Run(S101DatasetRules.DepthsHaveQuality).Count);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Check1062_SurveyedUnsurveyedAreaHasQuality(bool withSounding, int expected)
    {
        var f = Clean();
        f.Add("UnsurveyedArea", Surf(Outside(f)));
        if (withSounding) f.Add("Sounding", Multi(f.MultiPoint((1.15, 0.15, 5))));
        Assert.Equal(expected, f.Run(S101DatasetRules.SurveyedUnsurveyedAreaHasQuality).Count);
    }

    [Theory]
    [InlineData("10.1", 0)]
    [InlineData("15", 1)]
    public void Check1063_QualityLayersApart(string lowerMinimum, int expected)
    {
        var f = Clean();
        f.Add("QualityOfBathymetricData", [Surf(Outside(f))], [Attr.Simple("depthRangeMinimumValue", "0"), Attr.Simple("depthRangeMaximumValue", "10"), .. QualityOfBathymetry]);
        f.Add("QualityOfBathymetricData", [Surf(Outside(f))], [Attr.Simple("depthRangeMinimumValue", lowerMinimum), Attr.Simple("depthRangeMaximumValue", "20"), .. QualityOfBathymetry]);
        Assert.Equal(expected, f.Run(S101DatasetRules.QualityLayersApart).Count);
    }

    [Theory]
    [InlineData("UnderwaterAwashRock", "0.2", 0)]
    [InlineData("UnderwaterAwashRock", "0.5", 1)]
    [InlineData("Wreck", "1", 1)]
    [InlineData("Wreck", "0.2", 0)]
    [InlineData("Obstruction", "0.5", 1)]
    public void Checks1065_1066_1067_UncertaintyImproves(string type, string uncertainty, int expected)
    {
        var f = Clean();
        f.Add(type, [Pt(f.Point(0.5, 0.5))], Attr.Complex("verticalUncertainty", ("uncertaintyFixed", uncertainty)));
        var rule = type switch
        {
            "UnderwaterAwashRock" => S101DatasetRules.RockUncertaintyImproves,
            "Wreck" => S101DatasetRules.WreckUncertaintyImproves,
            _ => S101DatasetRules.ObstructionUncertaintyImproves,
        };
        Assert.Equal(expected, f.Run(rule).Count);
    }

    [Theory]
    [InlineData("5", 0)]
    [InlineData("4", 1)]
    public void Check1069_UnsurveyedQualityValues(string zone, int expected)
    {
        var f = Clean();
        f.Add("UnsurveyedArea", Surf(Outside(f)));
        f.Add("Sounding", Multi(f.MultiPoint((1.15, 0.15, 5))));
        f.Add("QualityOfBathymetricData", [Surf(Outside(f))],
            Attr.Simple("dataAssessment", "1"), Attr.Simple("categoryOfTemporalVariation", "6"),
            Attr.Complex("featuresDetected", ("leastDepthOfDetectedFeaturesMeasured", "false"), ("significantFeaturesDetected", "false")),
            Attr.Simple("fullSeafloorCoverageAchieved", "false"),
            Attr.Complex("zoneOfConfidence", ("categoryOfZoneOfConfidenceInData", zone)));
        Assert.Equal(expected, f.Run(S101DatasetRules.UnsurveyedQualityValues).Count);
    }

    [Theory]
    [InlineData("20210101", 0)]
    [InlineData("20200601", 1)]
    public void Check1075_QualityEndsWithLatestSurvey(string end, int expected)
    {
        var f = Clean();
        f.Add("QualityOfBathymetricData", [Surf(Outside(f))], [Attr.Complex("surveyDateRange", ("dateStart", "20190101"), ("dateEnd", end)), .. QualityOfBathymetry]);
        AddSurveys(f);
        Assert.Equal(expected, f.Run(S101DatasetRules.QualityEndsWithLatestSurvey).Count);
    }

    [Theory]
    [InlineData("6", 0)]
    [InlineData("2", 1)]
    public void Check1076_UnassessedQualityValues(string zone, int expected)
    {
        var f = Clean();
        f.Add("QualityOfBathymetricData", [Surf(Outside(f))],
            Attr.Simple("dataAssessment", "3"), Attr.Simple("categoryOfTemporalVariation", "6"),
            Attr.Complex("featuresDetected", ("leastDepthOfDetectedFeaturesMeasured", "false"), ("significantFeaturesDetected", "false")),
            Attr.Simple("fullSeafloorCoverageAchieved", "false"),
            Attr.Complex("zoneOfConfidence", ("categoryOfZoneOfConfidenceInData", zone)));
        Assert.Equal(expected, f.Run(S101DatasetRules.UnassessedQualityValues).Count);
    }

    [Theory]
    [InlineData("true", 0)]
    [InlineData("false", 1)]
    public void Check1077_QualityFeaturesDetected(string significant, int expected)
    {
        var f = Clean();
        f.Add("QualityOfBathymetricData", [Surf(Outside(f))],
            [Attr.Complex("featuresDetected", ("significantFeaturesDetected", significant), ("sizeOfFeaturesDetected", "2")), .. QualityOfBathymetry]);
        Assert.Equal(expected, f.Run(S101DatasetRules.QualityFeaturesDetected).Count);
    }

    [Theory]
    [InlineData("20200101", 0)]
    [InlineData("20200301", 1)]
    public void Check1079_ZonesOfConfidenceConsecutive(string secondStart, int expected)
    {
        var f = Clean();
        f.Add("QualityOfBathymetricData", [Surf(Outside(f))], Attr.Simple("dataAssessment", "1"),
            Attr.Complex("zoneOfConfidence", Attr.Simple("categoryOfZoneOfConfidenceInData", "2"),
                Attr.Complex("fixedDateRange", ("dateStart", "20100101"), ("dateEnd", "20200101"))),
            Attr.Complex("zoneOfConfidence", Attr.Simple("categoryOfZoneOfConfidenceInData", "3"),
                Attr.Complex("fixedDateRange", ("dateStart", secondStart))));
        Assert.Equal(expected, f.Run(S101DatasetRules.ZonesOfConfidenceConsecutive).Count);
    }

    [Theory]
    [InlineData("20180101", 0)]
    [InlineData("20190101", 1)]
    public void Check1083_QualityStartsWithOldestSurvey(string start, int expected)
    {
        var f = Clean();
        f.Add("QualityOfBathymetricData", [Surf(Outside(f))], [Attr.Complex("surveyDateRange", ("dateStart", start), ("dateEnd", "20210101")), .. QualityOfBathymetry]);
        AddSurveys(f);
        Assert.Equal(expected, f.Run(S101DatasetRules.QualityStartsWithOldestSurvey).Count);
    }

    [Theory]
    [InlineData("0.3", 0)]
    [InlineData("0.5", 0)]
    [InlineData("1", 1)]
    public void Check1084_DredgedUncertaintyWithinQuality(string uncertainty, int expected)
    {
        var f = Clean();
        f.Add("DredgedArea", [Surf(f.Square(0.2, 0.2, 0.3, 0.3))], Attr.Simple("depthRangeMinimumValue", "5"),
            Attr.Complex("verticalUncertainty", ("uncertaintyFixed", uncertainty)));
        Assert.Equal(expected, f.Run(S101DatasetRules.DredgedUncertaintyWithinQuality).Count);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("5", 1)]
    public void Check1085_SweptQualityExact(string horizontal, int expected)
    {
        var f = Clean();
        f.Add("SweptArea", Surf(Outside(f)), ("depthRangeMinimumValue", "12"));
        f.Add("QualityOfBathymetricData", [Surf(Outside(f))], Attr.Simple("dataAssessment", "1"),
            Attr.Complex("zoneOfConfidence", Attr.Simple("categoryOfZoneOfConfidenceInData", "1"),
                Attr.Complex("horizontalPositionUncertainty", ("uncertaintyFixed", horizontal)),
                Attr.Complex("verticalUncertainty", ("uncertaintyFixed", "0.2"))));
        Assert.Equal(expected, f.Run(S101DatasetRules.SweptQualityExact).Count);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Check1086_QualityHasUncertainties(bool withSpatialQuality, int expected)
    {
        var f = Clean();
        var quality = f.Add("QualityOfBathymetricData", [Surf(Outside(f))], Attr.Simple("dataAssessment", "1"),
            Attr.Complex("zoneOfConfidence", ("categoryOfZoneOfConfidenceInData", "2")));
        if (withSpatialQuality)
        {
            var spatial = f.Information("SpatialQuality", Attr.Complex("spatialAccuracy",
                Attr.Complex("horizontalPositionUncertainty", ("uncertaintyFixed", "5")),
                Attr.Complex("verticalUncertainty", ("uncertaintyFixed", "0.5"))));
            f.AssociateInformation(quality, spatial, "QualityOfBathymetricDataComposition", "theQualityInformation");
        }
        Assert.Equal(expected, f.Run(S101DatasetRules.QualityHasUncertainties).Count);
    }

    [Theory]
    [InlineData("horizontalPositionUncertainty", true, 1)]
    [InlineData("horizontalPositionUncertainty", false, 0)]
    [InlineData("verticalUncertainty", true, 1)]
    [InlineData("verticalUncertainty", false, 0)]
    public void Checks1087A_1087B_UncertaintyOnce(string uncertainty, bool onBoth, int expected)
    {
        var f = Clean();
        var zone = onBoth
            ? Attr.Complex("zoneOfConfidence", Attr.Simple("categoryOfZoneOfConfidenceInData", "2"), Attr.Complex(uncertainty, ("uncertaintyFixed", "1")))
            : Attr.Complex("zoneOfConfidence", ("categoryOfZoneOfConfidenceInData", "2"));
        var quality = f.Add("QualityOfBathymetricData", [Surf(Outside(f))], Attr.Simple("dataAssessment", "1"), zone);
        var spatial = f.Information("SpatialQuality", Attr.Complex("spatialAccuracy", Attr.Complex(uncertainty, ("uncertaintyFixed", "1"))));
        f.AssociateInformation(quality, spatial, "QualityOfBathymetricDataComposition", "theQualityInformation");
        var rule = uncertainty == "verticalUncertainty" ? S101DatasetRules.VerticalUncertaintyOnce : S101DatasetRules.HorizontalUncertaintyOnce;
        Assert.Equal(expected, f.Run(rule).Count);
    }

    // ── S-101 DCEG §24.5.1: spatial quality of bathymetric data (Critical) ──

    private static Attr Zone(string start, string end)
        => Attr.Complex("zoneOfConfidence", Attr.Simple("categoryOfZoneOfConfidenceInData", "2"),
            Attr.Complex("fixedDateRange", ("dateStart", start), ("dateEnd", end)));

    private static Attr Accuracy(string start, string end, string vertical)
        => Attr.Complex("spatialAccuracy", Attr.Complex("fixedDateRange", ("dateStart", start), ("dateEnd", end)),
            Attr.Complex("verticalUncertainty", ("uncertaintyFixed", vertical)));

    [Theory]
    [InlineData("matching", 0)]
    [InlineData("one-accuracy", 0)]
    [InlineData("extra-accuracy", 1)]
    [InlineData("other-dates", 1)]
    public void Check1376_SpatialAccuracyMatchesZones(string scenario, int expected)
    {
        var f = Clean();
        var quality = f.Add("QualityOfBathymetricData", [Surf(Outside(f))], Attr.Simple("dataAssessment", "1"),
            Zone("20200101", "20220101"), Zone("20220101", "20240101"));
        Attr[] accuracy = scenario switch
        {
            "matching" => [Accuracy("20220101", "20240101", "1"), Accuracy("20200101", "20220101", "0.5")],
            "one-accuracy" => [Accuracy("20200101", "20220101", "0.5")],
            "extra-accuracy" => [Accuracy("20200101", "20220101", "0.5"), Accuracy("20220101", "20240101", "1"), Accuracy("20240101", "20260101", "2")],
            _ => [Accuracy("20200101", "20210101", "0.5"), Accuracy("20210101", "20240101", "1")],
        };
        var spatial = f.Information("SpatialQuality", accuracy);
        f.AssociateInformation(quality, spatial, "QualityOfBathymetricDataComposition", "theQualityInformation");

        var findings = f.Run(S101DatasetRules.SpatialAccuracyMatchesZones);

        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Critical, x.Severity));
    }

    /// <summary>A square north of the clean cell's coverage and its quality data.</summary>
    private static uint Outside(S101Fixture f) => f.Square(1.1, 0.1, 1.2, 0.2);

    /// <summary>Two QualityOfSurvey features north of the coverage, surveyed 2018–2020 and 2019–2021.</summary>
    private static void AddSurveys(S101Fixture f)
    {
        f.Add("QualityOfSurvey", [Surf(f.Square(1.12, 0.12, 1.14, 0.14))], Attr.Complex("surveyDateRange", ("dateStart", "20180101"), ("dateEnd", "20200101")));
        f.Add("QualityOfSurvey", [Surf(f.Square(1.15, 0.15, 1.17, 0.17))], Attr.Complex("surveyDateRange", ("dateStart", "20190101"), ("dateEnd", "20210101")));
    }
}
