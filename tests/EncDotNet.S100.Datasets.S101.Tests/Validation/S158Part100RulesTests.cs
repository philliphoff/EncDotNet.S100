using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:100 Ed 1.0.0 check in
/// <see cref="S158Part100Rules"/>: each test adds one fault to a clean cell
/// (<see cref="S101Fixture.Clean"/>), writes it with
/// <see cref="S101DocumentWriter"/>, reads it back and runs the rule. The
/// rekeyed former <c>S101-R-*</c> rules are also covered by
/// <see cref="S101ValidationTests"/>.
/// </summary>
public sealed class S158Part100RulesTests
{
    // ── Catalogue wiring ────────────────────────────────────────────────

    [Fact]
    public void EveryRuleIsKeyedToTheCatalogue()
    {
        foreach (var rule in S158Part100Rules.Default.Rules)
        {
            Assert.StartsWith("S158-100-", rule.RuleId);
            var checkId = rule.RuleId["S158-100-".Length..];
            var check = S158Part100Checks.Get(checkId);
            Assert.True(S158Part100Checks.AppliesToS101(check), checkId);
            Assert.Equal("S-158:100", rule.SourceCheck?.Standard);
            Assert.Equal(checkId, rule.SourceCheck?.CheckId);
            Assert.StartsWith("S-100 Part ", rule.SourceCheck!.Clause);
            Assert.Equal(S158CheckRule.SeverityOf(check.Classification), rule.DefaultSeverity);
        }
    }

    [Fact]
    public void EveryApplicableCriticalCheckIsImplementedCoveredOrListed()
    {
        var applicable = S158Part100Checks.ForS101
            .Where(c => c.Classification == S158CheckClassification.CriticalError && !c.Parts.Contains("17"))
            .Select(c => c.CheckId)
            .ToHashSet();
        var implemented = S158Part100Rules.Default.Rules.Select(r => r.SourceCheck!.CheckId).ToHashSet();
        var covered = S158Part100Rules.CoveredBy.Keys.ToHashSet();
        var listed = S158Part100Rules.NotImplemented.Keys.ToHashSet();

        Assert.Equal(127, applicable.Count);
        Assert.Equal(64, implemented.Count);
        Assert.Subset(applicable, implemented);
        Assert.All(S158Part100Rules.CoveredBy.Values, id => Assert.Contains(id, implemented));
        Assert.Empty(implemented.Intersect(covered));
        Assert.Empty(implemented.Intersect(listed));
        Assert.Empty(covered.Intersect(listed));
        Assert.Equal(applicable.Order(), implemented.Union(covered).Union(listed).Order());
    }

    [Fact]
    public void CleanCellHasNoFindings()
    {
        foreach (var decoder in new[] { false, true })
        {
            var findings = S158Part100Rules.Default.Rules.SelectMany(r => Clean().Run(r, decoder)).ToList();
            Assert.True(findings.Count == 0, string.Join("\n", findings.Select(f => $"{f.RuleId}: {f.Message}")));
        }
    }

    // ── Part 5 and 5a ───────────────────────────────────────────────────

    [Fact]
    public void Check0001_ElementsAreInTheCatalogue()
    {
        var f = Clean();
        f.Add("NotAFeatureType", Pt(f.Point(0.5, 0.5)));
        f.Add("Landmark", Pt(f.Point(0.6, 0.6)), ("notAnAttribute", "1"));
        Assert.Equal(2, f.Run(S158Part100Rules.ElementsInCatalogue, withCatalogue: true).Count);
        Assert.Empty(f.Run(S158Part100Rules.ElementsInCatalogue)); // no decoder: skipped
    }

    [Fact]
    public void Check0003_PrimitiveIsPermitted()
    {
        var f = Clean();
        f.Add("DepthArea", Pt(f.Point(0.5, 0.5)));
        f.Add("Landmark", Pt(f.Point(0.6, 0.6)));
        Assert.Single(f.Run(S158Part100Rules.PermittedPrimitive, withCatalogue: true));
    }

    [Fact]
    public void Check0004_MultiplicityIsRespected()
    {
        var f = Clean();
        f.Add("Landmark", [Pt(f.Point(0.5, 0.5))], Attr.Simple("visualProminence", "1"), Attr.Simple("visualProminence", "2"));
        f.Add("Landmark", Pt(f.Point(0.6, 0.6)), ("categoryOfWreck", "1"));
        Assert.Equal(2, f.Run(S158Part100Rules.AttributeBindings, withCatalogue: true).Count);
    }

    [Fact]
    public void Check0005_ValuesAreListed()
    {
        var f = Clean();
        f.Add("Landmark", Pt(f.Point(0.5, 0.5)), ("categoryOfLandmark", "999"));
        f.Add("Landmark", Pt(f.Point(0.6, 0.6)), ("categoryOfLandmark", "1"));
        var finding = Assert.Single(f.Run(S158Part100Rules.ListedValues, withCatalogue: true));
        Assert.Equal("Landmark", finding.FeatureType);
        Assert.Equal("categoryOfLandmark", finding.Attribute);
    }

    [Theory]
    [InlineData("depthRangeMinimumValue", "abc", 1)]
    [InlineData("depthRangeMinimumValue", "4.5", 0)]
    [InlineData("inTheWater", "2", 1)]
    [InlineData("inTheWater", "1", 0)]
    public void Check0006_ValuesHaveTheirTypesFormat(string attribute, string value, int expected)
    {
        var f = Clean();
        f.Add(attribute == "inTheWater" ? "Building" : "DepthArea", attribute == "inTheWater" ? Pt(f.Point(0.5, 0.5)) : Surf(f.CoverageSurface), (attribute, value));
        Assert.Equal(expected, f.Run(S158Part100Rules.ValueFormats, withCatalogue: true).Count);
    }

    [Fact]
    public void Check0007And0008_AssociationsAreNotToSelfOrRepeated()
    {
        var f = Clean();
        var light = f.Add("LightAllAround", Pt(f.Point(0.5, 0.5)));
        var landmark = f.Add("Landmark", Pt(f.Point(0.5, 0.5)));
        f.Associate(light, light, "StructureEquipment", "theStructure");
        f.Associate(light, landmark, "StructureEquipment", "theStructure");
        f.Associate(light, landmark, "StructureEquipment", "theStructure");
        Assert.Single(f.Run(S158Part100Rules.NoSelfAssociation));
        Assert.Single(f.Run(S158Part100Rules.NoRepeatedAssociation));
    }

    [Fact]
    public void Check0010_ReferencesResolve()
    {
        var f = Clean();
        var light = f.Add("LightAllAround", Pt(f.Point(0.5, 0.5)));
        f.Add("Landmark", Pt(9999));
        light.RawAssociations.Add(new S101FeatureAssociation(1, 8888, 1, S101UpdateInstruction.Insert));
        light.RawInformationAssociations.Add(new S101InformationAssociation(1, 7777, 1, S101UpdateInstruction.Insert));
        f.CatalogueEntry("FACS", 1, "StructureEquipment");
        f.CatalogueEntry("IACS", 1, "AdditionalInformation");
        f.CatalogueEntry("ARCS", 1, "theStructure");
        Assert.Equal(3, f.Run(S158Part100Rules.ReferencesResolve).Count);
    }

    [Fact]
    public void Check0012_AssociationsAreBound()
    {
        var f = Clean();
        var light = f.Add("LightAllAround", Pt(f.Point(0.5, 0.5)));
        var landmark = f.Add("Landmark", Pt(f.Point(0.5, 0.5)));
        f.Associate(light, landmark, "StructureEquipment", "theStructure");
        f.Associate(landmark, f.DepthArea, "StructureEquipment", "theEquipment");
        var finding = Assert.Single(f.Run(S158Part100Rules.AssociationBindings, withCatalogue: true));
        Assert.Equal(landmark.FoidKey, finding.RelatedFeatureId);
    }

    // ── Part 7 ──────────────────────────────────────────────────────────

    [Fact]
    public void Check0019_CurveHasASegment()
    {
        var f = Clean();
        f.Add("Coastline", Crv(f.RawCurve([])));
        Assert.Single(f.Run(S158Part100Rules.CurveHasSegment));
    }

    [Fact]
    public void Check0021_RingsDoNotSelfIntersect()
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Surface(f.Curve((0.2, 0.2), (0.4, 0.4), (0.4, 0.2), (0.2, 0.4), (0.2, 0.2)))));
        Assert.Single(f.Run(S158Part100Rules.RingsDoNotSelfIntersect));
    }

    [Fact]
    public void Check0030_SpatialRecordsAreUsed()
    {
        var f = Clean();
        f.Point(0.5, 0.5);
        var finding = Assert.Single(f.Run(S158Part100Rules.SpatialRecordsUsed));
        Assert.StartsWith("point:", finding.RelatedFeatureId);
    }

    [Fact]
    public void Check0031And0033_FeaturesDontMixPrimitives()
    {
        var f = Clean();
        f.Add("Coastline", [Crv(f.Curve((0.1, 0.1), (0.2, 0.2))), Pt(f.Point(0.5, 0.5))]);
        f.Add("LandArea", [Surf(f.Square(0.2, 0.2, 0.3, 0.3, clockwise: true)), Pt(f.Point(0.6, 0.6))]);
        Assert.Single(f.Run(S158Part100Rules.CurveFeaturesOnlyCurves));
        Assert.Single(f.Run(S158Part100Rules.SurfaceFeaturesOnlySurfaces));
    }

    [Fact]
    public void Check0032_SpatialAssociationsReferenceGeometry()
    {
        var f = Clean();
        f.Add("Landmark", new S101SpatialAssociation(150, 1, 1));
        Assert.Single(f.Run(S158Part100Rules.SpatialRecordNames));
    }

    [Fact]
    public void Check0034And0147_InteriorRingsTouchAtOnePointAtMost()
    {
        var f = Clean();
        var shell = f.Curve((0.2, 0.2), (0.6, 0.2), (0.6, 0.6), (0.2, 0.6), (0.2, 0.2));
        var hole = f.Curve((0.3, 0.2), (0.3, 0.3), (0.5, 0.3), (0.5, 0.2), (0.3, 0.2)); // shares part of the west edge
        f.Add("LandArea", Surf(f.Surface([shell], [[hole]])));
        Assert.Single(f.Run(S158Part100Rules.ExteriorTouchesInteriorOnce));
        Assert.Single(f.Run(S158Part100Rules.InteriorTouchesOnce));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check0036_ExteriorRingsRunClockwise(bool clockwise, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.2, 0.2, 0.4, 0.4, clockwise)));
        Assert.Equal(expected, f.Run(S158Part100Rules.ExteriorClockwise).Count);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void Check0037_InteriorRingsRunAnticlockwise(bool clockwise, int expected)
    {
        var f = Clean();
        var shell = f.Curve((0.2, 0.2), (0.6, 0.2), (0.6, 0.6), (0.2, 0.6), (0.2, 0.2));
        var hole = clockwise
            ? f.Curve((0.3, 0.3), (0.4, 0.3), (0.4, 0.4), (0.3, 0.4), (0.3, 0.3))
            : f.Curve((0.3, 0.3), (0.3, 0.4), (0.4, 0.4), (0.4, 0.3), (0.3, 0.3));
        f.Add("LandArea", Surf(f.Surface([shell], [[hole]])));
        Assert.Equal(expected, f.Run(S158Part100Rules.InteriorAnticlockwise).Count);
    }

    [Fact]
    public void Check0040And0146_ExteriorAndInteriorAreTheRightWayRound()
    {
        var f = Clean();
        var shell = f.Curve((0.3, 0.3), (0.4, 0.3), (0.4, 0.4), (0.3, 0.4), (0.3, 0.3));
        var hole = f.Curve((0.2, 0.2), (0.2, 0.6), (0.6, 0.6), (0.6, 0.2), (0.2, 0.2));
        f.Add("LandArea", Surf(f.Surface([shell], [[hole]])));
        Assert.Single(f.Run(S158Part100Rules.ExteriorNotInsideInterior));
        Assert.Single(f.Run(S158Part100Rules.InteriorInsideExterior));
    }

    [Fact]
    public void Check0042_CurvesDoNotSelfIntersect()
    {
        var f = Clean();
        f.Add("Coastline", Crv(f.Curve((0.2, 0.2), (0.4, 0.4), (0.4, 0.2), (0.2, 0.4))));
        Assert.Single(f.Run(S158Part100Rules.CurvesDoNotSelfIntersect));
    }

    [Fact]
    public void Check0044And0058_CurvesHaveBeginAndEndPoints()
    {
        var f = Clean();
        f.Add("Coastline", Crv(f.RawCurve([], (0.2, 0.2), (0.3, 0.3))));
        f.Add("Coastline", Crv(f.RawCurve([new(110, f.Point(0.4, 0.4), 1)], (0.4, 0.4), (0.5, 0.5))));
        Assert.Single(f.Run(S158Part100Rules.CurveHasPointAssociations));
        Assert.Single(f.Run(S158Part100Rules.CurveBeginAndEnd));
    }

    [Fact]
    public void Check0045_SegmentsDontRepeatVertices()
    {
        var f = Clean();
        f.Add("Coastline", Crv(f.Curve((0.2, 0.2), (0.3, 0.3), (0.3, 0.3), (0.4, 0.2))));
        Assert.Single(f.Run(S158Part100Rules.NoRepeatedVertices));
    }

    [Fact]
    public void Check0046_ClosedCurvesHaveThreeVertices()
    {
        var f = Clean();
        f.Add("Coastline", Crv(f.Curve((0.2, 0.2), (0.3, 0.3), (0.2, 0.2))));
        Assert.Single(f.Run(S158Part100Rules.ClosedCurveVertices));
    }

    [Fact]
    public void Check0059_FeatureUsesEachCurveOnce()
    {
        var f = Clean();
        var curve = f.Curve((0.2, 0.2), (0.3, 0.3));
        f.Add("Coastline", [Crv(curve), Crv(curve, reverse: true)]);
        Assert.Single(f.Run(S158Part100Rules.CurveUsedOncePerFeature));
    }

    // ── Part 10a ────────────────────────────────────────────────────────

    [Fact]
    public void Check0055_RecordsHaveContent()
    {
        var f = Clean();
        f.Add("Landmark", []);
        f.Information("NauticalInformation");
        Assert.Equal(2, f.Run(S158Part100Rules.RecordsNotEmpty).Count);
    }

    [Fact]
    public void Check0056And0057_SharedFoids()
    {
        var f = Clean();
        var a = f.Add("Landmark", Pt(f.Point(0.5, 0.5)));
        var b = f.Add("Building", Pt(f.Point(0.6, 0.6)));
        b.Fidn = a.Fidn;
        Assert.Single(f.Run(S158Part100Rules.SharedFoidSameContent));
        Assert.Single(f.Run(S158Part100Rules.SharedFoidSamePrimitive));
    }

    [Fact]
    public void Check0061_InsertedRecordsHaveVersionOne()
    {
        var f = Clean();
        f.Add("Landmark", Pt(f.Point(0.5, 0.5))).Version = 2;
        Assert.Single(f.Run(S158Part100Rules.InsertedRecordVersionOne));
        f.ApplicationProfile = "2";
        Assert.Empty(f.Run(S158Part100Rules.InsertedRecordVersionOne));
    }

    [Fact]
    public void Check0071_AttributeIndicesRunFromOne()
    {
        var f = Clean();
        f.CatalogueEntry("ATCS", 77, "visualProminence");
        f.Add("Landmark", Pt(f.Point(0.5, 0.5))).RawAttributes =
        [
            new(77, 1, "1", 0, S101UpdateInstruction.Insert),
            new(77, 1, "2", 0, S101UpdateInstruction.Insert),
        ];
        Assert.Single(f.Run(S158Part100Rules.AttributeIndicesSequence));
    }

    [Fact]
    public void Check0073_ParentIndicesPointAtARow()
    {
        var f = Clean();
        f.CatalogueEntry("ATCS", 77, "featureName");
        f.Add("Landmark", Pt(f.Point(0.5, 0.5))).RawAttributes = [new(77, 1, "", 1, S101UpdateInstruction.Insert)];
        Assert.Single(f.Run(S158Part100Rules.ParentIndicesValid));
    }

    [Fact]
    public void Check0074_0080_0153_InsertedRecordsInsertEverything()
    {
        var f = Clean();
        f.CatalogueEntry("ATCS", 77, "visualProminence");
        var landmark = f.Add("Landmark", Pt(f.Point(0.5, 0.5)));
        landmark.RawAttributes = [new(77, 1, "1", 0, S101UpdateInstruction.None)];
        var light = f.Add("LightAllAround", Pt(f.Point(0.5, 0.5)));
        f.Associate(light, landmark, "StructureEquipment", "theStructure");
        f.AssociateInformation(light, f.Information("NauticalInformation", Attr.Simple("information", "x")), "AdditionalInformation", "providesInformation");
        light.AssociationInstruction = S101UpdateInstruction.Modify;
        Assert.Single(f.Run(S158Part100Rules.AttributeInstructionsInsert));
        Assert.Single(f.Run(S158Part100Rules.InformationAssociationInstructionsInsert));
        Assert.Single(f.Run(S158Part100Rules.FeatureAssociationInstructionsInsert));
    }

    [Fact]
    public void Check0075_RecordIdsInRange()
    {
        var f = Clean();
        f.Add("Landmark", Pt(f.Point(0.5, 0.5))).RecordId = 0;
        Assert.Single(f.Run(S158Part100Rules.RecordIdsInRange));
    }

    [Fact]
    public void Check0076_0077_0078_InformationAssociations()
    {
        var f = Clean();
        var info = f.Information("NauticalInformation", Attr.Simple("information", "x"));
        var landmark = f.Add("Landmark", Pt(f.Point(0.5, 0.5)));
        f.AssociateInformation(landmark, info, "AdditionalInformation", "providesInformation");
        f.AssociateInformation(landmark, info, "AdditionalInformation", "providesInformation");
        landmark.RawInformationAssociations.Add(new S101InformationAssociation(90, info, 91, S101UpdateInstruction.Insert));
        Assert.Single(f.Run(S158Part100Rules.InformationAssociationsUnique));
        Assert.Single(f.Run(S158Part100Rules.InformationAssociationCodesDeclared));
        Assert.Single(f.Run(S158Part100Rules.InformationRoleCodesDeclared));
    }

    public static TheoryData<string, string> CatalogueFields() => new()
    {
        { "ATCS", "100_0092" }, { "ITCS", "100_0095" }, { "FTCS", "100_0098" },
        { "IACS", "100_0101" }, { "FACS", "100_0104" }, { "ARCS", "100_0107" },
    };

    [Theory]
    [MemberData(nameof(CatalogueFields))]
    public void Check0092To0107_CatalogueNamesAreUnique(string field, string checkId)
    {
        var f = Clean();
        f.CatalogueEntry(field, 90, "SameName");
        f.CatalogueEntry(field, 91, "SameName");
        Assert.Single(f.Run(Rule(checkId)));
    }

    [Theory]
    [InlineData("ATCS", "100_0094")]
    [InlineData("ITCS", "100_0097")]
    [InlineData("FTCS", "100_0100")]
    [InlineData("IACS", "100_0103")]
    [InlineData("FACS", "100_0106")]
    [InlineData("ARCS", "100_0109")]
    public void Check0094To0109_CatalogueNamesAreDefined(string field, string checkId)
    {
        var f = Clean();
        f.CatalogueEntry(field, 90, "NotInTheCatalogue");
        Assert.Single(f.Run(Rule(checkId), withCatalogue: true));
    }

    [Fact]
    public void Check0117_InformationTypeCodesAreDeclared()
    {
        var f = Clean();
        f.Information("NauticalInformation", Attr.Simple("information", "x"));
        var doc = f.Build();
        var view = S101DatasetView.From(new S101Document
        {
            Identification = doc.Identification,
            StructureInfo = doc.StructureInfo,
            FeatureTypeCatalogue = doc.FeatureTypeCatalogue,
            AttributeTypeCatalogue = doc.AttributeTypeCatalogue,
            InformationTypeCatalogue = new Dictionary<ushort, string>(),
            InformationAssociationCatalogue = doc.InformationAssociationCatalogue,
            FeatureAssociationCatalogue = doc.FeatureAssociationCatalogue,
            RoleCatalogue = doc.RoleCatalogue,
            Points = doc.Points,
            CurveSegments = doc.CurveSegments,
            CompositeCurves = doc.CompositeCurves,
            Surfaces = doc.Surfaces,
            Features = doc.Features,
            InformationTypes = doc.InformationTypes,
        }, decoder: null);
        Assert.Single(S158Part100Rules.InformationTypeCodesDeclared.Evaluate(view, new ValidationContext()));
    }

    [Fact]
    public void Check0139And0140_CurvesHaveOneBeginAndOneEnd()
    {
        var f = Clean();
        var a = f.Point(0.2, 0.2);
        var b = f.Point(0.3, 0.3);
        f.Add("Coastline", Crv(f.RawCurve([new(110, a, 1), new(110, b, 1), new(110, b, 2)], (0.2, 0.2), (0.3, 0.3))));
        f.Add("Coastline", Crv(f.RawCurve([new(110, a, 1), new(110, a, 2), new(110, b, 2)], (0.2, 0.2), (0.3, 0.3))));
        Assert.Single(f.Run(S158Part100Rules.OneBeginPoint));
        Assert.Single(f.Run(S158Part100Rules.OneEndPoint));
    }

    [Fact]
    public void Check0145_SurfaceHasOneExterior()
    {
        var f = Clean();
        var a = f.Curve((0.2, 0.2), (0.3, 0.2), (0.3, 0.3), (0.2, 0.3), (0.2, 0.2));
        var b = f.Curve((0.5, 0.5), (0.6, 0.5), (0.6, 0.6), (0.5, 0.6), (0.5, 0.5));
        f.Add("LandArea", Surf(f.Surface(a, b)));
        f.Add("LandArea", Surf(f.Surface([], [[a]])));
        Assert.Equal(2, f.Run(S158Part100Rules.OneExteriorRing).Count);
    }

    [Fact]
    public void Check0148_InteriorRingsDontNest()
    {
        var f = Clean();
        var shell = f.Curve((0.1, 0.1), (0.9, 0.1), (0.9, 0.9), (0.1, 0.9), (0.1, 0.1));
        var outer = f.Curve((0.2, 0.2), (0.2, 0.8), (0.8, 0.8), (0.8, 0.2), (0.2, 0.2));
        var inner = f.Curve((0.3, 0.3), (0.3, 0.4), (0.4, 0.4), (0.4, 0.3), (0.3, 0.3));
        f.Add("LandArea", Surf(f.Surface([shell], [[outer], [inner]])));
        Assert.Single(f.Run(S158Part100Rules.InteriorNotInsideInterior));
    }

    [Fact]
    public void Check0151And0152_FeatureAssociationCodesAreDeclared()
    {
        var f = Clean();
        var light = f.Add("LightAllAround", Pt(f.Point(0.5, 0.5)));
        var landmark = f.Add("Landmark", Pt(f.Point(0.5, 0.5)));
        light.RawAssociations.Add(new S101FeatureAssociation(90, landmark.RecordId, 91, S101UpdateInstruction.Insert));
        Assert.Single(f.Run(S158Part100Rules.FeatureAssociationCodesDeclared));
        Assert.Single(f.Run(S158Part100Rules.FeatureRoleCodesDeclared));
    }

    private static IValidationRule<S101DatasetView> Rule(string checkId)
        => S158Part100Rules.Default.Rules.Single(r => r.RuleId == $"S158-100-{checkId}");
}
