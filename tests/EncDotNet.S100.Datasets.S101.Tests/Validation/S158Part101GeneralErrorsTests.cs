using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Error check on the
/// general encoding rules (S-101 DCEG §2) in <see cref="S101DatasetRules"/>
/// (issue #1826). The clean cell (<see cref="S101Fixture.Clean"/>) is one
/// DepthArea of 0–10 m over the whole coverage, 0–1° of latitude and
/// longitude, at an optimum display scale of 1:12 000.
/// </summary>
public sealed class S158Part101GeneralErrorsTests
{
    // SpatialQuality on curves and surfaces: needs the information
    // associations of spatial records, which the reader doesn't keep yet.
    private static readonly string[] Pending = ["101_1010", "101_1011"];

    private static bool InSection(S158Part101Check c)
        => c.Classification == S158CheckClassification.Error
            && (c.ClauseReference.StartsWith("2.", StringComparison.Ordinal) || c.ClauseReference.StartsWith("[2.", StringComparison.Ordinal));

    [Fact]
    public void EveryGeneralErrorCheckButTheSpatialQualityOnesIsImplemented()
    {
        var section = S158Part101Checks.All.Where(InSection).Select(c => c.CheckId).ToHashSet();
        var rules = S101DatasetRules.Default.Rules.Where(r => r.SourceCheck?.CheckId is { } id && section.Contains(id)).ToList();

        Assert.Equal(23, section.Count);
        Assert.Equal(section.Except(Pending).Order(), rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().Order());
        Assert.All(rules, r => Assert.Equal(ValidationSeverity.Error, r.DefaultSeverity));
    }

    [Fact]
    public void CleanCellWithGeneralAttributesHasNoFindings()
    {
        var f = Clean();
        f.Add("Landmark", [Pt(f.Point(0.5, 0.5))],
            Attr.Simple("categoryOfLandmark", "17"), Attr.Simple("colour", "1"), Attr.Simple("colour", "3"), Attr.Simple("colourPattern", "1"),
            Attr.Simple("elevation", "20"), Attr.Simple("verticalLength", "15"), Attr.Simple("height", "35"), Attr.Simple("scaleMinimum", "45000"),
            Attr.Complex("multiplicityOfFeatures", ("multiplicityKnown", "true"), ("numberOfFeatures", "2")),
            Attr.Complex("featureName", ("name", "Tower"), ("language", "eng"), ("nameUsage", "1")),
            Attr.Complex("featureName", ("name", "Tour"), ("language", "fra"), ("nameUsage", "2")),
            Attr.Complex("information", ("language", "fra"), ("text", "Tour")),
            Attr.Complex("information", ("language", "eng"), ("text", "Tower")),
            Attr.Complex("fixedDateRange", ("dateStart", "20260101")));
        f.Add("LightAllAround", [Pt(f.Point(0.5, 0.5))], Attr.Simple("colour", "1"), Attr.Simple("colour", "3"));
        f.Information("ServiceHours", Attr.Complex("scheduleByDayOfWeek", Attr.Complex("timeIntervalsByDayOfWeek",
            Attr.Simple("dayOfWeek", "1"), Attr.Simple("timeOfDayStart", "080000"), Attr.Simple("timeOfDayEnd", "120000"))));

        var ids = S158Part101Checks.All.Where(InSection).Select(c => $"S158-101-{c.CheckId}").ToHashSet();
        var findings = S101DatasetRules.Default.Run(S101DatasetView.From(f.Build(), decoder: null)).Findings
            .Where(x => ids.Contains(x.RuleId))
            .ToList();
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(x => $"{x.RuleId}: {x.Message}")));
    }

    // ── S-101 DCEG §2.1–§2.4: features and attributes ───────────────────

    [Theory]
    [InlineData("true", "2", 0)]
    [InlineData("false", "2", 1)]
    [InlineData(null, "2", 1)]
    public void Check1001_MultiplicityKnownWithNumber(string? known, string number, int expected)
    {
        var f = Clean();
        f.Add("Landmark", [Pt(f.Point(0.5, 0.5))], Attr.Simple("categoryOfLandmark", "17"), known is null
            ? Attr.Complex("multiplicityOfFeatures", ("numberOfFeatures", number))
            : Attr.Complex("multiplicityOfFeatures", ("multiplicityKnown", known), ("numberOfFeatures", number)));
        var findings = f.Run(S101DatasetRules.MultiplicityKnownWithNumber);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Error, x.Severity));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1002_MultiplicityNumberWhenKnown(bool withNumber, int expected)
    {
        var f = Clean();
        f.Add("Landmark", [Pt(f.Point(0.5, 0.5))], Attr.Simple("categoryOfLandmark", "17"), withNumber
            ? Attr.Complex("multiplicityOfFeatures", ("multiplicityKnown", "true"), ("numberOfFeatures", "3"))
            : Attr.Complex("multiplicityOfFeatures", ("multiplicityKnown", "true")));
        Assert.Equal(expected, f.Run(S101DatasetRules.MultiplicityNumberWhenKnown).Count);
    }

    [Theory]
    [InlineData("5", 0)]
    [InlineData("", 1)]
    [InlineData(null, 1)]
    public void Check1004_MandatoryAttributesKnown(string? contour, int expected)
    {
        var f = Clean();
        var line = Crv(f.Curve((0.2, 0.2), (0.2, 0.3)));
        if (contour is null) f.Add("DepthContour", line);
        else f.Add("DepthContour", line, ("valueOfDepthContour", contour));
        Assert.Equal(expected, f.Run(S101DatasetRules.MandatoryAttributesKnown).Count);
    }

    [Theory]
    [InlineData("text", 0)]
    [InlineData("fileReference", 0)]
    [InlineData(null, 1)]
    public void Check1004_ASubAttributeAlternativeCounts(string? sub, int expected)
    {
        // A CautionArea needs information.fileReference, information.text or
        // pictorialRepresentation.
        var f = Clean();
        f.Add("CautionArea", [Surf(f.Square(0.2, 0.2, 0.3, 0.3))], sub is null
            ? Attr.Complex("information", ("language", "eng"))
            : Attr.Complex("information", (sub, "Beware")));
        Assert.Equal(expected, f.Run(S101DatasetRules.MandatoryAttributesKnown).Count);
    }

    [Theory]
    [InlineData(new[] { "fra", "eng" }, 0)]
    [InlineData(new[] { "fra", "" }, 0)]
    [InlineData(new[] { "fra", "deu" }, 1)]
    public void Check1008_InformationInEnglish(string[] languages, int expected)
    {
        var f = Clean();
        var information = languages.Select(l => l.Length == 0
            ? Attr.Complex("information", ("text", "x"))
            : Attr.Complex("information", ("language", l), ("text", "x"))).ToArray();
        f.Add("Landmark", [Pt(f.Point(0.5, 0.5)),], [Attr.Simple("categoryOfLandmark", "17"), .. information]);
        Assert.Equal(expected, f.Run(S101DatasetRules.InformationInEnglish).Count);
    }

    [Fact]
    public void Check1008_AppliesToInformationTypes()
    {
        var f = Clean();
        f.Information("NauticalInformation", Attr.Complex("information", ("language", "fra"), ("text", "x")));
        Assert.Single(f.Run(S101DatasetRules.InformationInEnglish));
    }

    [Theory]
    [InlineData("dateStart", 0)]
    [InlineData("dateEnd", 0)]
    [InlineData(null, 1)]
    public void Check1018_FixedDateRangeKnown(string? field, int expected)
    {
        var f = Clean();
        f.Add("Landmark", [Pt(f.Point(0.5, 0.5))], Attr.Simple("categoryOfLandmark", "17"), field is null
            ? Attr.Complex("fixedDateRange", ("dateStart", ""))
            : Attr.Complex("fixedDateRange", (field, "20260101")));
        Assert.Equal(expected, f.Run(S101DatasetRules.FixedDateRangeKnown).Count);
    }

    [Theory]
    [InlineData("Landmark", "1", 0)]
    [InlineData("Landmark", null, 1)]
    [InlineData("Landmark", "", 1)]
    [InlineData("LightAllAround", null, 0)]
    public void Check1019_ColoursHavePattern(string type, string? pattern, int expected)
    {
        var f = Clean();
        Attr[] attributes = pattern is null
            ? [Attr.Simple("colour", "1"), Attr.Simple("colour", "3")]
            : [Attr.Simple("colour", "1"), Attr.Simple("colour", "3"), Attr.Simple("colourPattern", pattern)];
        f.Add(type, [Pt(f.Point(0.5, 0.5))], attributes);
        f.Add("Landmark", [Pt(f.Point(0.4, 0.4))], Attr.Simple("colour", "1")); // one colour: not checked
        Assert.Equal(expected, f.Run(S101DatasetRules.ColoursHavePattern).Count);
    }

    // ── S-101 DCEG §2.5: features, names and scale ──────────────────────

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void Check1022_UpdateKeepsCoverage(bool extend, int expected)
    {
        var baseFile = new S101DatasetFile("101AA00TEST.000", S101DocumentWriter.Write(Clean().Build()));
        var files = new S101DatasetFiles { Base = baseFile, Updates = [new S101DatasetFile("101AA00TEST.001", [])] };
        var updated = Clean();
        if (extend) updated.Add("DataCoverage", Surf(updated.Square(1.0, 0, 1.1, 1)), ("maximumDisplayScale", "8000"), ("optimumDisplayScale", "12000"));
        var view = S101DatasetView.From(updated.Build(), decoder: null);
        var findings = S101DatasetRules.UpdateKeepsCoverage.Evaluate(view, new ValidationContext { Services = files }).ToList();
        Assert.Equal(expected, findings.Count);
    }

    [Fact]
    public void Check1022_NeedsUpdates()
    {
        var baseFile = new S101DatasetFile("101AA00TEST.000", S101DocumentWriter.Write(Clean().Build()));
        var updated = Clean();
        updated.Add("DataCoverage", Surf(updated.Square(1.0, 0, 1.1, 1)), ("maximumDisplayScale", "8000"), ("optimumDisplayScale", "12000"));
        var view = S101DatasetView.From(updated.Build(), decoder: null);
        Assert.Empty(S101DatasetRules.UpdateKeepsCoverage.Evaluate(view, new ValidationContext { Services = new S101DatasetFiles { Base = baseFile } }));
        Assert.Empty(S101DatasetRules.UpdateKeepsCoverage.Evaluate(view, new ValidationContext()));
    }

    [Theory]
    [InlineData("35", 0)]
    [InlineData("35.0", 0)]
    [InlineData("30", 1)]
    public void Check1027_HeightIsElevationPlusLength(string height, int expected)
    {
        var f = Clean();
        f.Add("Landmark", Pt(f.Point(0.5, 0.5)), ("categoryOfLandmark", "17"), ("elevation", "20"), ("verticalLength", "15"), ("height", height));
        Assert.Equal(expected, f.Run(S101DatasetRules.HeightIsElevationPlusLength).Count);
    }

    [Theory]
    [InlineData("Tower", "eng", "Tower", "fra", 0)]
    [InlineData("Tower", "eng", "Mast", "eng", 0)]
    [InlineData("Tower", "eng", "Tower", "eng", 1)]
    public void Check1028_FeatureNamesDistinct(string name1, string language1, string name2, string language2, int expected)
    {
        var f = Clean();
        f.Add("Landmark", [Pt(f.Point(0.5, 0.5))], Attr.Simple("categoryOfLandmark", "17"),
            Attr.Complex("featureName", ("name", name1), ("language", language1)),
            Attr.Complex("featureName", ("name", name2), ("language", language2)));
        Assert.Equal(expected, f.Run(S101DatasetRules.FeatureNamesDistinct).Count);
    }

    [Theory]
    [InlineData("1", "2", 0)]
    [InlineData("1", "1", 1)]
    public void Check1029_OneDefaultName(string usage1, string usage2, int expected)
    {
        var f = Clean();
        AddNames(f, ("Tower", "eng", usage1), ("Tour", "fra", usage2));
        Assert.Equal(expected, f.Run(S101DatasetRules.OneDefaultName).Count);
    }

    [Theory]
    [InlineData("1", "2", 0)]
    [InlineData(null, "2", 1)]
    [InlineData(null, null, 0)]
    public void Check1030_AlternateNameHasDefault(string? usage1, string? usage2, int expected)
    {
        var f = Clean();
        AddNames(f, ("Tower", "eng", usage1), ("Tour", "fra", usage2));
        Assert.Equal(expected, f.Run(S101DatasetRules.AlternateNameHasDefault).Count);
    }

    [Theory]
    [InlineData("eng", "fra", "1", "2", 0)]
    [InlineData("eng", "eng", "1", null, 0)]
    [InlineData("eng", "eng", "1", "2", 1)]
    public void Check1031_OneDisplayedNamePerLanguage(string language1, string language2, string? usage1, string? usage2, int expected)
    {
        var f = Clean();
        AddNames(f, ("Tower", language1, usage1), ("Mast", language2, usage2));
        Assert.Equal(expected, f.Run(S101DatasetRules.OneDisplayedNamePerLanguage).Count);
    }

    [Theory]
    [InlineData("RangeSystem", "Landmark", "RangeSystemAggregation", "101_1033")]
    [InlineData("DeepWaterRoute", "DeepWaterRoutePart", "DeepWaterRouteAggregation", "101_1036")]
    [InlineData("FairwaySystem", "Fairway", "FairwayAggregation", "101_1037")]
    [InlineData("TwoWayRoute", "TwoWayRoutePart", "TwoWayRouteAggregation", "101_1038")]
    [InlineData("TrafficSeparationScheme", "PrecautionaryArea", "TrafficSeparationSchemeAggregation", "101_1039")]
    public void Checks1033_1036_To_1039_AggregationScaleMinimum(string collection, string component, string association, string checkId)
    {
        var rule = S101DatasetRules.Default.Rules.Single(r => r.SourceCheck?.CheckId == checkId);
        foreach (var (second, expected) in new[] { ("45000", 0), ("90000", 1) })
        {
            var f = Clean();
            var aggregate = f.Add(collection, []);
            var a = f.Add(component, Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("scaleMinimum", "45000"));
            var b = f.Add(component, Surf(f.Square(0.4, 0.2, 0.5, 0.3)), ("scaleMinimum", second));
            f.Associate(a, aggregate, association, "theCollection");
            f.Associate(b, aggregate, association, "theCollection");
            Assert.Equal(expected, f.Run(rule).Count);
        }
    }

    [Theory]
    [InlineData("45000", 0)]
    [InlineData("12000", 1)]
    [InlineData("8000", 1)]
    public void Check1042_ScaleMinimumBeyondOptimum(string scaleMinimum, int expected)
    {
        var f = Clean();
        f.Add("Landmark", Pt(f.Point(0.5, 0.5)), ("categoryOfLandmark", "17"), ("scaleMinimum", scaleMinimum));
        Assert.Equal(expected, f.Run(S101DatasetRules.ScaleMinimumBeyondOptimum).Count);
    }

    [Theory]
    [InlineData("080000", "120000", 0)]
    [InlineData("080000", "080000", 1)]
    public void Check1368_ServiceIntervalNotEmpty(string start, string end, int expected)
    {
        var f = Clean();
        f.Information("ServiceHours", Hours(Attr.Simple("timeOfDayStart", start), Attr.Simple("timeOfDayEnd", end)));
        Assert.Equal(expected, f.Run(S101DatasetRules.ServiceIntervalNotEmpty).Count);
    }

    [Theory]
    [InlineData("080000", 0)]
    [InlineData("", 1)]
    [InlineData(null, 1)]
    public void Check1369_ServiceIntervalHasStart(string? start, int expected)
    {
        var f = Clean();
        f.Information("ServiceHours", start is null
            ? Hours(Attr.Simple("timeOfDayEnd", "120000"))
            : Hours(Attr.Simple("timeOfDayStart", start), Attr.Simple("timeOfDayEnd", "120000")));
        Assert.Equal(expected, f.Run(S101DatasetRules.ServiceIntervalHasStart).Count);
    }

    [Theory]
    [InlineData("120000", 0)]
    [InlineData("", 1)]
    [InlineData(null, 1)]
    public void Check1370_ServiceIntervalHasEnd(string? end, int expected)
    {
        var f = Clean();
        f.Information("ServiceHours", end is null
            ? Hours(Attr.Simple("timeOfDayStart", "080000"))
            : Hours(Attr.Simple("timeOfDayStart", "080000"), Attr.Simple("timeOfDayEnd", end)));
        Assert.Equal(expected, f.Run(S101DatasetRules.ServiceIntervalHasEnd).Count);
    }

    /// <summary>Adds a Landmark with featureName instances of (name, language, nameUsage).</summary>
    private static void AddNames(S101Fixture f, params (string Name, string Language, string? Usage)[] names)
    {
        var attributes = names.Select(n => n.Usage is null
            ? Attr.Complex("featureName", ("name", n.Name), ("language", n.Language))
            : Attr.Complex("featureName", ("name", n.Name), ("language", n.Language), ("nameUsage", n.Usage)));
        f.Add("Landmark", [Pt(f.Point(0.5, 0.5))], [Attr.Simple("categoryOfLandmark", "17"), .. attributes]);
    }

    private static Attr Hours(params Attr[] interval)
        => Attr.Complex("scheduleByDayOfWeek", Attr.Complex("timeIntervalsByDayOfWeek", [Attr.Simple("dayOfWeek", "1"), .. interval]));
}
