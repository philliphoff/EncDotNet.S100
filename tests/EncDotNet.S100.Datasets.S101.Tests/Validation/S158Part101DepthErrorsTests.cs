using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Error check on depths
/// (S-101 DCEG §11) and on obstructions and hazards (DCEG §13) in
/// <see cref="S101DatasetRules"/> (issue #1826). The clean cell
/// (<see cref="S101Fixture.Clean"/>) is one DepthArea of 0–10 m over the
/// whole coverage.
/// </summary>
public sealed class S158Part101DepthErrorsTests
{
    [Fact]
    public void EveryDepthAndHazardErrorCheckIsImplementedOrDeferred()
    {
        var section = S158Part101Checks.All
            .Where(c => c.Classification == S158CheckClassification.Error
                && (c.ClauseReference.StartsWith("11.", StringComparison.Ordinal) || c.ClauseReference.StartsWith("13.", StringComparison.Ordinal)))
            .Select(c => c.CheckId)
            .ToHashSet();
        var implemented = S101DatasetRules.Default.Rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().Where(section.Contains).ToHashSet();
        var deferred = S101DatasetRules.S158Part101DepthErrorsDeferred.Keys.ToHashSet();

        Assert.Equal(34, section.Count);
        Assert.Equal(31, implemented.Count);
        Assert.Empty(implemented.Intersect(deferred));
        Assert.Equal(section.Order(), implemented.Union(deferred).Order());
        Assert.All(S101DatasetRules.Default.Rules.Where(r => r.SourceCheck?.CheckId is { } id && section.Contains(id)),
            r => Assert.Equal(ValidationSeverity.Error, r.DefaultSeverity));
    }

    [Fact]
    public void CleanCellWithHazardsHasNoFindings()
    {
        var f = Clean();
        f.Add("Sounding", Multi(f.MultiPoint((0.5, 0.5, 4.2), (0.6, 0.6, 7))));
        f.Add("Wreck", Pt(f.Point(0.3, 0.3)), ("valueOfSounding", "6"), ("expositionOfSounding", "1"));
        f.Add("Obstruction", Pt(f.Point(0.3, 0.4)), ("valueOfSounding", "12"), ("expositionOfSounding", "3"));
        f.Add("UnderwaterAwashRock", Pt(f.Point(0.3, 0.5)), ("valueOfSounding", "2"));
        f.Add("FoulGround", Pt(f.Point(0.3, 0.6)));
        var findings = S101DatasetRules.Default.Run(S101DatasetView.From(f.Build(), decoder: null)).Findings;
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(x => $"{x.RuleId}: {x.Message}")));
    }

    // ── S-101 DCEG §11: depths ──────────────────────────────────────────

    [Theory]
    [InlineData(0.0, 1)]
    [InlineData(4.0, 0)]
    public void Check1197_SoundingNotOnDepthAreaMinimum(double depth, int expected)
    {
        var f = Clean();
        f.Add("Sounding", Multi(f.MultiPoint((0.5, 0.5, depth), (0.6, 0.6, 5))));
        var findings = f.Run(S101DatasetRules.SoundingNotOnDepthAreaMinimum);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Error, x.Severity));
    }

    [Fact]
    public void Check1197_AllowsTheLeastDepthOfAnIsolatedShallowArea()
    {
        // A 0–5 m shoal inside a 5–10 m DepthArea: its least depth may be a sounding.
        var f = ShoalCell();
        f.Add("Sounding", Multi(f.MultiPoint((0.5, 0.5, 0))));
        Assert.Empty(f.Run(S101DatasetRules.SoundingNotOnDepthAreaMinimum));
    }

    [Theory]
    [InlineData(4.0, 0)]
    [InlineData(-1.0, 1)]
    public void Check1198_SoundingNotShallowerThanArea(double depth, int expected)
    {
        var f = Clean();
        f.Add("Sounding", Multi(f.MultiPoint((0.5, 0.5, depth))));
        Assert.Equal(expected, f.Run(S101DatasetRules.SoundingNotShallowerThanArea).Count);
    }

    [Fact]
    public void Check1198_ChecksDredgedAreas()
    {
        var f = Clean();
        f.Add("DredgedArea", Surf(f.Square(0.2, 0.2, 0.4, 0.4)), ("depthRangeMinimumValue", "8"));
        f.Add("Sounding", Multi(f.MultiPoint((0.3, 0.3, 7), (0.6, 0.6, 7))));
        var finding = Assert.Single(f.Run(S101DatasetRules.SoundingNotShallowerThanArea));
        Assert.Contains("1 sounding ", finding.Message);
        Assert.Contains("DredgedArea", finding.Message);
    }

    [Theory]
    [InlineData("2", 1)]
    [InlineData("3", 0)]
    public void Check1199_SoundingTechniqueNotRepeated(string technique, int expected)
    {
        var f = Clean();
        f.Add("QualityOfSurvey", Surf(f.Square(0.2, 0.2, 0.8, 0.8)), ("techniqueOfVerticalMeasurement", "2"));
        f.Add("Sounding", Multi(f.MultiPoint((0.5, 0.5, 5))), ("techniqueOfVerticalMeasurement", technique));
        f.Add("Sounding", Multi(f.MultiPoint((0.9, 0.9, 5))), ("techniqueOfVerticalMeasurement", "2")); // outside the survey
        Assert.Equal(expected, f.Run(S101DatasetRules.SoundingTechniqueNotRepeated).Count);
    }

    [Fact]
    public void Check1201_SoundingPositionsUnique()
    {
        var f = Clean();
        f.Add("Sounding", Multi(f.MultiPoint((0.5, 0.5, 5), (0.6, 0.6, 6))));
        var repeat = f.Add("DepthNoBottomFound", Multi(f.MultiPoint((0.6, 0.6, 30), (0.7, 0.7, 30))));
        var finding = Assert.Single(f.Run(S101DatasetRules.SoundingPositionsUnique));
        Assert.Equal(repeat.FoidKey, finding.RelatedFeatureId);
    }

    [Theory]
    [InlineData("12", 1)]
    [InlineData("10", 0)]
    public void Check1206_SweptAreaDepthMatchesQuality(string sweptDepth, int expected)
    {
        var f = Clean();
        var area = f.Square(0.2, 0.2, 0.4, 0.4);
        f.Add("QualityOfBathymetricData", Surf(area), ("depthRangeMinimumValue", "0"), ("depthRangeMaximumValue", "10"), ("zoneOfConfidence", "1"));
        f.Add("SweptArea", Surf(area), ("depthRangeMinimumValue", sweptDepth));
        // A SweptArea with another extent isn't compared.
        f.Add("SweptArea", Surf(f.Square(0.6, 0.6, 0.8, 0.8)), ("depthRangeMinimumValue", "12"));
        Assert.Equal(expected, f.Run(S101DatasetRules.SweptAreaDepthMatchesQuality).Count);
    }

    [Fact]
    public void Check1207_SweptAreasDoNotOverlap()
    {
        var f = Clean();
        f.Add("SweptArea", Surf(f.Square(0.2, 0.2, 0.5, 0.5)), ("depthRangeMinimumValue", "8"));
        f.Add("SweptArea", Surf(f.Square(0.3, 0.3, 0.4, 0.4)), ("depthRangeMinimumValue", "9"));
        f.Add("SweptArea", Surf(f.Square(0.7, 0.7, 0.8, 0.8)), ("depthRangeMinimumValue", "9"));
        var finding = Assert.Single(f.Run(S101DatasetRules.SweptAreasDoNotOverlap));
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
    }

    [Fact]
    public void Check1210_ContoursOffLand()
    {
        var f = ShoalCell(landIsland: true);
        f.Add("DepthContour", Crv(f.Curve((0.45, 0.3), (0.45, 0.5))), ("valueOfDepthContour", "5")); // runs onto the island
        f.Add("DepthContour", Crv(f.Curve((0.2, 0.2), (0.2, 0.3))), ("valueOfDepthContour", "5"));
        Assert.Single(f.Run(S101DatasetRules.ContoursOffLand));
    }

    [Fact]
    public void Check1210_AllowsAContourAlongTheCoast()
    {
        var f = ShoalCell(landIsland: true);
        f.Add("DepthContour", Crv(f.Curve((0.4, 0.4), (0.4, 0.6))), ("valueOfDepthContour", "0"));
        Assert.Empty(f.Run(S101DatasetRules.ContoursOffLand));
    }

    [Theory]
    [InlineData("4", 1)]
    [InlineData("3", 0)]
    public void Check1220_CoversAndUncoversOnDryingArea(string waterLevelEffect, int expected)
    {
        var f = Clean(); // DepthArea minimum 0
        f.Add("Obstruction", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("waterLevelEffect", waterLevelEffect), ("valueOfSounding", "-1"));
        Assert.Equal(expected, f.Run(S101DatasetRules.CoversAndUncoversOnDryingArea).Count);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("2", 1)]
    public void Check1221_AwashOnShallowArea(string minimum, int expected)
    {
        var f = new S101Fixture();
        var coverage = f.Square(0, 0, 1, 1);
        f.Add("DataCoverage", Surf(coverage), ("optimumDisplayScale", "12000"));
        f.Add("DepthArea", Surf(coverage), ("depthRangeMinimumValue", minimum), ("depthRangeMaximumValue", "10"));
        f.Add("UnderwaterAwashRock", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("waterLevelEffect", "5"), ("valueOfSounding", "0"));
        Assert.Equal(expected, f.Run(S101DatasetRules.AwashOnShallowArea).Count);
    }

    // ── S-101 DCEG §13: obstructions and hazards ────────────────────────

    [Fact]
    public void Check1228_SubmergedHazardSurfacesInWater()
    {
        var f = Clean();
        f.Add("Wreck", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), ("waterLevelEffect", "3"), ("valueOfSounding", "5"));
        f.Add("Obstruction", Surf(f.Square(0.9, 0.9, 1.1, 1.1)), ("waterLevelEffect", "3"), ("valueOfSounding", "5"));
        f.Add("Obstruction", Surf(f.Square(0.9, 0.1, 1.1, 0.2)), ("waterLevelEffect", "2"));
        var finding = Assert.Single(f.Run(S101DatasetRules.SubmergedHazardSurfacesInWater));
        Assert.Contains("Obstruction", finding.Message);
    }

    [Fact]
    public void Check1230_RockNotOnSounding()
    {
        var f = Clean();
        f.Add("Sounding", Multi(f.MultiPoint((0.5, 0.5, 5), (0.6, 0.6, 6))));
        f.Add("UnderwaterAwashRock", Pt(f.Point(0.5, 0.5)), ("valueOfSounding", "5"));
        f.Add("UnderwaterAwashRock", Pt(f.Point(0.7, 0.7)), ("valueOfSounding", "5"));
        Assert.Single(f.Run(S101DatasetRules.RockNotOnSounding));
    }

    // The checks of a hazard's sounding against the area around it, for each
    // hazard type: in a 0–10 m DepthArea, or a DredgedArea of 8 m, or one of
    // 8–12 m.
    public static TheoryData<string, string, string, string?, string?, int> HazardDepthCases() => new()
    {
        // check, hazard, valueOfSounding, expositionOfSounding, dredged range ("min-max", "min" or null for the DepthArea), findings
        { "101_1231", "UnderwaterAwashRock", "0", "1", null, 1 },
        { "101_1231", "UnderwaterAwashRock", "11", null, null, 1 },
        { "101_1231", "UnderwaterAwashRock", "5", null, null, 0 },
        { "101_1232", "UnderwaterAwashRock", "13", "1", "8-12", 1 },
        { "101_1232", "UnderwaterAwashRock", "7", "1", "8", 0 },
        { "101_1233", "UnderwaterAwashRock", "9", "3", null, 1 },
        { "101_1233", "UnderwaterAwashRock", "11", "3", null, 0 },
        { "101_1234", "UnderwaterAwashRock", "11", "3", "8-12", 1 },
        { "101_1234", "UnderwaterAwashRock", "13", "3", "8-12", 0 },
        { "101_1235", "UnderwaterAwashRock", "8", "3", "8", 1 },
        { "101_1235", "UnderwaterAwashRock", "8", "3", "8-12", 0 },
        { "101_1241", "Wreck", "12", "1", null, 1 },
        { "101_1242", "Wreck", "8", null, "8-12", 1 },
        { "101_1243", "Wreck", "3", "2", null, 1 },
        { "101_1243", "Wreck", "9", "2", "8", 1 },
        { "101_1243", "Wreck", "0", "2", null, 0 },
        { "101_1244", "Wreck", "10", "3", null, 1 },
        { "101_1245", "Wreck", "12", "3", "8-12", 1 },
        { "101_1246", "Wreck", "7", "3", "8", 1 },
        { "101_1255", "Obstruction", "0", null, null, 1 },
        { "101_1256", "Obstruction", "12.5", "1", "8-12", 1 },
        { "101_1257", "Obstruction", "1", "2", null, 1 },
        { "101_1258", "Obstruction", "4", "3", null, 1 },
        { "101_1259", "Obstruction", "9", "3", "8-12", 1 },
        { "101_1260", "Obstruction", "6", "3", "8", 1 },
        { "101_1260", "Obstruction", "9", "3", "8", 0 },
    };

    [Theory]
    [MemberData(nameof(HazardDepthCases))]
    public void HazardSoundingAgainstSurroundingDepth(string check, string hazard, string sounding, string? exposition, string? dredged, int expected)
    {
        var f = Clean();
        var at = (0.5, 0.5);
        if (dredged is not null)
        {
            var range = dredged.Split('-');
            var attributes = range.Length == 2
                ? new[] { ("depthRangeMinimumValue", range[0]), ("depthRangeMaximumValue", range[1]) }
                : [("depthRangeMinimumValue", range[0])];
            f.Add("DredgedArea", Surf(f.Square(0.4, 0.4, 0.6, 0.6)), attributes);
        }
        var hazardAttributes = new List<(string, string)> { ("valueOfSounding", sounding) };
        if (exposition is not null) hazardAttributes.Add(("expositionOfSounding", exposition));
        f.Add(hazard, Pt(f.Point(at.Item1, at.Item2)), [.. hazardAttributes]);

        var rule = S101DatasetRules.Default.Rules.Single(r => r.RuleId == $"S158-101-{check}");
        var findings = f.Run(rule);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Error, x.Severity));
    }

    [Fact]
    public void WreckSurfaceOverlappingADepthAreaIsChecked()
    {
        var f = Clean();
        f.Add("Wreck", Surf(f.Square(0.9, 0.9, 1.1, 1.1)), ("valueOfSounding", "12"), ("expositionOfSounding", "1"));
        Assert.Single(f.Run(S101DatasetRules.WreckWithinDepthAreaRange));
    }

    [Fact]
    public void Check1270_FoulGroundInWater()
    {
        var f = ShoalCell(landIsland: true);
        f.Add("FoulGround", Pt(f.Point(0.5, 0.5))); // on the island
        f.Add("FoulGround", Pt(f.Point(0.2, 0.2)));
        Assert.Single(f.Run(S101DatasetRules.FoulGroundInWater));
    }

    [Fact]
    public void Check1271_DiscoloredWaterInWater()
    {
        var f = ShoalCell(landIsland: true);
        f.Add("DiscoloredWater", Surf(f.Square(0.45, 0.45, 0.55, 0.55))); // on the island
        f.Add("DiscoloredWater", Surf(f.Square(0.1, 0.1, 0.2, 0.2)));
        Assert.Single(f.Run(S101DatasetRules.DiscoloredWaterInWater));
    }

    [Theory]
    [InlineData("2", false, 1)]
    [InlineData("1", true, 0)]
    [InlineData("3", false, 0)]
    public void Check1273_DryMarineFarmHasHeight(string waterLevelEffect, bool height, int expected)
    {
        var f = Clean();
        var attributes = new List<(string, string)> { ("waterLevelEffect", waterLevelEffect) };
        if (height) attributes.Add(("height", "2"));
        f.Add("MarineFarmCulture", Surf(f.Square(0.2, 0.2, 0.3, 0.3)), [.. attributes]);
        Assert.Equal(expected, f.Run(S101DatasetRules.DryMarineFarmHasHeight).Count);
    }

    /// <summary>
    /// A cell of a 5–10 m DepthArea with a hole at 0.4–0.6, filled by a 0–5 m
    /// DepthArea (an isolated shallow area) or, with
    /// <paramref name="landIsland"/>, a LandArea.
    /// </summary>
    private static S101Fixture ShoalCell(bool landIsland = false)
    {
        var f = new S101Fixture();
        var outer = f.Curve((0, 0), (1, 0), (1, 1), (0, 1), (0, 0));
        var hole = f.Curve((0.4, 0.4), (0.4, 0.6), (0.6, 0.6), (0.6, 0.4), (0.4, 0.4));
        var coverage = f.Surface(outer);
        f.Add("DataCoverage", Surf(coverage), ("optimumDisplayScale", "12000"));
        f.Add("NavigationalSystemOfMarks", Surf(coverage));
        f.Add("DepthArea", Surf(f.Surface([outer], [[hole]])), ("depthRangeMinimumValue", "5"), ("depthRangeMaximumValue", "10"));
        var island = f.Surface(-hole);
        if (landIsland) f.Add("LandArea", Surf(island));
        else f.Add("DepthArea", Surf(island), ("depthRangeMinimumValue", "0"), ("depthRangeMaximumValue", "5"));
        return f;
    }
}
