using System.Collections.ObjectModel;
using System.Security.Cryptography;

namespace EncDotNet.S100.Datasets.S101.Tests;

/// <summary>
/// The feature record <c>MASK</c> field (S-100 Part 10a; S-101 PS §4.8.3):
/// read, written and updated by <c>MUIN</c>.
/// </summary>
public sealed class S101MaskTests
{
    // SHA-256 of S101DocumentWriterTests.BuildSampleDocument() written before
    // MASK support: a cell without masks must still be written byte for byte
    // the same, with no MASK field definition in its DDR.
    private const string UnmaskedSampleSha256 = "0C7389C085DECC138FCE470949CF494DE92934149ADA6D9EC53ABC7225194450";

    [Fact]
    public void Write_DocumentWithoutMasks_IsUnchanged()
    {
        var bytes = S101DocumentWriter.Write(S101DocumentWriterTests.BuildSampleDocument());

        Assert.Equal(UnmaskedSampleSha256, Convert.ToHexString(SHA256.HashData(bytes)));
        Assert.DoesNotContain("MASK"u8.ToArray(), Windows(bytes, 4));
    }

    [Fact]
    public void WriteThenRead_PreservesMasks()
    {
        var original = WithMasks(S101DocumentWriterTests.BuildSampleDocument(), 50,
            new S101MaskedSpatialType(120, 20, S101MaskIndicator.TruncatedByDatasetLimit, S101UpdateInstruction.Insert),
            new S101MaskedSpatialType(125, 30, S101MaskIndicator.SuppressPortrayal, S101UpdateInstruction.Insert));

        var roundTripped = Read(S101DocumentWriter.Write(original));

        var feature = roundTripped.Features.Single(f => f.RecordId == 50);
        Assert.Equal(original.Features.Single(f => f.RecordId == 50).Masks, feature.Masks);
        Assert.All(roundTripped.Features.Where(f => f.RecordId != 50), f => Assert.Empty(f.Masks));
    }

    [Fact]
    public void Read_FeaturesWithoutMasks_ShareOneEmptyList()
    {
        var document = Read(S101DocumentWriter.Write(S101DocumentWriterTests.BuildSampleDocument()));

        var masks = document.Features.Select(f => f.Masks).ToList();
        Assert.All(masks, m => Assert.Same(masks[0], m));
        Assert.Empty(masks[0]);
    }

    [Fact]
    public void Read_IhoTestCell_KeepsMasks()
    {
        var path = LocateFixture(Path.Combine("S101", "S-101", "DATASET_FILES", "101AA00DS0016.000"));
        Assert.SkipWhen(path is null, "S-101 fixture 101AA00DS0016.000 not found.");

        var document = S101DocumentReader.ReadFromFile(path!);

        var masks = document.Features.SelectMany(f => f.Masks).ToList();
        Assert.NotEmpty(masks);
        Assert.All(masks, m =>
        {
            Assert.Equal(120, m.RecordName);
            Assert.True(document.CurveSegments.ContainsKey(m.RecordId));
            Assert.NotEqual(S101MaskIndicator.None, m.Indicator);
        });
    }

    [Fact]
    public void Apply_MaskInstructions_InsertAndDeleteByRecord()
    {
        var baseDoc = Doc(0, "1", Feature(10, S101UpdateInstruction.Insert,
            new S101MaskedSpatialType(120, 1, S101MaskIndicator.TruncatedByDatasetLimit, S101UpdateInstruction.Insert),
            new S101MaskedSpatialType(120, 2, S101MaskIndicator.TruncatedByDatasetLimit, S101UpdateInstruction.Insert)));
        var update = Doc(1, "2", Feature(10, S101UpdateInstruction.Modify,
            new S101MaskedSpatialType(120, 1, S101MaskIndicator.TruncatedByDatasetLimit, S101UpdateInstruction.Delete),
            new S101MaskedSpatialType(120, 3, S101MaskIndicator.SuppressPortrayal, S101UpdateInstruction.Insert)));

        var result = baseDoc.ApplyChanges(update);

        Assert.Equal(
            [
                new S101MaskedSpatialType(120, 2, S101MaskIndicator.TruncatedByDatasetLimit, S101UpdateInstruction.Insert),
                new S101MaskedSpatialType(120, 3, S101MaskIndicator.SuppressPortrayal, S101UpdateInstruction.None),
            ],
            result.Features.Single().Masks);
    }

    [Fact]
    public void Apply_UpdateWithoutMasks_KeepsExistingMasks()
    {
        var masks = new[] { new S101MaskedSpatialType(120, 1, S101MaskIndicator.TruncatedByDatasetLimit, S101UpdateInstruction.Insert) };
        var baseDoc = Doc(0, "1", Feature(10, S101UpdateInstruction.Insert, masks));
        var update = Doc(1, "2", Feature(10, S101UpdateInstruction.Modify));

        var result = baseDoc.ApplyChanges(update);

        Assert.Equal(masks, result.Features.Single().Masks);
    }

    [Fact]
    public void Apply_DeletingTheLastMask_LeavesNone()
    {
        var baseDoc = Doc(0, "1", Feature(10, S101UpdateInstruction.Insert,
            new S101MaskedSpatialType(120, 1, S101MaskIndicator.TruncatedByDatasetLimit, S101UpdateInstruction.Insert)));
        var update = Doc(1, "2", Feature(10, S101UpdateInstruction.Modify,
            new S101MaskedSpatialType(120, 1, S101MaskIndicator.None, S101UpdateInstruction.Delete)));

        Assert.Empty(baseDoc.ApplyChanges(update).Features.Single().Masks);
    }

    [Fact]
    public void ApplyThenWriteThenRead_KeepsUpdatedMasks()
    {
        var baseDoc = WithMasks(S101DocumentWriterTests.BuildSampleDocument(), 51,
            new S101MaskedSpatialType(120, 20, S101MaskIndicator.TruncatedByDatasetLimit, S101UpdateInstruction.Insert));
        var update = Read(S101DocumentWriter.Write(Doc(1, "2", Feature(51, S101UpdateInstruction.Modify,
            new S101MaskedSpatialType(120, 20, S101MaskIndicator.None, S101UpdateInstruction.Delete)))));

        var result = Read(S101DocumentWriter.Write(baseDoc.ApplyChanges(update)));

        Assert.Empty(result.Features.Single(f => f.RecordId == 51).Masks);
    }

    private static S101Document Read(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return S101DocumentReader.ReadFromStream(stream);
    }

    private static IEnumerable<byte[]> Windows(byte[] bytes, int size)
    {
        for (var i = 0; i + size <= bytes.Length; i++) yield return bytes[i..(i + size)];
    }

    private static S101Document WithMasks(S101Document document, uint featureId, params S101MaskedSpatialType[] masks) => new()
    {
        Identification = document.Identification,
        StructureInfo = document.StructureInfo,
        FeatureTypeCatalogue = document.FeatureTypeCatalogue,
        AttributeTypeCatalogue = document.AttributeTypeCatalogue,
        InformationTypeCatalogue = document.InformationTypeCatalogue,
        InformationAssociationCatalogue = document.InformationAssociationCatalogue,
        FeatureAssociationCatalogue = document.FeatureAssociationCatalogue,
        RoleCatalogue = document.RoleCatalogue,
        Points = document.Points,
        MultiPoints = document.MultiPoints,
        CurveSegments = document.CurveSegments,
        CompositeCurves = document.CompositeCurves,
        Surfaces = document.Surfaces,
        InformationTypes = document.InformationTypes,
        Features = [.. document.Features.Select(f => f.RecordId != featureId ? f : new S101FeatureRecord
        {
            RecordId = f.RecordId,
            FeatureTypeCode = f.FeatureTypeCode,
            ProducingAgency = f.ProducingAgency,
            FeatureIdentificationNumber = f.FeatureIdentificationNumber,
            FeatureIdentificationSubdivision = f.FeatureIdentificationSubdivision,
            Attributes = f.Attributes,
            SpatialAssociations = f.SpatialAssociations,
            FeatureAssociations = f.FeatureAssociations,
            InformationAssociations = f.InformationAssociations,
            Masks = masks,
            RecordVersion = f.RecordVersion,
            UpdateInstruction = f.UpdateInstruction,
        })],
    };

    private static S101FeatureRecord Feature(uint id, S101UpdateInstruction instruction, params S101MaskedSpatialType[] masks) => new()
    {
        RecordId = id,
        FeatureTypeCode = 1,
        Masks = masks,
        RecordVersion = 1,
        UpdateInstruction = instruction,
    };

    private static S101Document Doc(int updateNumber, string profile, params S101FeatureRecord[] features) => new()
    {
        Identification = new S101DatasetIdentification { DatasetName = $"TEST.{updateNumber:D3}", ApplicationProfile = profile, UpdateNumber = updateNumber },
        StructureInfo = new S101DatasetStructureInfo { CoordinateMultiplicationFactorX = 1, CoordinateMultiplicationFactorY = 1, CoordinateMultiplicationFactorZ = 1 },
        FeatureTypeCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
        AttributeTypeCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
        InformationTypeCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
        InformationAssociationCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
        FeatureAssociationCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
        RoleCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
        Points = ReadOnlyDictionary<uint, S101PointRecord>.Empty,
        CurveSegments = ReadOnlyDictionary<uint, S101CurveSegmentRecord>.Empty,
        CompositeCurves = ReadOnlyDictionary<uint, S101CompositeCurveRecord>.Empty,
        Surfaces = ReadOnlyDictionary<uint, S101SurfaceRecord>.Empty,
        InformationTypes = ReadOnlyDictionary<uint, S101InformationRecord>.Empty,
        Features = features,
    };

    private static string? LocateFixture(string relativeUnderDatasets)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "tests", "datasets", relativeUnderDatasets);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
