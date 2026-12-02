using EncDotNet.S100.Datasets.S57;

namespace EncDotNet.S100.Datasets.S101.Tests;

/// <summary>
/// Round-trip tests for <see cref="S101DocumentWriter"/>: a document written to
/// ISO 8211 bytes and read back with <see cref="S101DocumentReader"/> must be
/// equivalent to the original.
/// </summary>
public class S101DocumentWriterTests
{
    [Fact]
    public void WriteThenRead_PreservesAllRecordKinds()
    {
        var original = BuildSampleDocument();

        var bytes = S101DocumentWriter.Write(original);
        using var stream = new MemoryStream(bytes);
        var roundTripped = S101DocumentReader.ReadFromStream(stream);

        // Identification
        Assert.Equal(original.Identification.RecordName, roundTripped.Identification.RecordName);
        Assert.Equal(original.Identification.RecordId, roundTripped.Identification.RecordId);
        Assert.Equal(original.Identification.ProductSpecification, roundTripped.Identification.ProductSpecification);
        Assert.Equal(original.Identification.DatasetName, roundTripped.Identification.DatasetName);
        Assert.Equal(original.Identification.DatasetTitle, roundTripped.Identification.DatasetTitle);
        Assert.Equal(original.Identification.DatasetReferenceDate, roundTripped.Identification.DatasetReferenceDate);
        Assert.Equal(original.Identification.ApplicationProfile, roundTripped.Identification.ApplicationProfile);

        // Structure info (coordinate scale factors)
        Assert.Equal(original.StructureInfo.CoordinateMultiplicationFactorX, roundTripped.StructureInfo.CoordinateMultiplicationFactorX);
        Assert.Equal(original.StructureInfo.CoordinateMultiplicationFactorY, roundTripped.StructureInfo.CoordinateMultiplicationFactorY);
        Assert.Equal(original.StructureInfo.CoordinateMultiplicationFactorZ, roundTripped.StructureInfo.CoordinateMultiplicationFactorZ);

        // Catalogues
        Assert.Equal(original.FeatureTypeCatalogue, roundTripped.FeatureTypeCatalogue);
        Assert.Equal(original.AttributeTypeCatalogue, roundTripped.AttributeTypeCatalogue);
        Assert.Equal(original.InformationTypeCatalogue, roundTripped.InformationTypeCatalogue);

        // Record counts
        Assert.Equal(original.Points.Count, roundTripped.Points.Count);
        Assert.Equal(original.MultiPoints.Count, roundTripped.MultiPoints.Count);
        Assert.Equal(original.CurveSegments.Count, roundTripped.CurveSegments.Count);
        Assert.Equal(original.CompositeCurves.Count, roundTripped.CompositeCurves.Count);
        Assert.Equal(original.Surfaces.Count, roundTripped.Surfaces.Count);
        Assert.Equal(original.Features.Count, roundTripped.Features.Count);
        Assert.Equal(original.InformationTypes.Count, roundTripped.InformationTypes.Count);
    }

    [Fact]
    public void WriteThenRead_PreservesPointCoordinates()
    {
        var original = BuildSampleDocument();
        var bytes = S101DocumentWriter.Write(original);
        using var stream = new MemoryStream(bytes);
        var rt = S101DocumentReader.ReadFromStream(stream);

        var op = original.Points[1];
        var rp = rt.Points[1];
        Assert.Equal(op.X, rp.X);
        Assert.Equal(op.Y, rp.Y);
        Assert.Equal(op.RecordVersion, rp.RecordVersion);
    }

    [Fact]
    public void WriteThenRead_PreservesMultiPointSoundings()
    {
        var original = BuildSampleDocument();
        var bytes = S101DocumentWriter.Write(original);
        using var stream = new MemoryStream(bytes);
        var rt = S101DocumentReader.ReadFromStream(stream);

        Assert.Equal(original.MultiPoints[10].Points, rt.MultiPoints[10].Points);
    }

    [Fact]
    public void WriteThenRead_PreservesCurveGeometryAndTopology()
    {
        var original = BuildSampleDocument();
        var bytes = S101DocumentWriter.Write(original);
        using var stream = new MemoryStream(bytes);
        var rt = S101DocumentReader.ReadFromStream(stream);

        var oc = original.CurveSegments[20];
        var rc = rt.CurveSegments[20];
        Assert.Equal(oc.IntermediateCoordinates, rc.IntermediateCoordinates);
        Assert.Equal(oc.PointAssociations, rc.PointAssociations);
    }

    [Fact]
    public void WriteThenRead_PreservesSurfaceRings()
    {
        var original = BuildSampleDocument();
        var bytes = S101DocumentWriter.Write(original);
        using var stream = new MemoryStream(bytes);
        var rt = S101DocumentReader.ReadFromStream(stream);

        Assert.Equal(original.Surfaces[40].RingAssociations, rt.Surfaces[40].RingAssociations);
    }

    [Fact]
    public void WriteThenRead_PreservesFeatureAttributesAndSpatialAssociations()
    {
        var original = BuildSampleDocument();
        var bytes = S101DocumentWriter.Write(original);
        using var stream = new MemoryStream(bytes);
        var rt = S101DocumentReader.ReadFromStream(stream);

        var of = original.Features[0];
        var rf = rt.Features.Single(f => f.RecordId == of.RecordId);
        Assert.Equal(of.FeatureTypeCode, rf.FeatureTypeCode);
        Assert.Equal(of.ProducingAgency, rf.ProducingAgency);
        Assert.Equal(of.FeatureIdentificationNumber, rf.FeatureIdentificationNumber);
        Assert.Equal(of.FeatureIdentificationSubdivision, rf.FeatureIdentificationSubdivision);

        Assert.Equal(of.Attributes.Count, rf.Attributes.Count);
        for (int i = 0; i < of.Attributes.Count; i++)
        {
            Assert.Equal(of.Attributes[i].NumericCode, rf.Attributes[i].NumericCode);
            Assert.Equal(of.Attributes[i].Value, rf.Attributes[i].Value);
        }

        Assert.Equal(of.SpatialAssociations.Count, rf.SpatialAssociations.Count);
        for (int i = 0; i < of.SpatialAssociations.Count; i++)
        {
            Assert.Equal(of.SpatialAssociations[i].RecordName, rf.SpatialAssociations[i].RecordName);
            Assert.Equal(of.SpatialAssociations[i].RecordId, rf.SpatialAssociations[i].RecordId);
            Assert.Equal(of.SpatialAssociations[i].Orientation, rf.SpatialAssociations[i].Orientation);
        }
    }

    [Fact]
    public void WriteThenRead_PreservesFeatureAssociations()
    {
        var original = BuildSampleDocument();
        var bytes = S101DocumentWriter.Write(original);
        using var stream = new MemoryStream(bytes);
        var rt = S101DocumentReader.ReadFromStream(stream);

        var of = original.Features[0];
        var rf = rt.Features.Single(f => f.RecordId == of.RecordId);

        Assert.Equal(of.FeatureAssociations.Count, rf.FeatureAssociations.Count);
        for (int i = 0; i < of.FeatureAssociations.Count; i++)
        {
            Assert.Equal(of.FeatureAssociations[i].NumericCode, rf.FeatureAssociations[i].NumericCode);
            Assert.Equal(of.FeatureAssociations[i].RecordId, rf.FeatureAssociations[i].RecordId);
            Assert.Equal(of.FeatureAssociations[i].RoleCode, rf.FeatureAssociations[i].RoleCode);
            Assert.Equal(of.FeatureAssociations[i].UpdateInstruction, rf.FeatureAssociations[i].UpdateInstruction);
        }
    }

    [Fact]
    public void WriteThenRead_PreservesFeatureAssociationsWithCatalogue()
    {
        var original = BuildSampleDocument();
        // Populate the feature-association code catalogue and role catalogue so the
        // document exercises BOTH the FACS dataset catalogue and the FASC per-feature
        // pointers simultaneously (S-101 Part 10a: distinct tags, previously conflated).
        var featureAssociationCatalogue = Assert.IsAssignableFrom<IDictionary<ushort, string>>(original.FeatureAssociationCatalogue);
        var roleCatalogue = Assert.IsAssignableFrom<IDictionary<ushort, string>>(original.RoleCatalogue);
        featureAssociationCatalogue[8] = "RangeSystemAggregation";
        featureAssociationCatalogue[9] = "AidsToNavigationAssociation";
        roleCatalogue[3] = "theComponent";
        roleCatalogue[4] = "theCollection";

        var bytes = S101DocumentWriter.Write(original);
        using var stream = new MemoryStream(bytes);
        var rt = S101DocumentReader.ReadFromStream(stream);

        Assert.Equal("RangeSystemAggregation", rt.FeatureAssociationCatalogue[8]);
        Assert.Equal("AidsToNavigationAssociation", rt.FeatureAssociationCatalogue[9]);
        Assert.Equal("theComponent", rt.RoleCatalogue[3]);

        var of = original.Features[0];
        var rf = rt.Features.Single(f => f.RecordId == of.RecordId);
        Assert.Equal(of.FeatureAssociations.Count, rf.FeatureAssociations.Count);
        for (int i = 0; i < of.FeatureAssociations.Count; i++)
        {
            Assert.Equal(of.FeatureAssociations[i].NumericCode, rf.FeatureAssociations[i].NumericCode);
            Assert.Equal(of.FeatureAssociations[i].RecordId, rf.FeatureAssociations[i].RecordId);
            Assert.Equal(of.FeatureAssociations[i].RoleCode, rf.FeatureAssociations[i].RoleCode);
            Assert.Equal(of.FeatureAssociations[i].UpdateInstruction, rf.FeatureAssociations[i].UpdateInstruction);
        }
    }

    [Fact]
    public void WriteThenRead_PreservesCoordinateReferenceSystems()
    {
        var original = BuildSampleDocument();
        original = new S101Document
        {
            Identification = original.Identification,
            StructureInfo = original.StructureInfo,
            CoordinateReferenceSystems = CompoundCrs("Depth - mean sea level", "mean sea level", "3"),
            FeatureTypeCatalogue = original.FeatureTypeCatalogue,
            AttributeTypeCatalogue = original.AttributeTypeCatalogue,
            Points = original.Points,
            MultiPoints = original.MultiPoints,
            CurveSegments = original.CurveSegments,
            CompositeCurves = original.CompositeCurves,
            Surfaces = original.Surfaces,
            Features = original.Features,
            InformationTypes = original.InformationTypes,
            InformationTypeCatalogue = original.InformationTypeCatalogue,
            InformationAssociationCatalogue = original.InformationAssociationCatalogue,
            FeatureAssociationCatalogue = original.FeatureAssociationCatalogue,
            RoleCatalogue = original.RoleCatalogue,
        };

        using var stream = new MemoryStream(S101DocumentWriter.Write(original));
        var rt = S101DocumentReader.ReadFromStream(stream);

        Assert.Equal(2, rt.CoordinateReferenceSystems.Count);
        var horizontal = rt.CoordinateReferenceSystems[0];
        Assert.Equal((1, 1, 1, "WGS84", "4326", 2), (horizontal.Index, horizontal.Type, horizontal.CoordinateSystemType, horizontal.Name, horizontal.Identifier, horizontal.Source));
        Assert.Empty(horizontal.Axes);
        Assert.Equal(original.CoordinateReferenceSystems[1].VerticalDatum, rt.CoordinateReferenceSystems[1].VerticalDatum);
        Assert.Equal(original.CoordinateReferenceSystems[1].Axes, rt.CoordinateReferenceSystems[1].Axes);
        Assert.Equal(original.CoordinateReferenceSystems[1].Name, rt.CoordinateReferenceSystems[1].Name);
        Assert.Equal(3, rt.SoundingVerticalDatum?.FeatureCatalogueCode);
    }

    [Fact]
    public void Write_WithoutCoordinateReferenceSystems_ReadsBackNone()
    {
        using var stream = new MemoryStream(S101DocumentWriter.Write(BuildSampleDocument()));
        var rt = S101DocumentReader.ReadFromStream(stream);

        Assert.Empty(rt.CoordinateReferenceSystems);
        Assert.Null(rt.SoundingVerticalDatum);
    }

    [Fact]
    public void Read_IhoTestDataset_ExposesVerticalCrsDatum()
    {
        var fixture = LocateFixture(Path.Combine("S101", "S-101", "DATASET_FILES", "101AA00DS0004.000"));
        Assert.SkipWhen(fixture is null, "IHO S-101 test dataset 101AA00DS0004.000 not found.");

        var document = S101DocumentReader.ReadFromFile(fixture!);

        // S-101 §5: the WGS 84 horizontal CRS, then the vertical CRS of the soundings.
        Assert.Collection(
            document.CoordinateReferenceSystems,
            horizontal =>
            {
                Assert.Equal(1, horizontal.Index);
                Assert.Equal(S101CoordinateReferenceSystem.GeographicType, horizontal.Type);
                Assert.Equal("4326", horizontal.Identifier);
                Assert.Null(horizontal.VerticalDatum);
            },
            vertical =>
            {
                Assert.True(vertical.IsVertical);
                Assert.Equal([new S101CoordinateAxis(12, 4)], vertical.Axes);
                Assert.Equal("mean higher high water", vertical.VerticalDatum?.Name);
            });
        Assert.Equal(21, document.SoundingVerticalDatum?.FeatureCatalogueCode);
    }

    [Theory]
    [InlineData("3", 2, 3)]
    [InlineData("23", 2, 23)]
    [InlineData("", 2, null)]
    [InlineData("LAT", 2, null)]
    [InlineData("3", 1, null)]
    public void VerticalDatum_FeatureCatalogueCode_NeedsCatalogueSourceAndNumericId(string identifier, int source, int? expected)
    {
        var datum = new S101VerticalDatum { Identifier = identifier, Source = source };

        Assert.Equal(expected, datum.FeatureCatalogueCode);
    }

    private static IReadOnlyList<S101CoordinateReferenceSystem> CompoundCrs(string crsName, string datumName, string datumId) =>
    [
        new S101CoordinateReferenceSystem { Index = 1, Type = 1, CoordinateSystemType = 1, Name = "WGS84", Identifier = "4326", Source = 2 },
        new S101CoordinateReferenceSystem
        {
            Index = 2,
            Type = 5,
            CoordinateSystemType = 3,
            Name = crsName,
            Source = 255,
            Axes = [new S101CoordinateAxis(12, 4)],
            VerticalDatum = new S101VerticalDatum { Name = datumName, Identifier = datumId, Source = 2 },
        },
    ];

    [Fact]
    public void WriteToFile_WithEmptyPath_ThrowsArgumentException()
    {
        var document = BuildSampleDocument();

        Assert.Throws<ArgumentException>(() => S101DocumentWriter.WriteToFile("", document));
    }

    [Fact]
    public async Task WriteToFileAsync_WithEmptyPath_ThrowsArgumentException()
    {
        var document = BuildSampleDocument();

        await Assert.ThrowsAsync<ArgumentException>(() => S101DocumentWriter.WriteToFileAsync("", document, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ConvertRealS57Fixture_Translate_Write_Read_RoundTrips()
    {
        var fixture = LocateFixture(Path.Combine("S57", "US5MA1BO", "US5MA1BO.000"));
        Assert.SkipWhen(fixture is null, "S-57 fixture US5MA1BO.000 not found.");

        var dataset = S57Dataset.Open(fixture!);
        var translator = new S57ToS101Translator(S57S101Mapping.Default, allowedEnumValues: null);
        var docA = translator.Translate(dataset);

        var bytes = S101DocumentWriter.Write(docA);
        Assert.NotEmpty(bytes);

        using var stream = new MemoryStream(bytes);
        var docB = S101DocumentReader.ReadFromStream(stream);

        Assert.Equal(docA.Points.Count, docB.Points.Count);
        Assert.Equal(docA.MultiPoints.Count, docB.MultiPoints.Count);
        Assert.Equal(docA.CurveSegments.Count, docB.CurveSegments.Count);
        Assert.Equal(docA.CompositeCurves.Count, docB.CompositeCurves.Count);
        Assert.Equal(docA.Surfaces.Count, docB.Surfaces.Count);
        Assert.Equal(docA.Features.Count, docB.Features.Count);
        Assert.Equal(docA.FeatureTypeCatalogue, docB.FeatureTypeCatalogue);
        Assert.Equal(docA.AttributeTypeCatalogue, docB.AttributeTypeCatalogue);

        // Spot-check that per-feature attribute values survive the round-trip.
        var fa = docA.Features.First(f => f.Attributes.Count > 0);
        var fb = docB.Features.Single(f => f.RecordId == fa.RecordId);
        Assert.Equal(
            fa.Attributes.Select(a => (a.NumericCode, a.Value)),
            fb.Attributes.Select(a => (a.NumericCode, a.Value)));
    }

    internal static S101Document BuildSampleDocument()
    {
        return new S101Document
        {
            Identification = new S101DatasetIdentification
            {
                RecordName = 10,
                RecordId = 1,
                EncodingSpecification = "S-100 Part 10a",
                EncodingSpecificationEdition = "5.2.0",
                ProductSpecification = "INT.IHO.S-101.1.0",
                ProductSpecificationEdition = "1.0.0",
                ApplicationProfile = "1",
                DatasetName = "US5MA1BO.000",
                DatasetTitle = "Sample Cell",
                DatasetReferenceDate = "20240101",
                DatasetLanguage = "eng",
                DatasetAbstract = "abstract",
                DatasetEdition = "1",
            },
            StructureInfo = new S101DatasetStructureInfo
            {
                CoordinateMultiplicationFactorX = 10_000_000,
                CoordinateMultiplicationFactorY = 10_000_000,
                CoordinateMultiplicationFactorZ = 10,
            },
            FeatureTypeCatalogue = new Dictionary<ushort, string> { [42] = "DepthArea", [7] = "Sounding" },
            AttributeTypeCatalogue = new Dictionary<ushort, string> { [100] = "valdco", [200] = "objnam" },
            InformationTypeCatalogue = new Dictionary<ushort, string> { [5] = "SpatialQuality" },
            InformationAssociationCatalogue = new Dictionary<ushort, string>(),
            FeatureAssociationCatalogue = new Dictionary<ushort, string>(),
            RoleCatalogue = new Dictionary<ushort, string>(),
            Points = new Dictionary<uint, S101PointRecord>
            {
                [1] = new S101PointRecord { RecordId = 1, X = -710_000_000, Y = 420_000_000, RecordVersion = 1, UpdateInstruction = S101UpdateInstruction.Insert },
            },
            MultiPoints = new Dictionary<uint, S101MultiPointRecord>
            {
                [10] = new S101MultiPointRecord
                {
                    RecordId = 10,
                    Points = [(420_000_100, -710_000_100, 53), (420_000_200, -710_000_200, 128)],
                    RecordVersion = 1,
                    UpdateInstruction = S101UpdateInstruction.Insert,
                },
            },
            CurveSegments = new Dictionary<uint, S101CurveSegmentRecord>
            {
                [20] = new S101CurveSegmentRecord
                {
                    RecordId = 20,
                    PointAssociations =
                    [
                        new S101PointAssociation(110, 1, 1),
                        new S101PointAssociation(110, 2, 2),
                    ],
                    IntermediateCoordinates = [(420_000_050, -710_000_050), (420_000_060, -710_000_070)],
                    RecordVersion = 1,
                    UpdateInstruction = S101UpdateInstruction.Insert,
                },
            },
            CompositeCurves = new Dictionary<uint, S101CompositeCurveRecord>
            {
                [30] = new S101CompositeCurveRecord
                {
                    RecordId = 30,
                    CurveComponents = [new S101CurveUsage(120, 20, 1)],
                    RecordVersion = 1,
                    UpdateInstruction = S101UpdateInstruction.Insert,
                },
            },
            Surfaces = new Dictionary<uint, S101SurfaceRecord>
            {
                [40] = new S101SurfaceRecord
                {
                    RecordId = 40,
                    RingAssociations =
                    [
                        new S101RingAssociation(125, 30, 1, 1),
                        new S101RingAssociation(125, 31, 1, 2),
                    ],
                    RecordVersion = 1,
                    UpdateInstruction = S101UpdateInstruction.Insert,
                },
            },
            Features =
            [
                new S101FeatureRecord
                {
                    RecordId = 50,
                    FeatureTypeCode = 42,
                    ProducingAgency = 550,
                    FeatureIdentificationNumber = 123_456,
                    FeatureIdentificationSubdivision = 1,
                    Attributes =
                    [
                        new S101Attribute(200, 1, "Boston Harbor"),
                        new S101Attribute(100, 1, "10.5"),
                    ],
                    SpatialAssociations = [new S101SpatialAssociation(130, 40, 1)],
                    FeatureAssociations =
                    [
                        new S101FeatureAssociation(8, 51, 3, S101UpdateInstruction.Insert),
                        new S101FeatureAssociation(9, 52, 4, S101UpdateInstruction.Modify),
                    ],
                    RecordVersion = 1,
                    UpdateInstruction = S101UpdateInstruction.Insert,
                },
                new S101FeatureRecord
                {
                    RecordId = 51,
                    FeatureTypeCode = 42,
                    ProducingAgency = 550,
                    FeatureIdentificationNumber = 123_457,
                    FeatureIdentificationSubdivision = 1,
                    RecordVersion = 1,
                    UpdateInstruction = S101UpdateInstruction.Insert,
                },
                new S101FeatureRecord
                {
                    RecordId = 52,
                    FeatureTypeCode = 42,
                    ProducingAgency = 550,
                    FeatureIdentificationNumber = 123_458,
                    FeatureIdentificationSubdivision = 1,
                    RecordVersion = 1,
                    UpdateInstruction = S101UpdateInstruction.Insert,
                },
            ],
            InformationTypes = new Dictionary<uint, S101InformationRecord>
            {
                [60] = new S101InformationRecord
                {
                    RecordId = 60,
                    InformationTypeCode = 5,
                    Attributes = [new S101Attribute(200, 1, "quality note")],
                    RecordVersion = 1,
                    UpdateInstruction = S101UpdateInstruction.Insert,
                },
            },
        };
    }

    private static string? LocateFixture(string relativeUnderDatasets)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "tests", "datasets", relativeUnderDatasets);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }
        return null;
    }
}
