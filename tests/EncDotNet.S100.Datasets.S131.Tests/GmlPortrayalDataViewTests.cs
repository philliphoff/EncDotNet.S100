using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.Datasets.S131.Tests;

/// <summary>
/// Tests for <see cref="GmlPortrayalDataView"/> over a synthetic S-131 dataset
/// (<c>tests/datasets/PortrayalDataView/s131_portrayal_data_view.gml</c>):
/// handles, Part 13 attribute paths, associations resolved through the
/// feature catalogue (S-100 Part 10b §10b-11.4.1), and spatial records keyed
/// by shared geometry instances (Part 10b §10b-10.1.4).
/// </summary>
public class GmlPortrayalDataViewTests
{
    private const int B1 = 0;
    private const int B2 = 1;
    private const int P1 = 2;
    private const int Info1 = 3;
    private const int Q1 = 4;

    private static readonly Lazy<FeatureCatalogue> Catalogue = new(() =>
    {
        using var stream = Specification.TryOpenFeatureCatalogue("S-131")
            ?? throw new InvalidOperationException("S-131 FC not bundled.");
        return FeatureCatalogueReader.Read(stream);
    });

    private static GmlPortrayalDataView CreateView(IAssociationBindingResolver? bindings = null)
    {
        var dataset = S131Dataset.Open(Path.Combine(AppContext.BaseDirectory, "TestData", "PortrayalDataView", "s131_portrayal_data_view.gml"));
        return new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes, bindings ?? Catalogue.Value);
    }

    [Fact]
    public void Handles_AreDense_FeaturesFirst()
    {
        var view = CreateView();

        Assert.Equal([B1, B2, P1], view.FeatureHandles.ToArray());
        Assert.Equal([Info1, Q1], view.InformationHandles.ToArray());
        Assert.True(view.IsFeature(P1));
        Assert.False(view.IsFeature(Info1));
        Assert.Equal("Berth", view.GetCode(B1));
        Assert.Equal("SpatialQuality", view.GetCode(Q1));
        Assert.Equal("p1", view.GetExternalId(P1));
        Assert.True(view.TryGetHandle("info1", out var handle));
        Assert.Equal(Info1, handle);
        Assert.False(view.TryGetHandle("missing", out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => view.GetCode(5));
        Assert.Throws<ArgumentOutOfRangeException>(() => view.GetCode(-1));
    }

    [Fact]
    public void SimpleAttribute_ReturnsEveryValue()
    {
        var view = CreateView();

        Assert.Equal(["1", "7"], view.GetSimpleAttribute(B1, null, "status"));
        Assert.Empty(view.GetSimpleAttribute(B2, null, "status"));
    }

    [Fact]
    public void AttributePath_SelectsComplexInstance()
    {
        // Part 13 §13-8.2.1: "code:index" steps, 1-based.
        var view = CreateView();

        Assert.Equal(2, view.GetComplexAttributeCount(B1, null, "featureName"));
        Assert.Equal(["North Berth"], view.GetSimpleAttribute(B1, "featureName:1", "name"));
        Assert.Equal(["fra"], view.GetSimpleAttribute(B1, "featureName:2", "language"));
        Assert.Empty(view.GetSimpleAttribute(B1, "featureName:3", "name"));
        Assert.Equal(["--04-01"], view.GetSimpleAttribute(B1, "periodicDateRange:1;dateRange:1", "dateStart"));
        Assert.Equal(["Pilot required"], view.GetSimpleAttribute(Info1, "information:1", "text"));
    }

    [Fact]
    public void Associations_ResolveCodeFromCatalogue_AndSkipDanglingTargets()
    {
        var view = CreateView();

        var associations = view.GetAssociations(B1);

        Assert.Equal(2, associations.Count);
        Assert.Contains(new PortrayalAssociation(PortrayalAssociationKind.Information, "AdditionalInformation", "theInformation", Info1), associations);
        Assert.Contains(new PortrayalAssociation(PortrayalAssociationKind.Feature, "StructureEquipment", "theComponent", P1), associations);
    }

    [Fact]
    public void Associations_WithoutCatalogue_LeaveRoleOnlyCodeUnresolved()
    {
        var dataset = S131Dataset.Open(Path.Combine(AppContext.BaseDirectory, "TestData", "PortrayalDataView", "s131_portrayal_data_view.gml"));
        var view = new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes);

        var information = Assert.Single(view.GetAssociations(B1), a => a.Target == Info1);

        Assert.Null(information.AssociationCode);
    }

    [Fact]
    public void SharedSurface_IsOneSpatialUsedByBothFeatures()
    {
        var view = CreateView();

        var first = Assert.Single(view.GetSpatialAssociations(B1));
        var second = Assert.Single(view.GetSpatialAssociations(B2));

        Assert.Equal(first.Spatial, second.Spatial);
        Assert.Equal(SpatialType.Surface, first.Spatial.Type);
        Assert.Equal([B1, B2], view.GetFeaturesUsingSpatial(first.Spatial).ToArray());
        Assert.Same(view.GetSpatial(first.Spatial), view.GetSpatial(second.Spatial));
    }

    [Fact]
    public void SharedSurface_HasRingCurvesWithEndPoints()
    {
        var view = CreateView();
        var spatial = Assert.Single(view.GetSpatialAssociations(B2)).Spatial;

        var surface = Assert.IsType<SpatialSurface>(view.GetSpatial(spatial));
        var exterior = Assert.IsType<SpatialCurve>(view.GetSpatial(Assert.NotNull(surface.ExteriorRing).Spatial));
        var interior = Assert.IsType<SpatialCurve>(view.GetSpatial(Assert.Single(surface.InteriorRings).Spatial));

        // 5 exterior positions: the start and end points are separate records,
        // the 3 in between are control points (Part 3 curve, S-100 Part 10b).
        Assert.Equal(3, exterior.ControlPoints.Count);
        Assert.Equal(new GeoPosition(44.61, -63.55), exterior.ControlPoints[0]);
        var start = Assert.IsType<SpatialPoint>(view.GetSpatial(Assert.NotNull(exterior.StartPoint)));
        Assert.Equal(new GeoPosition(44.61, -63.59), start.Position);
        Assert.Equal(2, interior.ControlPoints.Count);

        // A ring is used by the features of its surface; end points by none.
        Assert.Equal([B1, B2], view.GetFeaturesUsingSpatial(exterior.Id).ToArray());
        Assert.True(view.GetFeaturesUsingSpatial(start.Id).IsEmpty);
    }

    [Fact]
    public void Point_CarriesScaleRangeMaskAndQualityAssociation()
    {
        var view = CreateView();

        var association = Assert.Single(view.GetSpatialAssociations(P1));
        Assert.Equal(SpatialType.Point, association.Spatial.Type);
        Assert.Equal(SpatialOrientation.Forward, association.Orientation);
        Assert.Equal(90000, association.ScaleMinimum);
        Assert.Equal(5000, association.ScaleMaximum);

        var point = Assert.IsType<SpatialPoint>(view.GetSpatial(association.Spatial));
        Assert.Equal(new GeoPosition(44.6475, -63.5713), point.Position);
        var quality = Assert.Single(point.InformationAssociations);
        Assert.Equal(new PortrayalAssociation(PortrayalAssociationKind.Information, "SpatialAssociation", "theQualityInformation", Q1), quality);

        var surface = Assert.Single(view.GetSpatialAssociations(B1)).Spatial;
        Assert.Equal([new SpatialMask(surface, SpatialMaskKind.SuppressPortrayal)], view.GetMasks(P1));
        Assert.Empty(view.GetMasks(B1));
    }

    [Fact]
    public void UnknownSpatial_ReturnsNothing()
    {
        var view = CreateView();

        Assert.Null(view.GetSpatial(new SpatialId(SpatialType.Point, 9999)));
        Assert.True(view.GetFeaturesUsingSpatial(new SpatialId(SpatialType.Point, 9999)).IsEmpty);
    }

    [Fact]
    public void FeatureCatalogue_ResolvesRoleThroughSupertypeBinding()
    {
        // S-131 FC 2.0.0 binds theInformation → AdditionalInformation on the
        // abstract FeatureType that Berth inherits.
        var catalogue = Catalogue.Value;

        Assert.Equal("AdditionalInformation", catalogue.ResolveAssociationCode("Berth", "theInformation", "NauticalInformation"));
        Assert.Equal("SpatialAssociation", catalogue.ResolveAssociationCode(null, "theQualityInformation", "SpatialQuality"));
        Assert.Null(catalogue.ResolveAssociationCode("Berth", "noSuchRole", null));
    }
}
