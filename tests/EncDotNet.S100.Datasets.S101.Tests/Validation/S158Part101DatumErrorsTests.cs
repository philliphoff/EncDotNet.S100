using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Error check on sounding
/// and vertical datums and quality of survey (S-101 DCEG §3.9–§3.11, with
/// 101_1043) in <see cref="S101DatasetRules"/> (issue #1826). Most fixtures
/// split the clean cell's coverage, 0–1° of latitude and longitude, into a
/// western datum area (verticalDatum 12) west of 0.5° and an eastern one
/// (verticalDatum 3).
/// </summary>
public sealed class S158Part101DatumErrorsTests
{
    private static readonly string[] Checks =
    [
        "101_1043", "101_1088", "101_1089", "101_1090", "101_1091", "101_1092", "101_1094",
        "101_1095", "101_1096", "101_1097", "101_1098", "101_1099", "101_1101", "101_1105",
    ];

    [Fact]
    public void EveryDatumAndSurveyErrorCheckIsImplemented()
    {
        var section = S158Part101Checks.All
            .Where(c => c.Classification == S158CheckClassification.Error
                && (c.ClauseReference.StartsWith("3.9", StringComparison.Ordinal) || c.ClauseReference.StartsWith("3.10", StringComparison.Ordinal)
                    || c.ClauseReference.StartsWith("3.11", StringComparison.Ordinal) || c.ClauseReference.Contains("[3.9.1]", StringComparison.Ordinal)
                    || c.CheckId == "101_1043"))
            .Select(c => c.CheckId)
            .ToHashSet();
        var rules = S101DatasetRules.Default.Rules.Where(r => r.SourceCheck?.CheckId is { } id && section.Contains(id)).ToList();

        Assert.Equal(Checks.Order(), section.Order());
        Assert.Equal(Checks.Order(), rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().Order());
        Assert.All(rules, r => Assert.Equal(ValidationSeverity.Error, r.DefaultSeverity));
    }

    [Fact]
    public void CleanCellWithDatumsHasNoFindings()
    {
        // One datum area of each kind over the whole coverage: the clean
        // cell's DepthArea covers it all.
        var f = Clean();
        f.Add("SoundingDatum", Surf(f.CoverageSurface), ("verticalDatum", "12"));
        f.Add("VerticalDatumOfData", Surf(f.CoverageSurface), ("verticalDatum", "13"));
        f.CoordinateReferenceSystems.Add(VerticalCrs("12"));
        f.Add("Sounding", Multi(f.MultiPoint((0.2, 0.2, 5), (0.3, 0.3, 6))));
        f.Add("DepthContour", Crv(f.Curve((0.6, 0.6), (0.6, 0.8))), ("valueOfDepthContour", "5"));
        f.Add("DepthArea", Surf(f.Square(0.1, 0.1, 0.2, 0.2)), ("depthRangeMinimumValue", "-2"), ("depthRangeMaximumValue", "0"));
        f.Add("Landmark", Pt(f.Point(0.5, 0.2)), ("categoryOfLandmark", "17"), ("height", "20"), ("verticalDatum", "13"));
        f.Add("QualityOfSurvey", [Surf(f.Square(0.1, 0.1, 0.4, 0.4))],
            Attr.Simple("measurementDistanceMinimum", "10"), Attr.Simple("measurementDistanceMaximum", "20"),
            Attr.Simple("scaleValueMinimum", "50000"), Attr.Simple("scaleValueMaximum", "10000"),
            Attr.Complex("featuresDetected", ("significantFeaturesDetected", "true"), ("sizeOfFeaturesDetected", "2")));

        var ids = Checks.Select(c => $"S158-101-{c}").ToHashSet();
        var findings = S101DatasetRules.Default.Run(S101DatasetView.From(f.Build(), decoder: null)).Findings
            .Where(x => ids.Contains(x.RuleId))
            .ToList();
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(x => $"{x.RuleId}: {x.Message}")));
    }

    [Theory]
    [InlineData("13", 0)]
    [InlineData("12", 1)]
    public void Check1043_IntertidalDatumsDiffer(string heightDatum, int expected)
    {
        var f = Clean();
        f.Add("SoundingDatum", Surf(f.CoverageSurface), ("verticalDatum", "12"));
        f.Add("VerticalDatumOfData", Surf(f.CoverageSurface), ("verticalDatum", heightDatum));
        f.Add("DepthArea", Surf(f.Square(0.1, 0.1, 0.2, 0.2)), ("depthRangeMinimumValue", "-2"), ("depthRangeMaximumValue", "0"));
        var findings = f.Run(S101DatasetRules.IntertidalDatumsDiffer);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Error, x.Severity));
    }

    // ── S-101 DCEG §3.9: sounding datum ─────────────────────────────────

    [Theory]
    [InlineData(0.5, 0)]
    [InlineData(0.4, 1)]
    public void Check1088_SoundingDatumsApart(double eastWest, int expected)
    {
        var f = Clean();
        f.Add("SoundingDatum", Surf(f.Square(0, 0, 1, 0.5)), ("verticalDatum", "12"));
        f.Add("SoundingDatum", Surf(f.Square(0, eastWest, 1, 1)), ("verticalDatum", "3"));
        Assert.Equal(expected, f.Run(S101DatasetRules.SoundingDatumsApart).Count);
    }

    [Theory]
    [InlineData(0.3, 0)]
    [InlineData(0.6, 1)]
    public void Check1089_SoundingsInOneDatum(double east, int expected)
    {
        var f = Halves("SoundingDatum");
        f.Add("Sounding", Multi(f.MultiPoint((0.2, 0.2, 5), (0.2, east, 6))));
        Assert.Equal(expected, f.Run(S101DatasetRules.SoundingsInOneDatum).Count);
    }

    [Theory]
    [InlineData(0.4, 0)]
    [InlineData(0.7, 1)]
    public void Check1090_DepthsInOneDatum(double east, int expected)
    {
        var f = Halves("SoundingDatum");
        f.Add("DepthContour", Crv(f.Curve((0.2, 0.2), (0.2, east))), ("valueOfDepthContour", "5"));
        f.Add("DepthContour", Crv(f.Curve((0.3, 0.2), (0.3, 0.7)))); // no depth: not checked
        // The clean cell's DepthArea spans both datum areas too.
        Assert.Equal(expected, f.Run(S101DatasetRules.DepthsInOneDatum).Count(x => x.Message.StartsWith("DepthContour", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(0.3, 0)]
    [InlineData(0.5, 1)]
    public void Check1091_SoundingsOffDatumBoundary(double longitude, int expected)
    {
        var f = Halves("SoundingDatum");
        f.Add("Sounding", Multi(f.MultiPoint((0.2, longitude, 5))));
        f.Add("Sounding", Multi(f.MultiPoint((0, 0.2, 5)))); // on the coverage limit: not a datum boundary
        Assert.Equal(expected, f.Run(S101DatasetRules.SoundingsOffDatumBoundary).Count);
    }

    [Theory]
    [InlineData("12", 0)]
    [InlineData("3", 1)]
    public void Check1092_SoundingDatumMatchesCrs(string crsDatum, int expected)
    {
        var f = Halves("SoundingDatum");
        f.CoordinateReferenceSystems.Add(VerticalCrs(crsDatum));
        f.Add("Sounding", Multi(f.MultiPoint((0.2, 0.2, 5))));
        Assert.Equal(expected, f.Run(S101DatasetRules.SoundingDatumMatchesCrs).Count);
    }

    [Fact]
    public void Check1092_NeedsOneVerticalCrs()
    {
        var f = Halves("SoundingDatum");
        f.Add("Sounding", Multi(f.MultiPoint((0.2, 0.2, 5))));
        Assert.Empty(f.Run(S101DatasetRules.SoundingDatumMatchesCrs));
    }

    [Theory]
    [InlineData(0.3, 0)]
    [InlineData(1.2, 1)]
    public void Check1094_SoundingGroupInOneDatum(double latitude, int expected)
    {
        var f = Halves("SoundingDatum");
        f.Add("Sounding", Multi(f.MultiPoint((0.2, 0.2, 5), (latitude, 0.2, 6))));
        Assert.Equal(expected, f.Run(S101DatasetRules.SoundingGroupInOneDatum).Count);
    }

    // ── S-101 DCEG §3.10: vertical datum ────────────────────────────────

    [Theory]
    [InlineData("height", 0)]
    [InlineData(null, 1)]
    public void Check1095_VerticalDatumHasHeight(string? attribute, int expected)
    {
        var f = Clean();
        var point = Pt(f.Point(0.5, 0.5));
        if (attribute is null) f.Add("Landmark", point, ("categoryOfLandmark", "17"), ("verticalDatum", "13"));
        else f.Add("Landmark", point, ("categoryOfLandmark", "17"), ("verticalDatum", "13"), (attribute, "20"));
        Assert.Equal(expected, f.Run(S101DatasetRules.VerticalDatumHasHeight).Count);
    }

    [Fact]
    public void Check1095_AClearanceValueIsAHeight()
    {
        var f = Clean();
        f.Add("CableOverhead", [Crv(f.Curve((0.1, 0.1), (0.1, 0.2)))], Attr.Simple("verticalDatum", "13"),
            Attr.Complex("verticalClearanceFixed", ("verticalClearanceValue", "20")));
        Assert.Empty(f.Run(S101DatasetRules.VerticalDatumHasHeight));
    }

    [Theory]
    [InlineData(0.4, 0)]
    [InlineData(0.7, 1)]
    public void Check1096_HeightsInOneDatum(double east, int expected)
    {
        var f = Halves("VerticalDatumOfData");
        f.Add("Building", Surf(f.Square(0.2, 0.2, 0.3, east)), ("height", "20"));
        f.Add("LandElevation", Crv(f.Curve((0.4, 0.2), (0.4, 0.7))), ("elevation", "5")); // a land elevation: 101_1098
        Assert.Equal(expected, f.Run(S101DatasetRules.HeightsInOneDatum).Count);
    }

    [Theory]
    [InlineData(0.5, 0)]
    [InlineData(0.6, 1)]
    public void Check1097_VerticalDatumsApart(double westEast, int expected)
    {
        var f = Clean();
        f.Add("VerticalDatumOfData", Surf(f.Square(0, 0, 1, westEast)), ("verticalDatum", "13"));
        f.Add("VerticalDatumOfData", Surf(f.Square(0, 0.5, 1, 1)), ("verticalDatum", "7"));
        Assert.Equal(expected, f.Run(S101DatasetRules.VerticalDatumsApart).Count);
    }

    [Theory]
    [InlineData(0.4, 0)]
    [InlineData(0.7, 1)]
    public void Check1098_ContoursInOneDatum(double east, int expected)
    {
        var f = Halves("VerticalDatumOfData");
        f.Add("LandElevation", Crv(f.Curve((0.2, 0.2), (0.2, east))), ("elevation", "5"));
        Assert.Equal(expected, f.Run(S101DatasetRules.ContoursInOneDatum).Count);
    }

    // ── S-101 DCEG §3.11: quality of survey ─────────────────────────────

    [Theory]
    [InlineData("true", "sizeOfFeaturesDetected", "2", 0)]
    [InlineData("false", "sizeOfFeaturesDetected", "2", 1)]
    [InlineData(null, "leastDepthOfDetectedFeaturesMeasured", "true", 1)]
    [InlineData("false", "leastDepthOfDetectedFeaturesMeasured", "false", 0)]
    public void Check1099_SurveyFeaturesDetected(string? significant, string detail, string value, int expected)
    {
        var f = Clean();
        f.Add("QualityOfSurvey", [Surf(f.Square(0.1, 0.1, 0.4, 0.4))], significant is null
            ? Attr.Complex("featuresDetected", (detail, value))
            : Attr.Complex("featuresDetected", ("significantFeaturesDetected", significant), (detail, value)));
        Assert.Equal(expected, f.Run(S101DatasetRules.SurveyFeaturesDetected).Count);
    }

    [Theory]
    [InlineData("10", "20", 0)]
    [InlineData("30", "20", 1)]
    public void Check1101_SurveyDistancesOrdered(string minimum, string maximum, int expected)
    {
        var f = Clean();
        f.Add("QualityOfSurvey", Surf(f.Square(0.1, 0.1, 0.4, 0.4)), ("measurementDistanceMinimum", minimum), ("measurementDistanceMaximum", maximum));
        Assert.Equal(expected, f.Run(S101DatasetRules.SurveyDistancesOrdered).Count);
    }

    [Theory]
    [InlineData("50000", "10000", 0)]
    [InlineData("10000", "10000", 1)]
    [InlineData("5000", "10000", 1)]
    public void Check1105_SurveyScalesOrdered(string minimum, string maximum, int expected)
    {
        var f = Clean();
        f.Add("QualityOfSurvey", Surf(f.Square(0.1, 0.1, 0.4, 0.4)), ("scaleValueMinimum", minimum), ("scaleValueMaximum", maximum));
        Assert.Equal(expected, f.Run(S101DatasetRules.SurveyScalesOrdered).Count);
    }

    /// <summary>The clean cell with a western and an eastern <paramref name="type"/> area.</summary>
    private static S101Fixture Halves(string type)
    {
        var f = Clean();
        Halves(f, type, "12", "3");
        return f;
    }

    private static void Halves(S101Fixture f, string type, string west, string east)
    {
        var line = f.Curve((0, 0.5), (1, 0.5));
        var westRing = f.Curve((1, 0.5), (1, 0), (0, 0), (0, 0.5));
        var eastRing = f.Curve((0, 0.5), (0, 1), (1, 1), (1, 0.5));
        f.Add(type, Surf(f.Surface(westRing, line)), ("verticalDatum", west));
        f.Add(type, Surf(f.Surface(eastRing, -line)), ("verticalDatum", east));
    }

    private static S101CoordinateReferenceSystem VerticalCrs(string datum) => new()
    {
        Index = 2,
        Type = S101CoordinateReferenceSystem.VerticalType,
        CoordinateSystemType = 3,
        Name = "Depth",
        Source = 255,
        Axes = [new S101CoordinateAxis(12, 4)],
        VerticalDatum = new S101VerticalDatum { Name = "datum", Identifier = datum, Source = S101VerticalDatum.FeatureCatalogueSource },
    };
}
