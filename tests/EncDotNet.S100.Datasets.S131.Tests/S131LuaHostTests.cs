using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Scripting;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.Datasets.S131.Tests;

/// <summary>
/// The S-131 Lua host: the generic <see cref="PortrayalLuaDataProvider"/>
/// over a <see cref="GmlPortrayalDataView"/> of S-131 GML (S-100 Part 13
/// §13-8.2; Part 10b), called the way the S-131 rules call it.
/// </summary>
public class S131LuaHostTests
{
    private static readonly Lazy<FeatureCatalogue> Catalogue = new(() =>
    {
        using var stream = Specification.TryOpenFeatureCatalogue("S-131")
            ?? throw new InvalidOperationException("S-131 FC not bundled.");
        return FeatureCatalogueReader.Read(stream);
    });

    private static (PortrayalLuaDataProvider Provider, Dictionary<string, object?> Host) Create(params string[] path)
    {
        var dataset = S131Dataset.Open(Path.Combine([AppContext.BaseDirectory, "TestData", .. path]));
        var view = new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes, Catalogue.Value);
        var provider = new PortrayalLuaDataProvider(view, Catalogue.Value, trace: _ => { });
        var context = new Capture();
        provider.RegisterHostFunctions(context);
        return (provider, context.Globals);
    }

    [Fact]
    public void GetFeatureTypeCode_ResolvesLuaIdsInDatasetOrder()
    {
        // harbour_point.gml has a Bollard, then a MooringBuoy.
        var (provider, _) = Create("harbour_point.gml");

        Assert.Equal("Bollard", provider.GetFeatureTypeCode("1"));
        Assert.Equal("MooringBuoy", provider.GetFeatureTypeCode("2"));
        Assert.Equal("Bollard", provider.GetFeatureTypeCode("1.0"));
        Assert.Null(provider.GetFeatureTypeCode("99999"));
        Assert.Null(provider.GetFeatureTypeCode("not-a-number"));
    }

    [Fact]
    public void Emit_ReferencesTheGmlId()
    {
        var (provider, host) = Create("harbour_point.gml");

        ((Func<string, string, string, bool>)host["HostPortrayalEmit"]!)("2", "PointInstruction:BOYMOR11", "");

        var emitted = Assert.Single(provider.EmittedInstructions);
        Assert.Equal("MooringBuoy", provider.GetFeatureTypeCode(emitted.FeatureRef));
    }

    [Fact]
    public void RoleBoundOnSupertype_AnswersItsAssociation()
    {
        // S-131 FC 2.0.0 binds theInformation → AdditionalInformation on the
        // abstract FeatureType, which Berth inherits. Berth b1 is feature 1;
        // its information type info1 follows the three features.
        var (_, host) = Create("PortrayalDataView", "s131_portrayal_data_view.gml");
        var information = (Func<double, string, string?, List<object>>)host["HostFeatureGetAssociatedInformationIDs"]!;
        var features = (Func<double, string, string?, List<object>>)host["HostFeatureGetAssociatedFeatureIDs"]!;

        Assert.Equal([4.0], information(1, "AdditionalInformation", "theInformation"));
        Assert.Equal([4.0], information(1, "AdditionalInformation", null));
        Assert.Empty(information(1, "TextAssociation", null));
        Assert.Empty(information(1, "AdditionalInformation", "theOrganisation"));
        Assert.Equal([3.0], features(1, "StructureEquipment", null));
        Assert.Equal("NauticalInformation", ((Func<double, string>)host["HostInformationTypeGetCode"]!)(4));
    }

    [Fact]
    public void SharedSurface_ReportsBothFeatures_AndItsRings()
    {
        var (_, host) = Create("PortrayalDataView", "s131_portrayal_data_view.gml");
        var associations = (Func<double, object?>)host["HostFeatureGetSpatialAssociations"]!;
        var data = (Func<string, object?>)host["HostGetSpatialData"]!;
        var users = (Func<string, List<object>>)host["HostSpatialGetAssociatedFeatureIDs"]!;

        var first = (Dictionary<string, object?>)Assert.Single(Assert.IsType<List<object>>(associations(1)));
        var second = (Dictionary<string, object?>)Assert.Single(Assert.IsType<List<object>>(associations(2)));
        Assert.Equal("Surface", first["SpatialType"]);
        Assert.Equal(first["SpatialID"], second["SpatialID"]);

        var surfaceId = (string)first["SpatialID"]!;
        Assert.Equal([1.0, 2.0], users(surfaceId));
        var surface = Assert.IsType<Dictionary<string, object?>>(data(surfaceId));
        var exterior = Assert.IsType<Dictionary<string, object?>>(surface["ExteriorRing"]);
        var ring = Assert.IsType<Dictionary<string, object?>>(data((string)exterior["SpatialID"]!));
        Assert.Equal("Curve", ring["RecordType"]);
        Assert.IsType<Dictionary<string, object?>>(data((string)ring["StartPointID"]!));
    }

    [Fact]
    public void SpatialQuality_IsReachedThroughTheSpatialObject()
    {
        // The Bollard's point carries an information association to q1
        // through theQualityInformation, which the FC binds to the
        // SpatialAssociation association (S-100 Part 10b §10b-11.3).
        var (_, host) = Create("PortrayalDataView", "s131_portrayal_data_view.gml");
        var point = (Dictionary<string, object?>)Assert.Single(
            Assert.IsType<List<object>>(((Func<double, object?>)host["HostFeatureGetSpatialAssociations"]!)(3)));

        var quality = ((Func<string, string, string?, List<object>>)host["HostSpatialGetAssociatedInformationIDs"]!)(
            (string)point["SpatialID"]!, "SpatialAssociation", "theQualityInformation");

        Assert.Equal([5.0], quality);
        Assert.Equal("SpatialQuality", ((Func<double, string>)host["HostInformationTypeGetCode"]!)(5));
    }

    [Fact]
    public void FeatureTypeInfo_IncludesInheritedBindings()
    {
        var (_, host) = Create("harbour_point.gml");

        var berth = ((Func<string, IReadOnlyDictionary<string, object?>>)host["HostGetFeatureTypeInfo"]!)("Berth");
        var bindings = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(berth["AttributeBindings"]);

        // featureName is bound on the abstract FeatureType.
        Assert.True(bindings.ContainsKey("featureName"));
    }

    private sealed class Capture : ILuaContext
    {
        public Dictionary<string, object?> Globals { get; } = new(StringComparer.Ordinal);

        public void Execute(string source)
        {
        }

        public void SetModuleLoader(Func<string, string?> loader)
        {
        }

        public void SetGlobal(string name, object? value) => Globals[name] = value;

        public object? GetGlobal(string name) => Globals.GetValueOrDefault(name);

        public object? Call(string functionName, params object?[] args) => null;

        public object?[] CallMultiReturn(string functionName, params object?[] args) => [];

        public string DescribeError(Exception exception) => exception.Message;

        public void Dispose()
        {
        }
    }
}
