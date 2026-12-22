using System.Text;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.ExchangeSets.Validation;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Hdf5.PureHdf;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// <see cref="ExchangeSetDatasetFactsReader"/> on small synthetic datasets of
/// the three S-100 encodings, for the S-158:100 checks that compare the
/// exchange catalogue with its datasets.
/// </summary>
public sealed class ExchangeSetDatasetFactsReaderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("s100-facts-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Hdf5_facts_come_from_the_root_and_the_feature_instances()
    {
        WriteHdf5("104ZZ00A.h5", crs: 4326, spacing: 0.001);

        var facts = await ReadOneAsync(new DatasetDiscoveryMetadata { FileName = "104ZZ00A.h5" });

        Assert.NotNull(facts);
        Assert.Equal(("S-104", "2.0.0"), (facts.ProductIdentifier, facts.ProductEdition));
        Assert.Equal(new DateOnly(2026, 11, 1), facts.IssueDate);
        Assert.Equal(new TimeOnly(6, 30), facts.IssueTime);
        Assert.Equal((60d, 1d, 61d, 2d), (facts.BoundingBox?.SouthBoundLatitude, facts.BoundingBox?.WestBoundLongitude, facts.BoundingBox?.NorthBoundLatitude, facts.BoundingBox?.EastBoundLongitude));
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero), facts.TemporalBegin);
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 0, 0, 0, TimeSpan.Zero), facts.TemporalEnd);
        // 0.001° is 111 m of latitude and, at 61° north, 54 m of longitude.
        Assert.InRange(facts.MaximumGridSpacing ?? 0, 111, 112);
        Assert.InRange(facts.MinimumGridSpacing ?? 0, 53.5, 54.5);
        Assert.Equal(["MD_104ZZ00A.XML"], facts.FileReferences);
    }

    [Theory]
    [InlineData(32631, 5d)]
    [InlineData(3035, null)]
    public async Task Hdf5_grid_spacing_is_in_metres_when_the_crs_is_known_to_be(int crs, double? expected)
    {
        WriteHdf5("102ZZ00A.h5", crs, spacing: 5);

        var facts = await ReadOneAsync(new DatasetDiscoveryMetadata { FileName = "102ZZ00A.h5" });

        Assert.Equal((expected, expected), (facts?.MinimumGridSpacing, facts?.MaximumGridSpacing));
    }

    [Fact]
    public async Task Gml_facts_come_from_the_dataset_identification()
    {
        File.WriteAllText(Path.Combine(_root, "124ZZ00A.gml"), """
            <S124:Dataset xmlns:S124="http://www.iho.int/S124/2.0" xmlns:S100="http://www.iho.int/s100gml/5.0" xmlns:gml="http://www.opengis.net/gml/3.2">
              <gml:boundedBy><gml:Envelope srsName="http://www.opengis.net/def/crs/EPSG/0/4326"><gml:lowerCorner>50 1</gml:lowerCorner><gml:upperCorner>51 2</gml:upperCorner></gml:Envelope></gml:boundedBy>
              <S100:DatasetIdentificationInformation>
                <S100:productIdentifier>S-124</S100:productIdentifier>
                <S100:productEdition>2.0.0</S100:productEdition>
                <S100:datasetFileIdentifier>124ZZ00A.gml</S100:datasetFileIdentifier>
                <S100:datasetReferenceDate>2026-11-01</S100:datasetReferenceDate>
                <S100:updateNumber>2</S100:updateNumber>
              </S100:DatasetIdentificationInformation>
              <S124:members><S124:NAVWARNPart><S124:information><S124:fileReference>124ZZ00A.TXT</S124:fileReference></S124:information></S124:NAVWARNPart></S124:members>
            </S124:Dataset>
            """, Encoding.UTF8);

        var facts = await ReadOneAsync(new DatasetDiscoveryMetadata { FileName = "124ZZ00A.gml" });

        Assert.NotNull(facts);
        Assert.Equal(("S-124", "2.0.0", "124ZZ00A.gml", 2), (facts.ProductIdentifier, facts.ProductEdition, facts.FileName, facts.UpdateNumber));
        Assert.Equal(new DateOnly(2026, 11, 1), facts.IssueDate);
        Assert.Equal((50d, 2d), (facts.BoundingBox?.SouthBoundLatitude, facts.BoundingBox?.EastBoundLongitude));
        Assert.Equal(["124ZZ00A.TXT"], facts.FileReferences);
    }

    [Fact]
    public async Task Iso8211_facts_come_from_DSID_and_the_file_reference_attributes()
    {
        WriteCell("101ZZ00A.000");

        var facts = await ReadOneAsync(new DatasetDiscoveryMetadata { FileName = "101ZZ00A.000" });

        Assert.NotNull(facts);
        Assert.Equal(("S-101", "2.0.0", "101ZZ00A.000", 3), (facts.ProductIdentifier, facts.ProductEdition, facts.FileName, facts.EditionNumber));
        Assert.Equal(new DateOnly(2026, 11, 1), facts.IssueDate);
        Assert.Null(facts.UpdateNumber);
        Assert.Equal(["101ZZ00NOTE1.TXT"], facts.FileReferences);
    }

    [Fact]
    public async Task Datasets_that_cannot_be_compared_are_left_out()
    {
        WriteHdf5("102ZZ00A.h5", crs: 32631, spacing: 5);
        File.WriteAllText(Path.Combine(_root, "102ZZ00B.h5"), "not HDF5");
        File.WriteAllText(Path.Combine(_root, "102ZZ00C.dat"), "another format");

        Assert.Null(await ReadOneAsync(new DatasetDiscoveryMetadata { FileName = "102ZZ00A.h5", DataProtection = true }));
        Assert.Null(await ReadOneAsync(new DatasetDiscoveryMetadata { FileName = "102ZZ00A.h5", CompressionFlag = true }));
        Assert.Null(await ReadOneAsync(new DatasetDiscoveryMetadata { FileName = "102ZZ00B.h5" }));
        Assert.Null(await ReadOneAsync(new DatasetDiscoveryMetadata { FileName = "102ZZ00C.dat" }));
        Assert.Null(await ReadOneAsync(new DatasetDiscoveryMetadata { FileName = "102ZZ00Missing.h5" }));
    }

    [Fact]
    public async Task S101_validation_leaves_out_cancelled_and_missing_cells()
    {
        WriteCell("101ZZ00A.000");
        var product = new ProductSpecification { Name = "S-101", ProductIdentifier = "S-101" };
        using var exchangeSet = new ExchangeSet(FileSystemAssetSource.Create(_root), new ExchangeCatalogue
        {
            Identifier = new ExchangeCatalogueIdentifier { Identifier = "TEST", DateTime = "2026-11-01T00:00:00Z" },
            DatasetDiscoveryMetadata =
            [
                new DatasetDiscoveryMetadata { FileName = "101ZZ00A.000", ProductSpecification = product },
                new DatasetDiscoveryMetadata { FileName = "101ZZ00B.000", ProductSpecification = product },
                new DatasetDiscoveryMetadata { FileName = "101ZZ00C", ProductSpecification = product, Purpose = "cancellation" },
            ],
        });

        var cells = await S101ExchangeSetValidation.ReadAsync(exchangeSet, TestContext.Current.CancellationToken);

        Assert.Single(cells);
    }

    private async Task<ExchangeSetDatasetFacts?> ReadOneAsync(DatasetDiscoveryMetadata dataset)
    {
        using var exchangeSet = new ExchangeSet(FileSystemAssetSource.Create(_root), new ExchangeCatalogue
        {
            Identifier = new ExchangeCatalogueIdentifier { Identifier = "TEST", DateTime = "2026-11-01T00:00:00Z" },
            DatasetDiscoveryMetadata = [dataset],
        });
        var facts = await ExchangeSetDatasetFactsReader.ReadAsync(exchangeSet, TestContext.Current.CancellationToken);
        return facts.GetValueOrDefault(dataset.RelativePath);
    }

    private void WriteCell(string fileName)
    {
        S101DocumentWriter.WriteToFile(
            Path.Combine(_root, fileName),
            new S101Document
            {
                Identification = new S101DatasetIdentification
                {
                    RecordName = 10,
                    RecordId = 1,
                    EncodingSpecification = "S-100 Part 10a",
                    EncodingSpecificationEdition = "5.2",
                    ProductSpecification = "INT.IHO.S-101.2.0",
                    ProductSpecificationEdition = "2.0.0",
                    DatasetName = fileName,
                    DatasetReferenceDate = "20261101",
                    DatasetLanguage = "EN",
                    DatasetEdition = "3",
                },
                StructureInfo = new S101DatasetStructureInfo { CoordinateMultiplicationFactorX = 1, CoordinateMultiplicationFactorY = 1, CoordinateMultiplicationFactorZ = 1 },
                FeatureTypeCatalogue = new Dictionary<ushort, string>(),
                AttributeTypeCatalogue = new Dictionary<ushort, string> { [1] = "fileReference", [2] = "headline" },
                Points = new Dictionary<uint, S101PointRecord>(),
                CurveSegments = new Dictionary<uint, S101CurveSegmentRecord>(),
                CompositeCurves = new Dictionary<uint, S101CompositeCurveRecord>(),
                Surfaces = new Dictionary<uint, S101SurfaceRecord>(),
                Features = [],
                InformationTypes = new Dictionary<uint, S101InformationRecord>
                {
                    [1] = new() { RecordId = 1, InformationTypeCode = 1, Attributes = [new(1, 1, "101ZZ00NOTE1.TXT"), new(2, 1, "Note")] },
                },
                InformationTypeCatalogue = new Dictionary<ushort, string> { [1] = "NauticalInformation" },
                InformationAssociationCatalogue = new Dictionary<ushort, string>(),
                FeatureAssociationCatalogue = new Dictionary<ushort, string>(),
                RoleCatalogue = new Dictionary<ushort, string>(),
            });
    }

    private void WriteHdf5(string fileName, int crs, double spacing)
    {
        var product = fileName[..3];
        var root = new Hdf5WriteGroup()
            .SetAttribute("productSpecification", $"INT.IHO.S-{product}.2.0.0")
            .SetAttribute("issueDate", "20261101").SetAttribute("issueTime", "063000Z")
            .SetAttribute("horizontalCRS", crs)
            .SetAttribute("metadata", $"MD_{Path.GetFileNameWithoutExtension(fileName)}.XML")
            .SetAttribute("southBoundLatitude", 60d).SetAttribute("westBoundLongitude", 1d)
            .SetAttribute("northBoundLatitude", 61d).SetAttribute("eastBoundLongitude", 2d);
        var feature = root.Group("WaterLevel");
        foreach (var (name, first, last) in new[] { ("WaterLevel.01", "20261101T000000Z", "20261101T120000Z"), ("WaterLevel.02", "20261101T060000Z", "20261102T000000Z") })
        {
            feature.Group(name)
                .SetAttribute("dateTimeOfFirstRecord", first).SetAttribute("dateTimeOfLastRecord", last)
                .SetAttribute("gridSpacingLatitudinal", spacing).SetAttribute("gridSpacingLongitudinal", spacing);
        }

        PureHdfWriter.Write(root, Path.Combine(_root, fileName));
    }
}
