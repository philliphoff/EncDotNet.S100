using System.Xml.Linq;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Datasets.S125.Tests;

public class S125FeatureXmlSourceTests
{
    private static FeatureXmlWriter CreateFeatureXml(S125Dataset dataset) =>
        new(new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes));

    private static readonly GmlReference AtonStatus = new() { Role = "AtoNStatus", Href = "#info1" };

    private static S125Dataset BuildDataset() => new()
    {
        ProductIdentifier = "S-125",
        DatasetIdentifier = "DS_TEST",
        Features =
        [
            new S125Feature
            {
                Id = "f1",
                FeatureType = "LateralBuoy",
                GeometryType = S100GeometryType.Point,
                Points = [new GeoPosition(36.95, -76.0)],
                Curves = [],
                ExteriorRing = [],
                InteriorRings = [],
                Attributes = S100AttributeSet.FromValues(new Dictionary<string, string>
                {
                    ["categoryOfLateralMark"] = "1",
                }),
                References = [AtonStatus],
                InformationReferences = [AtonStatus],
            },
        ],
        InformationTypes =
        [
            new S125InformationType
            {
                Id = "info1",
                TypeCode = "AtonStatusInformation",
                Attributes = S100AttributeSet.FromValues(new Dictionary<string, string>
                {
                    ["changeTypes"] = "1",
                }),
            },
        ],
    };

    [Fact]
    public void GetFeatureXml_EmitsDatasetWithFeaturesAndInformationTypes()
    {
        var source = CreateFeatureXml(BuildDataset());

        var doc = XDocument.Load(source.GetFeatureXml(TestContext.Current.CancellationToken).ReadSubtree());
        var root = doc.Root!;

        Assert.Equal("Dataset", root.Name.LocalName);
        Assert.NotNull(root.Element("Points"));
        Assert.NotNull(root.Element("Features"));
        Assert.NotNull(root.Element("InformationTypes"));

        var feature = root.Element("Features")!.Element("LateralBuoy")!;
        Assert.Equal("f1", feature.Attribute("id")!.Value);
        Assert.Equal("Point", feature.Attribute("primitive")!.Value);

        // Information reference must round-trip with informationRef attr.
        var atonStatus = feature.Element("AtoNStatus")!;
        Assert.Equal("info1", atonStatus.Attribute("informationRef")!.Value);

        // Simple attributes flowed through.
        Assert.Equal("1", feature.Element("categoryOfLateralMark")!.Value);

        // InformationTypes group carries the AtonStatusInformation instance.
        var info = root.Element("InformationTypes")!.Element("AtonStatusInformation")!;
        Assert.Equal("info1", info.Attribute("id")!.Value);
        Assert.Equal("1", info.Element("changeTypes")!.Value);
    }

    [Fact]
    public void FeatureTypesPresent_ReturnsUniqueFeatureCodes()
    {
        var source = CreateFeatureXml(BuildDataset());
        Assert.Contains("LateralBuoy", source.FeatureTypesPresent);
    }
}
