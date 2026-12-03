using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Error check on attributes
/// and their values (S-101 DCEG §27–§29) in <see cref="S101DatasetRules"/>
/// (issue #1826). The clean cell (<see cref="S101Fixture.Clean"/>) is one
/// DepthArea of 0–10 m over the whole coverage, 0–1° of latitude and
/// longitude.
/// </summary>
public sealed class S158Part101AttributeErrorsTests
{
    private static readonly string[] Sections = ["27.", "28.", "29."];

    [Fact]
    public void EveryAttributeErrorCheckIsImplemented()
    {
        var section = S158Part101Checks.All
            .Where(c => c.Classification == S158CheckClassification.Error
                && Sections.Any(s => c.ClauseReference.StartsWith(s, StringComparison.Ordinal)))
            .Select(c => c.CheckId)
            .ToHashSet();
        var rules = S101DatasetRules.Default.Rules.Where(r => r.SourceCheck?.CheckId is { } id && section.Contains(id)).ToList();

        Assert.Equal(23, section.Count);
        Assert.Equal(section.Order(), rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().Order());
        Assert.All(rules, r => Assert.Equal(ValidationSeverity.Error, r.DefaultSeverity));
    }

    [Fact]
    public void CleanCellWithAttributesHasNoFindings()
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.8, 0.8, 0.9, 0.9)));
        f.Add("LateralBuoy", Pt(f.Point(0.1, 0.1)), ("colourPattern", "1"), ("colour", "3"), ("colour", "1"));
        f.Add("RestrictedArea", [Surf(f.Square(0.1, 0.2, 0.2, 0.3))],
            Attr.Simple("restriction", "7"),
            Attr.Complex("fixedDateRange", ("dateStart", "20200101"), ("dateEnd", "20201231")),
            Attr.Complex("periodicDateRange", ("dateStart", "----0401"), ("dateEnd", "----0930")),
            Attr.Complex("information", ("fileReference", "a.txt"), ("fileLocator", "1")),
            Attr.Complex("information", ("fileReference", "b.txt")),
            Attr.Complex("information", ("text", "Closed in summer")));
        f.Add("QualityOfBathymetricData", [Surf(f.Square(0.3, 0.2, 0.4, 0.3))], Attr.Complex("surveyDateRange", ("dateStart", "20200101"), ("dateEnd", "20200101")));
        f.Add("DredgedArea", Surf(f.Square(0.3, 0.4, 0.4, 0.5)), ("depthRangeMinimumValue", "5"), ("depthRangeMaximumValue", "5"));
        f.Add("Bridge", [Crv(f.Curve((0.5, 0.1), (0.5, 0.2)))],
            Attr.Complex("horizontalClearanceFixed", ("horizontalClearanceValue", "20"), ("horizontalDistanceUncertainty", "1")),
            Attr.Complex("verticalClearanceFixed", Attr.Simple("verticalClearanceValue", "12"), Attr.Complex("verticalUncertainty", ("uncertaintyFixed", "0.5"))));
        f.Add("Obstruction", Pt(f.Point(0.6, 0.6)), ("waterLevelEffect", "3"), ("status", "1"));
        f.Add("Obstruction", Pt(f.Point(0.8, 0.8)), ("waterLevelEffect", "4"));
        f.Add("Obstruction", Crv(f.Curve((0.6, 0.1), (0.6, 0.3))), ("waterLevelEffect", "3"));
        f.Add("Obstruction", Surf(f.Square(0.6, 0.4, 0.7, 0.5)), ("waterLevelEffect", "5"));
        f.Add("LightSectored", [Pt(f.Point(0.5, 0.5))], Sector(90, 180));
        f.Information("NauticalInformation", Attr.Complex("information", ("text", "See chart")), Attr.Complex("periodicDateRange", ("dateStart", "----0401"), ("dateEnd", "----0930")));

        var ids = S158Part101Checks.All
            .Where(c => c.Classification == S158CheckClassification.Error && Sections.Any(s => c.ClauseReference.StartsWith(s, StringComparison.Ordinal)))
            .Select(c => $"S158-101-{c.CheckId}")
            .ToHashSet();
        var findings = S101DatasetRules.Default.Run(S101DatasetView.From(f.Build(), decoder: null)).Findings
            .Where(x => ids.Contains(x.RuleId))
            .ToList();
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(x => $"{x.RuleId}: {x.Message}")));
    }

    // ── S-101 DCEG §27: attribute values ────────────────────────────────

    [Theory]
    [InlineData("1", new[] { "3", "1" }, 0)]
    [InlineData("1", new[] { "3" }, 1)]
    [InlineData("1", new string[0], 1)]
    [InlineData(null, new[] { "3" }, 0)]
    public void Check1381_ColourPatternHasColours(string? pattern, string[] colours, int expected)
    {
        var f = Clean();
        var attributes = colours.Select(c => Attr.Simple("colour", c)).ToList();
        if (pattern is not null) attributes.Add(Attr.Simple("colourPattern", pattern));
        f.Add("LateralBuoy", [Pt(f.Point(0.5, 0.5))], [.. attributes]);
        var findings = f.Run(S101DatasetRules.ColourPatternHasColours);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Error, x.Severity));
    }

    [Theory]
    [InlineData("20200101", "20200102", 0)]
    [InlineData("20200101", "20200101", 1)]
    [InlineData("20200102", "20200101", 1)]
    [InlineData("----0102", "20200101", 0)]
    [InlineData("20200102", "", 0)]
    public void Check1383_FixedDateRangeEndsAfterStart(string start, string end, int expected)
    {
        var f = Clean();
        f.Add("RestrictedArea", [Surf(f.Square(0.2, 0.2, 0.3, 0.3))], Attr.Complex("fixedDateRange", ("dateStart", start), ("dateEnd", end)));
        Assert.Equal(expected, f.Run(S101DatasetRules.FixedDateRangeEndsAfterStart).Count);
    }

    [Theory]
    [InlineData("20200101", "20200101", 0)]
    [InlineData("20200102", "20200101", 1)]
    public void Check1384_SurveyDateRangeEndsAfterStart(string start, string end, int expected)
    {
        var f = Clean();
        f.Add("QualityOfBathymetricData", [Surf(f.Square(0.2, 0.2, 0.3, 0.3))], Attr.Complex("surveyDateRange", ("dateStart", start), ("dateEnd", end)));
        Assert.Equal(expected, f.Run(S101DatasetRules.SurveyDateRangeEndsAfterStart).Count);
    }

    [Theory]
    [InlineData("----0401", "----0930", 0, 0)]
    [InlineData("----0401", "", 1, 0)]
    [InlineData("", "----0930", 0, 1)]
    public void Check1386_1387_PeriodicDateRangeHasBothEnds(string start, string end, int expectedEnd, int expectedStart)
    {
        var f = Clean();
        var range = Attr.Complex("periodicDateRange", ("dateStart", start), ("dateEnd", end));
        f.Add("RestrictedArea", [Surf(f.Square(0.2, 0.2, 0.3, 0.3))], range);
        Assert.Equal(expectedEnd, f.Run(S101DatasetRules.PeriodicDateRangeHasEnd).Count);
        Assert.Equal(expectedStart, f.Run(S101DatasetRules.PeriodicDateRangeHasStart).Count);
    }

    [Fact]
    public void Check1386_ReadsInformationRecords()
    {
        var f = Clean();
        var id = f.Information("NauticalInformation", Attr.Complex("information", ("text", "Seasonal")), Attr.Complex("periodicDateRange", ("dateStart", "----0401")));
        var finding = Assert.Single(f.Run(S101DatasetRules.PeriodicDateRangeHasEnd));
        Assert.Equal($"info:{id}", finding.RelatedFeatureId);
    }

    [Theory]
    [InlineData("2", "5", 0)]
    [InlineData("5", "5", 0)]
    [InlineData("5", "2", 1)]
    public void Check1389_DepthRangeOrdered(string minimum, string maximum, int expected)
    {
        var f = Clean();
        f.Add("DredgedArea", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("depthRangeMinimumValue", minimum), ("depthRangeMaximumValue", maximum));
        Assert.Equal(expected, f.Run(S101DatasetRules.DepthRangeOrdered).Count);
    }

    [Theory]
    [InlineData("20", 0)]
    [InlineData("", 1)]
    public void Check1390_HorizontalClearanceHasValue(string value, int expected)
    {
        var f = Clean();
        f.Add("Bridge", [Crv(f.Curve((0.5, 0.1), (0.5, 0.2)))], Attr.Complex("horizontalClearanceFixed", ("horizontalClearanceValue", value), ("horizontalDistanceUncertainty", "1")));
        Assert.Equal(expected, f.Run(S101DatasetRules.HorizontalClearanceHasValue).Count);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("2", 0)]
    public void Check1392_PermanentHasNoPeriodicDates(string status, int expected)
    {
        var f = Clean();
        f.Add("RestrictedArea", [Surf(f.Square(0.2, 0.2, 0.3, 0.3))],
            Attr.Simple("status", status), Attr.Complex("periodicDateRange", ("dateStart", "----0401"), ("dateEnd", "----0930")));
        Assert.Equal(expected, f.Run(S101DatasetRules.PermanentHasNoPeriodicDates).Count);
    }

    [Theory]
    [InlineData(0.1, 0)]
    [InlineData(0.55, 1)]
    public void Check1393_SubmergedCurveOffLand(double latitude, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("Obstruction", Crv(f.Curve((latitude, 0.4), (latitude, 0.7))), ("waterLevelEffect", "3"));
        Assert.Equal(expected, f.Run(S101DatasetRules.SubmergedCurveOffLand).Count);
    }

    [Fact]
    public void Check1393_FlagsACurveInAnIntertidalArea()
    {
        var f = Clean();
        f.Add("DepthArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)), ("depthRangeMinimumValue", "-2"), ("depthRangeMaximumValue", "0"));
        f.Add("Obstruction", Crv(f.Curve((0.55, 0.52), (0.55, 0.58))), ("waterLevelEffect", "3"));
        var finding = Assert.Single(f.Run(S101DatasetRules.SubmergedCurveOffLand));
        Assert.Contains("intertidal", finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("water", 0)]
    [InlineData("outside", 1)]
    [InlineData("landCurve", 1)]
    public void Check1394_SubmergedPointInWater(string where, int expected)
    {
        var f = Clean();
        var (lat, lon) = where == "outside" ? (1.5, 1.5) : (0.5, 0.5);
        if (where == "landCurve") f.Add("LandArea", Crv(f.Curve((0.5, 0.4), (0.5, 0.6))));
        f.Add("Obstruction", Pt(f.Point(lat, lon)), ("waterLevelEffect", "3"));
        Assert.Equal(expected, f.Run(S101DatasetRules.SubmergedPointInWater).Count);
    }

    [Theory]
    [InlineData(0.1, 0)]
    [InlineData(0.55, 1)]
    public void Check1395_SubmergedSurfaceOffLand(double south, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("Obstruction", Surf(f.Square(south, 0.45, south + 0.1, 0.55)), ("waterLevelEffect", "3"));
        Assert.Equal(expected, f.Run(S101DatasetRules.SubmergedSurfaceOffLand).Count);
    }

    [Theory]
    [InlineData("4", 0.1, 0)]
    [InlineData("4", 0.55, 1)]
    [InlineData("5", 0.55, 1)]
    [InlineData("3", 0.55, 0)]
    public void Check1396_DryingSurfaceOffLand(string effect, double south, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("Obstruction", Surf(f.Square(south, 0.45, south + 0.1, 0.55)), ("waterLevelEffect", effect));
        Assert.Equal(expected, f.Run(S101DatasetRules.DryingSurfaceOffLand).Count);
    }

    [Theory]
    [InlineData(0.55, 0.55, 1)]
    [InlineData(0.5, 0.55, 0)]
    [InlineData(0.3, 0.3, 0)]
    public void Check1397_DryingPointOffLand(double lat, double lon, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("Obstruction", Pt(f.Point(lat, lon)), ("waterLevelEffect", "4"));
        Assert.Equal(expected, f.Run(S101DatasetRules.DryingPointOffLand).Count);
    }

    [Theory]
    [InlineData(0.1, 0)]
    [InlineData(0.55, 1)]
    public void Check1398_DryingCurveOffLand(double latitude, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.5, 0.5, 0.6, 0.6)));
        f.Add("Obstruction", Crv(f.Curve((latitude, 0.4), (latitude, 0.7))), ("waterLevelEffect", "5"));
        Assert.Equal(expected, f.Run(S101DatasetRules.DryingCurveOffLand).Count);
    }

    // ── S-101 DCEG §28, §29: complex attributes ─────────────────────────

    public static TheoryData<string, string, int> Clearances => new()
    {
        { "verticalClearanceFixed", "12", 0 },
        { "verticalClearanceFixed", "", 1 },
        { "verticalClearanceClosed", "", 1 },
        { "verticalClearanceOpen", "", 1 },
        { "verticalClearanceSafe", "", 1 },
    };

    [Theory]
    [MemberData(nameof(Clearances))]
    public void Check1399_1402_VerticalClearanceHasValue(string clearance, string value, int expected)
    {
        var f = Clean();
        f.Add("Bridge", [Crv(f.Curve((0.5, 0.1), (0.5, 0.2)))],
            Attr.Complex(clearance, Attr.Simple("verticalClearanceValue", value), Attr.Complex("verticalUncertainty", ("uncertaintyFixed", "0.5"))));
        var rules = new Dictionary<string, IValidationRule<S101DatasetView>>
        {
            ["verticalClearanceFixed"] = S101DatasetRules.VerticalClearanceFixedHasValue,
            ["verticalClearanceClosed"] = S101DatasetRules.VerticalClearanceClosedHasValue,
            ["verticalClearanceOpen"] = S101DatasetRules.VerticalClearanceOpenHasValue,
            ["verticalClearanceSafe"] = S101DatasetRules.VerticalClearanceSafeHasValue,
        };
        foreach (var (name, rule) in rules)
            Assert.Equal(name == clearance ? expected : 0, f.Run(rule).Count);
    }

    [Theory]
    [InlineData("a.txt", "b.txt", 0)]
    [InlineData("a.txt", "a.txt", 1)]
    public void Check1403_InformationFileReferencesDistinct(string first, string second, int expected)
    {
        var f = Clean();
        f.Add("RestrictedArea", [Surf(f.Square(0.2, 0.2, 0.3, 0.3))],
            Attr.Complex("information", ("fileReference", first)), Attr.Complex("information", ("fileReference", second)));
        f.Information("NauticalInformation", Attr.Complex("information", ("fileReference", first)), Attr.Complex("information", ("fileReference", second)));
        Assert.Equal(2 * expected, f.Run(S101DatasetRules.InformationFileReferencesDistinct).Count);
    }

    [Theory]
    [InlineData("text", 0)]
    [InlineData("fileReference", 0)]
    [InlineData("headline", 1)]
    public void Check1404_InformationHasContent(string code, int expected)
    {
        var f = Clean();
        f.Add("RestrictedArea", [Surf(f.Square(0.2, 0.2, 0.3, 0.3))], Attr.Complex("information", (code, "Closed")));
        Assert.Equal(expected, f.Run(S101DatasetRules.InformationHasContent).Count);
    }

    [Theory]
    [InlineData("a.txt", 0)]
    [InlineData("", 1)]
    public void Check1405_InformationFileLocatorHasReference(string reference, int expected)
    {
        var f = Clean();
        f.Add("RestrictedArea", [Surf(f.Square(0.2, 0.2, 0.3, 0.3))],
            Attr.Complex("information", ("fileLocator", "1"), ("fileReference", reference), ("text", "See file")));
        Assert.Equal(expected, f.Run(S101DatasetRules.InformationFileLocatorHasReference).Count);
    }

    [Theory]
    [InlineData(90.0, 180.0, 0, 0)]
    [InlineData(90.0, 90.0, 1, 1)]
    [InlineData(90.0, null, 1, 0)]
    [InlineData(null, 180.0, 0, 1)]
    public void Check1406_1407_SectorLimitsGiven(double? one, double? two, int expectedTwo, int expectedOne)
    {
        var f = Clean();
        f.Add("LightSectored", [Pt(f.Point(0.5, 0.5))], Sector(one, two));
        Assert.Equal(expectedTwo, f.Run(S101DatasetRules.SectorLimitTwoGiven).Count);
        Assert.Equal(expectedOne, f.Run(S101DatasetRules.SectorLimitOneGiven).Count);
    }

    /// <summary>The <c>sectorCharacteristics</c> of a light with one sector between these limit bearings; an unknown bearing is left empty.</summary>
    private static Attr Sector(double? one, double? two)
    {
        static string N(double? v) => v?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        return Attr.Complex("sectorCharacteristics",
            Attr.Simple("lightCharacteristic", "2"), Attr.Simple("signalGroup", "(1)"), Attr.Simple("signalPeriod", "3"),
            Attr.Complex("lightSector",
                Attr.Simple("colour", "1"),
                Attr.Complex("sectorLimit",
                    Attr.Complex("sectorLimitOne", ("sectorBearing", N(one))),
                    Attr.Complex("sectorLimitTwo", ("sectorBearing", N(two))))));
    }
}
