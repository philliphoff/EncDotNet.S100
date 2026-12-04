using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Warning check on the
/// general encoding rules (S-101 PS §4.8, DCEG §2–§4) in
/// <see cref="S101DatasetRules"/> (issue #1826).
/// </summary>
public sealed class S158Part101GeneralWarningsTests
{
    private static readonly string[] Checks =
    [
        "101_0011", "101_0012", "101_0013", "101_1003", "101_1006", "101_1007", "101_1009", "101_1032", "101_1034",
        "101_1035", "101_1041", "101_1044", "101_1045", "101_1053", "101_1068", "101_1070", "101_1074", "101_1078",
        "101_1080", "101_1100", "101_1107",
    ];

    // Warning checks of PS §4.8 and DCEG §2–§4 that the reader can't support
    // yet: 101_0017 needs the MASK field of feature records.
    private static readonly string[] Pending = ["101_0017"];

    [Fact]
    public void EveryGeneralWarningCheckIsImplementedOrPending()
    {
        var rules = S101DatasetRules.Default.Rules.ToDictionary(r => r.RuleId);
        foreach (var check in Checks)
        {
            Assert.True(rules.TryGetValue($"S158-101-{check}", out var rule), check);
            Assert.Equal(S158CheckClassification.Warning, S158Part101Checks.All.Single(c => c.CheckId == check).Classification);
            Assert.Equal(ValidationSeverity.Warning, rule.DefaultSeverity);
        }
        Assert.All(Pending, check => Assert.False(rules.ContainsKey($"S158-101-{check}")));
    }

    [Fact]
    public void CleanCellHasNoGeneralWarnings()
    {
        var f = Clean();
        f.Add("Landmark", Pt(f.Point(0.5, 0.5)), ("categoryOfLandmark", "17"), ("scaleMinimum", "21999"));
        f.Add("DepthContour", Crv(f.Curve((0.2, 0.2), (0.2, 0.4))), ("valueOfDepthContour", "5"));
        f.Add("DepthContour", Crv(f.Curve((0.3, 0.2), (0.3, 0.4))), ("valueOfDepthContour", "5"));

        var rules = S101DatasetRules.Default.Rules.Where(r => Checks.Contains(r.SourceCheck?.CheckId)).ToList();
        Assert.Equal(Checks.Length, rules.Count);
        var findings = rules.SelectMany(r => f.Run(r, withCatalogue: true)).ToList();
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(x => $"{x.RuleId}: {x.Message}")));
    }

    // ── S-101 PS §4.8: geometry shared between features ─────────────────

    [Theory]
    [InlineData("DepthContour", true, 1)]
    [InlineData("DepthContour", false, 0)]
    [InlineData("CableSubmarine", true, 0)]
    public void Check0011_CurveNotOnSameType(string type, bool shared, int expected)
    {
        var f = Clean();
        var curve = f.Curve((0.2, 0.2), (0.2, 0.4));
        f.Add(type, Crv(curve), ("valueOfDepthContour", "5"));
        f.Add(type, Crv(shared ? curve : f.Curve((0.3, 0.2), (0.3, 0.4))), ("valueOfDepthContour", "10"));
        var findings = f.Run(S101DatasetRules.CurveNotOnSameType);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Warning, x.Severity));
    }

    [Fact]
    public void Check0011_LineWorkAlongAnotherCurveCounts()
    {
        var f = Clean();
        f.Add("DepthContour", Crv(f.Curve((0.2, 0.2), (0.2, 0.4))), ("valueOfDepthContour", "5"));
        f.Add("DepthContour", Crv(f.Curve((0.2, 0.25), (0.2, 0.35))), ("valueOfDepthContour", "10"));
        Assert.Single(f.Run(S101DatasetRules.CurveNotOnSameType));
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("2", 0)]
    public void Check0012_CurveNotOnSameAttributes(string category, int expected)
    {
        var f = Clean();
        var curve = f.Curve((0.2, 0.2), (0.2, 0.4));
        f.Add("CableSubmarine", Crv(curve), ("categoryOfCable", "1"));
        f.Add("CableSubmarine", Crv(curve), ("categoryOfCable", category));
        Assert.Equal(expected, f.Run(S101DatasetRules.CurveNotOnSameAttributes).Count);
    }

    [Theory]
    [InlineData("1", "20200101", 1)]
    [InlineData("2", "20200101", 0)]
    [InlineData("1", "20210101", 1)]
    public void Check0013_CurveNotOnSameSurface(string condition, string reported, int expected)
    {
        var f = Clean();
        var boundary = f.Curve((0.2, 0.2), (0.3, 0.2), (0.3, 0.3), (0.2, 0.3), (0.2, 0.2));
        f.Add("Dyke", Surf(f.Surface(boundary)), ("condition", "1"), ("reportedDate", "20200101"));
        f.Add("Dyke", Crv(boundary), ("condition", condition), ("reportedDate", reported));
        Assert.Equal(expected, f.Run(S101DatasetRules.CurveNotOnSameSurface).Count);
    }

    // ── S-101 DCEG §2.3 and §2.4: geometry and attributes ───────────────

    [Theory]
    [InlineData(0.00001, 1)]
    [InlineData(0.0001, 0)]
    public void Check1003_ControlPointsNotTooDense(double step, int expected)
    {
        // 1:12,000 allows 3.6 m: 0.00001° of latitude is about 1.1 m.
        var f = Clean();
        f.Add("DepthContour", Crv(f.Curve((0.5, 0.5), (0.5 + step, 0.5), (0.5 + (2 * step), 0.5))), ("valueOfDepthContour", "5"));
        Assert.Equal(expected, f.Run(S101DatasetRules.ControlPointsNotTooDense).Count);
    }

    [Theory]
    [InlineData("height", "", 1)]
    [InlineData("height", "12", 0)]
    [InlineData("categoryOfLandmark", "", 0)]
    public void Check1006_OptionalAttributesNotUnknown(string attribute, string value, int expected)
    {
        var f = Clean();
        var attributes = attribute == "categoryOfLandmark"
            ? new[] { Attr.Simple(attribute, value) }
            : [Attr.Simple("categoryOfLandmark", "17"), Attr.Simple(attribute, value)];
        f.Add("Landmark", [Pt(f.Point(0.5, 0.5))], attributes);
        Assert.Equal(expected, f.Run(S101DatasetRules.OptionalAttributesNotUnknown, withCatalogue: true).Count);
    }

    [Fact]
    public void Check1006_AnOptionalComplexWithNothingKnownIsFlagged()
    {
        var f = Clean();
        f.Add("Landmark", [Pt(f.Point(0.5, 0.5))], Attr.Simple("categoryOfLandmark", "17"),
            Attr.Complex("featureName", ("name", "")));
        Assert.Single(f.Run(S101DatasetRules.OptionalAttributesNotUnknown, withCatalogue: true));
        Assert.Empty(f.Run(S101DatasetRules.OptionalAttributesNotUnknown));
    }

    [Fact]
    public void Check1006_AnUnknownDepthOfADangerIsAllowed()
    {
        var f = Clean();
        f.Add("Wreck", [Pt(f.Point(0.5, 0.5))], Attr.Simple("valueOfSounding", ""), Attr.Simple("waterLevelEffect", "3"));
        f.Add("Obstruction", [Pt(f.Point(0.6, 0.6))], Attr.Simple("height", ""), Attr.Simple("waterLevelEffect", "7"));
        Assert.Empty(f.Run(S101DatasetRules.OptionalAttributesNotUnknown, withCatalogue: true));
    }

    [Theory]
    [InlineData("Keep clear", 1)]
    [InlineData("Private", 0)]
    public void Check1007_InformationTextsDiffer(string second, int expected)
    {
        var f = Clean();
        f.Add("Landmark", [Pt(f.Point(0.5, 0.5))], Attr.Simple("categoryOfLandmark", "17"),
            Attr.Complex("information", ("text", "Keep clear")), Attr.Complex("information", ("text", second)));
        Assert.Equal(expected, f.Run(S101DatasetRules.InformationTextsDiffer).Count);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public void Check1009_NauticalInformationNeeded(int users, int expected)
    {
        var f = Clean();
        var info = f.Information("NauticalInformation", Attr.Complex("information", ("text", "Keep clear")));
        for (int i = 0; i < users; i++)
        {
            var landmark = f.Add("Landmark", [Pt(f.Point(0.5, 0.4 + (0.1 * i)))], Attr.Simple("categoryOfLandmark", "17"));
            f.AssociateInformation(landmark, info, "AdditionalInformation", "theInformation");
        }
        Assert.Equal(expected, f.Run(S101DatasetRules.NauticalInformationNeeded, withCatalogue: true).Count);
    }

    // ── S-101 DCEG §2.5.9: scale minimum ────────────────────────────────

    [Theory]
    [InlineData("44999", 1)]
    [InlineData("21999", 0)]
    public void Check1032_EquipmentScaleOfStructure(string equipmentScale, int expected)
    {
        var f = Clean();
        var point = f.Point(0.5, 0.5);
        var structure = f.Add("Landmark", Pt(point), ("categoryOfLandmark", "17"), ("scaleMinimum", "21999"));
        var light = f.Add("LightAllAround", Pt(point), ("scaleMinimum", equipmentScale));
        f.Associate(light, structure, "StructureEquipment", "theStructure");
        Assert.Equal(expected, f.Run(S101DatasetRules.EquipmentScaleOfStructure).Count);
    }

    [Theory]
    [InlineData("AslAggregation", "ArchipelagicSeaLane", "45000", 1)]
    [InlineData("AslAggregation", "ArchipelagicSeaLane", "22000", 0)]
    [InlineData("BridgeAggregation", "Bridge", "45000", 1)]
    public void Check1034_1035_AggregationScaleMinimum(string association, string collectionType, string secondScale, int expected)
    {
        var f = Clean();
        var collection = f.Add(collectionType, []);
        f.Associate(f.Add("SpanFixed", Pt(f.Point(0.5, 0.5)), ("scaleMinimum", "22000")), collection, association, "theCollection");
        f.Associate(f.Add("Pylon", Pt(f.Point(0.5, 0.6)), ("scaleMinimum", secondScale)), collection, association, "theCollection");
        var rule = association == "AslAggregation" ? S101DatasetRules.ArchipelagicSeaLaneScaleMinimum : S101DatasetRules.BridgeScaleMinimum;
        var findings = f.Run(rule);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Warning, x.Severity));
    }

    [Theory]
    [InlineData("22000", 1)]
    [InlineData("6000000", 1)]
    [InlineData("21999", 0)]
    [InlineData("999", 0)]
    public void Check1041_ScaleMinimumFromList(string scale, int expected)
    {
        var f = Clean();
        f.Add("Landmark", Pt(f.Point(0.5, 0.5)), ("categoryOfLandmark", "17"), ("scaleMinimum", scale));
        Assert.Equal(expected, f.Run(S101DatasetRules.ScaleMinimumFromList).Count);
    }

    // ── S-101 DCEG §3: meta features ────────────────────────────────────

    [Theory]
    [InlineData("3", "3", 1)]
    [InlineData("19", "26", 1)]
    [InlineData("12", "3", 0)]
    public void Check1044_IntertidalNotOnMeanSeaLevel(string soundingDatum, string heightDatum, int expected)
    {
        var f = Clean();
        f.Add("SoundingDatum", Surf(f.CoverageSurface), ("verticalDatum", soundingDatum));
        f.Add("VerticalDatumOfData", Surf(f.CoverageSurface), ("verticalDatum", heightDatum));
        f.Add("DepthArea", Surf(f.Square(0.1, 0.1, 0.2, 0.2)), ("depthRangeMinimumValue", "-2"), ("depthRangeMaximumValue", "0"));
        Assert.Equal(expected, f.Run(S101DatasetRules.IntertidalNotOnMeanSeaLevel).Count);
    }

    [Theory]
    [InlineData("5", 1)]
    [InlineData("10", 0)]
    public void Check1045_SpatialQualityAddsToMeta(string uncertainty, int expected)
    {
        var f = Clean();
        f.Add("QualityOfNonBathymetricData", [Surf(f.CoverageSurface)],
            Attr.Complex("horizontalPositionUncertainty", ("uncertaintyFixed", "5")));
        var landmark = f.Add("Landmark", Pt(f.Point(0.5, 0.5)), ("categoryOfLandmark", "17"));
        f.AssociateInformation(landmark, f.Information("SpatialQuality",
            Attr.Complex("spatialAccuracy", Attr.Complex("horizontalPositionUncertainty", ("uncertaintyFixed", uncertainty)))),
            "SpatialAssociation", "theQualityInformation");
        Assert.Equal(expected, f.Run(S101DatasetRules.SpatialQualityAddsToMeta).Count);
    }

    [Theory]
    [InlineData("12000", 1)]
    [InlineData("22000", 0)]
    public void Check1053_DataCoverageNotSplit(string optimum, int expected)
    {
        var f = Clean();
        f.Add("DataCoverage", Surf(f.Square(0, 1, 1, 2)),
            ("maximumDisplayScale", "8000"), ("minimumDisplayScale", "45000"), ("optimumDisplayScale", optimum), ("drawingIndex", "1"));
        Assert.Equal(expected, f.Run(S101DatasetRules.DataCoverageNotSplit).Count);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Check1068_LandOutsideBathymetricQuality(bool surface, int expected)
    {
        var f = Clean();
        f.Add("LandArea", surface ? Surf(f.Square(0.2, 0.2, 0.3, 0.3)) : Pt(f.Point(0.5, 0.5)));
        Assert.Equal(expected, f.Run(S101DatasetRules.LandOutsideBathymetricQuality).Count);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Check1070_UnsurveyedQualityHasData(bool sounding, int expected)
    {
        var f = Clean();
        f.Add("UnsurveyedArea", Surf(f.Square(0.2, 0.2, 0.3, 0.3)));
        if (sounding) f.Add("Sounding", [Multi(f.MultiPoint((0.25, 0.25, 12)))]);
        Assert.Equal(expected, f.Run(S101DatasetRules.UnsurveyedQualityHasData).Count);
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    public void Check1074_BathymetricQualityMinimumDepthPlaced(bool inSweptArea, bool overAnother, int expected)
    {
        var f = Clean(); // the clean cell's QualityOfBathymetricData covers 0–1°
        var square = overAnother ? f.Square(0.2, 0.2, 0.3, 0.3) : f.Square(0.2, 1.2, 0.3, 1.3);
        if (inSweptArea) f.Add("SweptArea", Surf(f.Square(0.1, 1.1, 0.4, 1.4)), ("depthRangeMinimumValue", "10"));
        f.Add("QualityOfBathymetricData", [Surf(square)], [.. QualityOfBathymetry, Attr.Simple("depthRangeMinimumValue", "10")]);
        Assert.Equal(expected, f.Run(S101DatasetRules.BathymetricQualityMinimumDepthPlaced).Count);
    }

    [Theory]
    [InlineData("2", 1, 1)]
    [InlineData("3", 1, 1)]
    [InlineData("2", 2, 0)]
    [InlineData("1", 1, 0)]
    public void Check1078_ChangingQualityHasZoneSequence(string variation, int zones, int expected)
    {
        var f = Clean();
        var attributes = new List<Attr> { Attr.Simple("dataAssessment", "1"), Attr.Simple("categoryOfTemporalVariation", variation) };
        for (int i = 0; i < zones; i++) attributes.Add(Attr.Complex("zoneOfConfidence", ("categoryOfZoneOfConfidenceInData", "2")));
        f.Add("QualityOfBathymetricData", [Surf(f.Square(0.2, 1.2, 0.3, 1.3))], [.. attributes]);
        Assert.Equal(expected, f.Run(S101DatasetRules.ChangingQualityHasZoneSequence).Count);
    }

    [Theory]
    [InlineData("dateStart", "dateEnd", 1)]
    [InlineData("dateEnd", "dateStart", 0)]
    public void Check1080_ZoneSequenceOpenEnded(string firstDate, string lastDate, int expected)
    {
        var f = Clean();
        f.Add("QualityOfBathymetricData", [Surf(f.Square(0.2, 1.2, 0.3, 1.3))],
            Attr.Simple("dataAssessment", "1"),
            Attr.Complex("zoneOfConfidence", Attr.Simple("categoryOfZoneOfConfidenceInData", "2"),
                Attr.Complex("fixedDateRange", (firstDate, "20200101"))),
            Attr.Complex("zoneOfConfidence", Attr.Simple("categoryOfZoneOfConfidenceInData", "4"),
                Attr.Complex("fixedDateRange", (lastDate, "20200101"))));
        Assert.Equal(expected, f.Run(S101DatasetRules.ZoneSequenceOpenEnded).Count);
    }

    [Theory]
    [InlineData("0", "false", 1)]
    [InlineData("0", "true", 0)]
    [InlineData("5", "false", 0)]
    public void Check1100_ZeroSpacingMeansFullCoverage(string distance, string full, int expected)
    {
        var f = Clean();
        f.Add("QualityOfSurvey", Surf(f.CoverageSurface), ("measurementDistanceMaximum", distance), ("fullSeafloorCoverageAchieved", full));
        Assert.Equal(expected, f.Run(S101DatasetRules.ZeroSpacingMeansFullCoverage).Count);
    }

    // ── S-101 DCEG §4: magnetic anomalies ───────────────────────────────

    [Theory]
    [InlineData("2", 1)]
    [InlineData("-2.5", 1)]
    [InlineData("-5", 0)]
    [InlineData("3", 0)]
    public void Check1107_MagneticAnomalyLarge(string value, int expected)
    {
        var f = Clean();
        f.Add("LocalMagneticAnomaly", [Pt(f.Point(0.5, 0.5))],
            Attr.Complex("valueOfLocalMagneticAnomaly", ("magneticAnomalyValue", value)));
        Assert.Equal(expected, f.Run(S101DatasetRules.MagneticAnomalyLarge).Count);
    }
}
