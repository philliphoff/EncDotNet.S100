using System.Collections.ObjectModel;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Datasets.S101.Tests;

/// <summary>
/// Masked curves (the <c>MASK</c> field, S-101 PS §4.8.3) aren't stroked: the
/// host suppresses masked spatial elements when it executes a
/// <c>LineInstruction</c> (S-100 Part 9a §9a-11.2.1). <see cref="S101VectorSource"/>
/// gives a feature with masks the <see cref="Feature.StrokeCurves"/> left to
/// draw, and the <c>SpatialReference</c> resolver leaves masked curves out.
/// </summary>
public sealed class S101MaskPortrayalTests
{
    private const byte RcnmPoint = 110;
    private const byte RcnmCurveSegment = 120;
    private const byte RcnmCompositeCurve = 125;
    private const byte RcnmSurface = 130;
    private const byte Forward = 1;
    private const byte Reverse = 2;
    private const byte UsageExterior = 1;

    // The corners of a 10×10 square, (lat, lon); x = 10 is the data limit.
    private static readonly GeoPosition P1 = new(0, 0);
    private static readonly GeoPosition P2 = new(0, 10);
    private static readonly GeoPosition P3 = new(10, 10);
    private static readonly GeoPosition P4 = new(10, 0);

    [Fact]
    public void DepthArea_CurveTruncatedByTheDataLimit_IsLeftOutOfItsOutline()
    {
        var feature = Feature(Ring(10, 11, 12, 13), Mask(RcnmCurveSegment, 11, S101MaskIndicator.TruncatedByDatasetLimit));

        // The cut edge P2–P3 is gone; the rest joins round the ring's start.
        // Like the outline, the run keeps the node where two curves meet twice.
        var stroke = Assert.Single(feature.StrokeCurves!);
        Assert.Equal([P3, P4, P4, P1, P2], stroke);

        // The fill still covers the whole square.
        Assert.Equal([P1, P2, P2, P3, P3, P4, P4, P1], feature.Coordinates);
    }

    [Fact]
    public void SeabedArea_EveryCurveSuppressed_StrokesNothing()
    {
        var feature = Feature(Ring(14), Mask(RcnmCurveSegment, 14, S101MaskIndicator.SuppressPortrayal));

        Assert.NotNull(feature.StrokeCurves);
        Assert.Empty(feature.StrokeCurves);
        Assert.Equal(5, feature.Coordinates.Count);
    }

    [Fact]
    public void SeabedArea_ManyCurvesAllSuppressed_StrokesNothing()
    {
        // More masks than S101CurveMasks scans in place, so they go in a set.
        var curves = Enumerable.Range(0, 12).Select(i => (uint)(100 + i)).ToArray();
        var feature = Feature(Ring(curves), curves.Select(c => new S101MaskedSpatialType(RcnmCurveSegment, c, S101MaskIndicator.SuppressPortrayal)).ToArray());

        Assert.Empty(feature.StrokeCurves!);
    }

    [Fact]
    public void MaskedMiddleCurve_LeavesOneRunJoinedRoundTheRingStart()
    {
        var feature = Feature(Ring(10, 11, 12, 13), Mask(RcnmCurveSegment, 12, S101MaskIndicator.SuppressPortrayal));

        Assert.Equal([P4, P1, P2, P2, P3], Assert.Single(feature.StrokeCurves!));
    }

    [Fact]
    public void TwoMaskedCurves_LeaveTwoRuns()
    {
        var feature = Feature(Ring(10, 11, 12, 13),
            Mask(RcnmCurveSegment, 11, S101MaskIndicator.TruncatedByDatasetLimit),
            Mask(RcnmCurveSegment, 13, S101MaskIndicator.SuppressPortrayal));

        Assert.Equal(2, feature.StrokeCurves!.Count);
        Assert.Equal([P1, P2], feature.StrokeCurves[0]);
        Assert.Equal([P3, P4], feature.StrokeCurves[1]);
    }

    [Fact]
    public void StrokeCurves_AreViewsOfTheFeatureCoordinates()
    {
        var feature = Feature(Ring(10, 11, 12, 13), Mask(RcnmCurveSegment, 11, S101MaskIndicator.TruncatedByDatasetLimit));

        var stroke = Assert.Single(feature.StrokeCurves!);
        Assert.Equal(feature.Coordinates[4], stroke[0]);
        Assert.Throws<ArgumentOutOfRangeException>(() => stroke[stroke.Count]);
        Assert.Equal(stroke.ToList(), Enumerable.Range(0, stroke.Count).Select(i => stroke[i]));
    }

    [Fact]
    public void FeatureWithoutMasks_HasNoStrokeCurves()
    {
        var feature = Feature(Ring(10, 11, 12, 13));

        Assert.Null(feature.StrokeCurves);
    }

    [Fact]
    public void MaskWithAnUnknownIndicator_IsDrawn()
    {
        var feature = Feature(Ring(10, 11, 12, 13), Mask(RcnmCurveSegment, 11, S101MaskIndicator.None));

        Assert.Null(feature.StrokeCurves);
    }

    [Fact]
    public void MaskedComponentOfACompositeCurve_MasksOnlyThatComponent()
    {
        // Composite 30 = curves 10 then 11.
        var feature = Feature(
            [new S101RingAssociation(RcnmCompositeCurve, 30, Forward, UsageExterior), Edge(12), Edge(13)],
            Mask(RcnmCurveSegment, 11, S101MaskIndicator.TruncatedByDatasetLimit));

        Assert.Equal([P3, P4, P4, P1, P2], Assert.Single(feature.StrokeCurves!));
    }

    [Fact]
    public void MaskedCompositeCurve_MasksEachOfItsComponents()
    {
        var feature = Feature(
            [new S101RingAssociation(RcnmCompositeCurve, 30, Forward, UsageExterior), Edge(12), Edge(13)],
            Mask(RcnmCompositeCurve, 30, S101MaskIndicator.TruncatedByDatasetLimit));

        Assert.Equal([P3, P4, P4, P1], Assert.Single(feature.StrokeCurves!));
    }

    [Fact]
    public void CurveFeature_MaskedCurve_IsLeftOut()
    {
        var doc = Document(new S101FeatureRecord
        {
            RecordId = 100,
            FeatureTypeCode = 2,
            Attributes = [],
            SpatialAssociations = [Curve(10), Curve(11), Curve(12)],
            FeatureAssociations = [],
            InformationAssociations = [],
            Masks = Mask(RcnmCurveSegment, 11, S101MaskIndicator.SuppressPortrayal),
        });

        var feature = Assert.Single(new S101VectorSource(S101Dataset.FromDocument(doc)).GetFeatures());

        Assert.Equal(2, feature.StrokeCurves!.Count);
        Assert.Equal([P1, P2], feature.StrokeCurves[0]);
        Assert.Equal([P3, P4], feature.StrokeCurves[1]);
    }

    [Fact]
    public void ReversedCompositeCurve_RunsItsComponentsBackwards()
    {
        var doc = Document(new S101FeatureRecord
        {
            RecordId = 100,
            FeatureTypeCode = 2,
            Attributes = [],
            SpatialAssociations = [new S101SpatialAssociation(RcnmCompositeCurve, 30, Reverse)],
            FeatureAssociations = [],
            InformationAssociations = [],
        });

        var feature = Assert.Single(new S101VectorSource(S101Dataset.FromDocument(doc)).GetFeatures());

        Assert.Equal([P3, P2, P2, P1], feature.Coordinates);
    }

    [Fact]
    public void GeometryProvider_CarriesTheStrokeCurves()
    {
        var feature = Feature(Ring(14), Mask(RcnmCurveSegment, 14, S101MaskIndicator.SuppressPortrayal));

        var geometry = new FeatureGeometryProvider<Feature>([feature]).GetGeometry("100");

        Assert.NotNull(geometry);
        Assert.Same(feature.StrokeCurves, geometry.StrokeParts);
        Assert.Equal(5, geometry.Coordinates.Count);
    }

    [Fact]
    public void SpatialReference_CurveTheFeatureMasks_ResolvesToNothing()
    {
        var resolver = Resolver();

        Assert.Empty(resolver.ResolveCurve("100", "120:11"));
        Assert.Empty(resolver.ResolveCurve("100.0", "120:11"));
    }

    [Fact]
    public void SpatialReference_CurveAnotherFeatureMasks_IsDrawn()
    {
        var resolver = Resolver();

        Assert.Equal([P2, P3], Assert.Single(resolver.ResolveCurve("101", "120:11")));
        Assert.Equal([P1, P2], Assert.Single(resolver.ResolveCurve("100", "120:10")));
    }

    [Fact]
    public void SpatialReference_CompositeWithAMaskedComponent_ResolvesToTheRunsLeft()
    {
        var resolver = Resolver();

        // Composite 30 = curves 10 then 11; feature 100 masks 11.
        Assert.Equal([P1, P2], Assert.Single(resolver.ResolveCurve("100", "125:30")));
        Assert.Equal([P1, P2, P2, P3], Assert.Single(resolver.ResolveCurve("101", "125:30")));
    }

    [Fact]
    public void SpatialReference_UnknownCurve_ResolvesToNothing()
    {
        var resolver = Resolver();

        Assert.Empty(resolver.ResolveCurve("100", "120:99"));
        Assert.Empty(resolver.ResolveCurve("100", "130:1"));
    }

    private static S101SpatialReferenceResolver Resolver()
    {
        var doc = Document(
            SurfaceFeature(100, 20, Mask(RcnmCurveSegment, 11, S101MaskIndicator.TruncatedByDatasetLimit)),
            SurfaceFeature(101, 20, []));
        return new S101SpatialReferenceResolver(S101Dataset.FromDocument(doc));
    }

    private static S101MaskedSpatialType[] Mask(byte rcnm, uint rcid, S101MaskIndicator mind) =>
        [new S101MaskedSpatialType(rcnm, rcid, mind)];

    private static Feature Feature(S101RingAssociation[] ring, params S101MaskedSpatialType[][] masks)
    {
        var all = masks.SelectMany(m => m).ToList();
        var doc = Document(ring, SurfaceFeature(100, 20, all));
        return Assert.Single(new S101VectorSource(S101Dataset.FromDocument(doc)).GetFeatures());
    }

    private static S101RingAssociation[] Ring(params uint[] curves) => [.. curves.Select(Edge)];

    private static S101RingAssociation Edge(uint curve) => new(RcnmCurveSegment, curve, Forward, UsageExterior);

    private static S101SpatialAssociation Curve(uint curve) => new(RcnmCurveSegment, curve, Forward);

    private static S101FeatureRecord SurfaceFeature(uint id, uint surface, IReadOnlyList<S101MaskedSpatialType> masks) => new()
    {
        RecordId = id,
        FeatureTypeCode = 1,
        Attributes = [],
        SpatialAssociations = [new S101SpatialAssociation(RcnmSurface, surface, Forward)],
        FeatureAssociations = [],
        InformationAssociations = [],
        Masks = masks,
    };

    private static S101Document Document(params S101FeatureRecord[] features) =>
        Document(Ring(10, 11, 12, 13), features);

    // Curves 10–13 run round the square P1→P2→P3→P4→P1; curve 14 is the whole
    // square as one closed curve; curves 100–111 are twelve short pieces of a
    // ring; composite 30 is curve 10 then curve 11.
    private static S101Document Document(S101RingAssociation[] ring, params S101FeatureRecord[] features)
    {
        var points = new List<S101PointRecord>
        {
            new() { RecordId = 1, Y = 0, X = 0 },
            new() { RecordId = 2, Y = 0, X = 10 },
            new() { RecordId = 3, Y = 10, X = 10 },
            new() { RecordId = 4, Y = 10, X = 0 },
        };
        var curves = new List<S101CurveSegmentRecord>
        {
            Segment(10, 1, 2),
            Segment(11, 2, 3),
            Segment(12, 3, 4),
            Segment(13, 4, 1),
            Segment(14, 1, 1, [(0, 10), (10, 10), (10, 0)]),
        };
        for (uint i = 0; i < 12; i++)
        {
            points.Add(new S101PointRecord { RecordId = 200 + i, Y = 0, X = (int)i });
            curves.Add(Segment(100 + i, 200 + i, 200 + ((i + 1) % 12)));
        }

        return new S101Document
        {
            Identification = new S101DatasetIdentification { DatasetName = "TEST.000" },
            StructureInfo = new S101DatasetStructureInfo
            {
                CoordinateMultiplicationFactorX = 1,
                CoordinateMultiplicationFactorY = 1,
                CoordinateMultiplicationFactorZ = 1,
            },
            FeatureTypeCatalogue = new Dictionary<ushort, string> { [1] = "SeabedArea", [2] = "DepthContour" },
            AttributeTypeCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
            Points = points.ToDictionary(p => p.RecordId),
            CurveSegments = curves.ToDictionary(c => c.RecordId),
            CompositeCurves = new Dictionary<uint, S101CompositeCurveRecord>
            {
                [30] = new()
                {
                    RecordId = 30,
                    CurveComponents = [new S101CurveUsage(RcnmCurveSegment, 10, Forward), new S101CurveUsage(RcnmCurveSegment, 11, Forward)],
                },
            },
            Surfaces = new Dictionary<uint, S101SurfaceRecord>
            {
                [20] = new() { RecordId = 20, RingAssociations = ring },
            },
            Features = features,
            InformationTypes = ReadOnlyDictionary<uint, S101InformationRecord>.Empty,
            InformationTypeCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
            InformationAssociationCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
            FeatureAssociationCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
            RoleCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
        };
    }

    private static S101CurveSegmentRecord Segment(uint id, uint start, uint end, (int, int)[]? via = null) => new()
    {
        RecordId = id,
        PointAssociations = [new S101PointAssociation(RcnmPoint, start, 1), new S101PointAssociation(RcnmPoint, end, 2)],
        IntermediateCoordinates = via ?? [],
    };
}
