using System.Collections.ObjectModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Datasets.S101.Tests;

/// <summary>
/// Tests for <see cref="S101PortrayalDataView"/>: handles and identifiers,
/// Part 13 attribute paths over the flat ISO 8211 <c>ATTR</c> list,
/// associations, and spatial records shared between features (S-100 Part 13
/// §13-8.2.1; Part 10a).
/// </summary>
public sealed class S101PortrayalDataViewTests
{
    // Numeric attribute codes.
    private const ushort FeatureName = 1;
    private const ushort Name = 2;
    private const ushort Language = 3;
    private const ushort ValueOfSounding = 4;
    private const ushort Colour = 5;
    private const ushort RhythmOfLight = 6;
    private const ushort SignalSequence = 7;
    private const ushort SignalDuration = 8;

    [Fact]
    public void Handles_PutFeaturesFirst_AndRoundTripExternalIds()
    {
        var view = CreateView(SharedEdgeDocument());

        Assert.Equal([0, 1, 2], view.FeatureHandles.ToArray());
        Assert.Equal([3], view.InformationHandles.ToArray());
        Assert.True(view.IsFeature(2));
        Assert.False(view.IsFeature(3));

        Assert.Equal("DepthArea", view.GetCode(0));
        Assert.Equal("ContactDetails", view.GetCode(3));

        // Features keep their decimal RCID; information records carry their RCNM
        // because their RCIDs may repeat feature RCIDs.
        Assert.Equal("11", view.GetExternalId(0));
        Assert.Equal("150:11", view.GetExternalId(3));
        Assert.True(view.TryGetHandle("11", out var feature));
        Assert.Equal(0, feature);
        Assert.True(view.TryGetHandle("150:11", out var information));
        Assert.Equal(3, information);
        Assert.False(view.TryGetHandle("99", out _));
        Assert.Equal(11u, view.GetRecordId(3));
    }

    [Fact]
    public void Handles_OutOfRange_Throw()
    {
        var view = CreateView(SharedEdgeDocument());

        Assert.Throws<ArgumentOutOfRangeException>(() => view.GetCode(4));
        Assert.Throws<ArgumentOutOfRangeException>(() => view.IsFeature(-1));
    }

    [Fact]
    public void SharedEdge_IsOneRecord_UsedByBothAreasAndTheLine()
    {
        // Two depth areas share curve 1 (area 11 through its ring, area 12
        // through composite curve 7); depth contour 13 is the edge itself.
        // Curve 2 is area 11's interior ring and part of composite curve 7.
        var view = CreateView(SharedEdgeDocument());
        var edge = new SpatialId(SpatialType.Curve, 1);

        Assert.Equal([0, 1, 2], view.GetFeaturesUsingSpatial(edge).ToArray());
        Assert.Equal([0, 1], view.GetFeaturesUsingSpatial(new SpatialId(SpatialType.Curve, 2)).ToArray());
        Assert.Equal([1], view.GetFeaturesUsingSpatial(new SpatialId(SpatialType.CompositeCurve, 7)).ToArray());
        Assert.Equal([0], view.GetFeaturesUsingSpatial(new SpatialId(SpatialType.Surface, 10)).ToArray());
        Assert.True(view.GetFeaturesUsingSpatial(new SpatialId(SpatialType.Point, 1)).IsEmpty);

        var first = Assert.IsType<SpatialSurface>(view.GetSpatial(new SpatialId(SpatialType.Surface, 10)));
        var second = Assert.IsType<SpatialSurface>(view.GetSpatial(new SpatialId(SpatialType.Surface, 11)));
        var composite = Assert.IsType<SpatialCompositeCurve>(view.GetSpatial(second.ExteriorRing!.Value.Spatial));
        Assert.Equal(edge, first.ExteriorRing!.Value.Spatial);
        Assert.Equal(edge, composite.Components[0].Spatial);
        Assert.Equal(SpatialOrientation.Reverse, composite.Components[0].Orientation);
        Assert.Equal(new SpatialId(SpatialType.Curve, 2), composite.Components[1].Spatial);
        Assert.Single(first.InteriorRings);
    }

    [Fact]
    public void Curve_ScalesCoordinates_WithTheDssiFactors()
    {
        var view = CreateView(SharedEdgeDocument());

        var curve = Assert.IsType<SpatialCurve>(view.GetSpatial(new SpatialId(SpatialType.Curve, 1)));
        Assert.Equal(new SpatialId(SpatialType.Point, 1), curve.StartPoint);
        Assert.Equal(new SpatialId(SpatialType.Point, 2), curve.EndPoint);
        var control = Assert.Single(curve.ControlPoints);
        Assert.Equal(50.5, control.Latitude, 9);
        Assert.Equal(-1.25, control.Longitude, 9);

        var start = Assert.IsType<SpatialPoint>(view.GetSpatial(curve.StartPoint!.Value));
        Assert.Equal(50.0, start.Position.Latitude, 9);
        Assert.Equal(-1.0, start.Position.Longitude, 9);
        Assert.Null(start.Z);
        Assert.Equal("120:1", curve.Id.ToString());
    }

    [Fact]
    public void MultiPoint_ScalesDepthsWithSomf()
    {
        var view = CreateView(SharedEdgeDocument());

        var soundings = Assert.IsType<SpatialMultiPoint>(view.GetSpatial(new SpatialId(SpatialType.MultiPoint, 3)));
        Assert.Equal(2, soundings.Positions.Count);
        Assert.Equal([12.5, 3.0], soundings.Z);
        Assert.Equal(51.0, soundings.Positions[1].Latitude, 9);
    }

    [Fact]
    public void GetSpatial_UnknownRecord_IsNull()
    {
        var view = CreateView(SharedEdgeDocument());

        Assert.Null(view.GetSpatial(new SpatialId(SpatialType.Curve, 99)));
        Assert.Null(view.GetSpatial(new SpatialId(SpatialType.Point, 3)));
    }

    [Fact]
    public void SpatialAssociations_AndMasks_ComeFromTheFeatureRecord()
    {
        var view = CreateView(SharedEdgeDocument());

        var association = Assert.Single(view.GetSpatialAssociations(2));
        Assert.Equal(new SpatialId(SpatialType.Curve, 1), association.Spatial);
        Assert.Equal(SpatialOrientation.Reverse, association.Orientation);

        var mask = Assert.Single(view.GetMasks(0));
        Assert.Equal(new SpatialMask(new SpatialId(SpatialType.Curve, 2), SpatialMaskKind.TruncatedByDatasetLimit), mask);
        Assert.Empty(view.GetSpatialAssociations(3));
    }

    [Fact]
    public void Associations_ResolveCodesAndTargets()
    {
        var view = CreateView(SharedEdgeDocument());

        Assert.Equal(
            [
                new PortrayalAssociation(PortrayalAssociationKind.Feature, "Adjacency", "theNeighbour", 1),
                new PortrayalAssociation(PortrayalAssociationKind.Information, "AdditionalInformation", "theInformation", 3),
            ],
            view.GetAssociations(0));

        // The spatial record's information association (INAS on the point).
        var point = Assert.IsType<SpatialPoint>(view.GetSpatial(new SpatialId(SpatialType.Point, 1)));
        Assert.Equal(3, Assert.Single(point.InformationAssociations).Target);
    }

    [Fact]
    public void Attributes_KeepMultiplicity_AndNavigatePaths()
    {
        var view = CreateView(SharedEdgeDocument());

        Assert.Equal(["1", "3"], view.GetSimpleAttribute(0, null, "colour"));
        Assert.Equal(["1", "3"], view.GetSimpleAttribute(0, "", "COLOUR"));
        Assert.Equal(2, view.GetComplexAttributeCount(0, "", "featureName"));
        Assert.Equal(["North"], view.GetSimpleAttribute(0, "featureName:1", "name"));
        Assert.Equal(["Nord"], view.GetSimpleAttribute(0, "featureName:2", "name"));
        Assert.Equal(["fra"], view.GetSimpleAttribute(0, "featureName:2", "language"));
        Assert.Empty(view.GetSimpleAttribute(0, "featureName:3", "name"));
        Assert.Empty(view.GetSimpleAttribute(0, "featureName", "name"));
        Assert.Empty(view.GetSimpleAttribute(0, "featureName:1;", "name"));
        Assert.Empty(view.GetSimpleAttribute(0, "", "unknownCode"));

        // Nested complex attributes: rhythmOfLight → signalSequence.
        Assert.Equal(2, view.GetComplexAttributeCount(1, "rhythmOfLight:1", "signalSequence"));
        Assert.Equal(["2.5"], view.GetSimpleAttribute(1, "rhythmOfLight:1;signalSequence:2", "signalDuration"));

        // Information types answer the same calls.
        Assert.Equal(["Harbour office"], view.GetSimpleAttribute(3, "", "name"));
    }

    [Fact]
    public void VisitAttributes_FollowsThePaixTree()
    {
        var view = CreateView(SharedEdgeDocument());

        Assert.Equal(
            ["colour=1", "colour=3", "<featureName", "name=North", "language=eng", ">", "<featureName", "name=Nord", "language=fra", ">"],
            Visit(view, 0));
        Assert.Equal(
            ["<rhythmOfLight", "<signalSequence", "signalDuration=1.0", ">", "<signalSequence", "signalDuration=2.5", ">", ">"],
            Visit(view, 1));
        Assert.Equal(["name=Harbour office"], Visit(view, 3));
    }

    private static List<string> Visit(S101PortrayalDataView view, int handle)
    {
        var visitor = new RecordingVisitor();
        view.VisitAttributes(handle, visitor);
        return visitor.Calls;
    }

    private sealed class RecordingVisitor : IPortrayalAttributeVisitor
    {
        public List<string> Calls { get; } = [];

        public void SimpleAttribute(string code, string value) => Calls.Add($"{code}={value}");

        public void BeginComplexAttribute(string code) => Calls.Add($"<{code}");

        public void EndComplexAttribute() => Calls.Add(">");
    }

    [Fact]
    public void SyntheticCells_EverySpatialAssociationResolves_AndListsItsFeature()
    {
        var root = LocateRepositoryRoot();
        Assert.SkipWhen(root is null, "S-101 synthetic fixtures not found.");

        using var stream = File.OpenRead(Path.Combine(root!, FeatureCataloguePath));
        var fc = FeatureCatalogueReader.Read(stream);
        foreach (var path in Directory.GetFiles(Path.Combine(root!, FixturePath), "*.000").Order(StringComparer.Ordinal))
        {
            var view = new S101PortrayalDataView(S101Dataset.Open(path), fc);
            foreach (var handle in view.FeatureHandles)
            {
                foreach (var association in view.GetSpatialAssociations(handle))
                {
                    Assert.NotNull(view.GetSpatial(association.Spatial));
                    Assert.Contains(handle, view.GetFeaturesUsingSpatial(association.Spatial).ToArray());
                }
            }
        }
    }

    private static readonly string FixturePath = Path.Combine("tests", "datasets", "S101", "S-101", "DATASET_FILES");
    private static readonly string FeatureCataloguePath = Path.Combine("src", "EncDotNet.S100.Specifications", "content", "S101", "2.1.0", "fc", "FeatureCatalogue.xml");

    private static string? LocateRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, FixturePath)) && File.Exists(Path.Combine(dir.FullName, FeatureCataloguePath)))
                return dir.FullName;
        }

        return null;
    }

    private static S101PortrayalDataView CreateView(S101Document document) =>
        new(S101Dataset.FromDocument(document), new FeatureCatalogue
        {
            Name = "S-101 test",
            VersionNumber = "1.0.0",
            VersionDate = "2024-01-01",
            ComplexAttributes =
            [
                new ComplexAttribute { Name = "Feature Name", Code = "featureName" },
                new ComplexAttribute
                {
                    Name = "Rhythm of Light",
                    Code = "rhythmOfLight",
                    SubAttributeBindings = [new SubAttributeBinding { AttributeRef = "signalSequence", Multiplicity = new Multiplicity { Lower = 0, IsInfinite = true } }],
                },
                new ComplexAttribute { Name = "Signal Sequence", Code = "signalSequence" },
            ],
        });

    // Area 11 (surface 10: exterior curve 1, interior curve 2) and area 12
    // (surface 11: exterior composite curve 7 = curve 1 reversed + curve 2)
    // share curve 1; contour 13 uses curve 1 directly. COMF 10^7, SOMF 10.
    private static S101Document SharedEdgeDocument() => new()
    {
        Identification = new S101DatasetIdentification { DatasetName = "VIEW.000" },
        StructureInfo = new S101DatasetStructureInfo
        {
            CoordinateMultiplicationFactorX = 10_000_000,
            CoordinateMultiplicationFactorY = 10_000_000,
            CoordinateMultiplicationFactorZ = 10,
        },
        FeatureTypeCatalogue = Map<ushort>((1, "DepthArea"), (2, "LightAllAround"), (3, "DepthContour")),
        AttributeTypeCatalogue = Map<ushort>(
            (FeatureName, "featureName"), (Name, "name"), (Language, "language"), (ValueOfSounding, "valueOfSounding"),
            (Colour, "colour"), (RhythmOfLight, "rhythmOfLight"), (SignalSequence, "signalSequence"), (SignalDuration, "signalDuration")),
        Points = new Dictionary<uint, S101PointRecord>
        {
            [1] = new() { RecordId = 1, Y = 500_000_000, X = -10_000_000, InformationAssociations = [new S101InformationAssociation(1, 11, 2)] },
            [2] = new() { RecordId = 2, Y = 510_000_000, X = -15_000_000 },
        },
        MultiPoints = new Dictionary<uint, S101MultiPointRecord>
        {
            [3] = new() { RecordId = 3, Points = [(500_000_000, -10_000_000, 125), (510_000_000, -10_000_000, 30)] },
        },
        CurveSegments = new Dictionary<uint, S101CurveSegmentRecord>
        {
            [1] = new()
            {
                RecordId = 1,
                PointAssociations = [new S101PointAssociation(110, 1, 1), new S101PointAssociation(110, 2, 2)],
                IntermediateCoordinates = [(505_000_000, -12_500_000)],
            },
            [2] = new() { RecordId = 2, PointAssociations = [new S101PointAssociation(110, 2, 1), new S101PointAssociation(110, 1, 2)] },
        },
        CompositeCurves = new Dictionary<uint, S101CompositeCurveRecord>
        {
            [7] = new() { RecordId = 7, CurveComponents = [new S101CurveUsage(120, 1, 2), new S101CurveUsage(120, 2, 1)] },
        },
        Surfaces = new Dictionary<uint, S101SurfaceRecord>
        {
            [10] = new() { RecordId = 10, RingAssociations = [new S101RingAssociation(120, 1, 1, 1), new S101RingAssociation(120, 2, 1, 2)] },
            [11] = new() { RecordId = 11, RingAssociations = [new S101RingAssociation(125, 7, 1, 1)] },
        },
        Features =
        [
            new S101FeatureRecord
            {
                RecordId = 11,
                FeatureTypeCode = 1,
                SpatialAssociations = [new S101SpatialAssociation(130, 10, 1)],
                FeatureAssociations = [new S101FeatureAssociation(1, 12, 1), new S101FeatureAssociation(1, 99, 1)],
                InformationAssociations = [new S101InformationAssociation(1, 11, 2)],
                Masks = [new S101MaskedSpatialType(120, 2, S101MaskIndicator.TruncatedByDatasetLimit)],
                Attributes =
                [
                    new S101Attribute(Colour, 1, "1"),
                    new S101Attribute(Colour, 1, "3"),
                    new S101Attribute(FeatureName, 1, ""),
                    new S101Attribute(Name, 1, "North", 3),
                    new S101Attribute(Language, 1, "eng", 3),
                    new S101Attribute(FeatureName, 1, ""),
                    new S101Attribute(Name, 1, "Nord", 6),
                    new S101Attribute(Language, 1, "fra", 6),
                ],
            },
            new S101FeatureRecord
            {
                RecordId = 12,
                FeatureTypeCode = 2,
                SpatialAssociations = [new S101SpatialAssociation(130, 11, 1)],
                Attributes =
                [
                    new S101Attribute(RhythmOfLight, 1, ""),
                    new S101Attribute(SignalSequence, 1, "", 1),
                    new S101Attribute(SignalDuration, 1, "1.0", 2),
                    new S101Attribute(SignalSequence, 1, "", 1),
                    new S101Attribute(SignalDuration, 1, "2.5", 4),
                ],
            },
            new S101FeatureRecord
            {
                RecordId = 13,
                FeatureTypeCode = 3,
                SpatialAssociations = [new S101SpatialAssociation(120, 1, 2)],
            },
        ],
        InformationTypes = new Dictionary<uint, S101InformationRecord>
        {
            [11] = new() { RecordId = 11, InformationTypeCode = 1, Attributes = [new S101Attribute(Name, 1, "Harbour office")] },
        },
        InformationTypeCatalogue = Map<ushort>((1, "ContactDetails")),
        InformationAssociationCatalogue = Map<ushort>((1, "AdditionalInformation")),
        FeatureAssociationCatalogue = Map<ushort>((1, "Adjacency")),
        RoleCatalogue = Map<ushort>((1, "theNeighbour"), (2, "theInformation")),
    };

    private static ReadOnlyDictionary<TKey, string> Map<TKey>(params (TKey Key, string Value)[] entries)
        where TKey : notnull =>
        new(entries.ToDictionary(e => e.Key, e => e.Value));
}
