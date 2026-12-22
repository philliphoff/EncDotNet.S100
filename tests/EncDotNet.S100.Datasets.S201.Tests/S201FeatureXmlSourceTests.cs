using System.Xml.Linq;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Datasets.S201.Tests;

public class S201FeatureXmlSourceTests
{
    private static FeatureXmlWriter CreateFeatureXml(S201Dataset dataset) =>
        new(new S201ListedValueDataView(new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes)));

    private static readonly GmlReference AtonStatus = new() { Role = "AtoNStatus", Href = "#info1" };

    private static readonly GmlReference ParentFeature = new() { Role = "theParentFeature", Href = "#structure1" };

    private static S201Dataset BuildDataset() => new()
    {
        ProductIdentifier = "S-201",
        DatasetIdentifier = "DS_TEST",
        Features =
        [
            new S201Feature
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
                References = [AtonStatus, ParentFeature],
                InformationReferences = [AtonStatus],
                FeatureReferences = [ParentFeature],
            },
            new S201Feature
            {
                Id = "structure1",
                FeatureType = "LateralBeacon",
                GeometryType = S100GeometryType.Point,
                Points = [new GeoPosition(36.96, -76.0)],
                Curves = [],
                ExteriorRing = [],
                InteriorRings = [],
                Attributes = S100AttributeSet.FromValues(new Dictionary<string, string>
                {
                    ["categoryOfLateralMark"] = "Starboard-Hand Lateral Mark",
                    ["colour"] = "1",
                }),
                InformationReferences = [],
                FeatureReferences = [],
            },
        ],
        InformationTypes =
        [
            new S201InformationType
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
        Assert.NotNull(root.Element("Features"));
        Assert.NotNull(root.Element("InformationTypes"));

        var feature = root.Element("Features")!.Element("LateralBuoy")!;
        Assert.Equal("f1", feature.Attribute("id")!.Value);
        Assert.Equal("Point", feature.Attribute("primitive")!.Value);

        var atonStatus = feature.Element("AtoNStatus")!;
        Assert.Equal("info1", atonStatus.Attribute("informationRef")!.Value);

        var parent = feature.Element("theParentFeature")!;
        Assert.Equal("structure1", parent.Attribute("featureRef")!.Value);

        Assert.Equal("1", feature.Element("categoryOfLateralMark")!.Value);

        var info = root.Element("InformationTypes")!.Element("AtonStatusInformation")!;
        Assert.Equal("info1", info.Attribute("id")!.Value);
        Assert.Equal("1", info.Element("changeTypes")!.Value);
    }

    [Fact]
    public void GetFeatureXml_SynthesisesDefaultShapeAndColourAfterTheAttributes()
    {
        var doc = XDocument.Load(CreateFeatureXml(BuildDataset()).GetFeatureXml(TestContext.Current.CancellationToken).ReadSubtree());
        var buoy = doc.Root!.Element("Features")!.Element("LateralBuoy")!;

        // Port-hand lateral buoy (code 1): can (2), red (3), after the encoded attributes.
        Assert.Equal(["categoryOfLateralMark", "buoyShape", "colour", "AtoNStatus", "theParentFeature"],
            buoy.Elements().Where(e => e.Name.LocalName != "Point").Select(e => e.Name.LocalName));
        Assert.Equal("2", buoy.Element("buoyShape")!.Value);
        Assert.Equal("3", buoy.Element("colour")!.Value);
    }

    [Fact]
    public void GetFeatureXml_WritesListedValueLabelsAsCodesAndKeepsEncodedColour()
    {
        var doc = XDocument.Load(CreateFeatureXml(BuildDataset()).GetFeatureXml(TestContext.Current.CancellationToken).ReadSubtree());
        var beacon = doc.Root!.Element("Features")!.Element("LateralBeacon")!;

        Assert.Equal("2", beacon.Element("categoryOfLateralMark")!.Value);
        Assert.Equal("1", Assert.Single(beacon.Elements("colour")).Value);
    }

    [Fact]
    public void ListedValueView_AnswersLuaQueriesWithCodesAndDefaults()
    {
        var dataset = BuildDataset();
        var view = new S201ListedValueDataView(new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes));
        Assert.True(view.TryGetHandle("structure1", out var beacon));
        Assert.True(view.TryGetHandle("f1", out var buoy));

        Assert.Equal(["2"], view.GetSimpleAttribute(beacon, null, "categoryOfLateralMark"));
        Assert.Equal(["2"], view.GetSimpleAttribute(buoy, null, "buoyShape"));
        Assert.Equal(["1"], view.GetSimpleAttribute(beacon, null, "colour"));
    }

    [Fact]
    public void FeatureTypesPresent_ReturnsUniqueFeatureCodes()
    {
        var source = CreateFeatureXml(BuildDataset());
        Assert.Contains("LateralBuoy", source.FeatureTypesPresent);
    }
}
